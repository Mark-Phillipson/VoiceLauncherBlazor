using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/core/updateSelections.

    /// <summary>
    /// Applies edits that were all expressed against the same original document, and moves ranges
    /// through them the way Cursorless does, with closed (non-expanding) range ends.
    /// </summary>
    internal static class EditApplier
    {
        public static TextDocument Apply(TextDocument document, IReadOnlyList<TextEdit> edits,
            IList<IList<Selection>> selectionsToUpdate)
        {
            var changes = edits.Select(edit => new Change(document.OffsetAt(edit.Range.Start),
                document.OffsetAt(edit.Range.End), edit.Text)).ToList();
            var ordered = changes.OrderBy(change => change.Start).ToList();
            for (var index = 1; index < ordered.Count; index++)
            {
                if (ordered[index].Start < ordered[index - 1].End)
                    throw new InvalidOperationException("Cursorless produced overlapping edits.");
            }

            var text = new StringBuilder(document.Text);
            // Apply from the end so earlier offsets stay valid. Equal starts keep their order.
            foreach (var change in ordered.Select((change, order) => (change, order))
                .OrderByDescending(item => item.change.Start).ThenByDescending(item => item.order))
                text.Remove(change.change.Start, change.change.End - change.change.Start).Insert(change.change.Start, change.change.Text);
            var result = new TextDocument(text.ToString());

            foreach (var selections in selectionsToUpdate)
            {
                for (var index = 0; index < selections.Count; index++)
                {
                    var selection = selections[index];
                    var range = selection.Range;
                    var start = document.OffsetAt(range.Start);
                    var end = document.OffsetAt(range.End);
                    var startShift = 0;
                    var endShift = 0;
                    foreach (var change in changes)
                    {
                        var (newStart, newEnd) = Update(change, start, end);
                        startShift += newStart - start;
                        endShift += newEnd - end;
                    }
                    var updated = new Range(result.PositionAt(start + startShift), result.PositionAt(end + endShift));
                    selections[index] = Selection.FromRange(updated, selection.IsReversed);
                }
            }
            return result;
        }

        private static (int Start, int End) Update(Change change, int start, int end)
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

            // Insertion touching the range. Closed ends never grow to include inserted text.
            if (start == end) return (start + change.Displacement, end + change.Displacement);
            if (change.Start > start && change.Start < end) return (start, end + change.Displacement);
            if (change.Start == start) return (start + change.Displacement, end + change.Displacement);
            return (start, end);
        }

        private sealed class Change
        {
            public Change(int start, int end, string text)
            {
                Start = start;
                End = end;
                Text = text;
            }

            public int Start { get; }
            public int End { get; }
            public string Text { get; }
            public int Displacement => Text.Length - (End - Start);
        }
    }
}
