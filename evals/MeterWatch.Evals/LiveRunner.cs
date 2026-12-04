using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace MeterWatch.Evals;

public sealed class EvalRunException(string message) : Exception(message);

public sealed class LiveRunner(HttpClient http, string? apiKey)
{
    public async Task<(CaseResult Result, EvalRecording Recording)> RunAsync(
        EvalCase evalCase,
        CancellationToken cancellationToken)
    {
        var oracle = await new OracleClient(http).ResolveAsync(evalCase, cancellationToken);
        var stopwatch = Stopwatch.StartNew();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/chat")
        {
            Content = JsonContent.Create(new
            {
                messages = new[] { new { role = "user", content = evalCase.Question } },
            }),
        };
        AddApiKey(request);

        using var response = await http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        stopwatch.Stop();

        if (!response.IsSuccessStatusCode)
        {
            throw new EvalRunException(
                $"{evalCase.Id}: POST /api/mcp/chat returned {(int)response.StatusCode}: {body}");
        }

        var chat = JsonSerializer.Deserialize<ChatResponse>(body, EvalJson.Options)
            ?? throw new EvalRunException($"{evalCase.Id}: chat response was empty.");

        var toolResults = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var call in chat.ToolCalls ?? [])
        {
            var key = call.Name;
            var suffix = 2;
            while (toolResults.ContainsKey(key))
            {
                key = $"{call.Name}#{suffix++}";
            }

            toolResults[key] = await InvokeToolAsync(call, cancellationToken);
        }

        var result = Scorer.Score(evalCase, chat, toolResults, oracle, stopwatch.ElapsedMilliseconds);
        var recording = new EvalRecording(
            evalCase.Id,
            DateTimeOffset.UtcNow,
            chat.Usage?.Model ?? "unknown",
            oracle,
            chat,
            toolResults);

        return (result, recording);
    }

    private async Task<JsonElement> InvokeToolAsync(ChatToolCall call, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/mcp/tools/{call.Name}/invoke")
        {
            Content = JsonContent.Create(new { arguments = call.Arguments }),
        };
        AddApiKey(request);

        using var response = await http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return JsonDocument.Parse(
                JsonSerializer.Serialize(new { error = (int)response.StatusCode, detail = body })).RootElement.Clone();
        }

        using var document = JsonDocument.Parse(body);
        return document.RootElement.TryGetProperty("result", out var result)
            ? result.Clone()
            : document.RootElement.Clone();
    }

    private void AddApiKey(HttpRequestMessage request)
    {
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
        }
    }
}
