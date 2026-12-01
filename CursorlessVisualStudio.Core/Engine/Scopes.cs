using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/processTargets/modifiers/scopeHandlers and src/tokenizer.

    internal enum Direction { Forward, Backward }
    internal enum Containment { Required, Disallowed, DisallowedIfStrict }

    internal sealed class ScopeRequirements
    {
        public Containment? Containment { get; set; }
        public Position? DistalPosition { get; set; }
        public bool AllowAdjacentScopes { get; set; }
        public bool SkipAncestorScopes { get; set; }
        public bool IncludeDescendantScopes { get; set; }

        public ScopeRequirements Clone() => (ScopeRequirements)MemberwiseClone();
    }

    /// <summary>One occurrence of a scope: its domain, and the target(s) it produces.</summary>
    internal sealed class Scope
    {
        private readonly Func<bool, IReadOnlyList<Target>> getTargets;

        public Scope(Range domain, Func<bool, IReadOnlyList<Target>> getTargets)
        {
            Domain = domain;
            this.getTargets = getTargets;
        }

        public Range Domain { get; }
        public IReadOnlyList<Target> GetTargets(bool isReversed) => getTargets(isReversed);
    }

    /// <summary>
    /// The Cursorless tokenizer. Identifiers are words joined by the language's word separators:
    /// "_" by default, and also "-" in CSS-like languages, as in Cursorless's defaults.
    /// </summary>
    internal static class Tokenizer
    {
        private static readonly string[] FixedTokens = { "!==", "!=", "+=", "-=", "*=", "/=", "%=", "<=", ">=", "=>", "->", "??", "\"\"\"", "```", "/*", "*/", "<!--", "-->" };
        private static readonly string[] RepeatableSymbols = { "-", "+", "*", "/", "=", "<", ">", "_", "#", ".", "|", "&", ":" };
        // JavaScript's \s, and its ASCII-only \w, spelled out so .NET's Unicode classes do not differ.
        private const string JsWhitespace = @"\t\n\v\f\r    -     　﻿";
        private const string Word = @"(?:\p{L}|\p{M}|\p{N})+";
        private static readonly Dictionary<string, (Regex Token, Regex Identifier)> Matchers = new Dictionary<string, (Regex, Regex)>();

        public static string[] WordSeparators(string languageId) =>
            languageId == "css" || languageId == "scss" || languageId == "less" ? new[] { "_", "-" } : new[] { "_" };

        public static Regex TokenMatcher(string languageId) => For(languageId).Token;
        public static Regex IdentifierMatcher(string languageId) => For(languageId).Identifier;

        private static (Regex Token, Regex Identifier) For(string languageId)
        {
            var separators = WordSeparators(languageId);
            var key = string.Join("\0", separators);
            lock (Matchers)
            {
                if (Matchers.TryGetValue(key, out var matchers)) return matchers;
                var identifier = "(?:" + string.Join("|", new[] { @"\p{L}", @"\p{M}", @"\p{N}" }.Concat(separators.Select(Regex.Escape))) + ")+";
                var token = string.Join("|", new[]
                {
                    string.Join("|", FixedTokens.Select(Regex.Escape)),
                    @"(?<![.0-9])[0-9]+\.[0-9]+(?![.0-9])",
                    identifier,
                    string.Join("|", RepeatableSymbols.Select(symbol => Regex.Escape(symbol) + "+")),
                    "[^" + JsWhitespace + "A-Za-z0-9_]",
                });
                matchers = (new Regex(token, RegexOptions.CultureInvariant), new Regex(identifier, RegexOptions.CultureInvariant));
                Matchers[key] = matchers;
                return matchers;
            }
        }
        public static readonly Regex WordMatcher = new Regex(Word, RegexOptions.CultureInvariant);
        public static readonly Regex CamelCase = new Regex(@"\p{Lu}?\p{Ll}+|\p{Lu}+(?!\p{Ll})|\p{N}+", RegexOptions.CultureInvariant);
        public static readonly Regex Character = new Regex(@"\p{L}\p{M}*|[\p{N}\p{P}\p{S}\p{Z}\p{C}]", RegexOptions.CultureInvariant);
        public static readonly Regex NonWhitespaceCharacter = new Regex(@"\p{L}\p{M}*|[\p{N}\p{P}\p{S}]", RegexOptions.CultureInvariant);
        public static readonly Regex NonWhitespaceSequence = new Regex("[^" + JsWhitespace + "]+", RegexOptions.CultureInvariant);
        public static readonly Regex PreferredSymbols = new Regex(@"[$]", RegexOptions.CultureInvariant);

        public static IEnumerable<Range> Matches(Regex regex, TextDocument document, Range range, Direction direction)
        {
            var offset = document.OffsetAt(range.Start);
            var ranges = regex.Matches(document.GetText(range)).Cast<Match>().Where(match => match.Length > 0)
                .Select(match => new Range(document.PositionAt(offset + match.Index), document.PositionAt(offset + match.Index + match.Length)));
            return direction == Direction.Forward ? ranges : ranges.Reverse();
        }
    }

    internal abstract class ScopeHandler
    {
        public abstract string ScopeType { get; }
        public abstract string IterationScopeType { get; }
        public string LanguageId { get; internal set; } = "plaintext";
        /// <summary>Syntax information for pairs; null when the language's syntax tree is unavailable.</summary>
        public LanguageCaptures? Captures { get; internal set; }
        protected abstract bool IsHierarchical { get; }
        public virtual bool IncludeAdjacentInEvery => false;

        protected abstract IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints);

        public virtual bool? IsPreferredOver(TextDocument document, Scope a, Scope b) => null;

        /// <summary>The handler for where "every" of this scope iterates.</summary>
        public virtual ScopeHandler CreateIterationHandler() => ScopeHandlers.Create(IterationScopeType, LanguageId, Captures);

        public IEnumerable<Scope> GenerateScopes(TextDocument document, Position position, Direction direction, ScopeRequirements? requirements = null)
        {
            var hints = requirements?.Clone() ?? new ScopeRequirements();
            if (hints.DistalPosition == null)
                hints.DistalPosition = direction == Direction.Forward ? Documents.End(document) : new Position(0, 0);
            Scope? previous = null;
            var current = position;
            foreach (var scope in GenerateCandidates(document, position, direction, hints))
            {
                if (ShouldYield(position, current, direction, hints, previous, scope))
                {
                    yield return scope;
                    previous = scope;
                    current = direction == Direction.Forward ? scope.Domain.End : scope.Domain.Start;
                }
                if (CanStopEarly(position, direction, hints, previous, scope)) yield break;
            }
        }

        private bool CanStopEarly(Position position, Direction direction, ScopeRequirements hints, Scope? previous, Scope scope)
        {
            if (IsHierarchical && !hints.SkipAncestorScopes) return false;
            var check = IsHierarchical && hints.SkipAncestorScopes ? previous : scope;
            if (check == null) return false;
            if (hints.Containment == Containment.Required
                && (direction == Direction.Forward ? check.Domain.End > position : check.Domain.Start < position))
                return true;
            return direction == Direction.Forward ? check.Domain.End >= hints.DistalPosition!.Value : check.Domain.Start <= hints.DistalPosition!.Value;
        }

        private static bool ShouldYield(Position initial, Position current, Direction direction, ScopeRequirements hints, Scope? previous, Scope scope) =>
            CheckRequirements(initial, hints, previous, scope)
            && (previous == null || CompareScopes(direction, hints.IncludeDescendantScopes ? initial : current, previous.Domain, scope.Domain) < 0);

        private static bool CheckRequirements(Position position, ScopeRequirements hints, Scope? previous, Scope scope)
        {
            var domain = scope.Domain;
            switch (hints.Containment)
            {
                case Containment.Disallowed when Contains(domain, position):
                case Containment.DisallowedIfStrict when domain.Start < position && position < domain.End:
                case Containment.Required when !Contains(domain, position):
                    return false;
            }
            if (hints.SkipAncestorScopes && previous != null && Contains(domain, previous.Domain)) return false;
            var intersection = new Range(position, hints.DistalPosition!.Value).Intersection(domain);
            return intersection != null && (!intersection.Value.IsEmpty || hints.AllowAdjacentScopes || domain.IsEmpty);
        }

        internal static bool Contains(Range range, Position position) => range.Start <= position && position <= range.End;
        internal static bool Contains(Range range, Range other) => range.Start <= other.Start && other.End <= range.End;

        internal static int CompareScopes(Direction direction, Position position, Range a, Range b) =>
            direction == Direction.Forward ? CompareForward(position, a, b) : CompareBackward(position, a, b);

        private static int CompareForward(Position position, Range a, Range b)
        {
            var aVisible = a.Start >= position;
            var bVisible = b.Start >= position;
            int value;
            if (aVisible && bVisible)
            {
                value = a.Start.CompareTo(b.Start);
                return value == 0 ? a.End.CompareTo(b.End) : value;
            }
            if (!aVisible && !bVisible)
            {
                value = a.End.CompareTo(b.End);
                return value == 0 ? -a.Start.CompareTo(b.Start) : value;
            }
            if (!aVisible)
            {
                value = a.End.CompareTo(b.Start);
                return value != 0 ? value : b.IsEmpty ? 1 : -1;
            }
            value = a.Start.CompareTo(b.End);
            return value != 0 ? value : a.IsEmpty ? -1 : 1;
        }

        private static int CompareBackward(Position position, Range a, Range b)
        {
            var aVisible = a.End <= position;
            var bVisible = b.End <= position;
            int value;
            if (aVisible && bVisible)
            {
                value = -a.End.CompareTo(b.End);
                return value == 0 ? -a.Start.CompareTo(b.Start) : value;
            }
            if (!aVisible && !bVisible)
            {
                value = -a.Start.CompareTo(b.Start);
                return value == 0 ? a.End.CompareTo(b.End) : value;
            }
            if (!aVisible)
            {
                value = -a.Start.CompareTo(b.End);
                return value != 0 ? value : b.IsEmpty ? 1 : -1;
            }
            value = -a.End.CompareTo(b.Start);
            return value != 0 ? value : a.IsEmpty ? -1 : 1;
        }

        protected static bool? PreferredBy(TextDocument document, Scope a, Scope b, params Regex[] matchers)
        {
            var textA = document.GetText(a.Domain);
            var textB = document.GetText(b.Domain);
            foreach (var matcher in matchers)
            {
                var matchesA = matcher.IsMatch(textA);
                var matchesB = matcher.IsMatch(textB);
                if (matchesA && !matchesB) return true;
                if (matchesB && !matchesA) return false;
            }
            return null;
        }
    }

    internal static class Documents
    {
        public static Position End(TextDocument document) => document.LineRange(document.LineCount - 1).End;
        public static Range Whole(TextDocument document) => new Range(new Position(0, 0), End(document));

        /// <summary>The line without its leading and trailing whitespace, or the whole line if it is blank.</summary>
        public static Range TrimmedLine(TextDocument document, int line)
        {
            var text = document.LineText(line);
            if (string.IsNullOrWhiteSpace(text)) return document.LineRange(line);
            var start = 0;
            while (char.IsWhiteSpace(text[start])) start++;
            var end = text.Length;
            while (char.IsWhiteSpace(text[end - 1])) end--;
            return new Range(new Position(line, start), new Position(line, end));
        }
    }

    internal static class ScopeHandlers
    {
        public static ScopeHandler Create(string scopeType, string languageId, LanguageCaptures? captures = null)
        {
            var handler = CreateHandler(scopeType, languageId, captures);
            handler.LanguageId = languageId;
            handler.Captures = captures;
            return handler;
        }

        /// <summary>Creates a handler from a command's scope type, such as {"type":"surroundingPair","delimiter":"any"}.</summary>
        public static ScopeHandler Create(Newtonsoft.Json.Linq.JObject scopeType, string languageId, LanguageCaptures? captures)
        {
            var name = Json.Text(scopeType["type"]) ?? throw new FormatException("The scope type has no name.");
            var isPair = name == "surroundingPair" || name == "surroundingPairInterior";
            foreach (var property in scopeType.Properties())
            {
                if (property.Name != "type" && !(isPair && property.Name == "delimiter"))
                    throw new NotSupportedException($"The scope option '{property.Name}' is not supported yet.");
            }
            if (!isPair) return Create(name, languageId, captures);
            var delimiter = Json.Text(scopeType["delimiter"]) ?? throw new FormatException("The pair scope has no delimiter.");
            ScopeHandler handler = name == "surroundingPair"
                ? new SurroundingPairScopeHandler(delimiter, requireStrongContainment: false)
                : new SurroundingPairInteriorScopeHandler(delimiter, languageId, captures);
            handler.LanguageId = languageId;
            handler.Captures = captures;
            return handler;
        }

        private static ScopeHandler CreateHandler(string scopeType, string languageId, LanguageCaptures? captures)
        {
            var code = captures?.CodeScopes;
            if (code != null && scopeType.StartsWith(CodeIterationScopeHandler.Prefix, StringComparison.Ordinal))
                return new CodeIterationScopeHandler(scopeType.Substring(CodeIterationScopeHandler.Prefix.Length), code);
            switch (scopeType)
            {
                case "line": return new LineScopeHandler(fullLine: false);
                case "fullLine": return new LineScopeHandler(fullLine: true);
                case "document": return new DocumentScopeHandler();
                case "paragraph": return new ParagraphScopeHandler();
                case "token": return new RegexScopeHandler("token", Tokenizer.TokenMatcher(languageId), Tokenizer.IdentifierMatcher(languageId), Tokenizer.PreferredSymbols);
                case "identifier": return new RegexScopeHandler("identifier", Tokenizer.IdentifierMatcher(languageId));
                case "nonWhitespaceSequence": return new RegexScopeHandler("nonWhitespaceSequence", Tokenizer.NonWhitespaceSequence);
                case "character": return new CharacterScopeHandler();
                case "word": return new WordScopeHandler();
                case "nonEmptyLine": return new NonEmptyLineScopeHandler();
                case "collectionItem": return CollectionItems.Create(languageId, captures);
                case "interior" when code != null && code.SupportedScopeTypes.Contains("interior"):
                    return new InteriorScopeHandler(new CodeScopeHandler("interior", code) { LanguageId = languageId, Captures = captures });
                default:
                    // Everything else comes from the language's syntax tree.
                    if (code != null && code.SupportedScopeTypes.Contains(scopeType)) return new CodeScopeHandler(scopeType, code);
                    throw new NotSupportedException(code == null
                        ? $"The '{scopeType}' scope needs the language's syntax tree, which Visual Studio does not provide for '{languageId}' yet."
                        : $"The '{scopeType}' scope is not supported in Visual Studio yet.");
            }
        }
    }

    internal sealed class LineScopeHandler : ScopeHandler
    {
        private readonly bool fullLine;
        public LineScopeHandler(bool fullLine) => this.fullLine = fullLine;
        public override string ScopeType => fullLine ? "fullLine" : "line";
        public override string IterationScopeType => "paragraph";
        protected override bool IsHierarchical => false;
        public override bool IncludeAdjacentInEvery => true;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            if (direction == Direction.Forward)
                for (var line = position.Line; line < document.LineCount; line++) yield return ToScope(document, line);
            else
                for (var line = position.Line; line >= 0; line--) yield return ToScope(document, line);
        }

        private Scope ToScope(TextDocument document, int line)
        {
            var content = fullLine ? document.LineRange(line) : Documents.TrimmedLine(document, line);
            return new Scope(document.LineRange(line), reversed => new[] { Target.Line(content, reversed) });
        }
    }

    internal sealed class DocumentScopeHandler : ScopeHandler
    {
        public override string ScopeType => "document";
        public override string IterationScopeType => "document";
        protected override bool IsHierarchical => false;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            var range = Documents.Whole(document);
            yield return new Scope(range, reversed => new[] { Target.Document(range, reversed) });
        }
    }

    internal sealed class ParagraphScopeHandler : ScopeHandler
    {
        public override string ScopeType => "paragraph";
        public override string IterationScopeType => "document";
        protected override bool IsHierarchical => false;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            var step = direction == Direction.Forward ? 1 : -1;
            var stop = direction == Direction.Forward ? document.LineCount : -1;
            int? start = StartLine(document, position, direction);
            var previous = position.Line;
            for (var line = position.Line + step; line != stop; line += step)
            {
                if (document.IsLineEmptyOrWhitespace(line))
                {
                    if (start != null)
                    {
                        yield return Create(document, start.Value, previous);
                        start = null;
                    }
                }
                else if (start == null) start = line;
                previous = line;
            }
            if (start != null) yield return Create(document, start.Value, previous);
        }

        private static int? StartLine(TextDocument document, Position position, Direction direction)
        {
            if (document.IsLineEmptyOrWhitespace(position.Line)) return null;
            var step = direction == Direction.Forward ? -1 : 1;
            var stop = direction == Direction.Forward ? -1 : document.LineCount;
            var start = position.Line;
            for (var line = position.Line + step; line != stop; line += step)
            {
                if (document.IsLineEmptyOrWhitespace(line)) break;
                start = line;
            }
            return start;
        }

        private static Scope Create(TextDocument document, int lineA, int lineB)
        {
            var domain = document.LineRange(lineA).Union(document.LineRange(lineB));
            var content = new Range(Documents.TrimmedLine(document, domain.Start.Line).Start, Documents.TrimmedLine(document, domain.End.Line).End);
            return new Scope(domain, reversed => new[] { Target.Paragraph(content, reversed) });
        }
    }

    /// <summary>Scopes found by searching inside each scope of another type (NestedScopeHandler).</summary>
    internal abstract class NestedScopeHandler : ScopeHandler
    {
        private ScopeHandler? search;
        protected override bool IsHierarchical => false;
        protected virtual string SearchScopeType => IterationScopeType;

        protected abstract IEnumerable<Scope> GenerateInSearchScope(TextDocument document, Direction direction, Scope searchScope);

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            search ??= ScopeHandlers.Create(SearchScopeType, LanguageId, Captures);
            var nested = hints.Clone();
            nested.Containment = hints.Containment == Containment.Required ? Containment.Required : (Containment?)null;
            return search.GenerateScopes(document, position, direction, nested)
                .SelectMany(searchScope => GenerateInSearchScope(document, direction, searchScope));
        }
    }

    /// <summary>Token-like scopes found by a regular expression within each line; all produce token targets.</summary>
    internal sealed class RegexScopeHandler : NestedScopeHandler
    {
        private readonly Regex regex;
        private readonly Regex[] preferred;

        public RegexScopeHandler(string scopeType, Regex regex, params Regex[] preferred)
        {
            ScopeType = scopeType;
            this.regex = regex;
            this.preferred = preferred;
        }

        public override string ScopeType { get; }
        public override string IterationScopeType => "line";

        protected override IEnumerable<Scope> GenerateInSearchScope(TextDocument document, Direction direction, Scope searchScope) =>
            Tokenizer.Matches(regex, document, searchScope.Domain, direction)
                .Select(range => new Scope(range, reversed => new[] { Target.Token(range, reversed) }));

        public override bool? IsPreferredOver(TextDocument document, Scope a, Scope b) =>
            preferred.Length == 0 ? null : PreferredBy(document, a, b, preferred);
    }

    internal sealed class CharacterScopeHandler : NestedScopeHandler
    {
        public override string ScopeType => "character";
        public override string IterationScopeType => "token";
        protected override string SearchScopeType => "line";

        protected override IEnumerable<Scope> GenerateInSearchScope(TextDocument document, Direction direction, Scope searchScope) =>
            Tokenizer.Matches(Tokenizer.Character, document, searchScope.Domain, direction)
                .Select(range => new Scope(range, reversed => new[] { Target.Plain(range, reversed, TextualType.Character) }));

        public override bool? IsPreferredOver(TextDocument document, Scope a, Scope b) =>
            PreferredBy(document, a, b, Tokenizer.IdentifierMatcher(LanguageId), Tokenizer.PreferredSymbols, Tokenizer.NonWhitespaceCharacter);
    }

    internal sealed class WordScopeHandler : NestedScopeHandler
    {
        public override string ScopeType => "word";
        public override string IterationScopeType => "identifier";

        protected override IEnumerable<Scope> GenerateInSearchScope(TextDocument document, Direction direction, Scope searchScope)
        {
            var offset = document.OffsetAt(searchScope.Domain.Start);
            var text = document.GetText(searchScope.Domain);
            var words = Tokenizer.WordMatcher.Matches(text).Cast<Match>().ToList();
            if (words.Count == 1) words = Tokenizer.CamelCase.Matches(text).Cast<Match>().ToList();
            var ranges = words.Select(match => new Range(document.PositionAt(offset + match.Index),
                document.PositionAt(offset + match.Index + match.Length))).ToList();
            var scopes = ranges.Select((range, index) => new Scope(range, reversed =>
            {
                Range? leading = index > 0 && range.Start > ranges[index - 1].End ? new Range(ranges[index - 1].End, range.Start) : (Range?)null;
                Range? trailing = index + 1 < ranges.Count && ranges[index + 1].Start > range.End ? new Range(range.End, ranges[index + 1].Start) : (Range?)null;
                var delimiter = leading ?? trailing;
                return new[] { Target.SubTokenWord(range, reversed, leading, trailing, delimiter == null ? "" : document.GetText(delimiter.Value)) };
            })).ToList();
            if (direction == Direction.Backward) scopes.Reverse();
            return scopes;
        }
    }
}
