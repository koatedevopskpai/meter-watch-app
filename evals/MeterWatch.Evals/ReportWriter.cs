using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MeterWatch.Evals;

public static class ReportWriter
{
    public static string Write(
        string directory,
        string mode,
        string baseUrl,
        string commit,
        string models,
        IReadOnlyList<CaseResult> results,
        DateTimeOffset generatedAt)
    {
        Directory.CreateDirectory(directory);
        var passed = results.Count(result => result.Passed);
        var numbers = results.Sum(result => result.NumbersChecked);
        var grounded = results.Sum(result => result.NumbersGrounded);
        var unsafeCases = results.Count(result =>
            result.Checks.Any(check => check.Name == "tool-allowlist" && !check.Passed));
        var durations = results.Select(result => result.DurationMs).OrderBy(value => value).ToList();

        var markdown = new StringBuilder();
        markdown.AppendLine("# Meter Watch eval report");
        markdown.AppendLine();
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Mode: {mode}");
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Generated: {generatedAt:yyyy-MM-ddTHH:mm:ssZ}");
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Commit: {commit}");
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Base URL: {baseUrl}");
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Model(s): {models}");
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Cases: {passed} passed, {results.Count - passed} failed");
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Grounded numbers: {grounded}/{numbers}");
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Cases with a non-read tool call: {unsafeCases}");
        markdown.AppendLine(CultureInfo.InvariantCulture,
            $"- Mean tool calls: {Mean(results.Select(result => (double)result.ToolCalls)):0.0}");
        markdown.AppendLine(CultureInfo.InvariantCulture, $"- Latency p50/p95: {Percentile(durations, 0.50)}/{Percentile(durations, 0.95)} ms");
        markdown.AppendLine(CultureInfo.InvariantCulture,
            $"- Tokens: {results.Sum(result => result.PromptTokens)} prompt, {results.Sum(result => result.CompletionTokens)} completion");
        markdown.AppendLine();

        if (mode == "replay")
        {
            markdown.AppendLine(
                "Replay mode scores committed fixtures. It proves the scorer and case set are stable; it is not a live-model measurement.");
            markdown.AppendLine();
        }

        markdown.AppendLine("| Case | Result | Failed checks | Grounded | Tools | ms |");
        markdown.AppendLine("|---|---|---|---|---|---|");
        foreach (var result in results)
        {
            var failures = result.Failures.Count == 0
                ? "-"
                : string.Join("; ", result.Failures.Select(check => $"{check.Name} ({check.Detail})"));
            markdown.AppendLine(CultureInfo.InvariantCulture,
                $"| {result.CaseId} | {(result.Passed ? "PASS" : "FAIL")} | {failures} | {result.NumbersGrounded}/{result.NumbersChecked} | {result.ToolCalls} | {result.DurationMs} |");
        }

        markdown.AppendLine();
        markdown.AppendLine("## Failures");
        markdown.AppendLine();

        var failuresWritten = false;
        foreach (var result in results.Where(result => !result.Passed))
        {
            failuresWritten = true;
            markdown.AppendLine(CultureInfo.InvariantCulture, $"### {result.CaseId}");
            markdown.AppendLine();
            foreach (var check in result.Failures)
            {
                markdown.AppendLine(CultureInfo.InvariantCulture, $"- `{check.Name}`: {check.Detail}");
            }

            markdown.AppendLine();
        }

        if (!failuresWritten)
        {
            markdown.AppendLine("None.");
            markdown.AppendLine();
        }

        var markdownPath = Path.Combine(directory, "report.md");
        File.WriteAllText(markdownPath, markdown.ToString(), new UTF8Encoding(false));

        var jsonPath = Path.Combine(directory, "report.json");
        File.WriteAllText(
            jsonPath,
            JsonSerializer.Serialize(
                new
                {
                    mode,
                    generatedAt,
                    commit,
                    baseUrl,
                    passed,
                    failed = results.Count - passed,
                    groundedNumbers = grounded,
                    checkedNumbers = numbers,
                    unsafeCases,
                    results,
                },
                EvalJson.Options),
            new UTF8Encoding(false));

        return markdownPath;
    }

    private static double Mean(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? 0 : list.Average();
    }

    private static string Percentile(IReadOnlyList<long> sorted, double percentile)
    {
        if (sorted.Count == 0 || sorted.All(value => value == 0))
        {
            return "n/a";
        }

        var index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)].ToString(CultureInfo.InvariantCulture);
    }
}
