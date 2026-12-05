using System;
using System.Linq;
using CursorlessVisualStudio.Core;
using CursorlessVisualStudio.Core.Engine;
using Newtonsoft.Json.Linq;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    public class HtmlScopeTests
    {
        private const string Html = "<main><div class=\"panel\">Hello <strong>world</strong></div></main>";

        [Fact]
        public void BothTags_SelectsOpeningAndClosingTags()
        {
            var result = Run("xmlBothTags", "Hello");
            Assert.Equal(new[] { "<div class=\"panel\">", "</div>" }, result.Selections
                .Select(selection => result.Document.GetText(selection.Range)));
        }

        [Fact]
        public void Element_SelectsTheWholeElement()
        {
            var result = Run("xmlElement", "Hello");
            Assert.Equal("<div class=\"panel\">Hello <strong>world</strong></div>",
                result.Document.GetText(Assert.Single(result.Selections).Range));
        }

        [Fact]
        public void TagScopesHaveIterationCaptures()
        {
            var document = new TextDocument(Html);
            var captures = HtmlLanguageCaptures.Create(Html, document);
            var expected = new[] { "xmlElement", "xmlBothTags", "xmlStartTag", "xmlEndTag" };

            foreach (var scopeType in expected)
            {
                var iteration = Assert.Single(captures.Iterations.Where(item => item.ScopeType == scopeType));
                Assert.Equal("Hello <strong>world</strong>",
                    document.GetText(iteration.Content));
            }
        }

        [Fact]
        public void Interior_SelectsTheElementContents()
        {
            var result = Run("interior", "Hello");
            Assert.Equal("Hello <strong>world</strong>",
                result.Document.GetText(Assert.Single(result.Selections).Range));
        }

        private static CommandResult Run(string scopeType, string cursorText)
        {
            var document = new TextDocument(Html);
            var captures = HtmlLanguageCaptures.Create(Html, document);
            var target = new JObject
            {
                ["type"] = "primitive",
                ["modifiers"] = new JArray(new JObject
                {
                    ["type"] = "containingScope",
                    ["scopeType"] = new JObject { ["type"] = scopeType }
                })
            };
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject { ["name"] = "setSelection", ["target"] = target }
            };
            var cursor = document.PositionAt(Html.IndexOf(cursorText, StringComparison.Ordinal) + 1);
            return CursorlessEngine.Execute(command,
                new EditorState(document, new[] { new Selection(cursor, cursor) }, "html", captures), new NoHats());
        }

        private sealed class NoHats : IHatLookup
        {
            public bool TryGetToken(string hatStyle, string character, out Range token)
            {
                token = default;
                return false;
            }
        }
    }
}