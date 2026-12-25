using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CursorlessVisualStudio.Core.Engine
{
    internal enum TextCase
    {
        Lower,
        Upper,
        Title
    }

    /// <summary>Text-editing actions that operate on resolved Cursorless targets.</summary>
    internal static class CursorlessEditingActions
    {
        private static readonly Regex TitleCaseBoundary = new Regex(
            @"(^|[^\p{L}\p{N}']|((^|\P{L})'))\p{L}",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);
        private static readonly Regex IncrementNumber = new Regex(
            @"-?\d+(?:_?\d+)*(?:\.\d+(?:_?\d+)*)?",
            RegexOptions.CultureInvariant);

        public static CommandResult TransformCase(EditorState state, IReadOnlyList<Target> targets, TextCase textCase, bool restoreSelection)
        {
            var edits = targets.Select(target =>
            {
                var original = state.Document.GetText(target.ContentRange);
                var transformed = textCase switch
                {
                    TextCase.Lower => original.ToLower(CultureInfo.CurrentCulture),
                    TextCase.Upper => original.ToUpper(CultureInfo.CurrentCulture),
                    TextCase.Title => TitleCaseBoundary.Replace(
                        original.ToLower(CultureInfo.CurrentCulture),
                        match => match.Value.Substring(0, match.Value.Length - 1)
                            + match.Value[match.Value.Length - 1].ToString().ToUpper(CultureInfo.CurrentCulture)),
                    _ => throw new ArgumentOutOfRangeException(nameof(textCase))
                };
                return new TextEdit(target.ContentRange, transformed);
            }).Where(edit => state.Document.GetText(edit.Range) != edit.Text)
                .Select(edit => EditApplier.Normalize(state.Document, edit))
                .ToList();

            var targetRanges = new TrackedRanges(targets.Select(target => target.ContentRange), open: false);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            var newDocument = edits.Count == 0
                ? state.Document
                : EditApplier.Apply(state.Document, edits, targetRanges, selections);
            var resultingTargets = targetRanges.Ranges.Select((range, index) =>
                Target.Untyped(range, targets[index].IsReversed, hasExplicitRange: true)).ToList();
            var newSelections = restoreSelection
                ? CursorlessEngine.Reselect(state.Selections, selections)
                : resultingTargets.Select(target => target.ContentSelection).ToList();
            return new CommandResult(newDocument, newSelections, edits, resultingTargets);
        }

        public static CommandResult IncrementDecrement(EditorState state, IReadOnlyList<Target> targets, bool increment)
        {
            var edits = new List<TextEdit>();
            var numberRanges = new List<Range>();
            foreach (var target in targets)
            {
                var targetText = state.Document.GetText(target.ContentRange);
                var targetOffset = state.Document.OffsetAt(target.ContentRange.Start);
                var versionMatches = Regex.Matches(targetText,
                    @"-?\d+(?:_?\d+)*(?:\.\d+(?:_?\d+)*){2,}",
                    RegexOptions.CultureInvariant);
                var versionRanges = new List<Range>();
                foreach (Match version in versionMatches)
                {
                    var versionStart = state.Document.PositionAt(targetOffset + version.Index);
                    var versionEnd = state.Document.PositionAt(targetOffset + version.Index + version.Length);
                    versionRanges.Add(new Range(versionStart, versionEnd));

                    foreach (Match component in Regex.Matches(version.Value, @"-?\d+(?:_?\d+)*",
                        RegexOptions.CultureInvariant))
                    {
                        var componentIndex = version.Index + component.Index;
                        var start = state.Document.PositionAt(targetOffset + componentIndex);
                        var end = state.Document.PositionAt(targetOffset + componentIndex + component.Length);
                        var range = new Range(start, end);
                        numberRanges.Add(range);
                        edits.Add(new TextEdit(range, UpdateNumber(component.Value, increment)));
                    }
                }

                foreach (Match match in IncrementNumber.Matches(targetText))
                {
                    var start = state.Document.PositionAt(targetOffset + match.Index);
                    var end = state.Document.PositionAt(targetOffset + match.Index + match.Length);
                    var range = new Range(start, end);
                    if (versionRanges.Any(versionRange =>
                        range.Start < versionRange.End && range.End > versionRange.Start))
                        continue;
                    numberRanges.Add(range);
                    edits.Add(new TextEdit(range, UpdateNumber(match.Value, increment)));
                }
            }

            if (edits.Count == 0)
                return new CommandResult(state.Document, state.Selections, edits, targets);

            var normalized = edits.Select(edit => EditApplier.Normalize(state.Document, edit)).ToList();
            var insertedRanges = new TrackedRanges(numberRanges, open: true);
            var newDocument = EditApplier.Apply(state.Document, normalized, insertedRanges);
            var that = insertedRanges.Ranges.Select(range =>
                Target.Untyped(range, false, hasExplicitRange: true)).ToList();
            // The editor selection is left where it was, matching Cursorless replacement behaviour.
            return new CommandResult(newDocument, state.Selections, normalized, that);
        }

        private static string UpdateNumber(string text, bool increment)
        {
            var withoutUnderscores = text.Replace("_", string.Empty);
            string updated;
            if (withoutUnderscores.Contains("."))
            {
                if (!decimal.TryParse(withoutUnderscores, NumberStyles.Float, CultureInfo.InvariantCulture, out var original))
                    throw new NotSupportedException($"The numeric literal '{text}' is outside the supported decimal range.");
                // Cursorless changes the tenths for values whose integer component is
                // -1, 0 or 1; larger values change by one whole number.
                var integerComponent = decimal.Truncate(original);
                var difference = Math.Abs(original) < 1m ? 0.1m : 1m;
                var value = original + (increment ? difference : -difference);
                var decimalPlaces = withoutUnderscores.Split('.')[1].Length;
                updated = FormatDecimal(value, withoutUnderscores, decimalPlaces);
            }
            else
            {
                if (!BigInteger.TryParse(withoutUnderscores, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var original))
                    throw new NotSupportedException($"The numeric literal '{text}' is not a supported integer.");
                var value = original + (increment ? BigInteger.One : BigInteger.MinusOne);
                updated = FormatInteger(value, withoutUnderscores);
            }

            return ReapplyNumericGrouping(text, updated);
        }

        private static string FormatDecimal(decimal value, string original, int decimalPlaces)
        {
            if (HasLeadingZeros(original))
            {
                var sign = value < 0 ? "-" : string.Empty;
                var absolute = Math.Abs(value);
                var integerLength = GetIntegerPartLength(original);
                var integerPart = decimal.Floor(absolute).ToString(CultureInfo.InvariantCulture).PadLeft(integerLength, '0');
                var fractionPart = (absolute - decimal.Floor(absolute)).ToString("F" + decimalPlaces, CultureInfo.InvariantCulture);
                return sign + integerPart + "." + fractionPart.Substring(2);
            }
            return value.ToString("F" + decimalPlaces, CultureInfo.InvariantCulture);
        }

        private static string FormatInteger(BigInteger value, string original)
        {
            if (!HasLeadingZeros(original)) return value.ToString(CultureInfo.InvariantCulture);
            var sign = value.Sign < 0 ? "-" : string.Empty;
            return sign + BigInteger.Abs(value).ToString(CultureInfo.InvariantCulture)
                .PadLeft(GetIntegerPartLength(original), '0');
        }

        private static bool HasLeadingZeros(string text) => Regex.IsMatch(text, @"^-?0\d", RegexOptions.CultureInvariant);

        private static int GetIntegerPartLength(string text) =>
            Regex.Match(text, @"^-?(\d+)", RegexOptions.CultureInvariant).Groups[1].Length;

        private static string ReapplyNumericGrouping(string original, string updated)
        {
            var originalParts = original.Split('.');
            var updatedParts = updated.Split('.');
            var integer = ApplyGrouping(originalParts[0], updatedParts[0], fromLeft: false);
            if (updatedParts.Length == 1) return integer;
            var fraction = ApplyGrouping(originalParts.Length > 1 ? originalParts[1] : string.Empty, updatedParts[1], fromLeft: true);
            return integer + "." + fraction;
        }

        private static string ApplyGrouping(string originalPart, string updatedPart, bool fromLeft)
        {
            var sign = updatedPart.StartsWith("-", StringComparison.Ordinal) ? "-" : string.Empty;
            var digits = sign.Length == 0 ? updatedPart : updatedPart.Substring(1);
            var originalGroups = originalPart.TrimStart('-').Split('_');
            if (originalGroups.Length <= 1 || digits.Length == 0) return sign + digits;

            var widths = originalGroups.Select(group => group.Length).ToList();
            var groups = new List<string>();
            if (fromLeft)
            {
                var offset = 0;
                foreach (var width in widths)
                {
                    if (offset >= digits.Length) break;
                    var take = Math.Min(width, digits.Length - offset);
                    groups.Add(digits.Substring(offset, take));
                    offset += take;
                }
                if (offset < digits.Length) groups.Add(digits.Substring(offset));
            }
            else
            {
                var remaining = digits.Length;
                for (var index = widths.Count - 1; index > 0 && remaining > 0; index--)
                {
                    var take = Math.Min(widths[index], remaining);
                    groups.Insert(0, digits.Substring(remaining - take, take));
                    remaining -= take;
                }
                if (remaining > 0) groups.Insert(0, digits.Substring(0, remaining));
            }
            return sign + string.Join("_", groups);
        }

        public static CommandResult ToggleLineComment(EditorState state, IReadOnlyList<Target> targets)
        {
            var lines = new SortedSet<int>();
            foreach (var target in targets)
                for (var line = target.ContentRange.Start.Line; line <= target.ContentRange.End.Line; line++)
                    lines.Add(line);

            var ranges = new List<Range>();
            var runStart = -1;
            var previous = -2;
            foreach (var line in lines)
            {
                if (runStart >= 0 && line != previous + 1)
                {
                    ranges.Add(LineRun(state.Document, runStart, previous));
                    runStart = -1;
                }
                if (runStart < 0) runStart = line;
                previous = line;
            }
            if (runStart >= 0) ranges.Add(LineRun(state.Document, runStart, previous));

            return new CommandResult(state.Document, state.Selections, Array.Empty<TextEdit>(), targets,
                toggleLineCommentRanges: ranges);
        }

        public static CommandResult ToggleBlockComment(EditorState state, IReadOnlyList<Target> targets)
        {
            var ranges = targets.Select(target => target.ContentRange)
                .Where(range => !range.IsEmpty)
                .OrderBy(range => range.Start)
                .ToList();
            var merged = new List<Range>();
            foreach (var range in ranges)
            {
                if (merged.Count == 0 || range.Start > merged[merged.Count - 1].End)
                    merged.Add(range);
                else
                {
                    var previous = merged[merged.Count - 1];
                    merged[merged.Count - 1] = new Range(previous.Start, range.End > previous.End ? range.End : previous.End);
                }
            }
            return new CommandResult(state.Document, state.Selections, Array.Empty<TextEdit>(), targets,
                toggleBlockCommentRanges: merged);
        }

        private static Range LineRun(TextDocument document, int first, int last) =>
            new Range(new Position(first, 0), new Position(last, document.LineText(last).Length));

        public static CommandResult BreakLine(EditorState state, IReadOnlyList<Target> targets)
        {
            var edits = new List<TextEdit>();
            foreach (var target in targets)
            {
                var position = target.ContentRange.Start;
                var lineText = state.Document.LineText(position.Line);
                var indentationLength = lineText.Length - lineText.TrimStart().Length;
                var indentation = lineText.Substring(0, indentationLength);
                var prefix = lineText.Substring(0, position.Character);
                var trailingWhitespace = Regex.Match(prefix, @"\s+$");
                var replacementRange = trailingWhitespace.Success
                    ? new Range(new Position(position.Line, trailingWhitespace.Index), position)
                    : Range.Empty(position);
                edits.Add(new TextEdit(replacementRange, state.Document.Eol + indentation,
                    isReplace: !replacementRange.IsEmpty));
            }

            if (edits.Count == 0)
                return new CommandResult(state.Document, state.Selections, edits, targets);

            var normalized = edits.Select(edit => EditApplier.Normalize(state.Document, edit)).ToList();
            var targetRanges = new TrackedRanges(targets.Select(target => target.ContentRange), open: false);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            var newDocument = EditApplier.Apply(state.Document, normalized, targetRanges, selections);
            var that = targetRanges.Ranges.Select((range, index) =>
                Target.Untyped(range, targets[index].IsReversed, hasExplicitRange: true)).ToList();
            return new CommandResult(newDocument, CursorlessEngine.Reselect(state.Selections, selections), normalized, that);
        }

        public static CommandResult JoinLines(EditorState state, IReadOnlyList<Target> targets)
        {
            var edits = new List<TextEdit>();
            var targetLineRanges = new List<(int Start, int End)>();
            foreach (var target in targets)
            {
                var firstLine = target.ContentRange.Start.Line;
                var lastLine = target.ContentRange.End.Line;
                if (firstLine == lastLine)
                    lastLine = Math.Min(firstLine + 1, state.Document.LineCount - 1);
                if (lastLine > firstLine) targetLineRanges.Add((firstLine, lastLine));
            }
            var joinedPairs = new HashSet<(int First, int Second)>();
            foreach (var range in targetLineRanges)
            {
                for (var line = range.Start; line < range.End; line++)
                {
                    if (!joinedPairs.Add((line, line + 1))) continue;
                    var firstText = state.Document.LineText(line);
                    var secondText = state.Document.LineText(line + 1);
                    var firstEnd = firstText.TrimEnd().Length;
                    var secondStart = string.IsNullOrWhiteSpace(secondText) ? 0 : secondText.Length - secondText.TrimStart().Length;
                    var replacement = string.IsNullOrWhiteSpace(secondText) ? string.Empty : " ";
                    edits.Add(new TextEdit(new Range(new Position(line, firstEnd), new Position(line + 1, secondStart)), replacement));
                }
            }
            if (edits.Count == 0) return new CommandResult(state.Document, state.Selections, edits, targets);
            var normalized = edits.Select(edit => EditApplier.Normalize(state.Document, edit)).ToList();
            var targetRanges = new TrackedRanges(targets.Select(target => target.ContentRange), open: false);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            var newDocument = EditApplier.Apply(state.Document, normalized, targetRanges, selections);
            var that = targetRanges.Ranges.Select((range, index) => Target.Untyped(range, targets[index].IsReversed, hasExplicitRange: true)).ToList();
            return new CommandResult(newDocument, CursorlessEngine.Reselect(state.Selections, selections), normalized, that);
        }
        public static CommandResult IndentLines(EditorState state, IReadOnlyList<Target> targets, bool indent,
            IReadOnlyList<Target>? originalTargets = null)
        {
            var lineNumbers = new SortedSet<int>();
            foreach (var target in targets)
                for (var line = target.ContentRange.Start.Line; line <= target.ContentRange.End.Line; line++)
                    lineNumbers.Add(line);

            var edits = new List<TextEdit>();
            foreach (var lineNumber in lineNumbers)
            {
                var lineRange = state.Document.LineRange(lineNumber);
                var lineText = state.Document.LineText(lineNumber);
                if (indent)
                    edits.Add(new TextEdit(Range.Empty(lineRange.Start), state.Document.IndentUnit));
                else
                {
                    var removeLength = 0;
                    while (removeLength < state.Document.IndentUnit.Length
                        && removeLength < lineText.Length
                        && lineText[removeLength] == state.Document.IndentUnit[removeLength])
                        removeLength++;
                    if (removeLength > 0)
                        edits.Add(new TextEdit(new Range(lineRange.Start, new Position(lineNumber, removeLength)), string.Empty));
                }
            }

            var marks = originalTargets ?? targets;
            if (edits.Count == 0)
                return new CommandResult(state.Document, state.Selections, edits, marks);

            var normalized = edits.Select(edit => EditApplier.Normalize(state.Document, edit)).ToList();
            var targetRanges = new TrackedRanges(marks.Select(target => target.ContentRange), open: false);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            var newDocument = EditApplier.Apply(state.Document, normalized, targetRanges, selections);
            var that = targetRanges.Ranges.Select((range, index) =>
                Target.Untyped(range, marks[index].IsReversed, hasExplicitRange: true)).ToList();
            return new CommandResult(newDocument, CursorlessEngine.Reselect(state.Selections, selections), normalized, that);
        }

        public static CommandResult EditNewLine(EditorState state, IReadOnlyList<Target> targets,
            IReadOnlyList<Target> originalTargets, bool before)
        {
            var mode = before ? "before" : "after";
            var destinationEdits = targets.Select(target =>
                new Destination(state.Document, target, mode).ConstructChangeEdit(string.Empty)).ToList();
            var edits = destinationEdits.Select(item => EditApplier.Normalize(state.Document, item.Edit)).ToList();
            // Multiple marks on the same line resolve to one containing-line destination;
            // Cursorless likewise retains only the first original target for that line.
            var marks = originalTargets.GroupBy(target => target.ContentRange.Start.Line)
                .Select(group => group.First()).ToList();
            // The action creates a new empty line/scope, but Cursorless keeps "that" on
            // the original target. Track those target ranges through the insertion edits.
            var targetRanges = new TrackedRanges(marks.Select(target => target.ContentRange), open: false);
            var insertedRanges = new TrackedRanges(destinationEdits.Select(item => item.Edit.Range), open: true);
            var newDocument = EditApplier.Apply(state.Document, edits, targetRanges, insertedRanges);
            // Destination.UpdateRange accounts for the inserted indentation and line delimiter.
            var actualRanges = destinationEdits.Select((item, index) =>
                item.UpdateRange(insertedRanges.Ranges[index], newDocument)).ToList();
            var that = targetRanges.Ranges.Select((range, index) =>
                Target.Untyped(range, marks[index].IsReversed, hasExplicitRange: true)).ToList();
            var cursors = actualRanges.Select(range => new Selection(range.Start, range.Start)).ToList();
            return new CommandResult(newDocument, cursors, edits, that);
        }

        public static CommandResult InsertEmptyLine(EditorState state, IReadOnlyList<Target> lineTargets,
            IReadOnlyList<Target> originalTargets, bool before)
        {
            var mode = before ? "before" : "after";
            // Cursorless uses the containing line as the insertion destination, but
            // keeps "that" on the original hat target. Multiple hats on one line
            // create only one blank line.
            var grouped = lineTargets.Select((target, index) => new { Target = target, Original = originalTargets[index] })
                .GroupBy(item => item.Target.ContentRange.Start.Line)
                .Select(group => group.First()).ToList();
            var destinationEdits = grouped.Select(item =>
                new Destination(state.Document, item.Target, mode).ConstructChangeEdit(string.Empty, skipIndentation: true)).ToList();
            var edits = destinationEdits.Select(item => EditApplier.Normalize(state.Document, item.Edit)).ToList();
            var targetRanges = new TrackedRanges(grouped.Select(item => item.Original.ContentRange), open: false);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            var newDocument = EditApplier.Apply(state.Document, edits, targetRanges, selections);
            var that = targetRanges.Ranges.Select((range, index) =>
                Target.Untyped(range, grouped[index].Original.IsReversed, hasExplicitRange: true)).ToList();
            // Unlike drink/pour, drop/float leave the current editor selection in place.
            return new CommandResult(newDocument, CursorlessEngine.Reselect(state.Selections, selections), edits, that);
        }

        public static CommandResult Clone(EditorState state, IReadOnlyList<Target> targets, bool before)
        {
            // Cursorless keeps the user's selection on the original target. To make
            // "clone after" leave the original in place, the duplicate is inserted
            // before it (and vice versa for "clone before").
            var insertionMode = before ? "after" : "before";
            var destinationEdits = targets.Select(target =>
                new Destination(state.Document, target, insertionMode).ConstructChangeEdit(state.Document.GetText(target.ContentRange))).ToList();
            var edits = destinationEdits.Select(item => EditApplier.Normalize(state.Document, item.Edit)).ToList();
            var insertedRanges = new TrackedRanges(destinationEdits.Select(item => item.Edit.Range), open: true);
            var originalRanges = new TrackedRanges(targets.Select(target => target.ContentRange), open: false);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            var newDocument = EditApplier.Apply(state.Document, edits, insertedRanges, originalRanges, selections);

            var copies = destinationEdits.Select((item, index) =>
                Target.Untyped(item.UpdateRange(insertedRanges.Ranges[index], newDocument), false, hasExplicitRange: true)).ToList();
            var originals = originalRanges.Ranges.Select((range, index) =>
                Target.Untyped(range, targets[index].IsReversed, hasExplicitRange: true)).ToList();
            return new CommandResult(newDocument, CursorlessEngine.Reselect(state.Selections, selections), edits, originals, copies);
        }

        public static CommandResult Replace(EditorState state, IReadOnlyList<Destination> destinations,
            IReadOnlyList<string> replacementTexts)
        {
            if (destinations.Count != replacementTexts.Count)
                throw new NotSupportedException("The number of replacement texts must match the number of destinations.");

            var changes = destinations.Select((destination, index) =>
                destination.ConstructChangeEdit(replacementTexts[index])).ToList();
            var edits = changes.Select(change => EditApplier.Normalize(state.Document, change.Edit)).ToList();
            var insertedRanges = new TrackedRanges(changes.Select(change => change.Edit.Range), open: true);
            var sourceRanges = new TrackedRanges(destinations.Select(destination => destination.Target.ContentRange), open: false);
            var newDocument = EditApplier.Apply(state.Document, edits, insertedRanges, sourceRanges);

            var actualRanges = changes.Select((change, index) =>
                change.UpdateRange(insertedRanges.Ranges[index], newDocument)).ToList();
            var that = actualRanges.Select(range => Target.Untyped(range, false, hasExplicitRange: true)).ToList();
            var sources = sourceRanges.Ranges.Select((range, index) =>
                Target.Untyped(range, destinations[index].Target.IsReversed,
                    hasExplicitRange: destinations[index].Target.HasExplicitRange)).ToList();
            // Cursorless replacement updates its source/that marks but leaves the editor selection alone.
            return new CommandResult(newDocument, state.Selections, edits, that, sources);
        }

        public static CommandResult Wrap(EditorState state, IReadOnlyList<Target> targets, string left, string right)
        {
            if (left == null) throw new ArgumentNullException(nameof(left));
            if (right == null) throw new ArgumentNullException(nameof(right));

            var edits = new List<TextEdit>();
            var trackedTargets = new TrackedRanges(targets.Select(target => target.ContentRange), open: true);
            var sourceRanges = new TrackedRanges(targets.Select(target => target.ContentRange), open: false);
            var selections = new TrackedRanges(state.Selections.Select(selection => selection.Range), open: false);
            foreach (var target in targets)
            {
                var range = target.ContentRange;
                edits.Add(new TextEdit(new Range(range.Start, range.Start), left));
                edits.Add(new TextEdit(new Range(range.End, range.End), right, isReplace: true));
            }

            var normalized = edits.Select(edit => EditApplier.Normalize(state.Document, edit)).ToList();
            var newDocument = EditApplier.Apply(state.Document, normalized, trackedTargets, sourceRanges, selections);
            var that = trackedTargets.Ranges.Select((range, index) =>
                Target.Untyped(range, targets[index].IsReversed, hasExplicitRange: true)).ToList();
            var sources = sourceRanges.Ranges.Select((range, index) =>
                Target.Untyped(range, targets[index].IsReversed, hasExplicitRange: true)).ToList();
            return new CommandResult(newDocument, CursorlessEngine.Reselect(state.Selections, selections), normalized, that, sources);
        }
    }
}
