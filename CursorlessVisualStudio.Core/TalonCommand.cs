using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CursorlessVisualStudio.Core
{
    /// <summary>A request written by Talon's community command client (request.json).</summary>
    public sealed class CommandServerRequest
    {
        private CommandServerRequest(string uuid, string commandId, JArray args)
        {
            Uuid = uuid;
            CommandId = commandId;
            Args = args;
        }

        public string Uuid { get; }
        public string CommandId { get; }
        public JArray Args { get; }

        public static CommandServerRequest Parse(string json)
        {
            JObject body;
            try
            {
                // DateParseHandling.None keeps every string exactly as Talon sent it.
                using (var reader = new JsonTextReader(new System.IO.StringReader(json ?? string.Empty)) { DateParseHandling = DateParseHandling.None })
                    body = JObject.Load(reader);
            }
            catch (JsonException exception)
            {
                throw new FormatException("The Talon request is not valid JSON: " + exception.Message, exception);
            }
            var uuid = body["uuid"] as JValue;
            var commandId = body["commandId"] as JValue;
            if (uuid?.Type != JTokenType.String || commandId?.Type != JTokenType.String)
                throw new FormatException("The Talon request has no uuid or commandId.");
            return new CommandServerRequest((string)uuid!, (string)commandId!, body["args"] as JArray ?? new JArray());
        }
    }

    /// <summary>A Cursorless command received from Talon, ready for <see cref="Engine.CursorlessEngine"/>.</summary>
    public sealed class SpokenCommand
    {
        public SpokenCommand(JObject command, bool usePrePhraseSnapshot)
        {
            Command = command;
            UsePrePhraseSnapshot = usePrePhraseSnapshot;
        }

        public JObject Command { get; }
        public bool UsePrePhraseSnapshot { get; }
    }

    public static class CursorlessCommandReader
    {
        public const string CommandId = "cursorless.command";
        /// <summary>COMMAND_VERSION of the cursorless-talon build this was tested against.</summary>
        public const int SupportedVersion = Engine.CursorlessEngine.SupportedVersion;

        /// <summary>
        /// Unwraps the Cursorless command from a Talon request. The engine decides which actions and
        /// targets are supported; anything else throws rather than being approximated.
        /// </summary>
        public static SpokenCommand Read(CommandServerRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (request.CommandId != CommandId)
                throw new NotSupportedException($"Visual Studio does not support the command '{request.CommandId}'.");
            // cursorless-talon always passes a second argument, which arrives as null: [command, null].
            var supplied = request.Args.Count;
            while (supplied > 0 && request.Args[supplied - 1].Type == JTokenType.Null) supplied--;
            if (supplied != 1 || !(request.Args[0] is JObject command))
                throw new FormatException("The Cursorless command payload is missing.");
            var version = command["version"];
            if (version?.Type != JTokenType.Integer || (long)version != SupportedVersion)
                throw new NotSupportedException(
                    $"Cursorless command version {Describe(version)} is not supported; version {SupportedVersion} is required.");
            if (!(command["action"] is JObject))
                throw new FormatException("The Cursorless command has no action.");
            var usePrePhraseSnapshot = command["usePrePhraseSnapshot"]?.Type == JTokenType.Boolean
                && (bool)command["usePrePhraseSnapshot"]!;
            return new SpokenCommand(command, usePrePhraseSnapshot);
        }

        /// <summary>
        /// Converts a Cursorless hat style ("default", "blue", "blue-wing") and character into a mark.
        /// The character is used exactly as supplied: its case is never changed.
        /// </summary>
        public static HatMark ParseMark(string style, string character)
        {
            if (style == null) throw new ArgumentNullException(nameof(style));
            var separator = style.IndexOf('-');
            var colorName = separator < 0 ? style : style.Substring(0, separator);
            var shapeName = separator < 0 ? null : style.Substring(separator + 1);
            HatColor color;
            switch (colorName)
            {
                case "default": color = HatColor.Default; break;
                case "blue": color = HatColor.Blue; break;
                case "green": color = HatColor.Green; break;
                case "red": color = HatColor.Red; break;
                case "pink": color = HatColor.Pink; break;
                case "yellow": color = HatColor.Yellow; break;
                case "userColor1": color = HatColor.UserColor1; break;
                case "userColor2": color = HatColor.UserColor2; break;
                default: throw new NotSupportedException($"Visual Studio has no '{colorName}' hat color.");
            }
            HatShape shape;
            switch (shapeName)
            {
                case null: shape = HatShape.Default; break;
                case "wing": shape = HatShape.Wing; break;
                case "curve": shape = HatShape.Curve; break;
                case "bolt": shape = HatShape.Bolt; break;
                default: throw new NotSupportedException($"Visual Studio has no '{shapeName}' hat shape.");
            }
            return new HatMark(color, shape, character);
        }

        private static string Describe(JToken? token) => token == null ? "(missing)" : token.ToString(Formatting.None);
    }

    public static class CommandServerResponse
    {
        /// <summary>
        /// Builds response.json. The trailing newline tells the Talon client the write is complete.
        /// </summary>
        public static string Create(string uuid, string? error)
        {
            var body = new JObject
            {
                ["uuid"] = uuid,
                ["warnings"] = new JArray(),
                ["error"] = error,
                // cursorless-talon inspects the return value as a dictionary, so it must be an object.
                ["returnValue"] = new JObject()
            };
            return body.ToString(Formatting.None) + "\n";
        }
    }
}
