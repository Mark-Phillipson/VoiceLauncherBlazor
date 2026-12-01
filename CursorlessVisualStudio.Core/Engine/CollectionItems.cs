using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/processTargets/modifiers/scopeHandlers (SortedScopeHandler,
    // FallbackScopeHandler, ConditionalScopeHandler, CollectionItemScopeHandler, InteriorScopeHandler).

    /// <summary>Merges several handlers' scopes into one ordered sequence (SortedScopeHandler).</summary>
    internal class SortedScopeHandler : ScopeHandler
    {
        private readonly IReadOnlyList<ScopeHandler> handlers;
        private SortedScopeHandler? iterationHandler;

        public SortedScopeHandler(IReadOnlyList<ScopeHandler> handlers, string scopeType)
        {
            this.handlers = handlers;
            ScopeType = scopeType;
        }

        public override string ScopeType { get; }
        public override string IterationScopeType => throw new InvalidOperationException("Use CreateIterationHandler.");
        protected override bool IsHierarchical => true;
        protected bool IsIterator { get; set; }
        /// <summary>Which handler produced the scope yielded last; "every" then stays with that handler.</summary>
        internal int? LastYieldedIndex { get; private set; }

        public override ScopeHandler CreateIterationHandler()
        {
            if (iterationHandler == null)
            {
                iterationHandler = CreateSibling(handlers.Select(handler => handler.CreateIterationHandler()).ToList());
                iterationHandler.IsIterator = true;
            }
            return iterationHandler;
        }

        protected virtual SortedScopeHandler CreateSibling(IReadOnlyList<ScopeHandler> iterationHandlers) =>
            new SortedScopeHandler(iterationHandlers, ScopeType) { LanguageId = LanguageId, Captures = Captures };

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            if (iterationHandler?.LastYieldedIndex != null)
            {
                foreach (var scope in handlers[iterationHandler.LastYieldedIndex.Value].GenerateScopes(document, position, direction, hints))
                    yield return scope;
                yield break;
            }

            var iterators = new List<(int Index, IEnumerator<Scope> Iterator)>();
            for (var index = 0; index < handlers.Count; index++)
            {
                var iterator = handlers[index].GenerateScopes(document, position, direction, hints).GetEnumerator();
                if (iterator.MoveNext()) iterators.Add((index, iterator));
            }
            while (iterators.Count > 0)
            {
                iterators.Sort((a, b) => Compare(document, direction, position, a.Iterator.Current, b.Iterator.Current));
                var current = iterators[0].Iterator.Current;
                LastYieldedIndex = iterators[0].Index;
                yield return current;
                // Advance every handler past the scope just yielded.
                var remaining = new List<(int Index, IEnumerator<Scope> Iterator)>();
                foreach (var item in iterators)
                {
                    var alive = true;
                    while (Compare(document, direction, position, current, item.Iterator.Current) >= 0)
                    {
                        if (!item.Iterator.MoveNext()) { alive = false; break; }
                    }
                    if (alive) remaining.Add(item);
                }
                iterators = remaining;
            }
        }

        protected virtual int Compare(TextDocument document, Direction direction, Position position, Scope a, Scope b) =>
            CompareScopes(direction, position, a.Domain, b.Domain);
    }

    /// <summary>For "every item": a bracket pair or list beats the whole line around it.</summary>
    internal sealed class CollectionItemCompoundScopeHandler : SortedScopeHandler
    {
        public CollectionItemCompoundScopeHandler(IReadOnlyList<ScopeHandler> handlers) : base(handlers, "collectionItem") { }

        protected override SortedScopeHandler CreateSibling(IReadOnlyList<ScopeHandler> iterationHandlers) =>
            new CollectionItemCompoundScopeHandler(iterationHandlers) { LanguageId = LanguageId, Captures = Captures };

        protected override int Compare(TextDocument document, Direction direction, Position position, Scope a, Scope b)
        {
            if (!IsIterator) return base.Compare(document, direction, position, a, b);
            var intersection = a.Domain.Intersection(b.Domain);
            if (intersection == null || intersection.Value.IsEmpty) return base.Compare(document, direction, position, a, b);
            var aIsLine = a.GetTargets(false).Single().TextualType == TextualType.Line;
            var bIsLine = b.GetTargets(false).Single().TextualType == TextualType.Line;
            if (aIsLine != bIsLine) return aIsLine ? 1 : -1;
            return base.Compare(document, direction, position, a, b);
        }
    }

    /// <summary>All scopes of the first handler, then all of the next (FallbackScopeHandler).</summary>
    internal sealed class FallbackScopeHandler : ScopeHandler
    {
        private readonly IReadOnlyList<ScopeHandler> handlers;

        public FallbackScopeHandler(IReadOnlyList<ScopeHandler> handlers) => this.handlers = handlers;

        public override string ScopeType => "fallback";
        public override string IterationScopeType => throw new InvalidOperationException("Use CreateIterationHandler.");
        protected override bool IsHierarchical => true;

        public override ScopeHandler CreateIterationHandler() =>
            new FallbackScopeHandler(handlers.Select(handler => handler.CreateIterationHandler()).ToList()) { LanguageId = LanguageId, Captures = Captures };

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints) =>
            handlers.SelectMany(handler => handler.GenerateScopes(document, position, direction, hints));
    }

    /// <summary>Another handler's scopes, filtered (ConditionalScopeHandler).</summary>
    internal sealed class ConditionalScopeHandler : ScopeHandler
    {
        private readonly ScopeHandler handler;
        private readonly Func<TextDocument, Scope, bool> predicate;

        public ConditionalScopeHandler(ScopeHandler handler, Func<TextDocument, Scope, bool> predicate)
        {
            this.handler = handler;
            this.predicate = predicate;
        }

        public override string ScopeType => "conditional";
        public override string IterationScopeType => throw new CursorlessCommandException("NoContainingScopeError", "Couldn't find containing Iteration scope for ConditionalScopeHandler.");
        protected override bool IsHierarchical => true;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints) =>
            handler.GenerateScopes(document, position, direction, hints).Where(scope => predicate(document, scope));
    }

    /// <summary>A language's "interior" captures as inside-of targets: trimmed content, removing all of it.</summary>
    internal sealed class InteriorScopeHandler : ScopeHandler
    {
        private readonly ScopeHandler code;

        public InteriorScopeHandler(ScopeHandler code) => this.code = code;

        public override string ScopeType => "interior";
        public override string IterationScopeType => "document";
        protected override bool IsHierarchical => true;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints) =>
            code.GenerateScopes(document, position, direction, hints).Select(scope => new Scope(scope.Domain,
                reversed => scope.GetTargets(reversed).Select(target => Target.Interior(document, target.ContentRange, reversed)).ToList()));
    }

    internal static class CollectionItems
    {
        /// <summary>The language's items (if any) together with comma-separated items found in the text.</summary>
        public static ScopeHandler Create(string languageId, LanguageCaptures? captures)
        {
            var textual = new CollectionItemTextualScopeHandler { LanguageId = languageId, Captures = captures };
            var code = captures?.CodeScopes;
            if (code == null || !code.SupportedScopeTypes.Contains("collectionItem")) return textual;
            var language = new CodeScopeHandler("collectionItem", code) { LanguageId = languageId, Captures = captures };
            return new CollectionItemCompoundScopeHandler(new ScopeHandler[] { language, textual }) { LanguageId = languageId, Captures = captures };
        }
    }

    /// <summary>
    /// Comma-separated items inside brackets, or on a line with commas (CollectionItemTextualScopeHandler).
    /// Commas inside strings are ignored; brackets without commas hold a single item.
    /// </summary>
    internal sealed class CollectionItemTextualScopeHandler : ScopeHandler
    {
        private readonly Dictionary<bool, (TextDocument Document, List<Scope> Scopes)> cache = new Dictionary<bool, (TextDocument, List<Scope>)>();

        public override string ScopeType => "collectionItem";
        public override string IterationScopeType => throw new InvalidOperationException("Use CreateIterationHandler.");
        protected override bool IsHierarchical => true;

        public override ScopeHandler CreateIterationHandler()
        {
            // Inside non-empty brackets, otherwise a line with a comma.
            var pairs = new ConditionalScopeHandler(Interiors("collectionBoundary"), (document, scope) => !scope.Domain.IsEmpty) { LanguageId = LanguageId, Captures = Captures };
            var lines = new ConditionalScopeHandler(ScopeHandlers.Create("line", LanguageId, Captures),
                (document, scope) => document.GetText(scope.Domain).Contains(",")) { LanguageId = LanguageId, Captures = Captures };
            return new FallbackScopeHandler(new ScopeHandler[] { pairs, lines }) { LanguageId = LanguageId, Captures = Captures };
        }

        private ScopeHandler Interiors(string delimiter) =>
            ScopeHandlers.Create(new JObject { ["type"] = "surroundingPairInterior", ["delimiter"] = delimiter }, LanguageId, Captures);

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            var isEvery = hints.Containment == null && hints.SkipAncestorScopes;
            if (!cache.TryGetValue(isEvery, out var cached) || !ReferenceEquals(cached.Document, document))
            {
                cached = (document, Build(document, isEvery));
                cache[isEvery] = cached;
            }
            var scopes = cached.Scopes.ToList();
            scopes.Sort((a, b) => CompareScopes(direction, position, a.Domain, b.Domain));
            return scopes;
        }

        private List<Range> InteriorRanges(TextDocument document, string delimiter) =>
            Interiors(delimiter).GenerateScopes(document, new Position(0, 0), Direction.Forward, new ScopeRequirements { IncludeDescendantScopes = true })
                .Select(scope => scope.Domain).ToList();

        private List<Scope> Build(TextDocument document, bool isEvery)
        {
            var interiors = InteriorRanges(document, "collectionBoundary");
            var scopes = new List<Scope>();
            var used = new HashSet<Range>();
            var separators = new List<Range>();
            for (var index = document.Text.IndexOf(','); index >= 0; index = document.Text.IndexOf(',', index + 1))
                separators.Add(new Range(document.PositionAt(index), document.PositionAt(index + 1)));

            if (separators.Count > 0)
            {
                var strings = InteriorRanges(document, "string");
                var stack = new List<(Range Iteration, List<Range> Delimiters)>();
                foreach (var separator in separators)
                {
                    if (strings.Any(range => ScopeHandler.Contains(range, separator))) continue;
                    (Range Iteration, List<Range> Delimiters)? current = null;
                    while (stack.Count > 0)
                    {
                        var last = stack[stack.Count - 1];
                        if (ScopeHandler.Contains(last.Iteration, separator)) { current = last; break; }
                        AddScopes(document, isEvery, scopes, last.Iteration, last.Delimiters);
                        stack.RemoveAt(stack.Count - 1);
                    }
                    var interior = interiors.Where(range => ScopeHandler.Contains(range, separator))
                        .OrderBy(range => CodeScopeHandler.Length(document, range)).Cast<Range?>().FirstOrDefault();
                    var iteration = interior ?? document.LineRange(separator.Start.Line);
                    if (current != null && current.Value.Iteration.Equals(iteration))
                    {
                        current.Value.Delimiters.Add(separator);
                        continue;
                    }
                    if (interior != null) used.Add(interior.Value);
                    stack.Add((iteration, new List<Range> { separator }));
                }
                foreach (var state in stack) AddScopes(document, isEvery, scopes, state.Iteration, state.Delimiters);
            }

            // Brackets without a comma hold one item, such as "[foo]".
            foreach (var interior in interiors)
            {
                if (used.Contains(interior) || interior.IsEmpty) continue;
                var content = Shrink(document, interior);
                if (!content.IsEmpty) scopes.Add(Item(document, isEvery, interior, content, null, null));
            }
            return scopes;
        }

        private static void AddScopes(TextDocument document, bool isEvery, List<Scope> scopes, Range iteration, List<Range> delimiters)
        {
            if (delimiters.Count == 0) return;
            Range? previous = null;
            var current = Shrink(document, new Range(iteration.Start, delimiters[0].Start));
            var previousEnd = delimiters[0].End;
            for (var index = 1; index < delimiters.Count; index++)
            {
                var next = Shrink(document, new Range(previousEnd, delimiters[index].Start));
                scopes.Add(Item(document, isEvery, iteration, current, previous, next));
                previous = current;
                current = next;
                previousEnd = delimiters[index].End;
            }
            var trailing = Shrink(document, new Range(previousEnd, iteration.End));
            scopes.Add(Item(document, isEvery, iteration, current, previous, trailing));
            // A trailing comma ("[a, b,]") leaves no last item.
            if (document.GetText(trailing).Trim().Length == 0) return;
            scopes.Add(Item(document, isEvery, iteration, trailing, current, null));
        }

        private static Scope Item(TextDocument document, bool isEvery, Range iteration, Range content, Range? previous, Range? next)
        {
            Range? leading = previous == null ? (Range?)null : new Range(previous.Value.End, content.Start);
            Range? trailing = next == null ? (Range?)null : new Range(content.End, next.Value.Start);
            Range? removal = !isEvery && leading != null && trailing != null
                && CodeScopeHandler.Length(document, leading.Value) > CodeScopeHandler.Length(document, trailing.Value)
                ? content.Union(leading.Value) : (Range?)null;
            var delimiter = iteration.Start.Line == iteration.End.Line ? ", " : ",\n";
            return new Scope(content, reversed => new[] { Target.ScopeType("collectionItem", content, reversed, null, removal, leading, trailing, delimiter) });
        }

        /// <summary>shrinkRangeToFitContent; an all-whitespace range keeps its full extent, as in Cursorless.</summary>
        private static Range Shrink(TextDocument document, Range range)
        {
            var text = document.GetText(range);
            var start = document.OffsetAt(range.Start) + (text.Length - text.TrimStart().Length);
            var end = document.OffsetAt(range.End) - (text.Length - text.TrimEnd().Length);
            return new Range(document.PositionAt(start), document.PositionAt(end));
        }
    }
}
