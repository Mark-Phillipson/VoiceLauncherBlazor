using System.Text;
using System.Text.RegularExpressions;
using CursorlessVisualStudio.Core;
using CursorlessVisualStudio.Core.Engine;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;
using Range = CursorlessVisualStudio.Core.Engine.Range;

namespace TestProjectxUnit.Cursorless
{
    /// <summary>
    /// Runs one Cursorless scope fixture (upstream resources/fixtures/scopes/&lt;language&gt;/*.scope):
    /// every scope of a type in a snippet, serialized exactly as upstream's serializeScopeFixture does,
    /// and compared as text.
    /// </summary>
    public static class ScopeFixture
    {
        private static readonly Regex FacetFromFile = new(@"^([a-zA-Z.]+)\d*\.scope$", RegexOptions.CultureInvariant);
        private static readonly HashSet<string> ContentRangeOnlyFacets = new() { "disqualifyDelimiter" };

        public sealed record FacetInfo(JObject ScopeType, bool IsIteration);

        /// <summary>Reads upstream's facet table (scopeSupportFacetInfos.ts) at the pinned commit.</summary>
        public static Dictionary<string, FacetInfo> ReadFacets(string sourceFile)
        {
            var text = File.ReadAllText(sourceFile);
            var result = new Dictionary<string, FacetInfo>(StringComparer.Ordinal);
            var entry = new Regex(@"^\s*""?([A-Za-z][A-Za-z.]*)""?\s*:\s*(\{(?:[^{}]|\{[^{}]*\})*\}|\w+\([^)]*\))", RegexOptions.Multiline);
            foreach (Match match in entry.Matches(text))
            {
                var body = match.Groups[2].Value;
                var call = Regex.Match(body, @"^\w+\(\s*""(\w+)""");
                if (call.Success)
                {
                    result[match.Groups[1].Value] = new FacetInfo(new JObject { ["type"] = call.Groups[1].Value }, true);
                    continue;
                }
                var simple = Regex.Match(body, @"scopeType:\s*""(\w+)""");
                var complex = Regex.Match(body, @"scopeType:\s*\{([^{}]*)\}");
                JObject scopeType;
                if (simple.Success) scopeType = new JObject { ["type"] = simple.Groups[1].Value };
                else if (complex.Success)
                {
                    var json = "{" + Regex.Replace(complex.Groups[1].Value, @"(\w+)\s*:", "\"$1\":").Trim().TrimEnd(',') + "}";
                    scopeType = JObject.Parse(json);
                }
                else continue;
                result[match.Groups[1].Value] = new FacetInfo(scopeType, Regex.IsMatch(body, @"isIteration:\s*true"));
            }
            return result;
        }

        public static FixtureResult Run(string root, string path, IReadOnlyDictionary<string, FacetInfo> facets)
        {
            var name = Path.GetRelativePath(root, path).Replace('\\', '/');
            var languageId = name.Split('/')[0];
            var fileMatch = FacetFromFile.Match(Path.GetFileName(path));
            if (!fileMatch.Success || !facets.TryGetValue(fileMatch.Groups[1].Value, out var facet))
                return new FixtureResult(name, FixtureOutcome.OutOfScope, "unknown facet");

            var fixture = File.ReadAllText(path).Replace("\r\n", "\n");
            var delimiter = Regex.Match(fixture, "^---$", RegexOptions.Multiline);
            if (!delimiter.Success) return new FixtureResult(name, FixtureOutcome.Failed, "No '---' delimiter in the fixture.");
            var code = fixture.Substring(0, delimiter.Index - 1);
            var document = new TextDocument(code);
            var captures = languageId == "csharp"
                ? CSharpLanguageCaptures.Create(CSharpSyntaxTree.ParseText(code), document)
                : LanguageCaptures.None;
            var state = new EditorState(document, Array.Empty<Selection>(), languageId, captures);

            string actual;
            int count;
            try
            {
                var codeLines = code.Split('\n');
                if (facet.IsIteration)
                {
                    var scopes = ScopeProvider.ProvideIterationScopeRanges(state, facet.ScopeType);
                    count = scopes.Count;
                    actual = Helper(codeLines, scopes.Select((scope, index) => SerializeIteration(codeLines, scope, scopes.Count > 1 ? index + 1 : null)));
                }
                else
                {
                    var scopes = ScopeProvider.ProvideScopeRanges(state, facet.ScopeType);
                    count = scopes.Count;
                    var contentOnly = ContentRangeOnlyFacets.Contains(fileMatch.Groups[1].Value);
                    actual = Helper(codeLines, scopes.Select((scope, index) =>
                    {
                        int? number = scopes.Count > 1 ? index + 1 : null;
                        return contentOnly ? SerializeContentOnly(codeLines, scope, number) : SerializeScope(codeLines, scope, number);
                    }));
                }
            }
            catch (NotSupportedException exception)
            {
                return new FixtureResult(name, FixtureOutcome.NotSupported, exception.Message);
            }
            catch (Exception exception)
            {
                return new FixtureResult(name, FixtureOutcome.Failed, $"{exception.GetType().Name}: {exception.Message}");
            }

            if (count == 0) return new FixtureResult(name, FixtureOutcome.Failed, "No scopes found.");
            return actual == fixture
                ? new FixtureResult(name, FixtureOutcome.Passed, string.Empty)
                : new FixtureResult(name, FixtureOutcome.Failed, Difference(fixture, actual));
        }

        private static string Difference(string expected, string actual)
        {
            var expectedLines = expected.Split('\n');
            var actualLines = actual.Split('\n');
            for (var index = 0; index < Math.Max(expectedLines.Length, actualLines.Length); index++)
            {
                var e = index < expectedLines.Length ? expectedLines[index] : "(end)";
                var a = index < actualLines.Length ? actualLines[index] : "(end)";
                if (e != a) return $"First difference at line {index + 1}.\nExpected: {e}\nActual:   {a}\n--- actual ---\n{actual}";
            }
            return "Texts differ.";
        }

        // ---- Port of serializeScopeFixture.ts, serializeHeader.ts, and serializeTargetRange.ts ----

        private static string Helper(string[] codeLines, IEnumerable<string> scopes) =>
            string.Join("\n", codeLines.Concat(new[] { "---", "", string.Join("\n\n", scopes).TrimStart(), "" }));

        private static string Concise(Range range) => $"{range.Start.Line}:{range.Start.Character}-{range.End.Line}:{range.End.Character}";

        private static string Header(string? header, int? scopeNumber, int? targetNumber, Range? range = null, string? prefix = null)
        {
            var parts = new List<string>();
            if (scopeNumber != null || targetNumber != null)
                parts.Add((scopeNumber != null ? $"#{scopeNumber}" : "") + (targetNumber != null ? $".{targetNumber}" : ""));
            if (prefix != null) parts.Add(header != null ? prefix + ":" : prefix);
            if (header != null) parts.Add(header);
            return $"[{string.Join(" ", parts)}] =" + (range != null ? " " + Concise(range.Value) : "");
        }

        private static string RangeLines(string[] codeLines, Range range)
        {
            var lines = new List<string>();
            var start = range.Start;
            var end = range.End;
            var indent = new string(' ', start.Line.ToString().Length + 1 + start.Character);
            var singleLine = start.Line == end.Line;
            lines.Add(indent + ">" + new string('-', singleLine ? end.Character - start.Character : codeLines[start.Line].Length - start.Character) + (singleLine ? "<" : ""));
            for (var line = start.Line; line <= end.Line; line++)
                lines.Add(codeLines[line].Length > 0 ? $"{line}| {codeLines[line]}" : $"{line}|");
            if (!singleLine) lines.Add(new string(' ', end.Line.ToString().Length + 2) + new string('-', end.Character) + "<");
            return string.Join("\n", lines);
        }

        private static string SerializeScope(string[] codeLines, ScopeRanges scope, int? scopeNumber)
        {
            if (scope.Targets.Count == 1) return SerializeTarget(codeLines, scope.Targets[0], scopeNumber, null, scope.Domain);
            var number = scopeNumber ?? 1;
            var parts = scope.Targets.Select((target, index) => SerializeTarget(codeLines, target, number, index + 1, null)).ToList();
            parts.Add("");
            parts.Add(Header("Domain", number, null, scope.Domain));
            parts.Add(RangeLines(codeLines, scope.Domain));
            return string.Join("\n", parts);
        }

        private static string SerializeContentOnly(string[] codeLines, ScopeRanges scope, int? scopeNumber) =>
            string.Join("\n", scope.Targets.SelectMany((target, index) => new[]
            {
                Header("Content", scopeNumber, scope.Targets.Count > 1 ? index + 1 : null, target.Content),
                RangeLines(codeLines, target.Content),
            }));

        private static string SerializeIteration(string[] codeLines, IterationScopeRanges scope, int? scopeNumber)
        {
            var lines = new List<string> { "" };
            var groupHeaders = scope.Ranges.All(range => scope.Domain.Equals(range));
            for (var index = 0; index < scope.Ranges.Count; index++)
            {
                if (!groupHeaders && index > 0) lines.Add("");
                lines.Add(Header("Content", scopeNumber, scope.Ranges.Count > 1 ? index + 1 : null, groupHeaders ? null : scope.Ranges[index]));
                if (!groupHeaders) lines.Add(RangeLines(codeLines, scope.Ranges[index]));
            }
            if (!groupHeaders) lines.Add("");
            lines.Add(Header("Domain", scopeNumber, null, scope.Domain));
            lines.Add(RangeLines(codeLines, scope.Domain));
            return string.Join("\n", lines);
        }

        private static string SerializeTarget(string[] codeLines, TargetRanges target, int? scopeNumber, int? targetNumber, Range? domain)
        {
            var lines = new List<string> { "" };
            var ranges = new List<(string Header, Range Range)> { ("Content", target.Content), ("Removal", target.Removal) };
            var groupDomain = domain != null && ranges.Any(item => item.Range.Equals(domain.Value));
            if (groupDomain) ranges.Add(("Domain", domain!.Value));

            var groups = new List<(List<string> Headers, Range Range)>();
            foreach (var (header, range) in ranges)
            {
                var existing = groups.FindIndex(group => group.Range.Equals(range));
                if (existing >= 0) groups[existing].Headers.Add(header);
                else groups.Add((new List<string> { header }, range));
            }
            for (var index = 0; index < groups.Count; index++)
            {
                if (index > 0) lines.Add("");
                var group = groups[index];
                for (var header = 0; header < group.Headers.Count; header++)
                    lines.Add(Header(group.Headers[header], scopeNumber, targetNumber, header == group.Headers.Count - 1 ? group.Range : null));
                lines.Add(RangeLines(codeLines, group.Range));
            }

            if (target.Prefix != null)
            {
                lines.Add("");
                lines.Add(Header("Prefix", scopeNumber, targetNumber, target.Prefix));
                lines.Add(RangeLines(codeLines, target.Prefix.Value));
            }
            if (target.LeadingDelimiter != null) lines.Add(Compact(codeLines, target.LeadingDelimiter, "Leading delimiter", scopeNumber, targetNumber));
            if (target.TrailingDelimiter != null) lines.Add(Compact(codeLines, target.TrailingDelimiter, "Trailing delimiter", scopeNumber, targetNumber));
            if (target.Interior != null)
                lines.AddRange(target.Interior.Select(interior => Compact(codeLines, interior, "Interior", scopeNumber, targetNumber)));
            if (target.Boundary != null)
                lines.AddRange(target.Boundary.Select((boundary, index) => Compact(codeLines, boundary, index == 0 ? "Boundary L" : "Boundary R", scopeNumber, targetNumber)));
            if (domain != null && !groupDomain)
            {
                lines.Add("");
                lines.Add(Header("Domain", scopeNumber, targetNumber, domain));
                lines.Add(RangeLines(codeLines, domain.Value));
            }
            lines.Add("\n" + Header("Insertion delimiter", scopeNumber, targetNumber) + " " + JsonString(target.InsertionDelimiter));
            return string.Join("\n", lines);
        }

        private static string Compact(string[] codeLines, TargetRanges target, string prefix, int? scopeNumber, int? targetNumber)
        {
            var lines = new List<string> { "" };
            if (target.Content.Equals(target.Removal))
            {
                lines.Add(Header(null, scopeNumber, targetNumber, target.Content, prefix));
                lines.Add(RangeLines(codeLines, target.Content));
            }
            else
            {
                lines.Add(Header("Content", scopeNumber, targetNumber, target.Content, prefix));
                lines.Add(RangeLines(codeLines, target.Content));
                lines.Add(Header("Removal", scopeNumber, targetNumber, target.Removal, prefix));
                lines.Add(RangeLines(codeLines, target.Removal));
            }
            return string.Join("\n", lines);
        }

        private static string JsonString(string value)
        {
            var builder = new StringBuilder("\"");
            foreach (var character in value)
            {
                switch (character)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default: builder.Append(character); break;
                }
            }
            return builder.Append('"').ToString();
        }
    }
}
