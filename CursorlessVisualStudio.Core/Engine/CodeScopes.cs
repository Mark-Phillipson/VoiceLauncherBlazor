using System;
using System.Collections.Generic;
using System.Linq;

namespace CursorlessVisualStudio.Core.Engine
{
    // Ported from the Cursorless engine (MIT licence, Copyright (c) 2021 Brandon Virgil Rule):
    // packages/lib-engine/src/processTargets/modifiers/scopeHandlers/TreeSitterScopeHandler,
    // processTargets/targets/ScopeTypeTarget.ts, and lib-common's scopeReferences.ts.

    /// <summary>
    /// One occurrence of a code scope, as a language's tree-sitter query would capture it: the
    /// content plus the optional related ranges (@scope.domain, .removal, .leading, ...).
    /// </summary>
    public sealed class ScopeCapture
    {
        public ScopeCapture(string scopeType, Range content, Range? domain = null, Range? removal = null,
            Range? leading = null, Range? trailing = null, Range? prefix = null, string? insertionDelimiter = null)
        {
            ScopeType = scopeType ?? throw new ArgumentNullException(nameof(scopeType));
            Content = content;
            Domain = domain;
            Removal = removal;
            Leading = leading;
            Trailing = trailing;
            Prefix = prefix;
            InsertionDelimiter = insertionDelimiter;
        }

        public string ScopeType { get; }
        public Range Content { get; }
        public Range? Domain { get; }
        public Range? Removal { get; }
        public Range? Leading { get; }
        public Range? Trailing { get; }
        public Range? Prefix { get; }
        public string? InsertionDelimiter { get; }
    }

    /// <summary>Where "every" of a code scope iterates, such as a block body for "every state".</summary>
    public sealed class IterationCapture
    {
        public IterationCapture(string scopeType, Range content, Range? domain = null)
        {
            ScopeType = scopeType ?? throw new ArgumentNullException(nameof(scopeType));
            Content = content;
            Domain = domain;
        }

        public string ScopeType { get; }
        public Range Content { get; }
        public Range? Domain { get; }
    }

    /// <summary>All code scopes of one document, from a language's syntax tree.</summary>
    public sealed class CodeScopes
    {
        public CodeScopes(IEnumerable<string> supportedScopeTypes, IReadOnlyList<ScopeCapture> scopes, IReadOnlyList<IterationCapture> iterations)
        {
            SupportedScopeTypes = new HashSet<string>(supportedScopeTypes);
            Scopes = scopes;
            Iterations = iterations;
        }

        public ISet<string> SupportedScopeTypes { get; }
        public IReadOnlyList<ScopeCapture> Scopes { get; }
        public IReadOnlyList<IterationCapture> Iterations { get; }
    }

    internal static class ScopeTypes
    {
        /// <summary>getDefaultInsertionDelimiter: what goes between two inserted copies of a scope.</summary>
        public static string DefaultInsertionDelimiter(string scopeType)
        {
            switch (scopeType)
            {
                case "namedFunction":
                case "class":
                    return "\n\n";
                case "collectionItem":
                case "anonymousFunction":
                case "statement":
                case "branch":
                case "ifStatement":
                case "comment":
                case "xmlElement":
                case "environment":
                    return "\n";
                default:
                    return " ";
            }
        }
    }

    /// <summary>A code scope from the syntax tree, such as "funk" or "arg" (TreeSitterScopeHandler).</summary>
    internal sealed class CodeScopeHandler : ScopeHandler
    {
        private readonly string scopeType;
        private readonly CodeScopes scopes;

        public CodeScopeHandler(string scopeType, CodeScopes scopes)
        {
            this.scopeType = scopeType;
            this.scopes = scopes;
        }

        public override string ScopeType => scopeType;
        public override string IterationScopeType => CodeIterationScopeHandler.Prefix + scopeType;
        protected override bool IsHierarchical => true;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            var isEvery = hints.Containment == null && hints.SkipAncestorScopes;
            var candidates = scopes.Scopes.Where(capture => capture.ScopeType == scopeType)
                .Select(capture => ToScope(document, capture, isEvery)).ToList();
            return Merge(candidates, direction, position);
        }

        private Scope ToScope(TextDocument document, ScopeCapture capture, bool isEvery)
        {
            var content = capture.Content;
            var prefix = capture.Prefix == null ? (Range?)null : new Range(capture.Prefix.Value.Start, content.Start);
            var leading = capture.Leading == null ? (Range?)null : new Range(capture.Leading.Value.Start, prefix?.Start ?? content.Start);
            var trailing = capture.Trailing == null ? (Range?)null : new Range(content.End, capture.Trailing.Value.End);
            var removal = capture.Removal;
            if (removal == null && (scopeType == "collectionItem" || scopeType == "argumentOrParameter") && !isEvery
                && leading != null && trailing != null && Length(document, leading.Value) > Length(document, trailing.Value))
                // A longer leading delimiter ("aaa,\n    bbb") is the better one to remove.
                removal = content.Union(leading.Value);
            var insertion = capture.InsertionDelimiter ?? ScopeTypes.DefaultInsertionDelimiter(scopeType);
            return new Scope(capture.Domain ?? content, reversed => new[]
            {
                Target.ScopeType(scopeType, content, reversed, prefix, removal, leading, trailing, insertion)
            });
        }

        internal static int Length(TextDocument document, Range range) => document.OffsetAt(range.End) - document.OffsetAt(range.Start);

        /// <summary>Sorts scopes for iteration and combines those with the same domain into one scope.</summary>
        internal static IEnumerable<Scope> Merge(List<Scope> candidates, Direction direction, Position position)
        {
            candidates.Sort((a, b) => CompareScopes(direction, position, a.Domain, b.Domain));
            var group = new List<Scope>();
            foreach (var scope in candidates)
            {
                if (group.Count > 0 && !group[group.Count - 1].Domain.Equals(scope.Domain))
                {
                    yield return Combine(group);
                    group = new List<Scope>();
                }
                group.Add(scope);
            }
            if (group.Count > 0) yield return Combine(group);
        }

        private static Scope Combine(List<Scope> group)
        {
            if (group.Count == 1) return group[0];
            var members = group.ToList();
            return new Scope(members[0].Domain, reversed => members.SelectMany(scope => scope.GetTargets(reversed))
                .GroupBy(target => target.EqualityKey).Select(targets => targets.First()).ToList());
        }
    }

    /// <summary>The ranges "every" iterates over for a code scope (TreeSitterIterationScopeHandler).</summary>
    internal sealed class CodeIterationScopeHandler : ScopeHandler
    {
        public const string Prefix = "iteration:";
        private readonly string scopeType;
        private readonly CodeScopes scopes;

        public CodeIterationScopeHandler(string scopeType, CodeScopes scopes)
        {
            this.scopeType = scopeType;
            this.scopes = scopes;
        }

        public override string ScopeType => Prefix + scopeType;
        public override string IterationScopeType => throw new InvalidOperationException("Iteration scopes have no iteration scope.");
        protected override bool IsHierarchical => true;

        protected override IEnumerable<Scope> GenerateCandidates(TextDocument document, Position position, Direction direction, ScopeRequirements hints)
        {
            var candidates = scopes.Iterations.Where(capture => capture.ScopeType == scopeType && !capture.Content.IsEmpty)
                .Select(capture => new Scope(capture.Domain ?? capture.Content, reversed => new[] { Target.Plain(capture.Content, reversed) }))
                .ToList();
            return CodeScopeHandler.Merge(candidates, direction, position);
        }
    }
}
