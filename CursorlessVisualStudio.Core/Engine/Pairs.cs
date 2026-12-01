using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/processTargets/modifiers/scopeHandlers/SurroundingPairScopeHandler and
    // packages/lib-common/src/references/pairedDelimiterReferences.ts.

    /// <summary>
    /// What a language's syntax tree tells Cursorless about delimiters (its tree-sitter
    /// "textFragment", "disqualifyDelimiter", and "pairDelimiter" captures). Strings and comments are
    /// separate fragments, so a bracket inside a string never pairs with one outside it.
    /// </summary>
    public sealed class LanguageCaptures
    {
        public LanguageCaptures(IReadOnlyList<Range> textFragments, IReadOnlyList<Range> disqualifiedDelimiters,
            IReadOnlyList<Range>? pairDelimiters = null, CodeScopes? codeScopes = null)
        {
            CodeScopes = codeScopes;
            TextFragments = textFragments ?? throw new ArgumentNullException(nameof(textFragments));
            DisqualifiedDelimiters = disqualifiedDelimiters ?? throw new ArgumentNullException(nameof(disqualifiedDelimiters));
            PairDelimiters = pairDelimiters ?? Array.Empty<Range>();
        }

        /// <summary>For languages without a syntax tree, such as plain text.</summary>
        public static LanguageCaptures None { get; } = new LanguageCaptures(Array.Empty<Range>(), Array.Empty<Range>());

        public IReadOnlyList<Range> TextFragments { get; }
        public IReadOnlyList<Range> DisqualifiedDelimiters { get; }
        public IReadOnlyList<Range> PairDelimiters { get; }
        /// <summary>Code scopes such as "funk" and "arg", when the language provides them.</summary>
        public CodeScopes? CodeScopes { get; }
    }

    internal enum DelimiterSide { Left, Right, Unknown }

    internal sealed class IndividualDelimiter
    {
        public IndividualDelimiter(string text, DelimiterSide side, string name, bool isSingleLine)
        {
            Text = text;
            Side = side;
            Name = name;
            IsSingleLine = isSingleLine;
        }

        public string Text { get; }
        public DelimiterSide Side { get; }
        public string Name { get; }
        public bool IsSingleLine { get; }
    }

    internal static class Delimiters
    {
        private sealed class Definition
        {
            public Definition(string[] left, string[] right, bool isSingleLine)
            {
                Left = left;
                Right = right;
                IsSingleLine = isSingleLine;
            }

            public string[] Left { get; }
            public string[] Right { get; }
            public bool IsSingleLine { get; }
        }

        private static readonly string[] None = Array.Empty<string>();

        // In Cursorless's order: longer delimiters must come before their prefixes in the regex.
        private static readonly string[] Order =
        {
            "angleBrackets", "curlyBrackets", "tripleBacktickQuotes", "tripleDoubleQuotes", "tripleSingleQuotes",
            "doubleQuotes", "escapedDoubleQuotes", "escapedParentheses", "escapedSquareBrackets", "escapedSingleQuotes",
            "parentheses", "backtickQuotes", "singleQuotes", "squareBrackets",
        };

        private static readonly Dictionary<string, string[]> Complex = new Dictionary<string, string[]>
        {
            ["any"] = Order,
            ["string"] = new[] { "tripleDoubleQuotes", "tripleSingleQuotes", "tripleBacktickQuotes", "doubleQuotes", "singleQuotes", "backtickQuotes" },
            ["collectionBoundary"] = new[] { "parentheses", "squareBrackets", "curlyBrackets", "angleBrackets" },
        };

        private static Definition Get(string name, string languageId)
        {
            switch (name)
            {
                case "angleBrackets": return new Definition(new[] { "</", "<" }, new[] { ">", "/>" }, false);
                case "curlyBrackets": return new Definition(new[] { "{", "${" }, new[] { "}" }, false);
                case "tripleBacktickQuotes":
                    return languageId == "markdown" ? new Definition(new[] { "```" }, new[] { "```" }, false) : new Definition(None, None, false);
                case "tripleDoubleQuotes":
                    if (languageId == "python") return new Definition(new[] { "\"\"\"" }, new[] { "\"\"\"" }, false);
                    if (languageId == "ruby") return new Definition(new[] { "%Q(" }, new[] { ")" }, false);
                    return new Definition(None, None, false);
                case "tripleSingleQuotes":
                    return languageId == "python" ? new Definition(new[] { "'''" }, new[] { "'''" }, false) : new Definition(None, None, false);
                case "doubleQuotes":
                    if (languageId == "lua") return new Definition(new[] { "\"", "[[" }, new[] { "\"", "]]" }, false);
                    if (languageId == "csharp") return new Definition(new[] { "@\"", "\"" }, new[] { "\"" }, false);
                    return new Definition(new[] { "\"" }, new[] { "\"" }, !(languageId == "ruby" || languageId == "clojure"));
                case "escapedDoubleQuotes": return new Definition(new[] { "\\\"" }, new[] { "\\\"" }, true);
                case "escapedParentheses": return new Definition(new[] { "\\(" }, new[] { "\\)" }, false);
                case "escapedSquareBrackets": return new Definition(new[] { "\\[" }, new[] { "\\]" }, false);
                case "escapedSingleQuotes": return new Definition(new[] { "\\'" }, new[] { "\\'" }, true);
                case "parentheses": return new Definition(new[] { "(", "$(" }, new[] { ")" }, false);
                case "backtickQuotes": return new Definition(new[] { "`" }, new[] { "`" }, false);
                case "singleQuotes":
                    return languageId == "nix" ? new Definition(new[] { "''" }, new[] { "''" }, false) : new Definition(new[] { "'" }, new[] { "'" }, true);
                case "squareBrackets": return new Definition(new[] { "[" }, new[] { "]" }, false);
                default: throw new NotSupportedException($"The '{name}' pair is not supported in Visual Studio yet.");
            }
        }

        public static IReadOnlyList<IndividualDelimiter> Individual(string delimiter, string languageId)
        {
            var names = Complex.TryGetValue(delimiter, out var complex) ? complex : new[] { delimiter };
            return names.SelectMany(name =>
            {
                var definition = Get(name, languageId);
                return definition.Left.Concat(definition.Right).Distinct().Select(text =>
                {
                    var isLeft = definition.Left.Contains(text);
                    var isRight = definition.Right.Contains(text);
                    var side = isLeft && !isRight ? DelimiterSide.Left : !isLeft && isRight ? DelimiterSide.Right : DelimiterSide.Unknown;
                    return new IndividualDelimiter(text, side, name, definition.IsSingleLine);
                });
            }).ToList();
        }
    }

    internal sealed class SurroundingPairOccurrence
    {
        public SurroundingPairOccurrence(string name, Range opening, Range closing)
        {
            Name = name;
            Opening = opening;
            Closing = closing;
        }

        public string Name { get; }
        public Range Opening { get; }
        public Range Closing { get; }
    }

    internal static class SurroundingPairs
    {
        private sealed class Occurrence
        {
            public Occurrence(IReadOnlyList<IndividualDelimiter> infos, Range range, Range? fragment)
            {
                Infos = infos;
                Range = range;
                Fragment = fragment;
            }

            public IReadOnlyList<IndividualDelimiter> Infos { get; }
            public Range Range { get; }
            public Range? Fragment { get; }
        }

        private sealed class Opening
        {
            public Opening(IndividualDelimiter info, Range range, Range? fragment)
            {
                Info = info;
                Range = range;
                Fragment = fragment;
            }

            public IndividualDelimiter Info { get; }
            public Range Range { get; }
            public Range? Fragment { get; }
        }

        /// <summary>Every matched pair in the document, in the order their closing delimiters appear.</summary>
        public static List<SurroundingPairOccurrence> Find(TextDocument document, IReadOnlyList<IndividualDelimiter> delimiters, LanguageCaptures captures)
        {
            var result = new List<SurroundingPairOccurrence>();
            if (delimiters.Count == 0) return result;
            var byText = delimiters.GroupBy(delimiter => delimiter.Text).ToDictionary(group => group.Key, group => (IReadOnlyList<IndividualDelimiter>)group.ToList());
            var alternatives = string.Join("|", delimiters.Select(delimiter => delimiter.Text).Distinct().Select(Regex.Escape));
            // A delimiter preceded by a backslash is escaped.
            var regex = new Regex(@"(?<!\\)(" + alternatives + ")", RegexOptions.CultureInvariant);

            var stack = new List<Opening>();
            foreach (Match match in regex.Matches(document.Text))
            {
                var range = new Range(document.PositionAt(match.Index), document.PositionAt(match.Index + match.Length));
                if (captures.DisqualifiedDelimiters.Any(capture => Contains(capture, range))) continue;
                var fragment = captures.TextFragments.Where(capture => Contains(capture, range))
                    .OrderBy(capture => document.OffsetAt(capture.End) - document.OffsetAt(capture.Start)).Cast<Range?>().FirstOrDefault();
                var pairDelimiter = captures.PairDelimiters.Where(capture => Contains(capture, range)).Cast<Range?>().FirstOrDefault();
                var occurrence = new Occurrence(byText[match.Value], pairDelimiter ?? range, fragment);

                // One delimiter text can close more than one kind of pair: use the nearest opener.
                IndividualDelimiter? closingInfo = null;
                var openingIndex = -1;
                foreach (var info in occurrence.Infos)
                {
                    if (info.Side == DelimiterSide.Left) continue;
                    var index = stack.FindLastIndex(open => open.Info.Name == info.Name
                        && Nullable.Equals(open.Fragment, occurrence.Fragment)
                        && (!info.IsSingleLine || open.Range.Start.Line == occurrence.Range.Start.Line));
                    if (index > openingIndex)
                    {
                        openingIndex = index;
                        closingInfo = info;
                    }
                }

                if (closingInfo == null)
                {
                    var openingInfo = occurrence.Infos.FirstOrDefault(info => info.Side != DelimiterSide.Right);
                    // A closing delimiter with nothing to close is ignored.
                    if (openingInfo != null) stack.Add(new Opening(openingInfo, occurrence.Range, occurrence.Fragment));
                    continue;
                }

                var opening = stack[openingIndex];
                stack.RemoveRange(openingIndex, stack.Count - openingIndex);
                result.Add(new SurroundingPairOccurrence(closingInfo.Name, opening.Range, occurrence.Range));
            }
            return result;
        }

        private static bool Contains(Range outer, Range inner) => outer.Start <= inner.Start && inner.End <= outer.End;
    }

    internal sealed class SurroundingPairScopeHandler : ScopeHandler
    {
        private readonly string delimiter;
        private readonly bool requireStrongContainment;
        private TextDocument? cachedDocument;
        private List<SurroundingPairOccurrence> cachedPairs = new List<SurroundingPairOccurrence>();

        public SurroundingPairScopeHandler(string delimiter, bool requireStrongContainment)
        {
            this.delimiter = delimiter;
            this.requireStrongContainment = requireStrongContainment;
        }

        public override string ScopeType => "surroundingPair";
        // Cursorless iterates "every pair" over lines with text.
        public override string IterationScopeType => "nonEmptyLine";
        protected override bool IsHierarchical => true;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            if (Captures == null)
                throw new NotSupportedException($"Surrounding pairs in '{LanguageId}' need its syntax tree, which Visual Studio does not provide yet.");
            if (!ReferenceEquals(document, cachedDocument))
            {
                cachedPairs = SurroundingPairs.Find(document, Delimiters.Individual(delimiter, LanguageId), Captures);
                cachedDocument = document;
            }
            IEnumerable<SurroundingPairOccurrence> pairs = cachedPairs;
            if (direction == Direction.Forward && hints.Containment == Containment.Required && hints.AllowAdjacentScopes && hints.SkipAncestorScopes)
            {
                // With an empty target between ")(" prefer the pair that starts there.
                var list = cachedPairs;
                pairs = list.Where((pair, index) => !(pair.Closing.End.Equals(position)
                    && index + 1 < list.Count && list[index + 1].Closing.Start.Equals(position)));
            }
            var scopes = pairs.Select(pair =>
            {
                var full = pair.Opening.Union(pair.Closing);
                var interior = new Range(pair.Opening.End, pair.Closing.Start);
                return new Scope(requireStrongContainment ? interior : full,
                    reversed => new[] { Target.SurroundingPair(full, reversed, interior, pair.Opening, pair.Closing) });
            }).ToList();
            scopes.Sort((a, b) => CompareScopes(direction, position, a.Domain, b.Domain));
            return scopes;
        }
    }

    /// <summary>The inside of the nearest pair that strictly contains the target ("inside").</summary>
    internal sealed class SurroundingPairInteriorScopeHandler : ScopeHandler
    {
        private readonly SurroundingPairScopeHandler pairs;

        public SurroundingPairInteriorScopeHandler(string delimiter, string languageId, LanguageCaptures? captures)
        {
            pairs = new SurroundingPairScopeHandler(delimiter, requireStrongContainment: true) { LanguageId = languageId, Captures = captures };
        }

        public override string ScopeType => "surroundingPairInterior";
        public override string IterationScopeType => pairs.IterationScopeType;
        protected override bool IsHierarchical => true;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints) =>
            pairs.GenerateScopes(document, position, direction, hints).Select(scope => new Scope(scope.Domain,
                reversed => scope.GetTargets(reversed).Select(target => target.GetInterior(document)!).ToList()));
    }

    /// <summary>Lines whose domain is not empty: the iteration scope for "every pair".</summary>
    internal sealed class NonEmptyLineScopeHandler : ScopeHandler
    {
        private readonly LineScopeHandler lines = new LineScopeHandler(fullLine: false);

        public override string ScopeType => "nonEmptyLine";
        public override string IterationScopeType => throw new CursorlessCommandException("NoContainingScopeError", "Couldn't find containing Iteration scope for ConditionalScopeHandler.");
        protected override bool IsHierarchical => true;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints) =>
            lines.GenerateScopes(document, position, direction, hints).Where(scope => !scope.Domain.IsEmpty);
    }
}
