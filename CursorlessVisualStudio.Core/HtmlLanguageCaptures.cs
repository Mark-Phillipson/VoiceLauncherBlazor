using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CursorlessVisualStudio.Core.Engine;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace CursorlessVisualStudio.Core
{
    /// <summary>
    /// HTML syntax captures used by the Cursorless scope engine. Visual Studio's HTML editor does
    /// not expose a Roslyn syntax tree, so this builds the small set of structural captures needed
    /// for HTML element/tag scopes directly from the editor snapshot.
    /// </summary>
    public static class HtmlLanguageCaptures
    {
        private static readonly Regex Markup = new Regex(
            @"<!--[\\s\\S]*?-->|<![^>]*>|<\\?[\\s\\S]*?\\?>|</?[A-Za-z][A-Za-z0-9:_-]*(?:\\s+(?:""[^""]*""|'[^']*'|[^'"">])*)?\\s*/?>",
            RegexOptions.CultureInvariant);
        private static readonly Regex TagName = new Regex(@"^</?([A-Za-z][A-Za-z0-9:_-]*)", RegexOptions.CultureInvariant);
        private static readonly Regex Attribute = new Regex(
            @"([^\\s=/>]+)(?:\\s*=\\s*(?:""([^""]*)""|'([^']*)'|([^\\s>]+)))?",
            RegexOptions.CultureInvariant);
        private static readonly HashSet<string> VoidElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta",
            "param", "source", "track", "wbr"
        };

        private sealed class OpenElement
        {
            public string Name = "";
            public int Start;
            public int StartTagEnd;
            public int NameStart;
            public int NameLength;
        }

        public static LanguageCaptures Create(string text, TextDocument document)
        {
            var scopes = new List<ScopeCapture>();
            var iterations = new List<IterationCapture>();
            var stack = new List<OpenElement>();
            var fragments = new List<Range>();
            var comments = new List<Range>();
            var markupRanges = new List<(int Start, int End)>();
            var elements = new List<(int Start, int End)>();

            Range R(int start, int end) => new Range(document.PositionAt(start), document.PositionAt(end));
            void Add(string type, int start, int end, Range? domain = null) =>
                scopes.Add(new ScopeCapture(type, R(start, end), domain));

            var cursor = 0;
            foreach (Match match in Markup.Matches(text))
            {
                if (match.Index > cursor)
                    fragments.Add(R(cursor, match.Index));
                markupRanges.Add((match.Index, match.Index + match.Length));

                if (match.Value.StartsWith("<!--", StringComparison.Ordinal))
                {
                    var comment = R(match.Index, match.Index + match.Length);
                    comments.Add(comment);
                    Add("comment", match.Index, match.Index + match.Length);
                    fragments.Add(comment);
                    cursor = match.Index + match.Length;
                    continue;
                }

                var nameMatch = TagName.Match(match.Value);
                if (!nameMatch.Success)
                {
                    cursor = match.Index + match.Length;
                    continue;
                }

                var name = nameMatch.Groups[1].Value;
                var nameStart = match.Index + nameMatch.Groups[1].Index;
                var isClosing = match.Value.StartsWith("</", StringComparison.Ordinal);
                var isSelfClosing = match.Value.TrimEnd().EndsWith("/>", StringComparison.Ordinal);
                if (!isClosing)
                {
                    var tagRange = R(match.Index, match.Index + match.Length);
                    var domain = tagRange;
                    Add("xmlStartTag", match.Index, match.Index + match.Length, domain);
                    Add("name", nameStart, nameStart + name.Length, domain);
                    Add("attribute", nameStart + name.Length, match.Index + match.Length - (isSelfClosing ? 2 : 1), domain);

                    var attributeStart = nameStart + name.Length;
                    var attributeText = text.Substring(attributeStart, match.Index + match.Length - attributeStart - (isSelfClosing ? 2 : 1));
                    foreach (Match attributeMatch in Attribute.Matches(attributeText))
                    {
                        if (string.IsNullOrWhiteSpace(attributeMatch.Groups[1].Value)) continue;
                        var attrNameStart = attributeStart + attributeMatch.Groups[1].Index;
                        var attrNameEnd = attrNameStart + attributeMatch.Groups[1].Length;
                        var attrDomain = R(attrNameStart, attributeStart + attributeMatch.Index + attributeMatch.Length);
                        Add("collectionKey", attrNameStart, attrNameEnd, attrDomain);
                        var valueGroup = attributeMatch.Groups[2].Success ? attributeMatch.Groups[2]
                            : attributeMatch.Groups[3].Success ? attributeMatch.Groups[3]
                            : attributeMatch.Groups[4];
                        if (valueGroup.Success)
                        {
                            var valueStart = attributeStart + valueGroup.Index;
                            var valueEnd = valueStart + valueGroup.Length;
                            Add("value", valueStart, valueEnd, attrDomain);
                            if (attributeMatch.Groups[2].Success || attributeMatch.Groups[3].Success)
                            {
                                Add("string", attributeStart + attributeMatch.Index, attributeStart + attributeMatch.Index + attributeMatch.Length, attrDomain);
                                Add("textFragment", valueStart, valueEnd, attrDomain);
                            }
                        }
                    }

                    if (!isSelfClosing && !VoidElements.Contains(name))
                    {
                        stack.Add(new OpenElement
                        {
                            Name = name,
                            Start = match.Index,
                            StartTagEnd = match.Index + match.Length,
                            NameStart = nameStart,
                            NameLength = name.Length
                        });
                    }
                    else
                    {
                        var element = R(match.Index, match.Index + match.Length);
                        Add("xmlElement", match.Index, match.Index + match.Length, element);
                    }
                }
                else
                {
                    var openIndex = stack.FindLastIndex(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (openIndex >= 0)
                    {
                        var open = stack[openIndex];
                        stack.RemoveRange(openIndex, stack.Count - openIndex);
                        var elementRange = R(open.Start, match.Index + match.Length);
                        var startTagRange = R(open.Start, open.StartTagEnd);
                        var endTagRange = R(match.Index, match.Index + match.Length);
                        Add("xmlElement", open.Start, match.Index + match.Length, elementRange);
                        Add("xmlStartTag", open.Start, open.StartTagEnd, elementRange);
                        Add("xmlEndTag", match.Index, match.Index + match.Length, elementRange);
                        Add("xmlBothTags", open.Start, open.StartTagEnd, elementRange);
                        Add("xmlBothTags", match.Index, match.Index + match.Length, elementRange);
                        Add("interior", open.StartTagEnd, match.Index, elementRange);
                        Add("name", open.NameStart, open.NameStart + open.NameLength, startTagRange);
                        Add("name", nameStart, nameStart + name.Length, endTagRange);
                        iterations.Add(new IterationCapture("xmlElement", R(open.StartTagEnd, match.Index), elementRange));
                        elements.Add((open.Start, match.Index + match.Length));
                    }
                }

                cursor = match.Index + match.Length;
            }

            if (cursor < text.Length) fragments.Add(R(cursor, text.Length));
            var supported = new[]
            {
                "xmlElement", "xmlStartTag", "xmlEndTag", "xmlBothTags", "interior",
                "name", "attribute", "collectionKey", "value", "string", "comment", "textFragment"
            };
            return new LanguageCaptures(fragments, Array.Empty<Range>(),
                codeScopes: new CodeScopes(supported, scopes, iterations));
        }
    }
}