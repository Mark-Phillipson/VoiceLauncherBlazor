using CursorlessVisualStudio.Core;
using Newtonsoft.Json.Linq;
using Xunit;

namespace TestProjectxUnit
{
    public class CursorlessTalonCommandTests
    {
        private const string Uuid = "5f0c1f0e-6f0b-4a53-9d0e-0d6c1a2b3c4d";

        [Fact]
        public void Take_ReadsCommandAndPrePhraseFlag()
        {
            // Shape recorded from cursorless-talon command version 7.
            var command = Read(Request(
                """{"version":7,"spokenForm":"take papa","usePrePhraseSnapshot":true,"action":{"name":"setSelection","target":{"type":"primitive","mark":{"type":"decoratedSymbol","symbolColor":"default","character":"P"}}}}"""));
            Assert.Equal("setSelection", (string?)command.Command["action"]?["name"]);
            Assert.Equal("P", (string?)command.Command["action"]?["target"]?["mark"]?["character"]);
            Assert.True(command.UsePrePhraseSnapshot);
        }

        [Fact]
        public void Take_AcceptsTrailingNullArgumentSentByCursorlessTalon()
        {
            // cursorless-talon calls run_rpc_command_get(command_id, arg1, arg2=None); the None is not dropped.
            var request = CommandServerRequest.Parse(
                """{"commandId":"cursorless.command","args":[{"version":7,"usePrePhraseSnapshot":false,"action":{"name":"setSelection","target":{"type":"primitive","mark":{"type":"decoratedSymbol","symbolColor":"blue","character":"a"}}}},null],"waitForFinish":false,"returnCommandOutput":true,"uuid":"UUID"}"""
                    .Replace("UUID", Uuid));
            var command = CursorlessCommandReader.Read(request);
            Assert.Equal("a", (string?)command.Command["action"]?["target"]?["mark"]?["character"]);
            Assert.False(command.UsePrePhraseSnapshot);
        }

        [Theory]
        [InlineData("default", HatColor.Default, HatShape.Default)]
        [InlineData("blue", HatColor.Blue, HatShape.Default)]
        [InlineData("default-wing", HatColor.Default, HatShape.Wing)]
        [InlineData("userColor1-bolt", HatColor.UserColor1, HatShape.Bolt)]
        [InlineData("userColor2-curve", HatColor.UserColor2, HatShape.Curve)]
        public void HatStyle_MapsColorAndShape(string style, HatColor color, HatShape shape)
        {
            Assert.Equal(new HatMark(color, shape, "."), CursorlessCommandReader.ParseMark(style, "."));
        }

        [Theory]
        [InlineData("purple")]
        [InlineData("Blue")]
        [InlineData("blue-fox")]
        [InlineData("blue-")]
        public void HatStyle_RejectsUnknownColorOrShape(string style)
        {
            Assert.Throws<NotSupportedException>(() => CursorlessCommandReader.ParseMark(style, "a"));
        }

        [Theory]
        // Untested command versions. Actions, targets, and modifiers are checked by the engine.
        [InlineData("""{"version":8,"action":{"name":"setSelection","target":{"type":"primitive","mark":{"type":"decoratedSymbol","symbolColor":"default","character":"a"}}}}""")]
        [InlineData("""{"version":"7","action":{"name":"setSelection","target":{"type":"primitive","mark":{"type":"decoratedSymbol","symbolColor":"default","character":"a"}}}}""")]
        [InlineData("""{"action":{"name":"setSelection","target":{"type":"primitive","mark":{"type":"decoratedSymbol","symbolColor":"default","character":"a"}}}}""")]
        public void UnsupportedVersions_AreRejected(string command)
        {
            Assert.Throws<NotSupportedException>(() => Read(Request(command)));
        }

        [Fact]
        public void OtherCommandIds_AreRejected()
        {
            var request = CommandServerRequest.Parse(
                $$"""{"commandId":"workbench.action.files.save","args":[],"waitForFinish":true,"returnCommandOutput":false,"uuid":"{{Uuid}}"}""");
            Assert.Throws<NotSupportedException>(() => CursorlessCommandReader.Read(request));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("""{"commandId":"cursorless.command","args":[]}""")]
        [InlineData("""{"uuid":7,"commandId":"cursorless.command","args":[]}""")]
        public void MalformedRequests_AreFormatErrors(string json)
        {
            Assert.Throws<FormatException>(() => CommandServerRequest.Parse(json));
        }

        [Theory]
        [InlineData("[]")]
        [InlineData("""["text"]""")]
        [InlineData("""[null]""")]
        [InlineData("""[null,{"version":7}]""")]
        [InlineData("""[{"version":7}]""")]
        [InlineData("""[{"version":7,"action":"setSelection"}]""")]
        public void MalformedCursorlessPayloads_AreFormatErrors(string args)
        {
            var request = CommandServerRequest.Parse(
                $$"""{"commandId":"cursorless.command","args":{{args}},"uuid":"{{Uuid}}"}""");
            Assert.Throws<FormatException>(() => CursorlessCommandReader.Read(request));
        }

        [Fact]
        public void Request_KeepsUuidAndDateLikeStringsVerbatim()
        {
            var request = CommandServerRequest.Parse(Request(
                """{"version":7,"spokenForm":"2026-11-12T08:31:10Z","action":{"name":"setSelection","target":{"type":"primitive","mark":{"type":"decoratedSymbol","symbolColor":"default","character":"a"}}}}"""));
            Assert.Equal(Uuid, request.Uuid);
            Assert.Equal("2026-11-12T08:31:10Z", (string?)request.Args[0]["spokenForm"]);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("No visible target has the hat 'Blue Default a'.")]
        public void Response_MirrorsUuidAndEndsWithNewline(string? error)
        {
            var response = CommandServerResponse.Create(Uuid, error);
            Assert.EndsWith("\n", response);
            Assert.DoesNotContain("\n", response.TrimEnd('\n'));
            var body = JObject.Parse(response);
            Assert.Equal(Uuid, (string?)body["uuid"]);
            Assert.Equal(error, (string?)body["error"]);
            Assert.Empty((JArray)body["warnings"]!);
            // cursorless-talon tests `"fallback" in response`, so this must be an object.
            Assert.IsType<JObject>(body["returnValue"]);
        }

        private static SpokenCommand Read(string request) =>
            CursorlessCommandReader.Read(CommandServerRequest.Parse(request));

        private static string Request(string command) =>
            $$"""{"commandId":"cursorless.command","args":[{{command}}],"waitForFinish":true,"returnCommandOutput":true,"uuid":"{{Uuid}}"}""";
    }
}
