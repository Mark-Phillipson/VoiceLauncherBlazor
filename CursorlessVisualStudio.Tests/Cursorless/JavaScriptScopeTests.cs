using System.Linq;
using CursorlessVisualStudio.Core;
using CursorlessVisualStudio.Core.Engine;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    public class JavaScriptScopeTests
    {
        [Fact]
        public void CapturesStringsAndCommentsWithoutPairingTheirDelimiters()
        {
            const string source = "const text = \"({[]})\"; // } ] )\n/* { [ ( */";
            var captures = Create(source);

            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "string"
                && source.Substring(Offset(source, scope.Content.Start), Length(source, scope.Content)) == "\"({[]})\"");
            Assert.Equal(2, captures.Scopes.Count(scope => scope.ScopeType == "comment"));
            Assert.DoesNotContain(captures.Scopes, scope => scope.ScopeType == "map" || scope.ScopeType == "list");
        }

        [Fact]
        public void CapturesNestedObjectsArraysAndObjectKeys()
        {
            const string source = "const settings = { name: \"demo\", retry: { count: 3 }, values: [1, 2, 3] };";
            var captures = Create(source);

            Assert.True(captures.Scopes.Count(scope => scope.ScopeType == "map") >= 2);
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "list");
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "collectionKey");
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "collectionItem");
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "value");
        }

        [Fact]
        public void CapturesNamedFunctionsArrowFunctionsAndClasses()
        {
            const string source = "function calculate(value) { return value * 2; }\nconst format = item => item.name;\nclass Cart { add(item) { this.item = item; } }";
            var captures = Create(source);

            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "namedFunction");
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "anonymousFunction");
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "class");
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "functionCall");
            Assert.Contains(captures.Iterations, iteration => iteration.ScopeType == "statement");
        }

        [Fact]
        public void CapturesArgumentListsAndTheirInteriors()
        {
            const string source = "const result = buildResult(first, nested(second));";
            var captures = Create(source);

            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "argumentList");
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "argumentOrParameter");
            Assert.Contains(captures.Scopes, scope => scope.ScopeType == "interior");
            Assert.True(captures.Scopes.Count(scope => scope.ScopeType == "functionCall") >= 2);
        }

        private static CodeScopes Create(string source) =>
            JavaScriptLanguageCaptures.Create(source, new TextDocument(source)).CodeScopes!;

        private static int Offset(string source, Position position)
        {
            var lines = source.Split('\n');
            var offset = 0;
            for (var line = 0; line < position.Line; line++) offset += lines[line].Length + 1;
            return offset + position.Character;
        }

        private static int Length(string source, Range range) =>
            Offset(source, range.End) - Offset(source, range.Start);
    }
}
