using CursorlessVisualStudio.Core;
using CursorlessVisualStudio.Core.Engine;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    /// <summary>
    /// Surrounding pairs in C#, using Roslyn in place of Cursorless's tree-sitter captures. Upstream
    /// has no C# pair fixtures, so these cover the cases the C# query file exists for.
    /// </summary>
    public class CSharpPairTests
    {
        [Fact]
        public void ComparisonOperators_AreNotAngleBrackets()
        {
            const string text = "if (a < b && c > d) { }";
            var result = Take(text, "any", text.IndexOf('a'));
            Assert.Equal("(a < b && c > d)", Selected(text, result));
        }

        [Fact]
        public void GenericTypeArguments_AreAngleBrackets()
        {
            const string text = "var list = new List<int>();";
            var result = Take(text, "angleBrackets", text.IndexOf("int", StringComparison.Ordinal));
            Assert.Equal("<int>", Selected(text, result));
        }

        [Fact]
        public void LambdaArrow_DoesNotCloseAnAngleBracket()
        {
            const string text = "Func<int, int> f = x => (x < 1 ? 0 : x);";
            var result = Take(text, "any", text.IndexOf("? 0", StringComparison.Ordinal));
            Assert.Equal("(x < 1 ? 0 : x)", Selected(text, result));
        }

        [Fact]
        public void BracketInsideAString_DoesNotPairWithOneOutside()
        {
            const string text = "Call(\")\", x);";
            var result = Take(text, "parentheses", text.IndexOf('x'));
            Assert.Equal("(\")\", x)", Selected(text, result));
        }

        [Fact]
        public void VerbatimString_IsADoubleQuotePairAcrossLines()
        {
            const string text = "var s = @\"first\nsecond\";";
            var result = Take(text, "doubleQuotes", text.IndexOf("second", StringComparison.Ordinal));
            Assert.Equal("@\"first\nsecond\"", Selected(text, result));
        }

        [Fact]
        public void BracketsInADocumentationComment_PairWithinTheComment()
        {
            const string text = "/// <see cref=\"A\"/> (note\n/// more)\nvoid M() { }";
            var result = Take(text, "angleBrackets", text.IndexOf("see", StringComparison.Ordinal));
            Assert.Equal("<see cref=\"A\"/>", Selected(text, result));
        }

        private static CommandResult Take(string text, string delimiter, int cursor)
        {
            var document = new TextDocument(text);
            var captures = CSharpLanguageCaptures.Create(CSharpSyntaxTree.ParseText(text), document);
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject
                {
                    ["name"] = "setSelection",
                    ["target"] = new JObject
                    {
                        ["type"] = "primitive",
                        ["modifiers"] = new JArray(new JObject
                        {
                            ["type"] = "containingScope",
                            ["scopeType"] = new JObject { ["type"] = "surroundingPair", ["delimiter"] = delimiter },
                        }),
                    },
                },
            };
            var position = document.PositionAt(cursor);
            return CursorlessEngine.Execute(command, new EditorState(document, new[] { new Selection(position, position) }, "csharp", captures), new NoHats());
        }

        private static string Selected(string text, CommandResult result)
        {
            var document = new TextDocument(text);
            var range = Assert.Single(result.Selections).Range;
            return document.GetText(range);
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
