using System;
using System.Collections.Generic;
using System.Linq;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/actions/BringMoveSwap.ts and processTargets/targets/DestinationImpl.ts.

    /// <summary>An edit plus how to find the text it inserted once all edits are applied.</summary>
    internal sealed class DestinationEdit
    {
        public DestinationEdit(TextEdit edit, Func<Range, TextDocument, Range> updateRange)
        {
            Edit = edit;
            UpdateRange = updateRange;
        }

        public TextEdit Edit { get; }
        public Func<Range, TextDocument, Range> UpdateRange { get; }
    }

    /// <summary>Where text goes: replacing a target ("to"), or next to it ("before", "after").</summary>
    internal sealed class Destination
    {
        private readonly TextDocument document;
        private readonly bool isBefore;
        private readonly bool isLineDelimiter;
        private readonly string indentation;

        public Destination(TextDocument document, Target target, string insertionMode)
        {
            this.document = document;
            Target = target;
            InsertionMode = insertionMode;
            isBefore = insertionMode == "before";
            isLineDelimiter = target.InsertionDelimiter.Contains("\n");
            indentation = isLineDelimiter ? Indentation(document, target.ContentRange) : string.Empty;
        }

        public Target Target { get; }
        public string InsertionMode { get; }
        public string InsertionDelimiter => Target.InsertionDelimiter;
        public bool IsRaw => Target.IsRaw;

        public DestinationEdit ConstructChangeEdit(string text, bool skipIndentation = false)
        {
            if (InsertionMode == "to")
                return new DestinationEdit(new TextEdit(Target.ContentRange, text), (range, _) => range);

            var position = InsertionPosition();
            var appliedIndentation = skipIndentation ? string.Empty : indentation;
            var editText = appliedIndentation + text;
            editText = isBefore ? editText + InsertionDelimiter : InsertionDelimiter + editText;
            return new DestinationEdit(new TextEdit(new Range(position, position), editText, isReplace: InsertionMode == "after"),
                (range, after) =>
                {
                    // Find the inserted text itself, between the indentation and delimiter.
                    var start = after.OffsetAt(range.Start) + appliedIndentation.Length;
                    if (!isBefore) start += DelimiterLength(after);
                    return new Range(after.PositionAt(start), after.PositionAt(start + text.Length));
                });
        }

        private Position InsertionPosition()
        {
            var position = isBefore ? Target.ContentRange.Start : Target.ContentRange.End;
            if (!isLineDelimiter) return position;
            // Inserting whole lines at a line's edge goes before its indentation or after its trailing space.
            var trimmed = Documents.TrimmedLine(document, position.Line);
            var line = document.LineRange(position.Line);
            if (position.Equals(isBefore ? trimmed.Start : trimmed.End)) return isBefore ? line.Start : line.End;
            return position;
        }

        private int DelimiterLength(TextDocument after)
        {
            // "\n" is inserted as "\r\n" in a CRLF document.
            var length = InsertionDelimiter.Length;
            return after.Eol == "\r\n" ? length + InsertionDelimiter.Count(character => character == '\n') : length;
        }

        /// <summary>The smallest indentation of the target's lines, ignoring blank lines in multi-line targets.</summary>
        private static string Indentation(TextDocument document, Range range)
        {
            var length = int.MaxValue;
            var result = string.Empty;
            var singleLine = range.Start.Line == range.End.Line;
            for (var line = range.Start.Line; line <= range.End.Line; line++)
            {
                var text = document.LineText(line);
                if (text.Length == 0 || (string.IsNullOrWhiteSpace(text) && !singleLine)) continue;
                var indent = string.IsNullOrWhiteSpace(text) ? text.Length : Documents.TrimmedLine(document, line).Start.Character;
                if (indent < length)
                {
                    length = indent;
                    result = text.Substring(0, indent);
                }
            }
            return result;
        }
    }

    internal static class BringMoveSwap
    {
        private sealed class PlannedEdit
        {
            public PlannedEdit(DestinationEdit edit, bool isSource, Target original)
            {
                Edit = edit;
                IsSource = isSource;
                Original = original;
            }

            public DestinationEdit Edit { get; }
            public bool IsSource { get; }
            public Target Original { get; }
        }

        private sealed class Mark
        {
            public Mark(Range range, bool isSource, Target original)
            {
                Range = range;
                IsSource = isSource;
                Original = original;
            }

            public Range Range { get; }
            public bool IsSource { get; }
            public Target Original { get; }
        }

        /// <summary>"bring" copies the sources to the destinations; "move" also removes the sources.</summary>
        public static CommandResult BringOrMove(EditorState state, bool bring, IReadOnlyList<Target> sources, IReadOnlyList<Destination> destinations)
        {
            var document = state.Document;
            // One source can go to several destinations ("bring air to bat and cap").
            if (sources.Count == 1) sources = Enumerable.Repeat(sources[0], destinations.Count).ToList();
            var shouldJoinSources = sources.Count != destinations.Count && destinations.Count == 1;
            var used = new List<Target>();
            var planned = new List<PlannedEdit>();

            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];
                var destination = index < destinations.Count ? destinations[index] : null;
                if (destination == null && !shouldJoinSources)
                    throw new CursorlessCommandException("Error", "Targets must have same number of args");
                PlannedEdit? destinationEdit = null;
                if (destination != null)
                {
                    var text = shouldJoinSources ? JoinSources(document, sources, destination) : document.GetText(source.ContentRange);
                    destinationEdit = new PlannedEdit(destination.ConstructChangeEdit(text), false, destination.Target);
                    planned.Add(destinationEdit);
                }
                else destination = destinations[0];

                if (used.Contains(source)) continue;
                // Moving a target into a destination that contains it does not delete it.
                if (bring || destinationEdit == null || !ScopeHandler.Contains(destinationEdit.Edit.Edit.Range, source.ContentRange))
                    used.Add(source);
                if (bring)
                {
                    // Not applied: tracks where the source text ends up, for the "source" mark.
                    var sourceEdit = new Destination(document, source, "to").ConstructChangeEdit(document.GetText(destination.Target.ContentRange));
                    planned.Add(new PlannedEdit(sourceEdit, true, source));
                }
            }

            if (!bring)
            {
                foreach (var source in CursorlessEngine.UnifyRemovalTargets(document, used))
                    planned.Add(new PlannedEdit(new DestinationEdit(new TextEdit(source.GetRemovalRange(document), string.Empty), (range, _) => range), true, source));
            }

            var applied = bring ? planned.Where(edit => !edit.IsSource).ToList() : planned;
            var (newDocument, selections, marks) = Perform(state, planned, applied,
                sourceEdits: planned.Where(edit => edit.IsSource).ToList(),
                destinationEdits: planned.Where(edit => !edit.IsSource).ToList());
            return new CommandResult(newDocument, selections, applied.Select(edit => EditApplier.Normalize(document, edit.Edit.Edit)).ToList(),
                marks.Where(mark => !mark.IsSource).Select(Stored).ToList(),
                marks.Where(mark => mark.IsSource).Select(Stored).ToList());
        }

        /// <summary>"swap air with bat": each target's text replaces the other's.</summary>
        public static CommandResult Swap(EditorState state, IReadOnlyList<Target> first, IReadOnlyList<Target> second)
        {
            var document = state.Document;
            var planned = new List<PlannedEdit>();
            for (var index = 0; index < first.Count; index++)
            {
                if (index >= second.Count) throw new CursorlessCommandException("Error", "Targets must have same number of args");
                var one = first[index];
                var other = second[index];
                planned.Add(new PlannedEdit(new Destination(document, other, "to").ConstructChangeEdit(document.GetText(one.ContentRange)), false, other));
                planned.Add(new PlannedEdit(new Destination(document, one, "to").ConstructChangeEdit(document.GetText(other.ContentRange)), true, one));
            }
            var (newDocument, selections, marks) = Perform(state, planned, planned, new List<PlannedEdit>(), planned);
            return new CommandResult(newDocument, selections, planned.Select(edit => EditApplier.Normalize(document, edit.Edit.Edit)).ToList(),
                marks.Select(Stored).ToList(), new List<Target>());
        }

        private static string JoinSources(TextDocument document, IReadOnlyList<Target> sources, Destination destination) =>
            string.Concat(sources.Select((source, index) =>
            {
                var text = document.GetText(source.ContentRange);
                var delimiter = !destination.IsRaw ? destination.InsertionDelimiter : !source.IsRaw ? source.InsertionDelimiter : null;
                return index > 0 && delimiter != null ? delimiter + text : text;
            }));

        private static (TextDocument Document, IReadOnlyList<Selection> Selections, List<Mark> Marks) Perform(EditorState state,
            List<PlannedEdit> planned, List<PlannedEdit> applied, List<PlannedEdit> sourceEdits, List<PlannedEdit> destinationEdits)
        {
            var document = state.Document;
            var edits = applied.Select(edit => EditApplier.Normalize(document, edit.Edit.Edit)).ToList();
            var sourceRanges = new TrackedRanges(sourceEdits.Select(edit => edit.Edit.Edit.Range), open: false);
            // The inserted text is tracked with open ends, so it grows to cover what was inserted.
            var destinationRanges = new TrackedRanges(destinationEdits.Select(edit => edit.Edit.Edit.Range), open: true);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            var newDocument = EditApplier.Apply(document, edits, sourceRanges, destinationRanges, selections);

            var marks = sourceEdits.Select((edit, index) => new Mark(edit.Edit.UpdateRange(sourceRanges.Ranges[index], newDocument), true, edit.Original))
                .Concat(destinationEdits.Select((edit, index) => new Mark(edit.Edit.UpdateRange(destinationRanges.Ranges[index], newDocument), false, edit.Original)))
                .OrderBy(mark => planned.FindIndex(edit => ReferenceEquals(edit.Original, mark.Original)))
                .ToList();
            return (newDocument, CursorlessEngine.Reselect(state.Selections, selections), marks);
        }

        /// <summary>A "that" or "source" mark, stored the way Cursorless stores selections.</summary>
        private static Target Stored(Mark mark) => Target.Untyped(mark.Range, mark.Original.IsReversed, hasExplicitRange: true);
    }
}
