using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace TestProjectxUnit.Cursorless
{
    /// <summary>
    /// Treats the Cursorless recorded test fixtures as the specification. Every fixture is run;
    /// those needing unimplemented features are reported, not failed. Wrong output fails, and so
    /// does any fixture in the baseline that no longer passes.
    ///
    /// Fetch the fixtures with CursorlessVisualStudio/Get-CursorlessFixtures.ps1. After making more
    /// fixtures pass, set UPDATE_CURSORLESS_BASELINE=1 and run this test to record them.
    /// </summary>
    public class CursorlessFixtureConformanceTests
    {
        private const string BaselineFile = "CursorlessFixtureBaseline.txt";
        private readonly ITestOutputHelper output;

        public CursorlessFixtureConformanceTests(ITestOutputHelper output) => this.output = output;

        [Fact]
        public void RecordedFixtures_SupportedFixturesPassAndBaselineHolds()
        {
            var repository = FindRepository();
            var root = Environment.GetEnvironmentVariable("CURSORLESS_FIXTURES_DIR")
                ?? Path.Combine(repository, "CursorlessVisualStudio", ".cursorless-upstream", "resources", "fixtures", "recorded");
            if (!FixturesPresent(root)) return;
            var results = Directory.EnumerateFiles(root, "*.yml", SearchOption.AllDirectories)
                .Select(path => RecordedFixture.Run(root, path))
                .OrderBy(result => result.Name, StringComparer.Ordinal)
                .ToList();
            Check(repository, results, BaselineFile, "Cursorless recorded fixtures");
        }

        /// <summary>
        /// Upstream's scope tests: every scope of a type in a small snippet, with its exact content,
        /// removal, domain, and delimiter ranges. Run for C# (Roslyn) and plain text.
        /// </summary>
        [Fact]
        public void ScopeFixtures_SupportedFixturesPassAndBaselineHolds()
        {
            var repository = FindRepository();
            var upstream = Path.Combine(repository, "CursorlessVisualStudio", ".cursorless-upstream");
            var root = Path.Combine(upstream, "resources", "fixtures", "scopes");
            if (!FixturesPresent(root)) return;
            var facetSource = Path.Combine(upstream, "packages", "lib-common", "src", "scopeSupportFacets");
            var facets = ScopeFixture.ReadFacets(Path.Combine(facetSource, "scopeSupportFacetInfos.ts"));
            var plaintextFacets = ScopeFixture.ReadFacets(Path.Combine(facetSource, "PlaintextScopeSupportFacetInfos.ts"));
            var results = new[] { "csharp", "plaintext" }
                .SelectMany(language => Directory.EnumerateFiles(Path.Combine(root, language), "*.scope", SearchOption.AllDirectories)
                    .Select(path => ScopeFixture.Run(root, path, language == "plaintext" ? plaintextFacets : facets)))
                .OrderBy(result => result.Name, StringComparer.Ordinal)
                .ToList();
            Check(repository, results, ScopeBaselineFile, "Cursorless scope fixtures");
        }

        private const string ScopeBaselineFile = "CursorlessScopeFixtureBaseline.txt";

        private bool FixturesPresent(string root)
        {
            if (Directory.Exists(root)) return true;
            output.WriteLine($"Cursorless fixtures not found at {root}. Run CursorlessVisualStudio/Get-CursorlessFixtures.ps1.");
            Assert.True(Environment.GetEnvironmentVariable("CURSORLESS_FIXTURES_REQUIRED") != "1",
                "CURSORLESS_FIXTURES_REQUIRED is set but the fixtures are missing.");
            return false;
        }

        private void Check(string repository, List<FixtureResult> results, string baselineFile, string title)
        {
            var passed = results.Where(result => result.Outcome == FixtureOutcome.Passed).Select(result => result.Name).ToList();
            var failed = results.Where(result => result.Outcome == FixtureOutcome.Failed).ToList();

            var baselinePath = Path.Combine(repository, "CursorlessVisualStudio.Tests", "Cursorless", baselineFile);
            var baseline = File.Exists(baselinePath)
                ? File.ReadAllLines(baselinePath).Where(line => line.Length > 0 && !line.StartsWith('#')).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            if (Environment.GetEnvironmentVariable("UPDATE_CURSORLESS_BASELINE") == "1")
            {
                File.WriteAllLines(baselinePath, new[] { $"# {title} that the Visual Studio engine passes. Regenerate with UPDATE_CURSORLESS_BASELINE=1." }
                    .Concat(passed));
                baseline = passed.ToHashSet(StringComparer.Ordinal);
            }
            var regressed = baseline.Except(passed).OrderBy(name => name, StringComparer.Ordinal).ToList();
            var newlyPassing = passed.Except(baseline).ToList();

            output.WriteLine(Summary(results, newlyPassing.Count));
            var problems = new StringBuilder();
            foreach (var failure in failed)
                problems.AppendLine($"FAILED {failure.Name}\n{failure.Reason}\n");
            foreach (var name in regressed)
                problems.AppendLine($"REGRESSED {name}: in the baseline but no longer passes ({results.FirstOrDefault(r => r.Name == name)?.Outcome.ToString() ?? "missing"}).");
            Assert.True(problems.Length == 0, problems.ToString());
        }

        private static string Summary(IReadOnlyList<FixtureResult> results, int newlyPassing)
        {
            var text = new StringBuilder();
            text.AppendLine($"Cursorless fixtures: {results.Count}");
            foreach (var group in results.GroupBy(result => result.Outcome).OrderBy(group => group.Key))
                text.AppendLine($"  {group.Key}: {group.Count()}");
            text.AppendLine($"  Passing but not yet in the baseline: {newlyPassing}");
            text.AppendLine("Most common reasons a fixture is not supported:");
            foreach (var group in results.Where(result => result.Outcome == FixtureOutcome.NotSupported)
                .GroupBy(result => result.Reason).OrderByDescending(group => group.Count()).Take(15))
                text.AppendLine($"  {group.Count(),5}  {group.Key}");
            text.AppendLine("Most common reasons a fixture is out of scope:");
            foreach (var group in results.Where(result => result.Outcome == FixtureOutcome.OutOfScope)
                .GroupBy(result => result.Reason).OrderByDescending(group => group.Count()).Take(10))
                text.AppendLine($"  {group.Count(),5}  {group.Key}");
            return text.ToString();
        }

        private static string FindRepository()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "CursorlessVisualStudio"))
                    && Directory.Exists(Path.Combine(directory.FullName, "CursorlessVisualStudio.Tests")))
                    return directory.FullName;
            }
            throw new DirectoryNotFoundException("Could not find the repository root from the test output folder.");
        }
    }
}
