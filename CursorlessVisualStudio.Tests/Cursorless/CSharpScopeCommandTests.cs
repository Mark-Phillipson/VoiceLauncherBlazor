using CursorlessVisualStudio.Core;
using CursorlessVisualStudio.Core.Engine;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    /// <summary>
    /// Whole commands on C# code scopes, as spoken in Visual Studio (CRLF files, cursor targets).
    /// The scopes themselves are checked against upstream's C# scope fixtures.
    /// </summary>
    public class CSharpScopeCommandTests
    {
        private const string Code =
            "class Foo\r\n" +
            "{\r\n" +
            "    int Bar(int aaa, int bbb)\r\n" +
            "    {\r\n" +
            "        var total = aaa + bbb;\r\n" +
            "        return total;\r\n" +
            "    }\r\n" +
            "}\r\n";

        [Fact]
        public void ChuckArg_RemovesTheParameterAndItsSeparator()
        {
            var result = Run("remove", Containing("argumentOrParameter"), At("int bbb"));
            Assert.Contains("int Bar(int aaa)", result.Document.Text);
        }

        [Fact]
        public void ChuckState_RemovesTheStatementLineAndItsCrlf()
        {
            var result = Run("remove", Containing("statement"), At("total = aaa"));
            Assert.Equal(Code.Replace("        var total = aaa + bbb;\r\n", ""), result.Document.Text);
        }

        [Fact]
        public void TakeFunk_SelectsTheWholeMethod()
        {
            var result = Run("setSelection", Containing("namedFunction"), At("return"));
            Assert.Equal("int Bar(int aaa, int bbb)\r\n    {\r\n        var total = aaa + bbb;\r\n        return total;\r\n    }", Selected(result));
        }

        [Fact]
        public void TakeInsideFunk_SelectsTheBodyWithoutItsBraces()
        {
            var target = new JObject { ["type"] = "primitive", ["modifiers"] = new JArray(new JObject { ["type"] = "interiorOnly" }, Modifier("containingScope", "namedFunction")) };
            var result = Run("setSelection", target, At("return"));
            Assert.Equal("var total = aaa + bbb;\r\n        return total;", Selected(result));
        }

        [Fact]
        public void TakeEveryArg_SelectsEachParameter()
        {
            var target = new JObject { ["type"] = "primitive", ["modifiers"] = new JArray(Modifier("everyScope", "argumentOrParameter")) };
            var result = Run("setSelection", target, At("int aaa"));
            Assert.Equal(new[] { "int aaa", "int bbb" }, result.Selections.Select(selection => new TextDocument(Code).GetText(selection.Range)));
        }

        [Fact]
        public void ChangeValue_ClearsTheInitializer()
        {
            var result = Run("clearAndSetSelection", Containing("value"), At("var total"));
            Assert.Contains("var total = ;", result.Document.Text);
        }

        private static JObject Modifier(string type, string scopeType) =>
            new() { ["type"] = type, ["scopeType"] = new JObject { ["type"] = scopeType } };

        private static JObject Containing(string scopeType) =>
            new() { ["type"] = "primitive", ["modifiers"] = new JArray(Modifier("containingScope", scopeType)) };

        private static Position At(string text)
        {
            var document = new TextDocument(Code);
            return document.PositionAt(Code.IndexOf(text, StringComparison.Ordinal) + 1);
        }

        private static CommandResult Run(string action, JObject target, Position cursor)
        {
            var document = new TextDocument(Code);
            var captures = CSharpLanguageCaptures.Create(CSharpSyntaxTree.ParseText(Code), document);
            var command = new JObject { ["version"] = 7, ["action"] = new JObject { ["name"] = action, ["target"] = target } };
            return CursorlessEngine.Execute(command, new EditorState(document, new[] { new Selection(cursor, cursor) }, "csharp", captures), new NoHats());
        }

        private static string Selected(CommandResult result) => result.Document.GetText(Assert.Single(result.Selections).Range);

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
