using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/processTargets/modifiers and createContinuousRangeTarget.

    /// <summary>A modifier stage: turns one target into zero or more targets.</summary>
    internal delegate IReadOnlyList<Target> ModifierStage(Target target, bool multipleTargets);

    internal static class Modifiers
    {
        public static ModifierStage Create(JObject modifier, TextDocument document, string languageId, LanguageCaptures? captures)
        {
            var type = Text(modifier["type"]);
            switch (type)
            {
                case "modifyIfUntyped":
                {
                    var nested = modifier["modifier"] as JObject
                        ?? throw new FormatException("The modifyIfUntyped modifier has no nested modifier.");
                    var inner = Create(nested, document, languageId, captures);
                    return (target, multiple) => target.HasExplicitScopeType
                        ? (IReadOnlyList<Target>)new[] { target }
                        : inner(target, multiple);
                }
                case "containingScope":
                {
                    var handler = Handler(modifier, languageId, captures);
                    var ancestorIndex = modifier["ancestorIndex"]?.Type == JTokenType.Integer ? (int)modifier["ancestorIndex"]! : 0;
                    return (target, _) => ContainingScopeTarget(document, target, handler, ancestorIndex)
                        ?? throw NoContainingScope(handler.ScopeType);
                }
                case "everyScope":
                {
                    var handler = Handler(modifier, languageId, captures);
                    return (target, multiple) => Every(document, target, handler, multiple);
                }
                case "ordinalScope":
                {
                    var handler = Handler(modifier, languageId, captures);
                    var start = (int?)modifier["start"] ?? throw new FormatException("An ordinal modifier has no start.");
                    var length = (int?)modifier["length"] ?? 1;
                    var isEvery = modifier["isEvery"]?.Type == JTokenType.Boolean && (bool)modifier["isEvery"]!;
                    return (target, multiple) =>
                    {
                        var targets = Every(document, target, handler, multiple);
                        var startIndex = start + (start < 0 ? targets.Count : 0);
                        var endIndex = startIndex + length - 1;
                        AssertIndices(handler.ScopeType, targets.Count, startIndex, endIndex);
                        if (isEvery) return targets.Skip(startIndex).Take(endIndex - startIndex + 1).ToList();
                        return new[] { startIndex == endIndex ? targets[startIndex]
                            : Ranges.Continuous(document, target.IsReversed, targets[startIndex], targets[endIndex], true, true) };
                    };
                }
                case "relativeScope":
                {
                    // "next line", "previous two tokens", "token" with offset 0 ("this token and the next").
                    var handler = Handler(modifier, languageId, captures);
                    var offset = (int?)modifier["offset"] ?? throw new FormatException("A relative modifier has no offset.");
                    var length = (int?)modifier["length"] ?? 1;
                    var direction = Json.Text(modifier["direction"]) == "backward" ? Direction.Backward : Direction.Forward;
                    var isEvery = Json.Flag(modifier["isEvery"]);
                    return (target, _) =>
                    {
                        var scopes = (offset == 0
                            ? RelativeInclusive(document, handler, target, length, direction)
                            : RelativeExclusive(document, handler, target, offset, length, direction, captures)).ToList();
                        if (scopes.Count < length)
                            throw new CursorlessCommandException("OutOfRangeError", $"Scope '{handler.ScopeType}' #{offset + length} is out of range");
                        if (isEvery) return scopes.SelectMany(scope => scope.GetTargets(target.IsReversed)).ToList();
                        return ScopeRange(document, target.IsReversed, scopes[0], scopes[scopes.Count - 1]);
                    };
                }
                case "interiorOnly":
                {
                    // "inside air": the inside of the nearest pair or code block; "inside pair air": that pair's inside.
                    var pairInterior = ScopeHandlers.Create(new JObject { ["type"] = "surroundingPairInterior", ["delimiter"] = "any" }, languageId, captures);
                    var hasCodeInterior = captures?.CodeScopes?.SupportedScopeTypes.Contains("interior") == true;
                    var codeInterior = hasCodeInterior ? ScopeHandlers.Create("interior", languageId, captures) : null;
                    var nearest = codeInterior == null ? pairInterior
                        : new SortedScopeHandler(new[] { codeInterior, pairInterior }, "interior") { LanguageId = languageId, Captures = captures };
                    return (target, multiple) =>
                    {
                        var own = target.GetInterior(document);
                        if (own != null) return new[] { own };
                        if (target.HasExplicitScopeType)
                        {
                            // "inside funk": every interior (such as a body) within the target.
                            if (codeInterior != null)
                            {
                                try { return Every(document, target, codeInterior, multiple); }
                                catch (CursorlessCommandException exception) when (exception.ErrorName == "NoContainingScopeError") { throw NoContainingScope("interior"); }
                            }
                            if (captures != null && ReferenceEquals(captures, LanguageCaptures.None)) throw NoContainingScope("interior");
                            throw new NotSupportedException("'inside' on a code scope needs the language's syntax tree, which Visual Studio does not provide yet.");
                        }
                        return ContainingScopeTarget(document, target, nearest, 0) ?? throw NoContainingScope("interior");
                    };
                }
                case "excludeInterior":
                {
                    // "bounds": the delimiters of the target's pair, or of the nearest pair around it.
                    var pair = ScopeHandlers.Create(new JObject { ["type"] = "surroundingPair", ["delimiter"] = "any" }, languageId, captures);
                    return (target, _) =>
                    {
                        var pairs = target.GetBoundary() != null ? new[] { target }
                            : ContainingScopeTarget(document, target, pair, 0) ?? throw NoContainingScope("surroundingPair");
                        return pairs.SelectMany(current => current.GetBoundary()!).ToList();
                    };
                }
                default:
                    throw new NotSupportedException($"The '{type ?? "?"}' modifier is not supported in Visual Studio yet.");
            }
        }

        /// <summary>
        /// Cursorless expands an empty, untyped target such as "this" with no selection to the token
        /// around it, keeping the target unchanged if there is none.
        /// </summary>
        public static ModifierStage ContainingTokenIfUntypedEmpty(TextDocument document, string languageId)
        {
            var handler = ScopeHandlers.Create("token", languageId);
            return (target, _) =>
            {
                if (target.HasExplicitScopeType || target.HasExplicitRange || !target.ContentRange.IsEmpty) return new[] { target };
                return ContainingScopeTarget(document, target, handler, 0) ?? (IReadOnlyList<Target>)new[] { target };
            };
        }

        private static ScopeHandler Handler(JObject modifier, string languageId, LanguageCaptures? captures) =>
            ScopeHandlers.Create(modifier["scopeType"] as JObject ?? throw new FormatException("The modifier has no scope type."), languageId, captures);

        internal static IReadOnlyList<Target>? ContainingScopeTarget(TextDocument document, Target target, ScopeHandler handler, int ancestorIndex)
        {
            var start = target.ContentRange.Start;
            var end = target.ContentRange.End;
            if (start.Equals(end))
            {
                var scope = PreferredScopeTouching(document, handler, start);
                if (scope != null && ancestorIndex > 0)
                    scope = Expand(document, handler, scope.Domain.End, Direction.Forward, ancestorIndex, allowAdjacent: true);
                return scope?.GetTargets(target.IsReversed);
            }
            var startScope = Expand(document, handler, start, Direction.Forward, ancestorIndex, allowAdjacent: false);
            if (startScope == null) return null;
            if (ScopeHandler.Contains(startScope.Domain, end)) return startScope.GetTargets(target.IsReversed);
            var endScope = Expand(document, handler, end, Direction.Backward, ancestorIndex, allowAdjacent: false);
            if (endScope == null) return null;
            return ScopeRange(document, target.IsReversed, startScope, endScope);
        }

        private static Scope? Expand(TextDocument document, ScopeHandler handler, Position position, Direction direction, int ancestorIndex, bool allowAdjacent) =>
            handler.GenerateScopes(document, position, direction,
                new ScopeRequirements { Containment = Containment.Required, AllowAdjacentScopes = allowAdjacent })
                .Skip(ancestorIndex).FirstOrDefault();

        private static IEnumerable<Scope> RelativeInclusive(TextDocument document, ScopeHandler handler, Target target, int length, Direction direction)
        {
            var range = target.ContentRange;
            var initial = PreferredScopeTouching(document, handler, direction == Direction.Forward ? range.Start : range.End, direction)?.Domain
                ?? throw NoContainingScope(handler.ScopeType);
            return handler.GenerateScopes(document, direction == Direction.Forward ? initial.Start : initial.End, direction,
                new ScopeRequirements { SkipAncestorScopes = true }).Take(length);
        }

        private static IEnumerable<Scope> RelativeExclusive(TextDocument document, ScopeHandler handler, Target target, int offset, int length,
            Direction direction, LanguageCaptures? captures)
        {
            var range = target.ContentRange;
            var initial = direction == Direction.Forward ? range.End : range.Start;
            // From an empty target, skip scopes starting there; otherwise only those starting inside it.
            var scopes = handler.GenerateScopes(document, initial, direction, new ScopeRequirements
            {
                Containment = range.IsEmpty ? Containment.Disallowed : Containment.DisallowedIfStrict,
                SkipAncestorScopes = true
            });
            var excluded = ExcludedInteriors(document, handler, initial, direction, captures);
            if (excluded.Count > 0) scopes = scopes.Where(scope => !excluded.Any(interior => ScopeHandler.Contains(interior, scope.Domain)));
            return scopes.Skip(offset - 1).Take(length);
        }

        /// <summary>
        /// "next pair" from inside a pair should not pick pairs nested within the one around the
        /// cursor, so scopes inside the containing scope's interior are skipped.
        /// </summary>
        private static List<Range> ExcludedInteriors(TextDocument document, ScopeHandler handler, Position initial, Direction direction, LanguageCaptures? captures)
        {
            var containing = handler.GenerateScopes(document, initial, direction, new ScopeRequirements
            {
                Containment = Containment.Required,
                AllowAdjacentScopes = true,
                SkipAncestorScopes = true
            }).FirstOrDefault()?.GetTargets(false).FirstOrDefault();
            if (containing == null) return new List<Range>();
            var interior = containing.GetInterior(document);
            if (interior != null)
            {
                var full = interior.Kind == TargetKind.Interior ? interior.InteriorRange!.Value : interior.ContentRange;
                return ScopeHandler.Contains(full, initial) ? new List<Range>() : new List<Range> { full };
            }
            // Languages without an "interior" scope (plain text) exclude nothing. With a syntax tree,
            // Cursorless looks for interiors inside the containing scope; for the scopes supported here
            // there are none, so it excludes the containing scope itself.
            return captures == null || ReferenceEquals(captures, LanguageCaptures.None)
                ? new List<Range>() : new List<Range> { containing.ContentRange };
        }

        private static Scope? PreferredScopeTouching(TextDocument document, ScopeHandler handler, Position position, Direction? forceDirection = null)
        {
            var candidates = handler.GenerateScopes(document, position, Direction.Forward, new ScopeRequirements
            {
                Containment = Containment.Required,
                AllowAdjacentScopes = true,
                SkipAncestorScopes = true
            }).Take(3).ToList();
            switch (candidates.Count)
            {
                case 0: return null;
                case 1: return candidates[0];
                case 2:
                    if (forceDirection == Direction.Forward) return candidates[1];
                    if (forceDirection == Direction.Backward) return candidates[0];
                    return handler.IsPreferredOver(document, candidates[0], candidates[1]) ?? false ? candidates[0] : candidates[1];
                default: throw new InvalidOperationException("Expected no more than 2 scope candidates.");
            }
        }

        private static IReadOnlyList<Target> ScopeRange(TextDocument document, bool isReversed, Scope first, Scope second)
        {
            var targets1 = first.GetTargets(isReversed);
            var targets2 = second.GetTargets(isReversed);
            if (targets1.Count != 1 || targets2.Count != 1) throw new InvalidOperationException("Scope range targets must be single-target.");
            var (start, end) = targets2[0].ContentRange.Start >= targets1[0].ContentRange.Start
                ? (targets1[0], targets2[0]) : (targets2[0], targets1[0]);
            return new[] { Ranges.Continuous(document, isReversed, start, end, true, true) };
        }

        private static IReadOnlyList<Target> Every(TextDocument document, Target target, ScopeHandler handler, bool multipleTargets)
        {
            List<Scope>? scopes = null;
            if (target.HasExplicitRange)
            {
                scopes = Overlapping(document, handler, target.ContentRange);
                if (scopes.Count == 1 && ScopeHandler.Contains(scopes[0].Domain, target.ContentRange)
                    && !target.HasExplicitScopeType && !multipleTargets)
                    scopes = null;
            }
            if (scopes == null)
            {
                var iteration = handler.CreateIterationHandler();
                var iterationTargets = ContainingScopeTarget(document, target, iteration, 0)
                    ?? throw NoContainingScope("iteration scope for " + handler.ScopeType);
                scopes = iterationTargets.SelectMany(iterationTarget => Overlapping(document, handler, iterationTarget.ContentRange)).ToList();
            }
            if (scopes.Count == 0) throw NoContainingScope(handler.ScopeType);
            return scopes.SelectMany(scope => scope.GetTargets(target.IsReversed)).ToList();
        }

        private static List<Scope> Overlapping(TextDocument document, ScopeHandler handler, Range range) =>
            handler.GenerateScopes(document, range.Start, Direction.Forward, new ScopeRequirements
            {
                DistalPosition = range.End,
                SkipAncestorScopes = true,
                AllowAdjacentScopes = handler.IncludeAdjacentInEvery
            }).ToList();

        private static void AssertIndices(string scopeType, int count, int startIndex, int endIndex)
        {
            foreach (var index in new[] { startIndex, endIndex })
            {
                if (index < 0 || index >= count)
                    throw new CursorlessCommandException("OutOfRangeError", $"Scope '{scopeType}' #{index + 1} is out of range");
            }
        }

        internal static CursorlessCommandException NoContainingScope(string scopeType) =>
            new CursorlessCommandException("NoContainingScopeError", $"Couldn't find containing {scopeType}.");

        private static string? Text(JToken? token) => token?.Type == JTokenType.String ? (string?)token : null;
    }

    internal static class Ranges
    {
        /// <summary>The target from <paramref name="anchor"/> to <paramref name="active"/> (targetsToContinuousTarget).</summary>
        public static Target FromAnchorToActive(TextDocument document, Target anchor, Target active, bool excludeAnchor, bool excludeActive)
        {
            var isReversed = anchor.ContentRange.Start > active.ContentRange.Start
                || (anchor.ContentRange.Start.Equals(active.ContentRange.Start) && anchor.ContentRange.End > active.ContentRange.End);
            return isReversed
                ? Continuous(document, true, active, anchor, !excludeActive, !excludeAnchor)
                : Continuous(document, false, anchor, active, !excludeAnchor, !excludeActive);
        }

        /// <summary>createContinuousRangeTarget: the start and end targets must already be in document order.</summary>
        public static Target Continuous(TextDocument document, bool isReversed, Target start, Target end, bool includeStart, bool includeEnd)
        {
            if (includeStart && includeEnd && start.Kind == end.Kind)
            {
                var rich = start.CreateRichRange(document, end, isReversed);
                if (rich != null) return rich;
            }
            if (start.TextualType == TextualType.Line && end.TextualType == TextualType.Line)
            {
                var lineStart = includeStart ? start.ContentRange.Start : new Position(start.ContentRange.End.Line + 1, 0);
                var lineEnd = includeEnd ? end.ContentRange.End : document.LineRange(end.ContentRange.Start.Line - 1).End;
                return Target.Line(new Range(lineStart, lineEnd), isReversed);
            }
            var range = new Range(includeStart ? start.ContentRange.Start : start.ContentRange.End,
                includeEnd ? end.ContentRange.End : end.ContentRange.Start);
            var textual = includeStart && includeEnd && start.TextualType == TextualType.Token && end.TextualType == TextualType.Token
                ? TextualType.Token : TextualType.Character;
            return Target.Untyped(range, isReversed, hasExplicitRange: true, textual);
        }
    }
}
