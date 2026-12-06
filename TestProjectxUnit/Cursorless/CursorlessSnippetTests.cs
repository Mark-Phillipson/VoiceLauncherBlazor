using System;
using System.Collections.Generic;
using CursorlessVisualStudio.Core.Engine;
using Newtonsoft.Json.Linq;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    public class CursorlessSnippetTests
    {
        [Fact]
        public void Snip_SelectsTheMostSpecificSnippetForTheActiveLanguage()
        {
            var result = Run(
                """{"name":"insertSnippet","snippetDescription":{"type":"list","snippets":[{"type":"custom","body":"global $0"},{"type":"custom","body":"csharp $1","languages":["csharp","javascript"]},{"type":"custom","body":"specific $1","languages":["csharp"]}]},"destination":{"type":"implicit"}}""",
                "csharp");

            Assert.Equal("specific $1", result.SnippetInsertion!.Body);
        }

        [Fact]
        public void Snip_UsesFallbackLanguageWhenNoExactLanguageExists()
        {
            var result = Run(
                """{"name":"insertSnippet","snippetDescription":{"type":"list","fallbackLanguage":"javascript","snippets":[{"type":"custom","body":"js $1","languages":["javascript"]},{"type":"custom","body":"python $1","languages":["python"]}]},"destination":{"type":"implicit"}}""",
                "typescript");

            Assert.Equal("js $1", result.SnippetInsertion!.Body);
        }

        [Fact]
        public void Snip_UsesGlobalSnippetWhenNoLanguageMatchOrFallbackExists()
        {
            var result = Run(
                """{"name":"insertSnippet","snippetDescription":{"type":"list","snippets":[{"type":"custom","body":"global $0"},{"type":"custom","body":"python $1","languages":["python"]}]},"destination":{"type":"implicit"}}""",
                "csharp");

            Assert.Equal("global $0", result.SnippetInsertion!.Body);
        }

        [Fact]
        public void Snip_PreservesSubstitutionsAndUsesCurrentCaretAsInsertionPoint()
        {
            var result = Run(
                """{"name":"insertSnippet","snippetDescription":{"type":"custom","body":"class $1 { $0 }","substitutions":{"1":"Widget"}},"destination":{"type":"implicit"}}""",
                "csharp",
                new Selection(new Position(0, 3), new Position(0, 3)));

            var insertion = result.SnippetInsertion!;
            Assert.Equal("class $1 { $0 }", insertion.Body);
            Assert.Equal("Widget", insertion.Substitutions["1"]);
            Assert.Equal(new Position(0, 3), insertion.Position);
            Assert.Equal("csharp", insertion.LanguageId);
        }

        [Fact]
        public void Snip_UsesTargetStartForBeforeDestination()
        {
            var result = Run(
                """{"name":"insertSnippet","snippetDescription":{"type":"custom","body":"$0"},"destination":{"type":"primitive","insertionMode":"before","target":{"type":"primitive","mark":{"type":"decoratedSymbol","symbolColor":"default","character":"a"}}}}""",
                "csharp",
                new Selection(new Position(0, 0), new Position(0, 0)),
                new Hats { ["default.a"] = new Range(new Position(0, 2), new Position(0, 3)) });

            Assert.Equal(new Position(0, 2), result.SnippetInsertion!.Position);
        }

        [Fact]
        public void Snip_RejectsWhenNoSnippetSupportsTheActiveLanguage()
        {
            var action = JObject.Parse(
                """{"name":"insertSnippet","snippetDescription":{"type":"list","snippets":[{"type":"custom","body":"$0","languages":["python"]}]},"destination":{"type":"implicit"}}""");
            var command = new JObject { ["version"] = 7, ["action"] = action };
            var state = new EditorState(new TextDocument("text"), new[] { new Selection(new Position(0, 0), new Position(0, 0)) }, "csharp");

            var exception = Assert.Throws<NotSupportedException>(() =>
                CursorlessEngine.Execute(command, state, new Hats()));

            Assert.Contains("csharp", exception.Message);
            Assert.Contains("python", exception.Message);
        }

        private static CommandResult Run(string action, string languageId, Selection? selection = null, Hats? hats = null)
        {
            var command = new JObject { ["version"] = 7, ["action"] = JObject.Parse(action) };
            var state = new EditorState(new TextDocument("zero one two"), new[] { selection ?? new Selection(new Position(0, 5), new Position(0, 5)) }, languageId);
            return CursorlessEngine.Execute(command, state, hats ?? new Hats());
        }

        private sealed class Hats : Dictionary<string, Range>, IHatLookup
        {
            public bool TryGetToken(string hatStyle, string character, out Range token) =>
                TryGetValue(hatStyle + "." + character, out token);
        }
    }
}
