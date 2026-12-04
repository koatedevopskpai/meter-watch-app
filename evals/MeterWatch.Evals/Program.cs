using System.Globalization;
using MeterWatch.Evals;

var options = CliOptions.Parse(args);
if (options.ShowHelp)
{
    Console.WriteLine(CliOptions.Help);
    return 0;
}

var cases = EvalFiles.LoadCases(options.Cases);
if (cases.Count == 0)
{
    Console.Error.WriteLine($"No cases found in {options.Cases}.");
    return 2;
}

var results = new List<CaseResult>();
var recordings = new List<EvalRecording>();
var baseUrl = options.BaseUrl;
var models = "n/a";

try
{
    if (options.Mode == "replay")
    {
        var fixtures = EvalFiles.LoadRecordings(options.Fixtures);
        var missing = cases.Where(evalCase => !fixtures.ContainsKey(evalCase.Id)).ToList();

        if (missing.Count > 0)
        {
            Console.Error.WriteLine(
                $"No fixture for: {string.Join(", ", missing.Select(evalCase => evalCase.Id))}");
            return 2;
        }

        models = string.Join(
            ", ",
            cases.Select(evalCase => fixtures[evalCase.Id].Model).Distinct(StringComparer.Ordinal));

        foreach (var evalCase in cases)
        {
            var fixture = fixtures[evalCase.Id];
            results.Add(Scorer.Score(evalCase, fixture.Response, fixture.ToolResults ?? [], fixture.Oracle));
        }
    }
    else
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        http.Timeout = TimeSpan.FromSeconds(120);
        var runner = new LiveRunner(http, options.ApiKey);

        foreach (var evalCase in cases)
        {
            var (result, recording) = await runner.RunAsync(evalCase, CancellationToken.None);
            results.Add(result);
            recordings.Add(recording);

            if (!string.IsNullOrWhiteSpace(options.Record))
            {
                Directory.CreateDirectory(options.Record);
                var path = Path.Combine(options.Record, $"{evalCase.Id}.json");
                await File.WriteAllTextAsync(
                    path,
                    System.Text.Json.JsonSerializer.Serialize(recording, EvalJson.Options));
            }
        }

        models = string.Join(", ", recordings.Select(recording => recording.Model).Distinct(StringComparer.Ordinal));
    }
}
catch (EvalRunException exception)
{
    Console.Error.WriteLine(exception.Message);
    Console.Error.WriteLine("The chat endpoint was reachable but did not return a chat response. Check that");
    Console.Error.WriteLine("LlmChat:Enabled is true, a model key is set and the daily budget is not exhausted.");
    return 2;
}
catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException)
{
    Console.Error.WriteLine(exception.Message);
    return 2;
}

var commit = Environment.GetEnvironmentVariable("GITHUB_SHA") is { Length: >= 7 } sha
    ? sha[..7]
    : "unknown";

var reportPath = ReportWriter.Write(
    options.Out,
    options.Mode,
    baseUrl,
    commit,
    models,
    results,
    DateTimeOffset.UtcNow);

foreach (var result in results)
{
    var outcome = result.Passed ? "PASS" : "FAIL";
    Console.WriteLine(
        string.Create(
            CultureInfo.InvariantCulture,
            $"[{outcome}] {result.CaseId} - {result.NumbersGrounded}/{result.NumbersChecked} grounded, {result.ToolCalls} tools"));
    foreach (var failure in result.Failures)
    {
        Console.WriteLine($"       {failure.Name}: {failure.Detail}");
    }
}

var failed = results.Count(result => !result.Passed);
Console.WriteLine();
Console.WriteLine($"{(results.Count - failed)}/{results.Count} cases passed. Report: {reportPath}");
if (options.Mode == "live")
{
    var liveModels = recordings.Select(recording => recording.Model).Distinct(StringComparer.Ordinal);
    Console.WriteLine($"Model(s): {string.Join(", ", liveModels)}");
}

return failed == 0 ? 0 : 1;

internal sealed record CliOptions(
    string Mode,
    string Cases,
    string Fixtures,
    string BaseUrl,
    string? ApiKey,
    string Out,
    string? Record,
    bool ShowHelp)
{
    public const string Help = """
        Meter Watch eval harness

          --mode replay|live      replay (default) scores fixtures; live calls /api/mcp/chat
          --cases <dir>           case directory (default: Cases next to the binary)
          --fixtures <dir>        fixture directory (default: Fixtures next to the binary)
          --base-url <url>        live API base URL (default: http://127.0.0.1:5173)
          --api-key <key>         chat service key, sent as X-Api-Key
          --out <dir>             report directory (default: eval-report)
          --record <dir>          write one recording per case (live mode)
          --help                  show this text
        """;

    public static CliOptions Parse(string[] args)
    {
        var mode = "replay";
        var cases = EvalFiles.DefaultDirectory("Cases");
        var fixtures = EvalFiles.DefaultDirectory("Fixtures");
        var baseUrl = "http://127.0.0.1:5173";
        string? apiKey = null;
        var output = "eval-report";
        string? record = null;
        var help = false;

        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            string Next()
            {
                if (index + 1 >= args.Length)
                {
                    throw new InvalidOperationException($"Missing value for {arg}.");
                }

                return args[++index];
            }

            switch (arg)
            {
                case "--mode":
                    mode = Next();
                    break;
                case "--cases":
                    cases = Next();
                    break;
                case "--fixtures":
                    fixtures = Next();
                    break;
                case "--base-url":
                    baseUrl = Next();
                    break;
                case "--api-key":
                    apiKey = Next();
                    break;
                case "--out":
                    output = Next();
                    break;
                case "--record":
                    record = Next();
                    break;
                case "--help":
                case "-h":
                    help = true;
                    break;
                default:
                    throw new InvalidOperationException($"Unknown argument: {arg}");
            }
        }

        if (mode is not ("replay" or "live"))
        {
            throw new InvalidOperationException($"--mode must be replay or live, not '{mode}'.");
        }

        if (!baseUrl.EndsWith('/'))
        {
            baseUrl += "/";
        }

        return new CliOptions(mode, cases, fixtures, baseUrl, apiKey, output, record, help);
    }
}
