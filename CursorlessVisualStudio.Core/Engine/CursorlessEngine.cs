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
        public string LanguageId { get; }
        public LanguageCaptures? Captures { get; }
    }

    public sealed class CommandResult
    {
        internal CommandResult(TextDocument document, IReadOnlyList<Selection> selections, IReadOnlyList<TextEdit> edits,
            IReadOnlyList<Target>? thatTargets, IReadOnlyList<Target>? sourceTargets = null,
            Position? scrollPosition = null, string? scrollAlignment = null,
            IReadOnlyList<Range>? toggleLineCommentRanges = null,
            IReadOnlyList<Range>? toggleBlockCommentRanges = null,
            SnippetInsertionRequest? snippetInsertion = null,
            IReadOnlyList<int>? toggleLineBreakpointLines = null)
        {
            Document = document;
            Selections = selections;
            Edits = edits;
            ThatTargets = thatTargets;
            SourceTargets = sourceTargets;
            ScrollPosition = scrollPosition;
            ScrollAlignment = scrollAlignment;
            ToggleLineCommentRanges = toggleLineCommentRanges;
            ToggleBlockCommentRanges = toggleBlockCommentRanges;
            SnippetInsertion = snippetInsertion;
            ToggleLineBreakpointLines = toggleLineBreakpointLines;
        }

        public TextDocument Document { get; }
        public IReadOnlyList<Selection> Selections { get; }
        public IReadOnlyList<TextEdit> Edits { get; }
        public IReadOnlyList<Target>? ThatTargets { get; }
        public IReadOnlyList<Target>? SourceTargets { get; }
        public Position? ScrollPosition { get; }
        public string? ScrollAlignment { get; }
        /// <summary>Line ranges to pass to the host IDE's native toggle-comment command.</summary>
        public IReadOnlyList<Range>? ToggleLineCommentRanges { get; }
        /// <summary>Text ranges to pass to the host IDE's native toggle-block-comment command.</summary>
        public IReadOnlyList<Range>? ToggleBlockCommentRanges { get; }
        /// <summary>A community Cursorless snippet to insert through the host editor's native snippet engine.</summary>
        public SnippetInsertionRequest? SnippetInsertion { get; }
        /// <summary>Line numbers on which the host IDE should toggle native line breakpoints.</summary>
        public IReadOnlyList<int>? ToggleLineBreakpointLines { get; }
    }

    public sealed class CursorlessCommandException : Exception
    {
        public CursorlessCommandException(string errorName, string message) : base(message) => ErrorName = errorName;
        public string ErrorName { get; }
    }

    public static class CursorlessEngine
    {
        public const int SupportedVersion = 7;

        public static readonly IReadOnlyCollection<string> SupportedActions = new[]
        {
            "setSelection", "setSelectionBefore", "setSelectionAfter", "addSelection", "addSelectionBefore", "addSelectionAfter", "deselect", "clearAndSetSelection", "remove", "breakLine",
            "replaceWithTarget", "moveToTarget", "swapTargets", "scrollToTop", "scrollToCenter", "scrollToBottom",
            "editNewLineBefore", "editNewLineAfter", "insertEmptyLineBefore", "insertEmptyLineAfter", "insertCopyBefore", "insertCopyAfter", "wrapWithPairedDelimiter",
            "indentLine", "outdentLine", "toggleLineComment", "toggleBlockComment", "toggleLineBreakpoint", "increment", "decrement", "joinLines", "insertSnippet", "replace", "executeCommand"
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
            var context = new TargetContext(state, hats);

            if (name == "toggleLineBreakpoint")
            {
                CheckOptions(action, "target");
                var breakpointTargets = context.Targets(Required(action, "target"), defaultToLine: true);
                var lines = breakpointTargets.Select(target => target.ContentRange.Start.Line).Distinct().OrderBy(line => line).ToList();
                return new CommandResult(state.Document, state.Selections, Array.Empty<TextEdit>(), breakpointTargets,
                    toggleLineBreakpointLines: lines);
            }

            switch (name)
            {
                case "addSelection":
                case "addSelectionBefore":
                case "addSelectionAfter":
                {
                    CheckOptions(action, "target");
                    var appendTargets = context.Targets(Required(action, "target"));
                    var selectionsToAdd = appendTargets.Select(target => name switch
                    {
                        "addSelectionBefore" => new Selection(target.ContentRange.Start, target.ContentRange.Start),
                        "addSelectionAfter" => new Selection(target.ContentRange.End, target.ContentRange.End),
                        _ => target.ContentSelection
                    });
                    var selections = state.Selections.Concat(selectionsToAdd).ToList();
                    return new CommandResult(state.Document, selections, Array.Empty<TextEdit>(), appendTargets);
                }
                case "executeCommand":
                {
                    CheckOptions(action, "commandId", "options", "target");
                    var commandId = Text(action["commandId"])
                        ?? throw new FormatException("The executeCommand action has no commandId.");
                    var options = action["options"] == null
                        ? new JObject()
                        : action["options"] as JObject
                            ?? throw new FormatException("The executeCommand options must be an object.");
                    foreach (var option in options.Properties())
                        if (option.Name != "restoreSelection")
                            throw new NotSupportedException($"The '{option.Name}' option of executeCommand is not supported in Visual Studio yet.");
                    if (options["restoreSelection"] != null && options["restoreSelection"]!.Type != JTokenType.Boolean)
                        throw new FormatException("The restoreSelection option must be a boolean.");
                    var restoreSelection = options["restoreSelection"]?.Value<bool>() ?? true;
                    var casing = commandId switch
                    {
                        "editor.action.transformToLowercase" => TextCase.Lower,
                        "editor.action.transformToUppercase" => TextCase.Upper,
                        "editor.action.transformToTitlecase" => TextCase.Title,
                        _ => throw new NotSupportedException($"The Cursorless executeCommand '{commandId}' is not supported in Visual Studio yet.")
                    };
                    var casingTargets = context.Targets(Required(action, "target"));
                    return CursorlessEditingActions.TransformCase(state, casingTargets, casing, restoreSelection);
                }
                case "replace":
                {
                    CheckOptions(action, "replaceWith", "destination");
                    var replacementDestinations = context.Destinations(Required(action, "destination"));
                    var replacement = action["replaceWith"];
                    IReadOnlyList<string> replacementTexts;
                    if (replacement is JArray replacementValues)
                    {
                        var values = replacementValues.Select(value => value.Type == JTokenType.String
                            ? value.ToString()
                            : throw new FormatException("Every replaceWith value must be a string.")).ToList();
                        replacementTexts = values.Count == 1
                            ? Enumerable.Repeat(values[0], replacementDestinations.Count).ToList()
                            : values;
                    }
                    else if (replacement is JObject numberRange
                        && numberRange["start"]?.Type == JTokenType.Integer)
                    {
                        var first = numberRange["start"]!.Value<long>();
                        replacementTexts = Enumerable.Range(0, replacementDestinations.Count)
                            .Select(index => checked(first + index).ToString(System.Globalization.CultureInfo.InvariantCulture))
                            .ToList();
                    }
                    else
                        throw new FormatException("The replace action has no valid replaceWith values.");
                    return CursorlessEditingActions.Replace(state, replacementDestinations, replacementTexts);
                }
                case "insertSnippet":
                {
                    CheckOptions(action, "snippetDescription", "destination");
                    var description = action["snippetDescription"] as JObject
                        ?? throw new FormatException("The snippet action has no snippetDescription.");
                    var destinations = context.Destinations(Required(action, "destination"));
                    if (destinations.Count != 1)
                        throw new NotSupportedException("Inserting one snippet into multiple destinations is not supported in Visual Studio yet.");
                    var destination = destinations[0];
                    if (destination.InsertionMode != "to")
                        throw new NotSupportedException("Snippet insertion before or after a target is not supported yet; insert at the caret or replace a selection.");
                    var snippet = CursorlessSnippetResolver.Resolve(description, state.LanguageId, destination.Target.ContentRange);
                    return new CommandResult(state.Document, state.Selections, Array.Empty<TextEdit>(), null,
                        snippetInsertion: snippet);
                }
                case "indentLine":
                case "outdentLine":
                {
                    CheckOptions(action, "target");
                    var target = Required(action, "target");
                    var (indentationTargets, originalTargets) = context.TargetsWithDefaultLine(target);
                    return CursorlessEditingActions.IndentLines(state, indentationTargets, name == "indentLine",
                        originalTargets);
                }
                case "increment":
                case "decrement":
                {
                    CheckOptions(action, "target");
                    var numberTargets = context.Targets(Required(action, "target"));
                    return CursorlessEditingActions.IncrementDecrement(state, numberTargets, name == "increment");
                }
                case "joinLines":
                {
                    CheckOptions(action, "target");
                    var joinTargets = context.Targets(Required(action, "target"), defaultToLine: true);
                    if (joinTargets.Any(target => target.TextualType != TextualType.Line))
                        throw new NotSupportedException("Joining token targets is not supported in Visual Studio yet; use a line target.");
                    return CursorlessEditingActions.JoinLines(state, joinTargets);
                }
                case "toggleBlockComment":
                {
                    CheckOptions(action, "target");
                    var blockCommentTargets = context.Targets(Required(action, "target"));
                    return CursorlessEditingActions.ToggleBlockComment(state, blockCommentTargets);
                }
                case "toggleLineComment":
                {
                    CheckOptions(action, "target");
                    var commentTargets = context.Targets(Required(action, "target"), defaultToLine: true);
                    return CursorlessEditingActions.ToggleLineComment(state, commentTargets);
                }
                case "editNewLineBefore":
                case "editNewLineAfter":
                {
                    CheckOptions(action, "target");
                    var target = Required(action, "target");
                    var (editingTargets, originalTargets) = context.TargetsWithDefaultLine(target);
                    return CursorlessEditingActions.EditNewLine(state, editingTargets, originalTargets,
                        name == "editNewLineBefore");
                }
                case "insertEmptyLineBefore":
                case "insertEmptyLineAfter":
                {
                    CheckOptions(action, "target");
                    var target = Required(action, "target");
                    var (emptyLineTargets, originalTargets) = context.TargetsWithDefaultLine(target);
                    return CursorlessEditingActions.InsertEmptyLine(state, emptyLineTargets, originalTargets,
                        name == "insertEmptyLineBefore");
                }
                case "insertCopyBefore":
                case "insertCopyAfter":
                {
                    CheckOptions(action, "target");
                    var cloneTargets = context.Targets(Required(action, "target"), defaultToLine: true);
                    return CursorlessEditingActions.Clone(state, cloneTargets, name == "insertCopyBefore");
                }
                case "wrapWithPairedDelimiter":
                {
                    CheckOptions(action, "left", "right", "target");
                    var left = Text(action["left"]) ?? throw new FormatException("The wrap action has no left delimiter.");
                    var right = Text(action["right"]) ?? throw new FormatException("The wrap action has no right delimiter.");
                    var wrapTargets = context.Targets(Required(action, "target"));
                    return CursorlessEditingActions.Wrap(state, wrapTargets, left, right);
                }
                case "replaceWithTarget":
                case "moveToTarget":
                {
                    CheckOptions(action, "source", "destination");
                    context.AllowDuplicateTargets = name == "replaceWithTarget";
                    var sources = context.Targets(Required(action, "source"));
                    var destinations = context.Destinations(Required(action, "destination"));
                    return BringMoveSwap.BringOrMove(state, name == "replaceWithTarget", sources, destinations);
                }
                case "swapTargets":
                {
                    CheckOptions(action, "target1", "target2");
                    var first = context.Targets(Required(action, "target1"));
                    var second = context.Targets(Required(action, "target2"));
                    return BringMoveSwap.Swap(state, first, second);
                }
            }

            CheckOptions(action, "target");
            var targets = context.Targets(Required(action, "target"));
            switch (name)
            {
                case "scrollToTop": return Scroll(state, targets, "top");
                case "scrollToCenter": return Scroll(state, targets, "center");
                case "scrollToBottom": return Scroll(state, targets, "bottom");
                case "setSelection": return SetSelection(state, targets, target => target.ContentSelection);
                case "setSelectionBefore": return SetSelection(state, targets, target => new Selection(target.ContentRange.Start, target.ContentRange.Start));
                case "setSelectionAfter": return SetSelection(state, targets, target => new Selection(target.ContentRange.End, target.ContentRange.End));
                case "deselect": return Deselect(state, targets);
                case "breakLine": return CursorlessEditingActions.BreakLine(state, targets);
                case "remove": return Remove(state, targets);
                case "clearAndSetSelection": return Clear(state, targets);
                default:
                    throw new NotSupportedException($"The Cursorless action '{name}' is not supported in Visual Studio yet.");
            }
        }

        private static void CheckOptions(JObject action, params string[] allowed)
        {
            foreach (var property in action.Properties())
                if (property.Name != "name" && !allowed.Contains(property.Name))
                    throw new NotSupportedException($"The '{property.Name}' option of '{Text(action["name"])}' is not supported.");
        }

        private static JObject Required(JObject action, string name) =>
            action[name] as JObject ?? throw new FormatException($"The Cursorless command has no {name}.");

        private static CommandResult SetSelection(EditorState state, IReadOnlyList<Target> targets, Func<Target, Selection> select) =>
            new CommandResult(state.Document, targets.Select(select).ToList(), Array.Empty<TextEdit>(), targets);

        private static CommandResult Scroll(EditorState state, IReadOnlyList<Target> targets, string alignment) =>
            new CommandResult(state.Document, state.Selections, Array.Empty<TextEdit>(), targets,
                scrollPosition: targets[0].ContentRange.Start, scrollAlignment: alignment);

        private static CommandResult Deselect(EditorState state, IReadOnlyList<Target> targets)
        {
            // Match Cursorless: deselect any selection that has a non-empty intersection
            // with a target. Empty caret selections are removed only when the target is
            // also empty at that position.
            var selections = state.Selections
                .Where(selection => !targets.Any(target =>
                {
                    var intersection = target.ContentRange.Intersection(selection.Range);
                    return intersection.HasValue &&
                        (!intersection.Value.IsEmpty || selection.IsEmpty);
                }))
                .ToList();

            if (selections.Count == 0)
                throw new CursorlessCommandException(
                    "SelectionRequiredError",
                    "Can't deselect every selection. At least one is required");

            return new CommandResult(state.Document, selections, Array.Empty<TextEdit>(), targets);
        }

        private static CommandResult Remove(EditorState state, IReadOnlyList<Target> targets)
        {
            var document = state.Document;
            var unified = UnifyRemovalTargets(document, targets);
            var edits = unified.Select(target => new TextEdit(target.GetRemovalRange(document), string.Empty)).ToList();
            var editRanges = new TrackedRanges(edits.Select(edit => edit.Range), open: false);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            var newDocument = EditApplier.Apply(document, edits, editRanges, selections);
            var that = unified.Select((target, index) =>
                Target.RawSelection(editRanges.Ranges[index], target.IsReversed)).ToList();
            return new CommandResult(newDocument, Reselect(state.Selections, selections), edits, that);
        }

        private static CommandResult Clear(EditorState state, IReadOnlyList<Target> targets)
        {
            var plain = targets.Select(target => Target.RawSelection(target.ContentRange, target.IsReversed)).ToList();
            var removed = Remove(state, plain);
            var selections = removed.ThatTargets!.Select(target => target.ContentSelection).ToList();
            return new CommandResult(removed.Document, selections, removed.Edits, removed.ThatTargets);
        }

        internal static IReadOnlyList<Selection> Reselect(IReadOnlyList<Selection> original, TrackedRanges updated) =>
            original.Select((selection, index) => Selection.FromRange(updated.Ranges[index], selection.IsReversed)).ToList();

        internal static IReadOnlyList<Target> UnifyRemovalTargets(TextDocument document, IReadOnlyList<Target> targets)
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

        private static Target Merge(TextDocument document, List<Target> group)
        {
            if (group.Count == 1) return group[0];

            var merged = Ranges.FromAnchorToActive(document, group[0], group[group.Count - 1], false, false);
            return group.All(target => target.Kind == TargetKind.RawSelection)
                ? Target.RawSelection(merged.ContentRange, merged.IsReversed)
                : merged;
        }

        private static string? Text(JToken? token) => token?.Type == JTokenType.String ? (string?)token : null;
    }

    internal sealed class TargetContext
    {
        private readonly EditorState state;
        private readonly TargetPipeline pipeline;
        private readonly List<JObject> previous = new List<JObject>();

        public TargetContext(EditorState state, IHatLookup hats)
        {
            this.state = state;
            pipeline = new TargetPipeline(state, hats);
        }

        public bool AllowDuplicateTargets { get; set; }

        public IReadOnlyList<Target> Targets(JObject partial, bool defaultToLine = false)
        {
            var full = Inference.Infer(partial, previous);
            if (defaultToLine) AddDefaultLineScope(full);
            previous.Add(partial);
            return Distinct(pipeline.Process(full));
        }

        public (IReadOnlyList<Target> EditingTargets, IReadOnlyList<Target> OriginalTargets)
            TargetsWithDefaultLine(JObject partial)
        {
            var full = Inference.Infer(partial, previous);
            var originalTargets = Distinct(pipeline.ProcessOriginal((JObject)full.DeepClone()));
            AddDefaultLineScope(full);
            previous.Add(partial);
            return (Distinct(pipeline.Process(full)), originalTargets);
        }

        private IReadOnlyList<Target> Distinct(IReadOnlyList<Target> targets) =>
            AllowDuplicateTargets ? targets
                : targets.GroupBy(target => target.EqualityKey).Select(group => group.First()).ToList();

        private static void AddDefaultLineScope(JObject target)
        {
            switch (Json.Text(target["type"]))
            {
                case "primitive":
                {
                    var modifiers = target["modifiers"] as JArray;
                    if (modifiers == null || modifiers.Count == 0)
                        target["modifiers"] = new JArray(new JObject
                        {
                            ["type"] = "modifyIfUntyped",
                            ["modifier"] = new JObject
                            {
                                ["type"] = "containingScope",
                                ["scopeType"] = new JObject { ["type"] = "line" }
                            }
                        });
                    break;
                }
                case "list":
                    foreach (var element in (target["elements"] as JArray ?? new JArray()).OfType<JObject>())
                        AddDefaultLineScope(element);
                    break;
                case "range":
                    if (target["anchor"] is JObject anchor) AddDefaultLineScope(anchor);
                    if (target["active"] is JObject active) AddDefaultLineScope(active);
                    break;
            }
        }

        public IReadOnlyList<Destination> Destinations(JObject destination)
        {
            switch (Json.Text(destination["type"]))
            {
                case "list":
                    return (destination["destinations"] as JArray ?? throw new FormatException("The destination list is empty."))
                        .OfType<JObject>().SelectMany(Destinations).ToList();
                case "primitive":
                {
                    var mode = Json.Text(destination["insertionMode"]) ?? "to";
                    if (mode != "to" && mode != "before" && mode != "after")
                        throw new NotSupportedException($"The insertion mode '{mode}' is not supported.");
                    var target = destination["target"] as JObject ?? throw new FormatException("The destination has no target.");
                    return Targets(target).Select(current => new Destination(state.Document, current, mode)).ToList();
                }
                case "implicit":
                    return Targets(new JObject { ["type"] = "implicit" }).Select(current => new Destination(state.Document, current, "to")).ToList();
                default:
                    throw new NotSupportedException($"'{Json.Text(destination["type"]) ?? "?"}' destinations are not supported.");
            }
        }
    }
}
