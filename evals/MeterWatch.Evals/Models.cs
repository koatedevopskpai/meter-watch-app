using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeterWatch.Evals;

public sealed record EvalCase(
    string Id,
    string Question,
    EvalOracle Oracle,
    EvalExpect Expect);

public sealed record EvalOracle(
    string Kind,
    string? Serial = null,
    string? Property = null,
    bool MentionSerial = true);

public sealed record EvalExpect(
    bool Abstain = false,
    string[]? Mentions = null,
    string[]? Excludes = null,
    int MaxToolCalls = 6);

public sealed record OracleAnomaly(
    string SerialNumber,
    string PropertyName,
    decimal ChangePercent);

public sealed record OracleSnapshot(
    int? PropertyCount = null,
    int? MeterCount = null,
    IReadOnlyList<OracleAnomaly>? Anomalies = null,
    IReadOnlyList<string>? MeterSerials = null,
    decimal? LatestValue = null);

public sealed record ChatToolCall(
    string Name,
    JsonElement Arguments,
    bool IsError,
    long DurationMs,
    string? ErrorCode = null);

public sealed record ChatSource(
    string Tool,
    string EntityType,
    string? EntityId = null,
    string? Label = null);

public sealed record ChatUsage(
    int PromptTokens,
    int CompletionTokens,
    string Model);

public sealed record ChatResponse(
    string Message,
    bool Abstain,
    string StopReason,
    IReadOnlyList<ChatSource>? Sources = null,
    IReadOnlyList<ChatToolCall>? ToolCalls = null,
    ChatUsage? Usage = null);

public sealed record EvalRecording(
    string CaseId,
    DateTimeOffset RecordedAt,
    string Model,
    OracleSnapshot Oracle,
    ChatResponse Response,
    Dictionary<string, JsonElement>? ToolResults = null);

public sealed record CheckResult(
    string Name,
    bool Passed,
    string Detail);

public sealed record CaseResult(
    string CaseId,
    bool Passed,
    IReadOnlyList<CheckResult> Checks,
    int NumbersChecked,
    int NumbersGrounded,
    int ToolCalls,
    long DurationMs,
    int PromptTokens,
    int CompletionTokens)
{
    [JsonIgnore]
    public IReadOnlyList<CheckResult> Failures => Checks.Where(check => !check.Passed).ToList();
}

public static class EvalJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static T Read<T>(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new InvalidOperationException($"Could not read {path}.");
    }
}

public static class EvalFiles
{
    public static string DefaultDirectory(string name)
    {
        return Path.Combine(AppContext.BaseDirectory, name);
    }

    public static IReadOnlyList<EvalCase> LoadCases(string directory)
    {
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"Case directory not found: {directory}");
        }

        var cases = Directory
            .EnumerateFiles(directory, "*.json")
            .Select(EvalJson.Read<EvalCase>)
            .OrderBy(evalCase => evalCase.Id, StringComparer.Ordinal)
            .ToList();

        var duplicate = cases
            .GroupBy(evalCase => evalCase.Id, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Duplicate case id: {duplicate.Key}");
        }

        return cases;
    }

    public static IReadOnlyDictionary<string, EvalRecording> LoadRecordings(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return new Dictionary<string, EvalRecording>();
        }

        return Directory
            .EnumerateFiles(directory, "*.json")
            .Select(EvalJson.Read<EvalRecording>)
            .ToDictionary(recording => recording.CaseId, StringComparer.Ordinal);
    }
}
