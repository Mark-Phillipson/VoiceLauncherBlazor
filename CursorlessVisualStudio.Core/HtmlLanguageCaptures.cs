using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CursorlessVisualStudio.Core.Engine;

namespace CursorlessVisualStudio.Core
{
    /// <summary>
    /// Syntax-aware HTML/XML scopes. This first pass deliberately preserves source ranges and
    /// tolerates incomplete editor buffers; it does not attempt browser DOM error recovery.
    /// </summary>
    public static class HtmlLanguageCaptures
    {
        private static readonly Regex Tags = new Regex(
            @"<(?<closing>/)?(?<name>[A-Za-z][A-Za-z0-9:_-]*)(?<tail>(?:[^""'>]|""[^""]*""|'[^']*')*)>",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex Attributes = new Regex(
            @"(?<name>[^\s=/>]+)(?:\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)'|(?<bare>[^\s>]+)))?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex Comments = new Regex(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly HashSet<string> VoidElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"
        };

        public static LanguageCaptures Create(TextDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            var scopes = new List<ScopeCapture>();
            var commentMatches = Comments.Matches(document.Text).Cast<Match>().ToList();
            var fragments = commentMatches.Select(match => Span(document, match.Index, match.Index + match.Length)).ToList();
            foreach (var comment in commentMatches)
            {
                var commentRange = Span(document, comment.Index, comment.Index + comment.Length);
                Add(scopes, "comment", commentRange, commentRange);
            }
            var openElements = new List<OpenElement>();

            foreach (Match tag in Tags.Matches(document.Text))
            {
                if (commentMatches.Any(comment => comment.Index <= tag.Index && comment.Index + comment.Length >= tag.Index + tag.Length))
                    continue;
                var name = tag.Groups["name"];
                var tagRange = Span(document, tag.Index, tag.Index + tag.Length);
                var nameRange = Span(document, name.Index, name.Index + name.Length);
                var closing = tag.Groups["closing"].Success;
                var elementName = name.Value;

                if (closing)
                {
                    Add(scopes, "xmlEndTag", tagRange, tagRange);
                    Add(scopes, "xmlBothTags", tagRange, tagRange);
                    Add(scopes, "name", nameRange, tagRange);
                    var openIndex = openElements.FindLastIndex(item => string.Equals(item.Name, elementName, StringComparison.OrdinalIgnoreCase));
                    if (openIndex >= 0)
                    {
                        var open = openElements[openIndex];
                        openElements.RemoveRange(openIndex, openElements.Count - openIndex);
                        var elementRange = Span(document, open.Start, tag.Index + tag.Length);
                        var interior = Span(document, open.End, tag.Index);
                        Add(scopes, "xmlElement", elementRange, elementRange);
                        Add(scopes, "xmlTags", Span(document, open.Start, open.End), elementRange);
                        Add(scopes, "xmlTags", tagRange, elementRange);
                        Add(scopes, "xmlElementInterior", interior, elementRange);
                    }
                    continue;
                }

                Add(scopes, "xmlStartTag", tagRange, tagRange);
                Add(scopes, "xmlBothTags", tagRange, tagRange);
                Add(scopes, "name", nameRange, tagRange);
                ReadAttributes(document, tag, scopes);

                var selfClosing = tag.Groups["tail"].Value.TrimEnd().EndsWith("/", StringComparison.Ordinal);
                if (selfClosing || VoidElements.Contains(elementName))
                {
                    Add(scopes, "xmlElement", tagRange, tagRange);
                    Add(scopes, "xmlTags", tagRange, tagRange);
                }
                else
                {
                    openElements.Add(new OpenElement(elementName, tag.Index, tag.Index + tag.Length));
                }
            }

            var codeScopes = new CodeScopes(
                new[] { "xmlElement", "xmlElementInterior", "xmlStartTag", "xmlEndTag", "xmlBothTags", "xmlTags", "xmlAttribute", "xmlAttributeKey", "xmlAttributeValue", "name", "value", "comment" },
                scopes,
                new[]
                {
                    new IterationCapture("xmlElement", Documents.Whole(document)),
                    new IterationCapture("xmlAttribute", Documents.Whole(document)),
                    new IterationCapture("comment", Documents.Whole(document)),
                });
            return new LanguageCaptures(fragments, Array.Empty<Range>(), codeScopes: codeScopes);
        }

        private static void ReadAttributes(TextDocument document, Match tag, List<ScopeCapture> scopes)
        {
            var tail = tag.Groups["tail"];
            foreach (Match attribute in Attributes.Matches(tail.Value))
            {
                var name = attribute.Groups["name"];
                if (name.Length == 0) continue;
                var start = tail.Index + attribute.Index + name.Index;
                var nameRange = Span(document, start, start + name.Length);
                var attributeRange = Span(document, tail.Index + attribute.Index, tail.Index + attribute.Index + attribute.Length);
                Add(scopes, "xmlAttribute", attributeRange, Span(document, tag.Index, tag.Index + tag.Length));
                Add(scopes, "xmlAttributeKey", nameRange, attributeRange);
                Add(scopes, "name", nameRange, attributeRange);

                var value = attribute.Groups["double"].Success ? attribute.Groups["double"]
                    : attribute.Groups["single"].Success ? attribute.Groups["single"]
                    : attribute.Groups["bare"];
                if (value.Success)
                {
                    var valueRange = Span(document, tail.Index + attribute.Index + value.Index, tail.Index + attribute.Index + value.Index + value.Length);
                    Add(scopes, "xmlAttributeValue", valueRange, attributeRange);
                    Add(scopes, "value", valueRange, attributeRange);
                }
            }
        }

        private static void Add(List<ScopeCapture> scopes, string type, Range content, Range domain) =>
            scopes.Add(new ScopeCapture(type, content, domain));

        private static Range Span(TextDocument document, int start, int end) =>
            new Range(document.PositionAt(start), document.PositionAt(end));

        private sealed class OpenElement
        {
            public OpenElement(string name, int start, int end) { Name = name; Start = start; End = end; }
            public string Name { get; }
            public int Start { get; }
            public int End { get; }
        }
    }
}
