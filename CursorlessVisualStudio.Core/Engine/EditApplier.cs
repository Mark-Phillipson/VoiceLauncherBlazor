using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/core/updateSelections.

    /// <summary>
    /// Ranges carried through a set of edits. Closed ranges never grow to include text inserted at
    /// their edges (editor selections); open ranges do (the text an action just inserted).
    /// </summary>
    internal sealed class TrackedRanges
    {
        public TrackedRanges(IEnumerable<Range> ranges, bool open)
        {
            Ranges = ranges.ToList();
            Open = open;
        }

        public List<Range> Ranges { get; }
        public bool Open { get; }
    }

    /// <summary>
    /// Applies edits that were all expressed against the same original document, and moves ranges
    /// through them the way Cursorless does.
    /// </summary>
    internal static class EditApplier
    {
        /// <summary>
        /// Like VS Code, inserted text takes the document's line endings, so a line brought into a
        /// CRLF file gets "\r\n". Visual Studio does not do this itself.
        /// </summary>
        public static TextEdit Normalize(TextDocument document, TextEdit edit)
        {
            var text = edit.Text.Replace("\r\n", "\n");
            if (document.Eol == "\r\n") text = text.Replace("\n", "\r\n");
            return text == edit.Text ? edit : new TextEdit(edit.Range, text, edit.IsReplace);
        }

        public static TextDocument Apply(TextDocument document, IReadOnlyList<TextEdit> edits, params TrackedRanges[] tracked)
        {
            var changes = edits.Select(edit => new Change(document.OffsetAt(edit.Range.Start),
                document.OffsetAt(edit.Range.End), edit.Text, edit.IsReplace)).ToList();
            var ordered = changes.OrderBy(change => change.Start).ToList();
            for (var index = 1; index < ordered.Count; index++)
            {
                if (ordered[index].Start < ordered[index - 1].End)
                    throw new InvalidOperationException("Cursorless produced overlapping edits.");
            }

            var text = new StringBuilder(document.Text);
            // Apply from the end so earlier offsets stay valid. At the same position the first edit
            // ends up first in the document.
            foreach (var item in changes.Select((change, order) => (change, order))
                .OrderByDescending(item => item.change.Start).ThenByDescending(item => item.order))
                text.Remove(item.change.Start, item.change.End - item.change.Start).Insert(item.change.Start, item.change.Text);
            var result = new TextDocument(text.ToString());

            foreach (var set in tracked)
            {
                for (var index = 0; index < set.Ranges.Count; index++)
                {
                    var range = set.Ranges[index];
                    var start = document.OffsetAt(range.Start);
                    var end = document.OffsetAt(range.End);
                    var startShift = 0;
                    var endShift = 0;
                    // Each change is handled independently against the original offsets.
                    foreach (var change in changes)
                    {
                        var (newStart, newEnd) = Update(change, start, end, set.Open);
                        startShift += newStart - start;
                        endShift += newEnd - end;
                    }
                    set.Ranges[index] = new Range(result.PositionAt(start + startShift), result.PositionAt(end + endShift));
                }
            }
            return result;
        }

        private static (int Start, int End) Update(Change change, int start, int end, bool open)
        {
            // Edit strictly after the range, or strictly before it.
            if (change.Start > end) return (start, end);
            if (change.End < start) return (start + change.Displacement, end + change.Displacement);

            if (change.End > change.Start)
            {
                // Delete or replace: an edge inside the replaced text is clamped to the end of the new text.
                var finalEnd = change.End + change.Displacement;
                return (change.End <= start ? start + change.Displacement : Math.Min(start, finalEnd),
                    change.End <= end ? end + change.Displacement : Math.Min(end, finalEnd));
            }

            var insertedEnd = change.Start + change.Text.Length;
            if (start == end)
            {
                // An insertion at an empty range: a replace keeps the range on the left, otherwise it
                // moves right. Open ranges grow to contain the inserted text either way.
                if (open) return (change.Start, insertedEnd);
                return change.IsReplace ? (change.Start, change.Start) : (insertedEnd, insertedEnd);
            }
            if (change.Start > start && change.Start < end) return (start, end + change.Displacement);
            if (change.Start == start) return open ? (start, end + change.Displacement) : (start + change.Displacement, end + change.Displacement);
            return open ? (start, end + change.Displacement) : (start, end);
        }

        private sealed class Change
        {
            public Change(int start, int end, string text, bool isReplace)
            {
                Start = start;
                End = end;
                Text = text;
                IsReplace = isReplace;
            }

            public int Start { get; }
            public int End { get; }
            public string Text { get; }
            public bool IsReplace { get; }
            public int Displacement => Text.Length - (End - Start);
        }
    }
}
