using System;
using System.Collections.Generic;

namespace CursorlessVisualStudio.Core.Engine
{
    /// <summary>A zero-based line/character position, measured in UTF-16 code units like Cursorless.</summary>
    public readonly struct Position : IEquatable<Position>, IComparable<Position>
    {
        public Position(int line, int character)
        {
            if (line < 0 || character < 0) throw new ArgumentOutOfRangeException(nameof(line), "Positions cannot be negative.");
            Line = line;
            Character = character;
        }

        public int Line { get; }
        public int Character { get; }

        public int CompareTo(Position other) => Line != other.Line ? Line.CompareTo(other.Line) : Character.CompareTo(other.Character);
        public bool Equals(Position other) => Line == other.Line && Character == other.Character;
        public override bool Equals(object? obj) => obj is Position other && Equals(other);
        public override int GetHashCode() => Line * 397 ^ Character;
        public override string ToString() => $"{Line}:{Character}";
        public static bool operator <(Position a, Position b) => a.CompareTo(b) < 0;
        public static bool operator >(Position a, Position b) => a.CompareTo(b) > 0;
        public static bool operator <=(Position a, Position b) => a.CompareTo(b) <= 0;
        public static bool operator >=(Position a, Position b) => a.CompareTo(b) >= 0;
        public static Position Min(Position a, Position b) => a <= b ? a : b;
        public static Position Max(Position a, Position b) => a >= b ? a : b;
    }

    /// <summary>A range whose start is never after its end.</summary>
    public readonly struct Range : IEquatable<Range>
    {
        public Range(Position a, Position b)
        {
            Start = Position.Min(a, b);
            End = Position.Max(a, b);
        }

        public Position Start { get; }
        public Position End { get; }
        public bool IsEmpty => Start.Equals(End);

        public static Range Empty(Position position) => new Range(position, position);
        public Range Union(Range other) => new Range(Position.Min(Start, other.Start), Position.Max(End, other.End));

        /// <summary>Like VS Code: touching ranges intersect in an empty range.</summary>
        public Range? Intersection(Range other)
        {
            var start = Position.Max(Start, other.Start);
            var end = Position.Min(End, other.End);
            return start > end ? (Range?)null : new Range(start, end);
        }

        public bool Equals(Range other) => Start.Equals(other.Start) && End.Equals(other.End);
        public override bool Equals(object? obj) => obj is Range other && Equals(other);
        public override int GetHashCode() => Start.GetHashCode() * 397 ^ End.GetHashCode();
        public override string ToString() => $"[{Start}-{End}]";
    }

    public readonly struct Selection : IEquatable<Selection>
    {
        public Selection(Position anchor, Position active)
        {
            Anchor = anchor;
            Active = active;
        }

        public Position Anchor { get; }
        public Position Active { get; }
        public bool IsReversed => Active < Anchor;
        public bool IsEmpty => Anchor.Equals(Active);
        public Range Range => new Range(Anchor, Active);

        public static Selection FromRange(Range range, bool isReversed) =>
            isReversed ? new Selection(range.End, range.Start) : new Selection(range.Start, range.End);

        public bool Equals(Selection other) => Anchor.Equals(other.Anchor) && Active.Equals(other.Active);
        public override bool Equals(object? obj) => obj is Selection other && Equals(other);
        public override int GetHashCode() => Anchor.GetHashCode() * 397 ^ Active.GetHashCode();
        public override string ToString() => $"{Anchor}->{Active}";
    }

    public sealed class TextEdit
    {
        public TextEdit(Range range, string text, bool isReplace = false)
        {
            Range = range;
            Text = text ?? throw new ArgumentNullException(nameof(text));
            IsReplace = isReplace;
        }

        /// <summary>The range to replace, in the document before any edit of the command.</summary>
        public Range Range { get; }
        public string Text { get; }
        /// <summary>
        /// For an insertion: an empty selection at the insertion point stays before the new text
        /// (as when inserting "after" a target) instead of moving past it.
        /// </summary>
        public bool IsReplace { get; }
    }

    /// <summary>
    /// Immutable document text with line lookup. "\r\n", "\n", and "\r" all end a line, and the
    /// line break is not part of the line's range.
    /// </summary>
    public sealed class TextDocument
    {
        private readonly List<int> lineStarts = new List<int> { 0 };
        private readonly List<int> lineEnds = new List<int>();

        public TextDocument(string text, string indentUnit = "    ")
        {
            Text = text ?? throw new ArgumentNullException(nameof(text));
            IndentUnit = string.IsNullOrEmpty(indentUnit) ? "    " : indentUnit;
            for (var index = 0; index < text.Length; index++)
            {
                var character = text[index];
                if (character != '\r' && character != '\n') continue;
                lineEnds.Add(index);
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                lineStarts.Add(index + 1);
            }
            lineEnds.Add(text.Length);
        }

        public string Text { get; }
        public int LineCount => lineStarts.Count;
        /// <summary>The document's line ending, taken from its first line break; "\n" if it has none.</summary>
        public string Eol => lineEnds.Count > 1 && lineStarts[1] - lineEnds[0] == 2 ? "\r\n" : "\n";
        public string IndentUnit { get; }

        public Range LineRange(int line) => new Range(new Position(line, 0), new Position(line, LineLength(line)));
        public string LineText(int line) => Text.Substring(lineStarts[CheckLine(line)], LineLength(line));
        public bool IsLineEmptyOrWhitespace(int line) => string.IsNullOrWhiteSpace(LineText(line));

        public int OffsetAt(Position position)
        {
            var line = CheckLine(position.Line);
            if (position.Character > LineLength(line))
                throw new ArgumentOutOfRangeException(nameof(position), $"Position {position} is past the end of its line.");
            return lineStarts[line] + position.Character;
        }

        public Position PositionAt(int offset)
        {
            if (offset < 0 || offset > Text.Length) throw new ArgumentOutOfRangeException(nameof(offset));
            var line = lineStarts.BinarySearch(offset);
            if (line < 0) line = ~line - 1;
            // An offset inside a "\r\n" pair belongs to the end of the line.
            return new Position(line, Math.Min(offset - lineStarts[line], LineLength(line)));
        }

        public string GetText(Range range) => Text.Substring(OffsetAt(range.Start), OffsetAt(range.End) - OffsetAt(range.Start));

        public bool Contains(Position position) =>
            position.Line < LineCount && position.Character <= LineLength(position.Line);

        private int LineLength(int line) => lineEnds[CheckLine(line)] - lineStarts[line];

        private int CheckLine(int line)
        {
            if (line < 0 || line >= LineCount) throw new ArgumentOutOfRangeException(nameof(line), $"Line {line} is not in the document.");
            return line;
        }
    }
}
