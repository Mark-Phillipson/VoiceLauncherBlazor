using System.Linq;
using CursorlessVisualStudio.Core;
using CursorlessVisualStudio.Core.Engine;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    public class HtmlLanguageCapturesTests
    {
        [Fact]
        public void Create_CapturesNestedElementsAndBothTags()
        {
            var document = new TextDocument("<main><h1>Hello</h1></main>");
            var captures = HtmlLanguageCaptures.Create(document).CodeScopes!;

            var elements = captures.Scopes.Where(scope => scope.ScopeType == "xmlElement")
                .Select(scope => document.GetText(scope.Content)).ToArray();
            Assert.Equal(2, elements.Length);
            Assert.Contains("<main><h1>Hello</h1></main>", elements);
            Assert.Contains("<h1>Hello</h1>", elements);

            var tags = captures.Scopes.Where(scope => scope.ScopeType == "xmlTags")
                .Select(scope => document.GetText(scope.Content)).ToArray();
            Assert.Equal(new[] { "<h1>", "</h1>", "<main>", "</main>" }, tags);
        }

        [Fact]
        public void TakeElement_UsesTheInnermostContainingHtmlElement()
        {
            var document = new TextDocument("<main><h1>Hello</h1></main>");
            var captures = HtmlLanguageCaptures.Create(document);
            var cursor = document.PositionAt(document.Text.IndexOf("Hello"));
            var target = new Newtonsoft.Json.Linq.JObject
            {
                ["type"] = "primitive",
                ["modifiers"] = new Newtonsoft.Json.Linq.JArray(
                    new Newtonsoft.Json.Linq.JObject
                    {
                        ["type"] = "containingScope",
                        ["scopeType"] = new Newtonsoft.Json.Linq.JObject { ["type"] = "xmlElement" }
                    })
            };
            var command = new Newtonsoft.Json.Linq.JObject
            {
                ["version"] = 7,
                ["action"] = new Newtonsoft.Json.Linq.JObject { ["name"] = "setSelection", ["target"] = target }
            };

            var result = CursorlessEngine.Execute(command,
                new EditorState(document, new[] { new Selection(cursor, cursor) }, "html", captures),
                new NoHats());

            Assert.Equal("<h1>Hello</h1>", document.GetText(Assert.Single(result.Selections).Range));
        }

        [Fact]
        public void Create_CapturesAttributeKeyAndValueWithoutQuotes()
        {
            var document = new TextDocument("<input aria-label='Search box' disabled>");
            var captures = HtmlLanguageCaptures.Create(document).CodeScopes!;

            Assert.Equal(new[] { "aria-label", "disabled" }, captures.Scopes
                .Where(scope => scope.ScopeType == "xmlAttributeKey")
                .Select(scope => document.GetText(scope.Content)));
            Assert.Equal("Search box", document.GetText(Assert.Single(captures.Scopes.Where(scope => scope.ScopeType == "xmlAttributeValue")).Content));
        }

        [Fact]
        public void Create_CapturesSelfClosingAndVoidElements()
        {
            var document = new TextDocument("<img src='photo.png'><br />");
            var captures = HtmlLanguageCaptures.Create(document).CodeScopes!;

            Assert.Equal(2, captures.Scopes.Count(scope => scope.ScopeType == "xmlElement"));
        }

        [Fact]
        [Fact]
        public void Create_CapturesBothOpeningAndClosingTags()
        {
            var document = new TextDocument("<section><p>Text</p></section>");
            var captures = HtmlLanguageCaptures.Create(document).CodeScopes!;

            var tags = captures.Scopes.Where(scope => scope.ScopeType == "xmlBothTags")
                .Select(scope => document.GetText(scope.Content)).ToArray();

            Assert.Equal(new[] { "<section>", "<p>", "</p>", "</section>" }, tags);
        }

        [Fact]
        public void Create_CapturesMarkupInsideRazorExpressions()
        {
            var document = new TextDocument(@"<h1>@Model.Title</h1><div class=""@Model.CssClass"">@if (Model.Show) { <span>Visible</span> }</div>");
            var captures = HtmlLanguageCaptures.Create(document).CodeScopes!;

            var elements = captures.Scopes.Where(scope => scope.ScopeType == "xmlElement")
                .Select(scope => document.GetText(scope.Content)).ToArray();
            Assert.Contains("<h1>@Model.Title</h1>", elements);
            Assert.Contains("<span>Visible</span>", elements);
            Assert.Contains(@"<div class=""@Model.CssClass"">@if (Model.Show) { <span>Visible</span> }</div>", elements);
        }

        public void Create_CommentsAreTextFragments()
        {
            var document = new TextDocument("<div><!-- <fake> --></div>");
            var captures = HtmlLanguageCaptures.Create(document);

            Assert.Single(captures.TextFragments);
            Assert.Equal("<!-- <fake> -->", document.GetText(captures.TextFragments[0]));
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
