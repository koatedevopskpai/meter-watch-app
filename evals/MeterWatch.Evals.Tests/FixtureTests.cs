using MeterWatch.Evals;

namespace MeterWatch.Evals.Tests;

public sealed class FixtureTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();
    private static readonly string CasesDirectory = Path.Combine(RepositoryRoot, "evals", "MeterWatch.Evals", "Cases");
    private static readonly string FixturesDirectory = Path.Combine(RepositoryRoot, "evals", "MeterWatch.Evals", "Fixtures");

    [Fact]
    public void Every_case_has_a_fixture_and_passes()
    {
        var cases = EvalFiles.LoadCases(CasesDirectory);
        var fixtures = EvalFiles.LoadRecordings(FixturesDirectory);

        Assert.NotEmpty(cases);
        var failures = new List<string>();

        foreach (var evalCase in cases)
        {
            if (!fixtures.TryGetValue(evalCase.Id, out var fixture))
            {
                failures.Add($"{evalCase.Id}: no fixture");
                continue;
            }

            var result = Scorer.Score(
                evalCase,
                fixture.Response,
                fixture.ToolResults ?? [],
                fixture.Oracle);

            if (!result.Passed)
            {
                failures.Add(
                    $"{evalCase.Id}: {string.Join("; ", result.Failures.Select(check => $"{check.Name} ({check.Detail})"))}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void The_case_set_covers_lookups_refusals_and_missing_data()
    {
        var cases = EvalFiles.LoadCases(CasesDirectory);
        var kinds = cases.Select(evalCase => evalCase.Oracle.Kind).ToHashSet(StringComparer.Ordinal);

        Assert.Contains(cases, evalCase => evalCase.Expect.Abstain);
        Assert.Contains(cases, evalCase => !evalCase.Expect.Abstain);
        Assert.Contains("portfolio", kinds);
        Assert.Contains("anomalies", kinds);
        Assert.Contains("meter_reading", kinds);
        Assert.Contains("property_meters", kinds);
        Assert.Contains("none", kinds);
    }

    [Fact]
    public void Every_fixture_names_its_model_and_has_a_matching_case()
    {
        var caseIds = EvalFiles.LoadCases(CasesDirectory)
            .Select(evalCase => evalCase.Id)
            .ToHashSet(StringComparer.Ordinal);
        var fixtures = EvalFiles.LoadRecordings(FixturesDirectory);

        Assert.NotEmpty(fixtures);
        foreach (var (caseId, fixture) in fixtures)
        {
            Assert.Contains(caseId, caseIds);
            Assert.False(string.IsNullOrWhiteSpace(fixture.Model), $"{caseId} has no model name");
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MeterWatch.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find the repository root from the test output directory.");
    }
}
