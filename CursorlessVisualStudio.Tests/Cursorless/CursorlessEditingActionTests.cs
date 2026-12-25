using System.Collections.Generic;
using System.Linq;
using CursorlessVisualStudio.Core.Engine;
using Newtonsoft.Json.Linq;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    public class CursorlessEditingActionTests
    {
        [Fact]
        public void Join_JoinsTheTargetLineToTheFollowingLineWithASpace()
        {
            var result = Run("joinLines", "one\ntwo", Span(0, 1, 0, 2));
            Assert.Equal("one two", result.Document.Text);
            Assert.Single(result.Edits);
        }

        [Fact]
        public void Join_MultipleLineTargetJoinsEveryLineInTheRange()
        {
            var result = Run("joinLines", "one\ntwo\nthree", Span(0, 0, 2, 5));
            Assert.Equal("one two three", result.Document.Text);
            Assert.Equal(2, result.Edits.Count);
        }

        [Fact]
        public void Join_RemovesBlankFollowingLineWithoutAddingASpace()
        {
            var result = Run("joinLines", "one\n\ntwo", Span(0, 0, 0, 3));
            Assert.Equal("one\ntwo", result.Document.Text);
        }
        [Theory]
        [InlineData("increment", "5", "6")]
        [InlineData("decrement", "5", "4")]
        [InlineData("increment", "0.5", "0.6")]
        [InlineData("decrement", "0.5", "0.4")]
        [InlineData("increment", "-0.5", "-0.4")]
        [InlineData("decrement", "-0.5", "-0.6")]
        [InlineData("increment", "009", "010")]
        [InlineData("decrement", "009", "008")]
        [InlineData("increment", "1_01_001", "1_01_002")]
        [InlineData("increment", "007.999", "008.999")]
        public void IncrementDecrement_UpdatesNumbersAndPreservesFormatting(string action, string text, string expected)
        {
            var result = Run(action, text, Span(0, 0, 0, text.Length),
                new Selection(new Position(0, 0), new Position(0, 0)));

            Assert.Equal(expected, result.Document.Text);
            Assert.Equal(new Selection(new Position(0, 0), new Position(0, 0)), Assert.Single(result.Selections));
            Assert.Equal(expected.Length, Assert.Single(result.ThatTargets!).ContentRange.End.Character);
        }

        [Fact]
        public void Increment_MultipleNumbersInTarget_UpdatesEveryNumberAndReturnsEachNumberAsThat()
        {
            var text = "version 1.2.3";
            var result = Run("increment", text, Span(0, 0, 0, text.Length));

            Assert.Equal("version 1.3.4", result.Document.Text);
            Assert.Equal(new[] { Span(0, 8, 0, 11), Span(0, 12, 0, 13) },
                result.ThatTargets!.Select(target => target.ContentRange));
        }

        [Fact]
        public void Increment_TargetWithoutNumbers_DoesNotChangeDocumentOrSelection()
        {
            var selection = new Selection(new Position(0, 1), new Position(0, 3));
            var result = Run("increment", "hello", Span(0, 0, 0, 5), selection);

            Assert.Equal("hello", result.Document.Text);
            Assert.Equal(selection, Assert.Single(result.Selections));
            Assert.Empty(result.Edits);
        }

        [Fact]
        public void BlockComment_PassesTheTargetTextRangeToTheHostEditor()
        {
            var result = Run("toggleBlockComment", "first second", Span(0, 6, 0, 12));
            Assert.Equal(Span(0, 6, 0, 12), Assert.Single(result.ToggleBlockCommentRanges!));
            Assert.Empty(result.Edits);
        }

        [Fact]
        public void BlockComment_MergesOverlappingTargetsIntoOneHostCommandRange()
        {
            var first = new TargetRangeFixture(0, 0, 0, 5);
            var second = new TargetRangeFixture(0, 3, 0, 8);
            var result = RunWithTwoHats("toggleBlockComment", "first second", first, second);
            Assert.Equal(Span(0, 0, 0, 8), Assert.Single(result.ToggleBlockCommentRanges!));
        }

        [Fact]
        public void Comment_TogglesTheContainingLineThroughTheHostEditor()
        {
            var result = Run("toggleLineComment", "hello", Span(0, 1, 0, 4));

            Assert.Equal(Span(0, 0, 0, 5), Assert.Single(result.ToggleLineCommentRanges!));
            Assert.Empty(result.Edits);
        }

        [Fact]
        public void Comment_MergesAdjacentTargetLinesIntoOneHostCommandRange()
        {
            var result = Run("toggleLineComment", "one\ntwo\nthree", Span(0, 0, 2, 5));

            Assert.Equal(Span(0, 0, 2, 5), Assert.Single(result.ToggleLineCommentRanges!));
        }

        [Fact]
        public void Comment_KeepsSeparateNonAdjacentLineRunsSeparate()
        {
            var first = new TargetRangeFixture(0, 0, 0, 3);
            var third = new TargetRangeFixture(2, 0, 2, 5);
            var result = RunWithTwoHats("toggleLineComment", "one\ntwo\nthree", first, third);

            Assert.Equal(new[] { Span(0, 0, 0, 3), Span(2, 0, 2, 5) }, result.ToggleLineCommentRanges);
        }

        [Fact]
        public void Drink_InsertsEditableLineBeforeTheTargetLine()
        {
            var result = Run("editNewLineBefore", "// hello", Span(0, 3, 0, 8));
            Assert.Equal("\n// hello", result.Document.Text);
            Assert.Equal(new Selection(new Position(0, 0), new Position(0, 0)), Assert.Single(result.Selections));
            Assert.Equal(Span(1, 3, 1, 8), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void Pour_InsertsEditableLineAfterTheTargetLine()
        {
            var result = Run("editNewLineAfter", "// hello", Span(0, 3, 0, 8));
            Assert.Equal("// hello\n", result.Document.Text);
            Assert.Equal(new Selection(new Position(1, 0), new Position(1, 0)), Assert.Single(result.Selections));
            Assert.Equal(Span(0, 3, 0, 8), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Theory]
        [InlineData("insertEmptyLineBefore", "\n// hello", 1)]
        [InlineData("insertEmptyLineAfter", "// hello\n", 0)]
        public void DropOrFloat_InsertsBlankLineAndKeepsTheSelectionOnTheOriginal(
            string action, string expectedText, int expectedTargetLine)
        {
            var originalSelection = new Selection(new Position(0, 0), new Position(0, 0));
            var result = Run(action, "// hello", Span(0, 3, 0, 8), originalSelection);

            Assert.Equal(expectedText, result.Document.Text);
            var expectedSelection = new Selection(new Position(expectedTargetLine, 0),
                new Position(expectedTargetLine, 0));
            Assert.Equal(expectedSelection, Assert.Single(result.Selections));
            Assert.Equal(Span(expectedTargetLine, 3, expectedTargetLine, 8),
                Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void Clone_CopiesTheContainingLineAndKeepsSelectionOnTheOriginal()
        {
            var result = Run("insertCopyAfter", "// hello", Span(0, 3, 0, 8));
            Assert.Equal("// hello\n// hello", result.Document.Text);
            Assert.Equal(new Selection(new Position(1, 0), new Position(1, 0)), Assert.Single(result.Selections));
            var that = Assert.Single(result.ThatTargets!);
            Assert.Equal(Span(1, 0, 1, 8), that.ContentRange);
            Assert.Equal("UntypedTarget", that.TypeName);
            var source = Assert.Single(result.SourceTargets!);
            Assert.Equal(Span(0, 0, 0, 8), source.ContentRange);
        }

        [Fact]
        public void Indent_AddsOneIndentationLevelToTheTargetLine()
        {
            var result = Run("indentLine", "    hello", Span(0, 4, 0, 9));
            Assert.Equal("        hello", result.Document.Text);
            Assert.Equal(Span(0, 8, 0, 13), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void Dedent_RemovesOneIndentationLevelFromTheTargetLine()
        {
            var result = Run("outdentLine", "        hello", Span(0, 8, 0, 13));
            Assert.Equal("    hello", result.Document.Text);
            Assert.Equal(Span(0, 4, 0, 9), Assert.Single(result.ThatTargets!).ContentRange);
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

        [Fact]
        public void Clear_ReturnsTheClearedRangeAsARawSelectionTarget()
        {
            var result = Run("clearAndSetSelection", "hello world", Span(0, 0, 0, 5));

            Assert.Equal(" world", result.Document.Text);
            var that = Assert.Single(result.ThatTargets!);
            Assert.Equal("RawSelectionTarget", that.TypeName);
            Assert.Equal(Span(0, 0, 0, 0), that.ContentRange);
        }

        [Theory]
        [InlineData("Proper Case", "Proper Case")]
        [InlineData("MOUNTAIN", "MOUNTAIN")]
        [InlineData("valley", "valley")]
        public void Replace_ReplacesTheTargetAndKeepsTheEditorSelection(string replacement, string expected)
        {
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject
                {
                    ["name"] = "replace",
                    ["replaceWith"] = new JArray(replacement),
                    ["destination"] = new JObject
                    {
                        ["type"] = "primitive",
                        ["insertionMode"] = "to",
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
                    }
                }
            };
            var state = new EditorState(new TextDocument("hello world"),
                new[] { new Selection(new Position(0, 0), new Position(0, 0)) });
            var result = CursorlessEngine.Execute(command, state,
                new Hats(new Dictionary<string, Range> { ["default.h"] = Span(0, 0, 0, 5) }));

            Assert.Equal(expected + " world", result.Document.Text);
            Assert.Equal(new Selection(new Position(0, 0), new Position(0, 0)),
                Assert.Single(result.Selections));
            Assert.Equal(Span(0, 0, 0, expected.Length), Assert.Single(result.ThatTargets!).ContentRange);
        }

        private static CommandResult Run(string action, string text, Range hat, Selection? selection = null,
            string? left = null, string? right = null) =>
            RunWithHats(action, text, new Dictionary<string, Range> { ["default.h"] = hat }, selection, left, right);

        private static CommandResult RunWithTwoHats(string action, string text, TargetRangeFixture first, TargetRangeFixture second) =>
            RunWithHats(action, text, new Dictionary<string, Range>
            {
                ["default.h"] = Span(first.StartLine, first.StartCharacter, first.EndLine, first.EndCharacter),
                ["default.b"] = Span(second.StartLine, second.StartCharacter, second.EndLine, second.EndCharacter)
            });

        private static CommandResult RunWithHats(string action, string text, Dictionary<string, Range> hats,
            Selection? selection = null, string? left = null, string? right = null)
        {
            var descriptor = new JObject
            {
                ["name"] = action,
                ["target"] = hats.Count == 1
                    ? new JObject { ["type"] = "primitive", ["mark"] = new JObject { ["type"] = "decoratedSymbol", ["symbolColor"] = "default", ["character"] = "h" } }
                    : new JObject { ["type"] = "list", ["elements"] = new JArray(
                        new JObject { ["type"] = "primitive", ["mark"] = new JObject { ["type"] = "decoratedSymbol", ["symbolColor"] = "default", ["character"] = "h" } },
                        new JObject { ["type"] = "primitive", ["mark"] = new JObject { ["type"] = "decoratedSymbol", ["symbolColor"] = "default", ["character"] = "b" } }) }
            };
            if (left != null) descriptor["left"] = left;
            if (right != null) descriptor["right"] = right;
            var command = new JObject { ["version"] = 7, ["action"] = descriptor };
            var state = new EditorState(new TextDocument(text),
                new[] { selection ?? new Selection(new Position(0, 0), new Position(0, 0)) });
            return CursorlessEngine.Execute(command, state, new Hats(hats));
        }

        private static Range Span(int startLine, int startCharacter, int endLine, int endCharacter) =>
            new(new Position(startLine, startCharacter), new Position(endLine, endCharacter));

        private sealed class TargetRangeFixture
        {
            public TargetRangeFixture(int startLine, int startCharacter, int endLine, int endCharacter)
            { StartLine = startLine; StartCharacter = startCharacter; EndLine = endLine; EndCharacter = endCharacter; }
            public int StartLine { get; }
            public int StartCharacter { get; }
            public int EndLine { get; }
            public int EndCharacter { get; }
        }

        private sealed class Hats : Dictionary<string, Range>, IHatLookup
        {
            public Hats(IDictionary<string, Range> values) : base(values) { }
            public bool TryGetToken(string hatStyle, string character, out Range token) =>
                TryGetValue(hatStyle + "." + character, out token);
        }
    }
}
