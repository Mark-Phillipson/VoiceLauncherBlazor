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
        public void Chuck_LastTokenOnCrlfLine_KeepsTheLineBreak()
        {
            var document = new TextDocument("int value;\r\nreturn value;\r\n");
            var result = Run("remove", Hat("default", "v"), document, new Hats { ["default.v"] = Span(1, 7, 1, 12) },
                new Selection(new Position(1, 13), new Position(1, 13)));

            Assert.Equal("int value;\r\nreturn;\r\n", result.Document.Text);
            Assert.Equal(new Selection(new Position(1, 7), new Position(1, 7)), Assert.Single(result.Selections));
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
        [InlineData("""{"name":"wrapWithPairedDelimiter","left":"(","right":")","target":{"type":"primitive","mark":{"type":"decoratedSymbol","symbolColor":"default","character":"a"}}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"range","rangeType":"vertical","anchor":{"type":"primitive"},"active":{"type":"primitive"},"excludeAnchor":false,"excludeActive":false}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"primitive","modifiers":[{"type":"containingScope","scopeType":{"type":"namedFunction"}}],"mark":{"type":"decoratedSymbol","symbolColor":"default","character":"a"}}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"primitive","modifiers":[{"type":"relativeScope","scopeType":{"type":"line"},"offset":1,"length":1,"direction":"forward"}]}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"primitive","modifiers":[{"type":"containingScope","scopeType":{"type":"surroundingPair","delimiter":"any"}}]}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"primitive","mark":{"type":"that"}}}""")]
        [InlineData("""{"name":"setSelection","target":{"type":"implicit"}}""")]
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
