using System.Linq;
using CursorlessVisualStudio.Core;
using CursorlessVisualStudio.Core.Engine;
using Xunit;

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
        public void Create_CommentsAreTextFragments()
        {
            var document = new TextDocument("<div><!-- <fake> --></div>");
            var captures = HtmlLanguageCaptures.Create(document);

            Assert.Single(captures.TextFragments);
            Assert.Equal("<!-- <fake> -->", document.GetText(captures.TextFragments[0]));
        }
    }
}
