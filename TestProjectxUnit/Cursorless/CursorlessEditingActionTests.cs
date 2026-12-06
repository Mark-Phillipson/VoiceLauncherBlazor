using System.Collections.Generic;
using CursorlessVisualStudio.Core.Engine;
using Newtonsoft.Json.Linq;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    public class CursorlessEditingActionTests
    {
        [Fact]
        public void Drink_InsertsEditableLineBeforeTheTargetLine()
        {
            var result = Run("editNewLineBefore", "// hello", Span(0, 3, 0, 8));

            Assert.Equal("\n// hello", result.Document.Text);
            Assert.Equal(new Selection(new Position(0, 0), new Position(0, 0)), Assert.Single(result.Selections));
        }

        [Fact]
        public void Pour_InsertsEditableLineAfterTheTargetLine()
        {
            var result = Run("editNewLineAfter", "// hello", Span(0, 3, 0, 8));

            Assert.Equal("// hello\n", result.Document.Text);
            Assert.Equal(new Selection(new Position(1, 0), new Position(1, 0)), Assert.Single(result.Selections));
        }

        [Fact]
        public void Clone_CopiesTheContainingLineAndPlacesCursorAtTheCopy()
        {
            var result = Run("insertCopyAfter", "// hello", Span(0, 3, 0, 8));

            Assert.Equal("// hello\n// hello", result.Document.Text);
            Assert.Equal(new Selection(new Position(1, 0), new Position(1, 0)), Assert.Single(result.Selections));
            Assert.Equal(Span(1, 0, 1, 8), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void Indent_AddsOneIndentationLevelToTheTargetLine()
        {
            var result = Run("indentLine", "    hello", Span(0, 4, 0, 9));

            Assert.Equal("        hello", result.Document.Text);
        }

        [Fact]
        public void Dedent_RemovesOneIndentationLevelFromTheTargetLine()
        {
            var result = Run("outdentLine", "        hello", Span(0, 8, 0, 13));

            Assert.Equal("    hello", result.Document.Text);
        }

        [Fact]
        public void Indent_MultipleLineTarget_IndentsEachLineOnlyOnce()
        {
            var text = "one\ntwo\nthree";
            var result = Run("indentLine", text, Span(0, 0, 2, 5));

            Assert.Equal("    one\n    two\n    three", result.Document.Text);
        }

        [Fact]
        public void Wrap_AddsBothDelimitersWithoutMovingTheEditorSelection()
        {
            var originalSelection = new Selection(new Position(0, 0), new Position(0, 0));
            var result = Run("wrapWithPairedDelimiter", "// hello", Span(0, 3, 0, 8),
                originalSelection, left: "(", right: ")");

            Assert.Equal("// (hello)", result.Document.Text);
            Assert.Equal(originalSelection, Assert.Single(result.Selections));
            Assert.Equal(Span(0, 3, 0, 10), Assert.Single(result.ThatTargets!).ContentRange);
        }

        private static CommandResult Run(string action, string text, Range hat, Selection? selection = null,
            string? left = null, string? right = null)
        {
            var descriptor = new JObject
            {
                ["name"] = action,
                ["target"] = new JObject
                {
                    ["type"] = "primitive",
                    ["mark"] = new JObject
                    {
                        ["type"] = "decoratedSymbol",
                        ["symbolColor"] = "default",
                        ["character"] = "h"
                    }
                }
            };
            if (left != null) descriptor["left"] = left;
            if (right != null) descriptor["right"] = right;

            var command = new JObject { ["version"] = 7, ["action"] = descriptor };
            var state = new EditorState(new TextDocument(text),
                new[] { selection ?? new Selection(new Position(0, 0), new Position(0, 0)) });
            return CursorlessEngine.Execute(command, state, new Hats { ["default.h"] = hat });
        }

        private static Range Span(int startLine, int startCharacter, int endLine, int endCharacter) =>
            new(new Position(startLine, startCharacter), new Position(endLine, endCharacter));

        private sealed class Hats : Dictionary<string, Range>, IHatLookup
        {
            public bool TryGetToken(string hatStyle, string character, out Range token) =>
                TryGetValue(hatStyle + "." + character, out token);
        }
    }
}
