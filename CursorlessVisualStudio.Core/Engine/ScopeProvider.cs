using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/scopeProviders.

    /// <summary>The ranges of one target, as the Cursorless scope visualizer and scope tests show them.</summary>
    public sealed class TargetRanges
    {
        internal TargetRanges(TextDocument document, Target target)
        {
            Content = target.ContentRange;
            Removal = target.GetRemovalRange(document);
            Prefix = target.PrefixRange;
            var leading = target.GetLeadingDelimiterTarget(document);
            var trailing = target.GetTrailingDelimiterTarget(document);
            LeadingDelimiter = leading == null ? null : new TargetRanges(document, leading);
            TrailingDelimiter = trailing == null ? null : new TargetRanges(document, trailing);
            var interior = target.GetInterior(document);
            Interior = interior == null ? null : new[] { new TargetRanges(document, interior) };
            Boundary = target.GetBoundary()?.Select(boundary => new TargetRanges(document, boundary)).ToList();
            InsertionDelimiter = target.InsertionDelimiter;
        }

        public Range Content { get; }
        public Range Removal { get; }
        public Range? Prefix { get; }
        public TargetRanges? LeadingDelimiter { get; }
        public TargetRanges? TrailingDelimiter { get; }
        public IReadOnlyList<TargetRanges>? Interior { get; }
        public IReadOnlyList<TargetRanges>? Boundary { get; }
        public string InsertionDelimiter { get; }
    }

    public sealed class ScopeRanges
    {
        internal ScopeRanges(Range domain, IReadOnlyList<TargetRanges> targets)
        {
            Domain = domain;
            Targets = targets;
        }

        public Range Domain { get; }
        public IReadOnlyList<TargetRanges> Targets { get; }
    }

    public sealed class IterationScopeRanges
    {
        internal IterationScopeRanges(Range domain, IReadOnlyList<Range> ranges)
        {
            Domain = domain;
            Ranges = ranges;
        }

        public Range Domain { get; }
        public IReadOnlyList<Range> Ranges { get; }
    }

    /// <summary>Every scope of a type in a document: what "every" and the scope visualizer see.</summary>
    public static class ScopeProvider
    {
        public static IReadOnlyList<ScopeRanges> ProvideScopeRanges(EditorState state, JObject scopeType)
        {
            var handler = ScopeHandlers.Create(scopeType, state.LanguageId, state.Captures);
            return All(state.Document, handler)
                .Select(scope => new ScopeRanges(scope.Domain, scope.GetTargets(false).Select(target => new TargetRanges(state.Document, target)).ToList()))
                .ToList();
        }

        public static IReadOnlyList<IterationScopeRanges> ProvideIterationScopeRanges(EditorState state, JObject scopeType)
        {
            var handler = ScopeHandlers.Create(scopeType, state.LanguageId, state.Captures);
            var iteration = handler.CreateIterationHandler();
            return All(state.Document, iteration)
                .Select(scope => new IterationScopeRanges(scope.Domain, scope.GetTargets(false).Select(target => target.ContentRange).ToList()))
                .ToList();
        }

        private static IEnumerable<Scope> All(TextDocument document, ScopeHandler handler) =>
            handler.GenerateScopes(document, new Position(0, 0), Direction.Forward, new ScopeRequirements
            {
                IncludeDescendantScopes = true,
                DistalPosition = Documents.End(document),
            });
    }
}
