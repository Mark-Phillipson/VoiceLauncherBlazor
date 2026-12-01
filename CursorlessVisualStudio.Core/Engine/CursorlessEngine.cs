using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CursorlessVisualStudio.Core.Engine
{
    // Action semantics follow the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/actions and processTargets.

    /// <summary>Finds the token under a hat, by Cursorless hat style ("blue", "blue-wing") and character.</summary>
    public interface IHatLookup
    {
        bool TryGetToken(string hatStyle, string character, out Range token);
    }

    public sealed class EditorState
    {
        public EditorState(TextDocument document, IReadOnlyList<Selection> selections, string languageId = "plaintext",
            LanguageCaptures? captures = null)
        {
            Captures = captures;
            Document = document ?? throw new ArgumentNullException(nameof(document));
            Selections = selections ?? throw new ArgumentNullException(nameof(selections));
            LanguageId = languageId ?? throw new ArgumentNullException(nameof(languageId));
        }

        public TextDocument Document { get; }
        public IReadOnlyList<Selection> Selections { get; }
        /// <summary>A VS Code language id such as "csharp" or "css". It changes how identifiers split.</summary>
        public string LanguageId { get; }
        /// <summary>
        /// Strings, comments, and operators from the language's syntax tree, used to match pairs.
        /// <see cref="LanguageCaptures.None"/> for languages without one; null if unknown, which
        /// makes pair commands unsupported rather than approximate.
        /// </summary>
        public LanguageCaptures? Captures { get; }
    }

    public sealed class CommandResult
    {
        internal CommandResult(TextDocument document, IReadOnlyList<Selection> selections, IReadOnlyList<TextEdit> edits,
            IReadOnlyList<Target>? thatTargets)
        {
            Document = document;
            Selections = selections;
            Edits = edits;
            ThatTargets = thatTargets;
        }

        /// <summary>The document after the command.</summary>
        public TextDocument Document { get; }
        /// <summary>The editor selections after the command, in the new document.</summary>
        public IReadOnlyList<Selection> Selections { get; }
        /// <summary>The edits to apply, all against the original document.</summary>
        public IReadOnlyList<TextEdit> Edits { get; }
        /// <summary>What "that" refers to after the command.</summary>
        public IReadOnlyList<Target>? ThatTargets { get; }
    }

    /// <summary>
    /// An error Cursorless itself would raise for this command, such as a hat that does not exist.
    /// Unimplemented features throw <see cref="NotSupportedException"/> instead.
    /// </summary>
    public sealed class CursorlessCommandException : Exception
    {
        public CursorlessCommandException(string errorName, string message) : base(message) => ErrorName = errorName;

        /// <summary>The error name Cursorless records in test fixtures (thrownError.name).</summary>
        public string ErrorName { get; }
    }

    /// <summary>
    /// Runs Cursorless commands against a plain text model. It does not depend on any IDE: the
    /// Visual Studio extension and the recorded-fixture tests both drive it.
    /// </summary>
    public static class CursorlessEngine
    {
        public const int SupportedVersion = 7;

        public static readonly IReadOnlyCollection<string> SupportedActions = new[]
        {
            "setSelection", "setSelectionBefore", "setSelectionAfter", "clearAndSetSelection", "remove"
        };

        public static CommandResult Execute(JObject command, EditorState state, IHatLookup hats)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (hats == null) throw new ArgumentNullException(nameof(hats));
            var version = command["version"];
            if (version?.Type != JTokenType.Integer || (long)version != SupportedVersion)
                throw new NotSupportedException(
                    $"Cursorless command version {(version == null ? "(missing)" : version.ToString())} is not supported; version {SupportedVersion} is required.");
            if (!(command["action"] is JObject action))
                throw new FormatException("The Cursorless command has no action.");
            var name = Text(action["name"]) ?? throw new FormatException("The Cursorless action has no name.");
            if (!SupportedActions.Contains(name))
                throw new NotSupportedException($"The Cursorless action '{name}' is not supported in Visual Studio yet.");
            foreach (var property in action.Properties())
            {
                if (property.Name != "name" && property.Name != "target")
                    throw new NotSupportedException($"The '{property.Name}' option of '{name}' is not supported.");
            }
            if (!(action["target"] is JObject partial)) throw new FormatException("The Cursorless command has no target.");
            // Like Cursorless, a target named twice ("take air and air") is used once.
            var targets = new TargetPipeline(state, hats).Process(Inference.Infer(partial, new List<JObject>()))
                .GroupBy(target => target.EqualityKey).Select(group => group.First()).ToList();

            switch (name)
            {
                case "setSelection":
                    return SetSelection(state, targets, target => target.ContentSelection);
                case "setSelectionBefore":
                    return SetSelection(state, targets, target => new Selection(target.ContentRange.Start, target.ContentRange.Start));
                case "setSelectionAfter":
                    return SetSelection(state, targets, target => new Selection(target.ContentRange.End, target.ContentRange.End));
                case "remove":
                    return Remove(state, targets);
                case "clearAndSetSelection":
                    return Clear(state, targets);
                default:
                    throw new NotSupportedException($"The Cursorless action '{name}' is not supported in Visual Studio yet.");
            }
        }

        private static CommandResult SetSelection(EditorState state, IReadOnlyList<Target> targets, Func<Target, Selection> select) =>
            new CommandResult(state.Document, targets.Select(select).ToList(), Array.Empty<TextEdit>(), targets);

        private static CommandResult Remove(EditorState state, IReadOnlyList<Target> targets)
        {
            var document = state.Document;
            var unified = UnifyRemovalTargets(document, targets);
            var edits = unified.Select(target => new TextEdit(target.GetRemovalRange(document), string.Empty)).ToList();
            var editRanges = edits.Select(edit => Selection.FromRange(edit.Range, false)).ToList<Selection>();
            var selections = state.Selections.ToList<Selection>();
            var newDocument = EditApplier.Apply(document, edits, new List<IList<Selection>> { editRanges, selections });
            var that = unified.Select((target, index) => Target.RawSelection(editRanges[index].Range, target.IsReversed)).ToList();
            return new CommandResult(newDocument, selections, edits, that);
        }

        private static CommandResult Clear(EditorState state, IReadOnlyList<Target> targets)
        {
            // Clear removes exactly the content, not the surrounding whitespace, then selects the gaps.
            var plain = targets.Select(target => Target.Plain(target.ContentRange, target.IsReversed)).ToList();
            var removed = Remove(state, plain);
            var selections = removed.ThatTargets!.Select(target => target.ContentSelection).ToList();
            return new CommandResult(removed.Document, selections, removed.Edits, removed.ThatTargets);
        }

        /// <summary>Merges targets whose removal ranges overlap or touch, as Cursorless does before deleting.</summary>
        private static IReadOnlyList<Target> UnifyRemovalTargets(TextDocument document, IReadOnlyList<Target> targets)
        {
            if (targets.Count < 2) return targets;
            var results = targets.OrderBy(target => target.ContentRange.Start).ToList();
            bool merged;
            do
            {
                var next = new List<Target>();
                var group = new List<Target>();
                foreach (var target in results)
                {
                    if (group.Count > 0 && group[group.Count - 1].GetRemovalRange(document)
                        .Intersection(target.GetRemovalRange(document)) == null)
                    {
                        next.Add(Merge(document, group));
                        group = new List<Target>();
                    }
                    group.Add(target);
                }
                next.Add(Merge(document, group));
                merged = next.Count != results.Count;
                results = next;
            }
            while (merged);
            return results;
        }

        private static Target Merge(TextDocument document, List<Target> group) =>
            group.Count == 1 ? group[0] : Ranges.FromAnchorToActive(document, group[0], group[group.Count - 1], false, false);

        private static string? Text(JToken? token) => token?.Type == JTokenType.String ? (string?)token : null;
    }
}
