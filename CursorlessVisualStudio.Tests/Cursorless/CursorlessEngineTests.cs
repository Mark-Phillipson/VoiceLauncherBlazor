using CursorlessVisualStudio.Core.Engine;
using Newtonsoft.Json.Linq;
using Xunit;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    /// <summary>
    /// Behaviour the upstream fixtures do not cover: Visual Studio's CRLF documents, case-sensitive
    /// hats, and refusing everything not implemented. Cursorless semantics are covered by
    /// <see cref="CursorlessFixtureConformanceTests"/>.
    /// </summary>
    public class CursorlessEngineTests
    {
        [Fact]
        public void Take_UppercaseAndLowercaseHatsAreDifferentTargets()
        {
            var document = new TextDocument("A + a");
            var hats = new Hats { ["blue.A"] = Span(0, 0, 0, 1), ["blue.a"] = Span(0, 4, 0, 5) };

            var upper = Run("setSelection", Hat("blue", "A"), document, hats);
            var lower = Run("setSelection", Hat("blue", "a"), document, hats);

            Assert.Equal(new Selection(new Position(0, 0), new Position(0, 1)), Assert.Single(upper.Selections));
            Assert.Equal(new Selection(new Position(0, 4), new Position(0, 5)), Assert.Single(lower.Selections));
        }

        [Fact]
        public void Append_AddsTargetToExistingSelections()
        {
            var document = new TextDocument("first second");
            var existing = new Selection(new Position(0, 0), new Position(0, 5));
            var result = Run("addSelection", Hat("default", "s"), document,
                new Hats { ["default.s"] = Span(0, 6, 0, 12) }, existing);

            Assert.Equal(new[] { existing, new Selection(new Position(0, 6), new Position(0, 12)) }, result.Selections);
            Assert.Equal(document.Text, result.Document.Text);
            Assert.Empty(result.Edits);
            Assert.Equal(Span(0, 6, 0, 12), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Theory]
        [InlineData("addSelectionBefore", 6)]
        [InlineData("addSelectionAfter", 12)]
        public void AppendBeforeOrAfter_AddsCaretAtTargetBoundary(string action, int position)
        {
            var document = new TextDocument("first second");
            var existing = new Selection(new Position(0, 0), new Position(0, 5));
            var result = Run(action, Hat("default", "s"), document,
                new Hats { ["default.s"] = Span(0, 6, 0, 12) }, existing);

            var expectedCaret = new Selection(new Position(0, position), new Position(0, position));
            Assert.Equal(new[] { existing, expectedCaret }, result.Selections);
            Assert.Equal(document.Text, result.Document.Text);
            Assert.Empty(result.Edits);
            Assert.Equal(Span(0, 6, 0, 12), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void AppendList_AddsEveryTargetAfterExistingSelectionsInTargetOrder()
        {
            var document = new TextDocument("first second third");
            var existing = new Selection(new Position(0, 0), new Position(0, 5));
            var target = new JObject
            {
                ["type"] = "list",
                ["elements"] = new JArray(Hat("default", "t"), Hat("default", "s"))
            };
            var result = Run("addSelection", target, document,
                new Hats { ["default.t"] = Span(0, 13, 0, 18), ["default.s"] = Span(0, 6, 0, 12) },
                existing);

            Assert.Equal(new[]
            {
                existing,
                new Selection(new Position(0, 13), new Position(0, 18)),
                new Selection(new Position(0, 6), new Position(0, 12)),
            }, result.Selections);
            Assert.Equal(2, result.ThatTargets!.Count);
        }

        [Fact]
        public void Give_RemovesMatchingTargetFromCurrentSelections()
        {
            var document = new TextDocument("first second third");
            var first = new Selection(new Position(0, 0), new Position(0, 5));
            var second = new Selection(new Position(0, 6), new Position(0, 12));
            var third = new Selection(new Position(0, 13), new Position(0, 18));
            var result = Run("deselect", Hat("default", "s"), document,
                new Hats { ["default.s"] = Span(0, 6, 0, 12) }, first, second, third);

            Assert.Equal(new[] { first, third }, result.Selections);
            Assert.Equal(document.Text, result.Document.Text);
            Assert.Empty(result.Edits);
            Assert.Equal(Span(0, 6, 0, 12), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void GiveList_RemovesEveryMatchingTargetFromCurrentSelections()
        {
            var document = new TextDocument("first second third");
            var first = new Selection(new Position(0, 0), new Position(0, 5));
            var second = new Selection(new Position(0, 6), new Position(0, 12));
            var third = new Selection(new Position(0, 13), new Position(0, 18));
            var target = new JObject
            {
                ["type"] = "list",
                ["elements"] = new JArray(Hat("default", "t"), Hat("default", "s"))
            };
            var result = Run("deselect", target, document,
                new Hats { ["default.t"] = Span(0, 13, 0, 18), ["default.s"] = Span(0, 6, 0, 12) },
                first, second, third);

            Assert.Equal(new[] { first }, result.Selections);
            Assert.Equal(2, result.ThatTargets!.Count);
        }

        [Fact]
        public void Break_SplitsAtTargetAndKeepsTheOriginalSelection()
        {
            var document = new TextDocument("// bbb aaa");
            var selection = new Selection(new Position(0, 0), new Position(0, 0));
            var result = Run("breakLine", Hat("default", "a"), document,
                new Hats { ["default.a"] = Span(0, 7, 0, 10) }, selection);

            Assert.Equal("// bbb\naaa", result.Document.Text);
            Assert.Equal(selection, Assert.Single(result.Selections));
            Assert.Equal(Span(1, 0, 1, 3), Assert.Single(result.ThatTargets!).ContentRange);
            Assert.Single(result.Edits);
        }

        [Fact]
        public void Break_OnIndentedCrlfLine_PreservesIndentationAndLineEnding()
        {
            var document = new TextDocument("    alpha beta\r\n");
            var result = Run("breakLine", Hat("default", "b"), document,
                new Hats { ["default.b"] = Span(0, 10, 0, 14) });

            Assert.Equal("    alpha\r\n    beta\r\n", result.Document.Text);
            Assert.Equal(Span(1, 4, 1, 8), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void BreakPoint_TogglesTheContainingLineAndPreservesSelectionAndDocument()
        {
            var document = new TextDocument("first line\\r\\nsecond target line\\r\\nthird line");
            var selection = new Selection(new Position(0, 2), new Position(0, 5));
            var result = Run("toggleLineBreakpoint", Hat("default", "t"), document,
                new Hats { ["default.t"] = Span(1, 7, 1, 13) }, selection);

            Assert.Equal(document.Text, result.Document.Text);
            Assert.Empty(result.Edits);
            Assert.Equal(selection, Assert.Single(result.Selections));
            Assert.Equal(new[] { 1 }, result.ToggleLineBreakpointLines);
            Assert.Equal(Span(1, 0, 1, 19), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void Chuck_LastTokenOnCrlfLine_KeepsTheLineBreak()
        {
            var document = new TextDocument("int value;\r\nreturn value;\r\n");
            var result = Run("remove", Hat("default", "v"), document, new Hats { ["default.v"] = Span(1, 7, 1, 12) },
                new Selection(new Position(1, 13), new Position(1, 13)));

            Assert.Equal("int value;\r\nreturn;\r\n", result.Document.Text);
            Assert.Equal(new Selection(new Position(1, 7), new Position(1, 7)), Assert.Single(result.Selections));
            Assert.Equal("RawSelectionTarget", Assert.Single(result.ThatTargets!).TypeName);
            var edit = Assert.Single(result.Edits);
            Assert.Equal(Span(1, 6, 1, 12), edit.Range);
        }

        [Fact]
        public void Chuck_OnlyTokenOnCrlfLine_LeavesAnEmptyLineAndBothLineBreaks()
        {
            var document = new TextDocument("a\r\n  value  \r\nb");
            var result = Run("remove", Hat("default", "v"), document, new Hats { ["default.v"] = Span(1, 2, 1, 7) });

            Assert.Equal("a\r\n\r\nb", result.Document.Text);
        }

        [Fact]
        public void ChuckList_EditsAreAgainstTheOriginalDocumentAndSelectionsFollow()
        {
            var document = new TextDocument("one two three four");
            var hats = new Hats { ["default.o"] = Span(0, 0, 0, 3), ["default.h"] = Span(0, 8, 0, 13) };
            var target = new JObject { ["type"] = "list", ["elements"] = new JArray(Hat("default", "h"), Hat("default", "o")) };

            var result = Run("remove", target, document, hats, new Selection(new Position(0, 18), new Position(0, 18)));

            Assert.Equal("two four", result.Document.Text);
            Assert.Equal(new[] { Span(0, 0, 0, 4), Span(0, 8, 0, 14) }, result.Edits.Select(edit => edit.Range));
            Assert.Equal(new Selection(new Position(0, 8), new Position(0, 8)), Assert.Single(result.Selections));
        }

        [Fact]
        public void MissingHat_IsACursorlessErrorAndNothingChanges()
        {
            var exception = Assert.Throws<CursorlessCommandException>(() =>
                Run("remove", Hat("blue", "z"), new TextDocument("text"), new Hats()));
            Assert.Equal("Error", exception.ErrorName);
        }

        [Theory]
        [InlineData("""{"name":"setSelection","target":{"type":"range","rangeType":"vertical","anchor":{"type":"primitive"},"active":{"type":"primitive"},"excludeAnchor":false,"excludeActive":false}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"primitive","modifiers":[{"type":"containingScope","scopeType":{"type":"namedFunction"}}],"mark":{"type":"decoratedSymbol","symbolColor":"default","character":"a"}}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"primitive","modifiers":[{"type":"extendThroughEndOf"}]}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"primitive","modifiers":[{"type":"containingScope","scopeType":{"type":"surroundingPair","delimiter":"any"}}]}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"primitive","mark":{"type":"that"}}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"range","anchor":{"type":"primitive","modifiers":[{"type":"everyScope","scopeType":{"type":"line"}}]},"active":{"type":"primitive"}}}""")]
        public void Unimplemented_IsRefusedRatherThanApproximated(string action)
        {
            var state = new EditorState(new TextDocument("a"), new[] { new Selection(new Position(0, 0), new Position(0, 0)) });
            var command = new JObject { ["version"] = 7, ["action"] = JObject.Parse(action) };
            Assert.Throws<NotSupportedException>(() =>
                CursorlessEngine.Execute(command, state, new Hats { ["default.a"] = Span(0, 0, 0, 1) }));
        }

        [Fact]
        public void ChuckLine_OnCrlfDocument_RemovesTheLineAndItsLineBreak()
        {
            var document = new TextDocument("int a;\r\n    int b;\r\nint c;\r\n");
            var result = Run("remove", WithModifier(Hat("default", "b"), Containing("line")), document,
                new Hats { ["default.b"] = Span(1, 8, 1, 9) });

            Assert.Equal("int a;\r\nint c;\r\n", result.Document.Text);
        }

        [Fact]
        public void TakeThis_EmptySelectionInsideIdentifier_SelectsTheToken()
        {
            var document = new TextDocument("var hatCount = 3;");
            var result = Run("setSelection", new JObject { ["type"] = "primitive" }, document, new Hats(),
                new Selection(new Position(0, 6), new Position(0, 6)));

            Assert.Equal(new Selection(new Position(0, 4), new Position(0, 12)), Assert.Single(result.Selections));
        }

        [Fact]
        public void ChuckSub_CursorInsideCamelCaseWord_RemovesJustThatWord()
        {
            var document = new TextDocument("GetHatCount();");
            var target = new JObject { ["type"] = "primitive", ["modifiers"] = new JArray(Containing("word")) };
            var result = Run("remove", target, document, new Hats(), new Selection(new Position(0, 4), new Position(0, 4)));

            Assert.Equal("GetCount();", result.Document.Text);
        }

        [Fact]
        public void TakeLineAirAndBat_SecondTargetInheritsTheLineModifier()
        {
            var document = new TextDocument("  alpha one\r\n  bravo two\r\n");
            var target = new JObject
            {
                ["type"] = "list",
                ["elements"] = new JArray(WithModifier(Hat("default", "a"), Containing("line")), Hat("default", "b"))
            };
            var result = Run("setSelection", target, document,
                new Hats { ["default.a"] = Span(0, 2, 0, 7), ["default.b"] = Span(1, 2, 1, 7) });

            Assert.Equal(new[]
            {
                new Selection(new Position(0, 2), new Position(0, 11)),
                new Selection(new Position(1, 2), new Position(1, 11)),
            }, result.Selections);
        }

        [Fact]
        public void TakeEveryLine_OutsideAnyParagraph_IsACursorlessError()
        {
            var document = new TextDocument("\r\n\r\n");
            var target = new JObject { ["type"] = "primitive", ["modifiers"] = new JArray(new JObject { ["type"] = "everyScope", ["scopeType"] = new JObject { ["type"] = "line" } }) };
            var exception = Assert.Throws<CursorlessCommandException>(() =>
                Run("setSelection", target, document, new Hats(), new Selection(new Position(1, 0), new Position(1, 0))));
            Assert.Equal("NoContainingScopeError", exception.ErrorName);
        }

        [Fact]
        public void ChuckNextLine_OnCrlfDocument_RemovesTheFollowingLine()
        {
            var document = new TextDocument("int a;\r\nint b;\r\nint c;");
            var target = new JObject { ["type"] = "primitive", ["modifiers"] = new JArray(Relative("line", 1, 1, "forward")) };
            var result = Run("remove", target, document, new Hats(), new Selection(new Position(0, 2), new Position(0, 2)));

            Assert.Equal("int a;\r\nint c;", result.Document.Text);
        }

        [Fact]
        public void TakePreviousTwoTokens_SelectsFromTheFirstToTheSecond()
        {
            var document = new TextDocument("var total = count + 1;");
            var target = new JObject { ["type"] = "primitive", ["modifiers"] = new JArray(Relative("token", 1, 2, "backward")) };
            var result = Run("setSelection", target, document, new Hats(), new Selection(new Position(0, 18), new Position(0, 18)));

            Assert.Equal("= count", document.GetText(Assert.Single(result.Selections).Range));
        }

        [Fact]
        public void NextLine_OnTheLastLine_IsOutOfRange()
        {
            var target = new JObject { ["type"] = "primitive", ["modifiers"] = new JArray(Relative("line", 1, 1, "forward")) };
            var exception = Assert.Throws<CursorlessCommandException>(() =>
                Run("setSelection", target, new TextDocument("only\r\n"), new Hats(), new Selection(new Position(1, 0), new Position(1, 0))));
            Assert.Equal("OutOfRangeError", exception.ErrorName);
        }

        [Fact]
        public void BringLineAfterLine_OnCrlfDocument_InsertsCrlfAndKeepsIndentation()
        {
            var document = new TextDocument("class C\r\n{\r\n    int a;\r\n    int b;\r\n}\r\n");
            var hats = new Hats { ["default.a"] = Span(2, 8, 2, 9), ["default.b"] = Span(3, 8, 3, 9) };
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject
                {
                    ["name"] = "replaceWithTarget",
                    ["source"] = WithModifier(Hat("default", "a"), Containing("line")),
                    ["destination"] = new JObject { ["type"] = "primitive", ["insertionMode"] = "after", ["target"] = Hat("default", "b") },
                },
            };
            var result = CursorlessEngine.Execute(command, new EditorState(document, new[] { new Selection(new Position(0, 0), new Position(0, 0)) }), hats);

            // "b" inherits "line" from the source, so the copy goes on its own line after it.
            Assert.Equal("class C\r\n{\r\n    int a;\r\n    int b;\r\n    int a;\r\n}\r\n", result.Document.Text);
            Assert.All(result.Edits, edit => Assert.DoesNotContain("\n", edit.Text.Replace("\r\n", "")));
            Assert.Equal(Span(4, 4, 4, 10), Assert.Single(result.ThatTargets!).ContentRange);
        }

        [Fact]
        public void BringAir_InsertsAtTheCursorAndMarksTheSource()
        {
            var document = new TextDocument("var total = count;\r\n");
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject
                {
                    ["name"] = "replaceWithTarget",
                    ["source"] = Hat("default", "c"),
                    ["destination"] = new JObject { ["type"] = "implicit" },
                },
            };
            var result = CursorlessEngine.Execute(command, new EditorState(document, new[] { new Selection(new Position(1, 0), new Position(1, 0)) }),
                new Hats { ["default.c"] = Span(0, 12, 0, 17) });

            Assert.Equal("var total = count;\r\ncount", result.Document.Text);
            Assert.Equal(new Selection(new Position(1, 5), new Position(1, 5)), Assert.Single(result.Selections));
            Assert.Equal(Span(0, 12, 0, 17), Assert.Single(result.SourceTargets!).ContentRange);
        }

        [Fact]
        public void SwapAirWithBat_ExchangesTheTokensInOneEditSet()
        {
            var document = new TextDocument("first + second");
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject { ["name"] = "swapTargets", ["target1"] = Hat("default", "f"), ["target2"] = Hat("default", "s") },
            };
            var result = CursorlessEngine.Execute(command, new EditorState(document, new[] { new Selection(new Position(0, 0), new Position(0, 0)) }),
                new Hats { ["default.f"] = Span(0, 0, 0, 5), ["default.s"] = Span(0, 8, 0, 14) });

            Assert.Equal("second + first", result.Document.Text);
            Assert.Equal(2, result.Edits.Count);
        }

        [Theory]
        [InlineData("scrollToTop", "top")]
        [InlineData("scrollToCenter", "center")]
        [InlineData("scrollToBottom", "bottom")]
        public void ScrollAction_UsesTargetPositionWithoutChangingSelection(string action, string alignment)
        {
            var document = new TextDocument("first line\r\nsecond line\r\nthird line");
            var selection = new Selection(new Position(2, 2), new Position(2, 2));
            var result = Run(action, Hat("default", "s"), document,
                new Hats { ["default.s"] = Span(1, 0, 1, 6) }, selection);

            Assert.Equal(document.Text, result.Document.Text);
            Assert.Empty(result.Edits);
            Assert.Equal(selection, Assert.Single(result.Selections));
            Assert.Equal(new Position(1, 0), result.ScrollPosition);
            Assert.Equal(alignment, result.ScrollAlignment);
        }

        [Theory]
        [InlineData("editor.action.transformToLowercase", "HELLO World", "hello world")]
        [InlineData("editor.action.transformToUppercase", "Hello world", "HELLO WORLD")]
        [InlineData("editor.action.transformToTitlecase", "hELLO, wORLD", "Hello, World")]
        public void ExecuteCommand_TransformsTheResolvedTarget(string commandId, string source, string expected)
        {
            var document = new TextDocument(source);
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject
                {
                    ["name"] = "executeCommand",
                    ["commandId"] = commandId,
                    ["target"] = Hat("default", "h")
                }
            };
            var result = CursorlessEngine.Execute(command,
                new EditorState(document, new[] { new Selection(new Position(0, 0), new Position(0, 0)) }),
                new Hats { ["default.h"] = Span(0, 0, 0, source.Length) });

            Assert.Equal(expected, result.Document.Text);
            Assert.Equal(new Selection(new Position(0, 0), new Position(0, 0)), Assert.Single(result.Selections));
            Assert.Equal(expected, result.Document.GetText(Assert.Single(result.ThatTargets!).ContentRange));
            Assert.Single(result.Edits);
        }

        [Fact]
        public void ExecuteCommand_CanKeepTheTransformedTargetSelectedWhenRequested()
        {
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject
                {
                    ["name"] = "executeCommand",
                    ["commandId"] = "editor.action.transformToUppercase",
                    ["options"] = new JObject { ["restoreSelection"] = false },
                    ["target"] = Hat("default", "h")
                }
            };
            var result = CursorlessEngine.Execute(command,
                new EditorState(new TextDocument("hello"), new[] { new Selection(new Position(0, 0), new Position(0, 0)) }),
                new Hats { ["default.h"] = Span(0, 0, 0, 5) });

            Assert.Equal("HELLO", result.Document.Text);
            Assert.Equal(new Selection(new Position(0, 0), new Position(0, 5)), Assert.Single(result.Selections));
        }

        [Fact]
        public void ExecuteCommand_RefusesUnrelatedCommands()
        {
            var command = new JObject
            {
                ["version"] = 7,
                ["action"] = new JObject
                {
                    ["name"] = "executeCommand",
                    ["commandId"] = "workbench.action.files.save",
                    ["target"] = Hat("default", "a")
                }
            };
            var state = new EditorState(new TextDocument("a"),
                new[] { new Selection(new Position(0, 0), new Position(0, 0)) });

            var exception = Assert.Throws<NotSupportedException>(() =>
                CursorlessEngine.Execute(command, state, new Hats { ["default.a"] = Span(0, 0, 0, 1) }));

            Assert.Contains("workbench.action.files.save", exception.Message);
        }

        private static JObject Relative(string scopeType, int offset, int length, string direction) => new()
        {
            ["type"] = "relativeScope",
            ["scopeType"] = new JObject { ["type"] = scopeType },
            ["offset"] = offset,
            ["length"] = length,
            ["direction"] = direction,
        };

        [Fact]
        public void TextDocument_TreatsCrLfAsOneLineBreak()
        {
            var document = new TextDocument("ab\r\ncd\ne\rf");
            Assert.Equal(4, document.LineCount);
            Assert.Equal("cd", document.LineText(1));
            Assert.Equal(4, document.OffsetAt(new Position(1, 0)));
            Assert.Equal(new Position(0, 2), document.PositionAt(3));
            Assert.Equal(new Position(3, 1), document.PositionAt(document.Text.Length));
        }

        private static Range Span(int startLine, int startCharacter, int endLine, int endCharacter) =>
            new(new Position(startLine, startCharacter), new Position(endLine, endCharacter));

        private static JObject Hat(string style, string character) => new()
        {
            ["type"] = "primitive",
            ["mark"] = new JObject { ["type"] = "decoratedSymbol", ["symbolColor"] = style, ["character"] = character }
        };

        private static JObject Containing(string scopeType) =>
            new() { ["type"] = "containingScope", ["scopeType"] = new JObject { ["type"] = scopeType } };

        private static JObject WithModifier(JObject target, JObject modifier)
        {
            target["modifiers"] = new JArray(modifier);
            return target;
        }

        private static CommandResult Run(string action, JObject target, TextDocument document, Hats hats, params Selection[] selections)
        {
            var command = new JObject { ["version"] = 7, ["action"] = new JObject { ["name"] = action, ["target"] = target } };
            if (selections.Length == 0) selections = new[] { new Selection(new Position(0, 0), new Position(0, 0)) };
            return CursorlessEngine.Execute(command, new EditorState(document, selections), hats);
        }

        private sealed class Hats : Dictionary<string, Range>, IHatLookup
        {
            public bool TryGetToken(string hatStyle, string character, out Range token) =>
                TryGetValue(hatStyle + "." + character, out token);
        }
    }
}
