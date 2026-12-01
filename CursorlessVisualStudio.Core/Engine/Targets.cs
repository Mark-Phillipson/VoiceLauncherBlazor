using System;
using System.Collections.Generic;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/processTargets/targets and its insertion/removal behaviours.

    public enum TargetKind { Untyped, Plain, RawSelection, Token, Line, Paragraph, Document, SubTokenWord, SurroundingPair, Interior, Implicit, ScopeType }
    public enum TextualType { Character, Word, Token, Line }

    /// <summary>A resolved Cursorless target: a range in the document plus how it behaves when removed.</summary>
    public sealed class Target
    {
        private Target(TargetKind kind, Range contentRange, bool isReversed, bool hasExplicitRange, TextualType textualType,
            Range? leadingDelimiter = null, Range? trailingDelimiter = null, Range? interiorRange = null,
            Range? openingDelimiter = null, Range? closingDelimiter = null, string? wordDelimiter = null,
            string? scopeTypeName = null, Range? prefixRange = null, Range? explicitRemoval = null)
        {
            this.wordDelimiter = wordDelimiter;
            ScopeTypeName = scopeTypeName;
            PrefixRange = prefixRange;
            this.explicitRemoval = explicitRemoval;
            InteriorRange = interiorRange;
            OpeningDelimiter = openingDelimiter;
            ClosingDelimiter = closingDelimiter;
            Kind = kind;
            ContentRange = contentRange;
            IsReversed = isReversed;
            HasExplicitRange = hasExplicitRange;
            TextualType = textualType;
            LeadingDelimiter = leadingDelimiter;
            TrailingDelimiter = trailingDelimiter;
        }

        public TargetKind Kind { get; }
        public Range ContentRange { get; }
        public bool IsReversed { get; }
        public bool HasExplicitRange { get; }
        public TextualType TextualType { get; }
        private readonly string? wordDelimiter;
        private readonly Range? explicitRemoval;

        /// <summary>For code scopes: the scope type, such as "namedFunction".</summary>
        public string? ScopeTypeName { get; }
        /// <summary>For code scopes: text that belongs before the content, such as a decorator.</summary>
        public Range? PrefixRange { get; }

        /// <summary>Only untyped targets (marks, "this") and implicit ones lack an explicit scope type.</summary>
        public bool HasExplicitScopeType => Kind != TargetKind.Untyped && Kind != TargetKind.Implicit;

        /// <summary>Raw targets contribute no delimiter of their own when text is inserted.</summary>
        public bool IsRaw => Kind == TargetKind.RawSelection || Kind == TargetKind.Implicit;

        /// <summary>What separates this target from text inserted before or after it ("bring air after bat").</summary>
        public string InsertionDelimiter
        {
            get
            {
                switch (Kind)
                {
                    case TargetKind.Line: return "\n";
                    case TargetKind.Paragraph:
                    case TargetKind.Document: return "\n\n";
                    case TargetKind.Plain:
                    case TargetKind.RawSelection:
                    case TargetKind.Implicit: return "";
                    case TargetKind.SubTokenWord:
                    case TargetKind.ScopeType: return wordDelimiter ?? "";
                    default: return " ";
                }
            }
        }
        /// <summary>For word targets: the separators around the word within its identifier.</summary>
        public Range? LeadingDelimiter { get; }
        public Range? TrailingDelimiter { get; }
        /// <summary>For pairs: the range between the delimiters. For interiors: the whole inside, before trimming.</summary>
        public Range? InteriorRange { get; }
        /// <summary>For pairs: the opening and closing delimiters ("bounds").</summary>
        public Range? OpeningDelimiter { get; }
        public Range? ClosingDelimiter { get; }

        /// <summary>The name Cursorless records in test fixtures, for example "UntypedTarget".</summary>
        public string TypeName => Kind + "Target";
        public Selection ContentSelection => Selection.FromRange(ContentRange, IsReversed);

        internal object EqualityKey => (Kind, ContentRange, IsReversed, HasExplicitRange, TextualType, LeadingDelimiter, TrailingDelimiter, InteriorRange, OpeningDelimiter, ClosingDelimiter, (ScopeTypeName, PrefixRange, explicitRemoval, wordDelimiter));

        public static Target Untyped(Range range, bool isReversed, bool hasExplicitRange, TextualType textualType = TextualType.Token) =>
            new Target(TargetKind.Untyped, range, isReversed, hasExplicitRange, textualType);
        public static Target Plain(Range range, bool isReversed, TextualType textualType = TextualType.Token) =>
            new Target(TargetKind.Plain, range, isReversed, true, textualType);
        public static Target RawSelection(Range range, bool isReversed) =>
            new Target(TargetKind.RawSelection, range, isReversed, true, TextualType.Character);
        public static Target Token(Range range, bool isReversed) =>
            new Target(TargetKind.Token, range, isReversed, true, TextualType.Token);
        public static Target Line(Range range, bool isReversed) =>
            new Target(TargetKind.Line, range, isReversed, true, TextualType.Line);
        public static Target Paragraph(Range range, bool isReversed) =>
            new Target(TargetKind.Paragraph, range, isReversed, true, TextualType.Line);
        public static Target Document(Range range, bool isReversed) =>
            new Target(TargetKind.Document, range, isReversed, true, TextualType.Line);
        public static Target SubTokenWord(Range range, bool isReversed, Range? leading, Range? trailing, string insertionDelimiter) =>
            new Target(TargetKind.SubTokenWord, range, isReversed, true, TextualType.Word, leading, trailing, wordDelimiter: insertionDelimiter);

        /// <summary>A code scope from the syntax tree (ScopeTypeTarget).</summary>
        public static Target ScopeType(string scopeType, Range content, bool isReversed, Range? prefix, Range? removal,
            Range? leading, Range? trailing, string insertionDelimiter) =>
            new Target(TargetKind.ScopeType, content, isReversed, true, TextualType.Token, leading, trailing,
                wordDelimiter: insertionDelimiter, scopeTypeName: scopeType, prefixRange: prefix, explicitRemoval: removal);

        /// <summary>The range removed with the target, including a prefix such as a decorator.</summary>
        private Range ContentWithPrefix => PrefixRange == null ? ContentRange : ContentRange.Union(PrefixRange.Value);

        /// <summary>The separator before the target ("leading delimiter"), as a target of its own.</summary>
        public Target? GetLeadingDelimiterTarget(TextDocument document)
        {
            switch (Kind)
            {
                case TargetKind.Untyped:
                case TargetKind.Token:
                case TargetKind.SurroundingPair:
                    return Optional(TokenRemoval.LeadingWhitespace(document, ContentRange.Start));
                case TargetKind.ScopeType:
                    if (LeadingDelimiter != null) return Plain(LeadingDelimiter.Value, IsReversed);
                    return TrailingDelimiter == null ? Optional(TokenRemoval.LeadingWhitespace(document, ContentWithPrefix.Start)) : null;
                case TargetKind.SubTokenWord:
                    return Optional(LeadingDelimiter);
                case TargetKind.Line:
                    return Optional(LineRemoval.Leading(document, LineRemoval.FullLine(document, ContentRange)));
                case TargetKind.Paragraph:
                {
                    var range = LineRemoval.ParagraphLeading(document, ContentRange);
                    return range == null ? null : Line(range.Value, IsReversed);
                }
                default:
                    return null;
            }
        }

        /// <summary>The separator after the target ("trailing delimiter"), as a target of its own.</summary>
        public Target? GetTrailingDelimiterTarget(TextDocument document)
        {
            switch (Kind)
            {
                case TargetKind.Untyped:
                case TargetKind.Token:
                case TargetKind.SurroundingPair:
                    return Optional(TokenRemoval.TrailingWhitespace(document, ContentRange.End));
                case TargetKind.ScopeType:
                    if (TrailingDelimiter != null) return Plain(TrailingDelimiter.Value, IsReversed);
                    return LeadingDelimiter == null ? Optional(TokenRemoval.TrailingWhitespace(document, ContentRange.End)) : null;
                case TargetKind.SubTokenWord:
                    return Optional(TrailingDelimiter);
                case TargetKind.Line:
                    return Optional(LineRemoval.Trailing(document, LineRemoval.FullLine(document, ContentRange)));
                case TargetKind.Paragraph:
                {
                    var range = LineRemoval.ParagraphTrailing(document, ContentRange);
                    return range == null ? null : Line(range.Value, IsReversed);
                }
                default:
                    return null;
            }
        }

        private Target? Optional(Range? range) => range == null ? null : Plain(range.Value, IsReversed);

        /// <summary>A target nobody named, such as the cursor in "bring air" (ImplicitTarget).</summary>
        public static Target Implicit(Range range, bool isReversed) =>
            new Target(TargetKind.Implicit, range, isReversed, true, TextualType.Character);
        public static Target SurroundingPair(Range range, bool isReversed, Range interior, Range opening, Range closing) =>
            new Target(TargetKind.SurroundingPair, range, isReversed, true, TextualType.Token, interiorRange: interior,
                openingDelimiter: opening, closingDelimiter: closing);

        /// <summary>The inside of a pair: removal takes all of it, selection trims surrounding whitespace.</summary>
        public static Target Interior(TextDocument document, Range fullInterior, bool isReversed) =>
            new Target(TargetKind.Interior, ShrinkToContent(document, fullInterior), isReversed, true, TextualType.Token, interiorRange: fullInterior);

        /// <summary>"inside": the pair's interior, or null for targets without one.</summary>
        public Target? GetInterior(TextDocument document)
        {
            switch (Kind)
            {
                case TargetKind.SurroundingPair: return Interior(document, InteriorRange!.Value, IsReversed);
                // "inside file": the text without leading and trailing blank space.
                case TargetKind.Document: return Plain(ShrinkToContent(document, ContentRange), IsReversed);
                default: return null;
            }
        }

        /// <summary>"bounds": the pair's two delimiters as tokens, or null for targets without them.</summary>
        public IReadOnlyList<Target>? GetBoundary() =>
            Kind == TargetKind.SurroundingPair
                ? new[] { Token(OpeningDelimiter!.Value, IsReversed), Token(ClosingDelimiter!.Value, IsReversed) }
                : null;

        /// <summary>
        /// getSmartRemovalTarget: a range covering whole lines is removed like lines (or a paragraph,
        /// if blank lines surround it); anything else like a token.
        /// </summary>
        private static Range SmartRemoval(TextDocument document, Range range)
        {
            var startTrimmed = document.IsLineEmptyOrWhitespace(range.Start.Line) ? (Range?)null : Documents.TrimmedLine(document, range.Start.Line);
            var endTrimmed = document.IsLineEmptyOrWhitespace(range.End.Line) ? (Range?)null : Documents.TrimmedLine(document, range.End.Line);
            if (startTrimmed != null && endTrimmed != null && startTrimmed.Value.Start.Equals(range.Start) && endTrimmed.Value.End.Equals(range.End))
            {
                var before = range.Start.Line == 0 || document.IsLineEmptyOrWhitespace(range.Start.Line - 1);
                var after = range.End.Line == document.LineCount - 1 || document.IsLineEmptyOrWhitespace(range.End.Line + 1);
                return before && after ? LineRemoval.GetParagraphRemovalRange(document, range) : LineRemoval.GetRemovalRange(document, range);
            }
            return TokenRemoval.GetRemovalRange(document, range);
        }

        private static Range ShrinkToContent(TextDocument document, Range range)
        {
            var text = document.GetText(range);
            var start = document.OffsetAt(range.Start) + (text.Length - text.TrimStart().Length);
            var end = document.OffsetAt(range.End) - (text.Length - text.TrimEnd().Length);
            // All whitespace: start passes end, and the range (like VS Code's) swaps them, keeping all of it.
            return new Range(document.PositionAt(start), document.PositionAt(end));
        }

        public Range GetRemovalRange(TextDocument document)
        {
            switch (Kind)
            {
                case TargetKind.Plain:
                case TargetKind.RawSelection:
                case TargetKind.Document:
                case TargetKind.Implicit:
                    return ContentRange;
                case TargetKind.Untyped:
                    // Inside a run of whitespace, adjacent whitespace is not removed.
                    return document.GetText(ContentRange).Trim().Length == 0
                        ? ContentRange
                        : TokenRemoval.GetRemovalRange(document, ContentRange);
                case TargetKind.Token:
                case TargetKind.SurroundingPair:
                    return TokenRemoval.GetRemovalRange(document, ContentRange);
                case TargetKind.Interior:
                    return InteriorRange!.Value;
                case TargetKind.Line:
                    return LineRemoval.GetRemovalRange(document, ContentRange);
                case TargetKind.Paragraph:
                    return LineRemoval.GetParagraphRemovalRange(document, ContentRange);
                case TargetKind.SubTokenWord:
                    var delimiter = TrailingDelimiter ?? LeadingDelimiter;
                    return delimiter == null ? ContentRange : ContentRange.Union(delimiter.Value);
                case TargetKind.ScopeType:
                {
                    if (explicitRemoval != null) return explicitRemoval.Value;
                    var scopeDelimiter = TrailingDelimiter ?? LeadingDelimiter;
                    if (scopeDelimiter != null) return ContentWithPrefix.Union(scopeDelimiter.Value);
                    return SmartRemoval(document, ContentWithPrefix);
                }
                default:
                    throw new NotSupportedException($"Removing a {TypeName} is not supported.");
            }
        }

        /// <summary>
        /// The target from this one to <paramref name="end"/> when both ends are included and both
        /// targets are the same kind (maybeCreateRichRangeTarget). Null when the kind has no rich form.
        /// </summary>
        internal Target? CreateRichRange(TextDocument document, Target end, bool isReversed)
        {
            var range = new Range(ContentRange.Start, end.ContentRange.End);
            switch (Kind)
            {
                case TargetKind.Untyped:
                    return null;
                case TargetKind.Interior:
                    return Interior(document, InteriorRange!.Value.Union(end.InteriorRange!.Value), isReversed);
                case TargetKind.SubTokenWord:
                    return new Target(Kind, range, isReversed, true, TextualType, LeadingDelimiter, end.TrailingDelimiter, wordDelimiter: wordDelimiter);
                case TargetKind.ScopeType:
                {
                    if (ScopeTypeName != end.ScopeTypeName) return null;
                    Range? removal = explicitRemoval != null || end.explicitRemoval != null
                        ? (explicitRemoval ?? ContentRange).Union(end.explicitRemoval ?? end.ContentRange) : (Range?)null;
                    return new Target(Kind, ContentRange.Union(end.ContentRange), isReversed, true, TextualType, LeadingDelimiter, end.TrailingDelimiter,
                        wordDelimiter: wordDelimiter, scopeTypeName: ScopeTypeName, prefixRange: PrefixRange, explicitRemoval: removal);
                }
                default:
                    return new Target(Kind, range, isReversed, HasExplicitRange, TextualType, LeadingDelimiter, TrailingDelimiter,
                        InteriorRange, OpeningDelimiter, ClosingDelimiter, wordDelimiter);
            }
        }
    }

    internal static class LineRemoval
    {
        public static Range FullLine(TextDocument document, Range contentRange) =>
            new Range(new Position(contentRange.Start.Line, 0), document.LineRange(contentRange.End.Line).End);

        /// <summary>Whole lines plus one line break, preferring the following one.</summary>
        public static Range GetRemovalRange(TextDocument document, Range contentRange)
        {
            var fullLine = new Range(new Position(contentRange.Start.Line, 0), document.LineRange(contentRange.End.Line).End);
            var delimiter = Trailing(document, fullLine) ?? Leading(document, fullLine);
            return delimiter == null ? fullLine : fullLine.Union(delimiter.Value);
        }

        public static Range? Leading(TextDocument document, Range fullLine) =>
            fullLine.Start.Line > 0 ? new Range(document.LineRange(fullLine.Start.Line - 1).End, fullLine.Start) : (Range?)null;

        public static Range? Trailing(TextDocument document, Range fullLine) =>
            fullLine.End.Line + 1 < document.LineCount ? new Range(fullLine.End, new Position(fullLine.End.Line + 1, 0)) : (Range?)null;

        /// <summary>The paragraph plus the blank lines after it (or else before it), as whole lines.</summary>
        public static Range GetParagraphRemovalRange(TextDocument document, Range contentRange)
        {
            var delimiter = ParagraphTrailing(document, contentRange) ?? ParagraphLeading(document, contentRange);
            return GetRemovalRange(document, delimiter == null ? contentRange : contentRange.Union(delimiter.Value));
        }

        public static Range? ParagraphLeading(TextDocument document, Range contentRange)
        {
            var startLine = contentRange.Start.Line;
            var leading = startLine - 1;
            while (leading >= 0 && document.IsLineEmptyOrWhitespace(leading)) leading--;
            if (leading >= 0)
                return leading + 1 == startLine ? (Range?)null
                    : new Range(new Position(leading + 1, 0), document.LineRange(startLine - 1).End);
            return startLine > 0 ? new Range(new Position(0, 0), document.LineRange(startLine - 1).End) : (Range?)null;
        }

        public static Range? ParagraphTrailing(TextDocument document, Range contentRange)
        {
            var endLine = contentRange.End.Line;
            var trailing = endLine + 1;
            while (trailing < document.LineCount && document.IsLineEmptyOrWhitespace(trailing)) trailing++;
            if (trailing < document.LineCount)
                return trailing - 1 == endLine ? (Range?)null
                    : new Range(new Position(endLine + 1, 0), document.LineRange(trailing - 1).End);
            return endLine < document.LineCount - 1
                ? new Range(new Position(endLine + 1, 0), document.LineRange(document.LineCount - 1).End) : (Range?)null;
        }
    }

    internal static class TokenRemoval
    {
        private static readonly HashSet<string> LeadingDelimiters = new HashSet<string> { "\"", "'", "(", "[", "{", "<" };
        private static readonly HashSet<string> TrailingDelimiters = new HashSet<string> { "\"", "'", ")", "]", "}", ">", ",", ";", ":" };

        /// <summary>
        /// Removes the token plus whitespace on at most one side, so that the remaining tokens stay
        /// separated. See getTokenRemovalRange in Cursorless for the reasoning behind each rule.
        /// </summary>
        public static Range GetRemovalRange(TextDocument document, Range contentRange)
        {
            var start = contentRange.Start;
            var end = contentRange.End;
            var leading = LeadingWhitespace(document, start) ?? Range.Empty(start);
            var trailing = TrailingWhitespace(document, end) ?? Range.Empty(end);
            var fullLine = new Range(new Position(start.Line, 0), document.LineRange(end.Line).End);

            // Do not leave a line holding only whitespace.
            if (leading.Union(trailing).Equals(fullLine)) return fullLine;

            if (!trailing.IsEmpty && (!leading.IsEmpty || start.Equals(fullLine.Start)
                || LeadingDelimiters.Contains(LeadingCharacter(document, start))))
                return contentRange.Union(trailing);

            if (!leading.IsEmpty && (end.Equals(fullLine.End)
                || TrailingDelimiters.Contains(TrailingCharacter(document, end))))
                return contentRange.Union(leading);

            return contentRange;
        }

        public static Range? LeadingWhitespace(TextDocument document, Position start)
        {
            var text = document.LineText(start.Line);
            var index = start.Character;
            while (index > 0 && char.IsWhiteSpace(text[index - 1])) index--;
            return index == start.Character ? (Range?)null : new Range(new Position(start.Line, index), start);
        }

        public static Range? TrailingWhitespace(TextDocument document, Position end)
        {
            var text = document.LineText(end.Line);
            var index = end.Character;
            while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
            return index == end.Character ? (Range?)null : new Range(end, new Position(end.Line, index));
        }

        private static string LeadingCharacter(TextDocument document, Position start) =>
            start.Character > 0 ? document.LineText(start.Line).Substring(start.Character - 1, 1) : string.Empty;

        private static string TrailingCharacter(TextDocument document, Position end)
        {
            var text = document.LineText(end.Line);
            return end.Character < text.Length ? text.Substring(end.Character, 1) : string.Empty;
        }
    }
}
