using System.Globalization;
using System.Text.RegularExpressions;
using CursorlessVisualStudio.Core.Engine;
using Newtonsoft.Json.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    public enum FixtureOutcome { Passed, Failed, NotSupported, OutOfScope }

    public sealed record FixtureResult(string Name, FixtureOutcome Outcome, string Reason);

    /// <summary>
    /// Runs one Cursorless recorded test fixture (upstream resources/fixtures/recorded) through the
    /// IDE-independent engine, comparing the same final-state fields that upstream's runner compares.
    /// </summary>
    public static class RecordedFixture
    {
        // Fields that test things this engine does not model (hat allocation, flashes, clipboard,
        // fallbacks to Talon). Such fixtures are reported as out of scope, never as passed.
        private static readonly HashSet<string> TopLevelKeys = new() { "languageId", "command", "initialState", "finalState", "thrownError", "spokenFormError" };
        private static readonly HashSet<string> InitialKeys = new() { "documentContents", "selections", "marks", "visibleRanges" };
        private static readonly HashSet<string> FinalKeys = new() { "documentContents", "selections", "thatMark", "sourceMark", "visibleRanges" };

        public static FixtureResult Run(string root, string path)
        {
            var name = Path.GetRelativePath(root, path).Replace('\\', '/');
            JObject fixture;
            try
            {
                fixture = Load(path);
            }
            catch (YamlException exception)
            {
                // Valid YAML that YamlDotNet rejects (a whitespace-only first line in a "|2-" block).
                return new FixtureResult(name, FixtureOutcome.OutOfScope, "YamlDotNet cannot read the file: " + exception.Message);
            }

            var scope = OutOfScopeReason(fixture);
            if (scope != null) return new FixtureResult(name, FixtureOutcome.OutOfScope, scope);

            var initial = (JObject)fixture["initialState"]!;
            var document = new TextDocument((string?)initial["documentContents"] ?? string.Empty);
            var languageId = (string?)fixture["languageId"] ?? "plaintext";
            // Languages with an upstream tree-sitter query file have syntax captures this engine does
            // not compute, so pair commands in them are reported as unsupported.
            var queries = Path.Combine(root, "..", "..", "queries");
            var captures = File.Exists(Path.Combine(queries, languageId + ".scm")) ? null : LanguageCaptures.None;
            var state = new EditorState(document, ReadSelections(initial["selections"]), languageId, captures);
            var hats = new FixtureHats(initial["marks"] as JObject);
            var expectedError = (string?)fixture["thrownError"]?["name"];

            CommandResult result;
            try
            {
                result = CursorlessEngine.Execute((JObject)fixture["command"]!, state, hats);
            }
            catch (NotSupportedException exception)
            {
                return new FixtureResult(name, FixtureOutcome.NotSupported, exception.Message);
            }
            catch (CursorlessCommandException exception)
            {
                return expectedError == exception.ErrorName
                    ? new FixtureResult(name, FixtureOutcome.Passed, string.Empty)
                    : new FixtureResult(name, FixtureOutcome.Failed, $"Unexpected error {exception.ErrorName}: {exception.Message}");
            }
            catch (Exception exception)
            {
                return new FixtureResult(name, FixtureOutcome.Failed, $"{exception.GetType().Name}: {exception.Message}");
            }

            if (expectedError != null)
                return new FixtureResult(name, FixtureOutcome.Failed, $"Expected error {expectedError}, but none was thrown.");
            var final = fixture["finalState"] as JObject
                ?? throw new InvalidOperationException("Fixture has neither finalState nor thrownError.");
            var mismatch = Compare(final, result);
            return mismatch == null
                ? new FixtureResult(name, FixtureOutcome.Passed, string.Empty)
                : new FixtureResult(name, FixtureOutcome.Failed, mismatch);
        }

        private static string? OutOfScopeReason(JObject fixture)
        {
            foreach (var property in fixture.Properties())
                if (!TopLevelKeys.Contains(property.Name)) return $"fixture field '{property.Name}'";
            foreach (var property in ((JObject)fixture["initialState"]!).Properties())
                if (!InitialKeys.Contains(property.Name)) return $"initial state field '{property.Name}'";
            if (fixture["finalState"] is JObject final)
                foreach (var property in final.Properties())
                    if (!FinalKeys.Contains(property.Name)) return $"final state field '{property.Name}'";
            // Upstream's hat map stores unknown graphemes such as emoji as U+FFFD; the Visual Studio
            // hat map keeps the exact character instead.
            if (fixture["initialState"]?["marks"] is JObject marks && marks.Properties().Any(mark => mark.Name.Contains('�')))
                return "hat grapheme normalisation";

            // These actions are deliberately delegated to Visual Studio's native editor/snippet
            // services. The IDE-independent engine returns a request; it does not mutate the text,
            // so comparing its document directly with the post-IDE fixture state is invalid.
            var actionName = (string?)fixture["command"]?["action"]?["name"];
            if (actionName == "insertSnippet") return "snippet insertion is performed by the Visual Studio host";
            if (actionName is "toggleLineComment" or "toggleBlockComment")
                return "comment toggling is performed by the Visual Studio host";
            return null;
        }

        private static string? Compare(JObject expected, CommandResult result)
        {
            var expectedText = (string?)expected["documentContents"] ?? string.Empty;
            if (expectedText != result.Document.Text)
                return $"Document differs.\nExpected: {Show(expectedText)}\nActual:   {Show(result.Document.Text)}";
            var expectedSelections = expected["selections"] ?? new JArray();
            var actualSelections = new JArray(result.Selections.Select(SerializeSelection));
            if (!JToken.DeepEquals(expectedSelections, actualSelections))
                return $"Selections differ.\nExpected: {expectedSelections.ToString(Newtonsoft.Json.Formatting.None)}\nActual:   {actualSelections.ToString(Newtonsoft.Json.Formatting.None)}";
            if (expected["thatMark"] is JToken expectedThat)
            {
                var actualThat = result.ThatTargets == null ? (JToken)JValue.CreateNull() : new JArray(result.ThatTargets.Select(SerializeTarget));
                if (!JToken.DeepEquals(expectedThat, actualThat))
                    return $"thatMark differs.\nExpected: {expectedThat.ToString(Newtonsoft.Json.Formatting.None)}\nActual:   {actualThat.ToString(Newtonsoft.Json.Formatting.None)}";
            }
            if (expected["sourceMark"] is JToken expectedSource)
            {
                var actualSource = result.SourceTargets == null ? (JToken)JValue.CreateNull() : new JArray(result.SourceTargets.Select(SerializeTarget));
                if (!JToken.DeepEquals(expectedSource, actualSource))
                    return $"sourceMark differs.\nExpected: {expectedSource.ToString(Newtonsoft.Json.Formatting.None)}\nActual:   {actualSource.ToString(Newtonsoft.Json.Formatting.None)}";
            }
            return null;
        }

        private static string Show(string text) => text.Replace("\n", "\\n");

        private static JObject SerializePosition(Position position) =>
            new() { ["line"] = position.Line, ["character"] = position.Character };

        private static JObject SerializeSelection(Selection selection) =>
            new() { ["anchor"] = SerializePosition(selection.Anchor), ["active"] = SerializePosition(selection.Active) };

        private static JObject SerializeTarget(Target target) => new()
        {
            ["type"] = target.TypeName,
            ["contentRange"] = new JObject { ["start"] = SerializePosition(target.ContentRange.Start), ["end"] = SerializePosition(target.ContentRange.End) },
            ["isReversed"] = target.IsReversed,
            ["hasExplicitRange"] = target.HasExplicitRange
        };

        private static Position ReadPosition(JToken token) => new((int)token["line"]!, (int)token["character"]!);

        private static IReadOnlyList<Selection> ReadSelections(JToken? token) =>
            token is JArray array
                ? array.Select(selection => new Selection(ReadPosition(selection["anchor"]!), ReadPosition(selection["active"]!))).ToList()
                : Array.Empty<Selection>();

        private sealed class FixtureHats : IHatLookup
        {
            private readonly Dictionary<string, Range> tokens = new(StringComparer.Ordinal);

            public FixtureHats(JObject? marks)
            {
                if (marks == null) return;
                // Keys are "<hatStyle>.<character>"; the style never contains a dot, the character may.
                foreach (var property in marks.Properties())
                    tokens[property.Name] = new Range(ReadPosition(property.Value["start"]!), ReadPosition(property.Value["end"]!));
            }

            public bool TryGetToken(string hatStyle, string character, out Range token) =>
                tokens.TryGetValue(hatStyle + "." + character, out token);
        }

        // ---- YAML to JSON, typed the way the fixture recorder wrote it ----

        private static readonly Regex Integer = new(@"^-?[0-9]+$", RegexOptions.CultureInvariant);

        public static JObject Load(string path)
        {
            var stream = new YamlStream();
            using (var reader = new StreamReader(path))
                stream.Load(reader);
            return (JObject)Convert(stream.Documents[0].RootNode, rawStrings: false);
        }

        private static JToken Convert(YamlNode node, bool rawStrings)
        {
            switch (node)
            {
                case YamlMappingNode mapping:
                {
                    var result = new JObject();
                    var isHat = mapping.Children.TryGetValue(new YamlScalarNode("type"), out var type)
                        && type is YamlScalarNode { Value: "decoratedSymbol" };
                    foreach (var (key, value) in mapping.Children)
                    {
                        var name = ((YamlScalarNode)key).Value!;
                        // Document text and hat characters are always strings, even when they look like numbers.
                        var raw = name is "documentContents" or "spokenForm" or "clipboard" or "text" || (isHat && name == "character");
                        result[name] = Convert(value, raw);
                    }
                    return result;
                }
                case YamlSequenceNode sequence:
                    return new JArray(sequence.Children.Select(child => Convert(child, rawStrings)));
                case YamlScalarNode scalar:
                {
                    var value = scalar.Value ?? string.Empty;
                    if (rawStrings || scalar.Style != ScalarStyle.Plain) return new JValue(value);
                    if (value is "null" or "~" or "") return JValue.CreateNull();
                    if (value is "true" or "false") return new JValue(value == "true");
                    if (Integer.IsMatch(value)) return new JValue(long.Parse(value, CultureInfo.InvariantCulture));
                    return new JValue(value);
                }
                default:
                    throw new YamlException($"Unsupported YAML node {node.NodeType}.");
            }
        }
    }
}
