using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MeterWatch.Api.Mcp;

public sealed class LlmUnavailableException(string message) : Exception(message);

public sealed record LlmChatMessage(string Role, string Content);

public sealed record LlmToolTrace(
    string Name,
    JsonElement Arguments,
    bool IsError,
    long DurationMs);

public sealed record LlmUsage(int PromptTokens, int CompletionTokens, string Model);

public sealed record LlmChatResult(
    string Message,
    IReadOnlyList<LlmToolTrace> ToolCalls,
    LlmUsage Usage);

public sealed class LlmChatService(HttpClient http, IConfiguration configuration, McpGateway gateway)
{
    private static readonly object BudgetLock = new();
    private static DateOnly _budgetDay = DateOnly.FromDateTime(DateTime.UtcNow);
    private static int _budgetUsed;

    private readonly string _baseUrl = (configuration["LlmChat:BaseUrl"] ?? "https://api.openai.com/v1").TrimEnd('/');
    private readonly string _apiKey = configuration["LlmChat:ApiKey"] ?? string.Empty;
    private readonly string _model = configuration["LlmChat:Model"] ?? "gpt-4o-mini";
    private readonly string _apiKeyHeader = configuration["LlmChat:ApiKeyHeader"] ?? "Authorization";
    private readonly string _apiKeyPrefix = configuration["LlmChat:ApiKeyPrefix"] ?? "Bearer ";
    private readonly int _maxToolCalls = configuration.GetValue("LlmChat:MaxToolCalls", 6);
    private readonly int _maxOutputTokens = configuration.GetValue("LlmChat:MaxOutputTokens", 800);
    private readonly int _dailyRequestBudget = configuration.GetValue("LlmChat:DailyRequestBudget", 50);
    private readonly int _maxToolResultBytes = configuration.GetValue("LlmChat:MaxToolResultBytes", 8000);

    public static bool IsEnabled(IConfiguration configuration)
    {
        return configuration.GetValue<bool>("LlmChat:Enabled")
            && !string.IsNullOrWhiteSpace(configuration["LlmChat:ApiKey"]);
    }

    public async Task<LlmChatResult> ChatAsync(
        IReadOnlyList<LlmChatMessage> messages,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            throw new LlmUnavailableException("Chat is not configured.");
        }

        ReserveBudget();

        var tools = await gateway.ListToolsAsync(cancellationToken);
        var toolDefinitions = new JsonArray(tools.Select(tool => (JsonNode)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["parameters"] = JsonNode.Parse(tool.InputSchema.GetRawText()),
            },
        }).ToArray());

        var conversation = new JsonArray
        {
            new JsonObject
            {
                ["role"] = "system",
                ["content"] =
                    "You are the Meter Watch assistant for property managers. Use the read-only tools to answer. "
                    + "Never claim to create or change a reading. If a tool returns an error, say so. "
                    + "Quote the numbers the tools return and keep the answer under 200 words.",
            },
        };

        foreach (var message in messages.TakeLast(8))
        {
            conversation.Add(new JsonObject
            {
                ["role"] = message.Role == "assistant" ? "assistant" : "user",
                ["content"] = message.Content.Length > 2000 ? message.Content[..2000] : message.Content,
            });
        }

        var traces = new List<LlmToolTrace>();
        var promptTokens = 0;
        var completionTokens = 0;

        for (var turn = 0; turn <= _maxToolCalls; turn++)
        {
            var payload = new JsonObject
            {
                ["model"] = _model,
                ["messages"] = conversation.DeepClone(),
                ["temperature"] = 0.2,
                ["max_tokens"] = _maxOutputTokens,
                ["tools"] = toolDefinitions.DeepClone(),
                ["tool_choice"] = "auto",
            };

            var response = await PostAsync(payload, cancellationToken);
            var usage = response.TryGetProperty("usage", out var usageElement) ? usageElement : default;
            if (usage.ValueKind == JsonValueKind.Object)
            {
                promptTokens += usage.TryGetProperty("prompt_tokens", out var prompt) ? prompt.GetInt32() : 0;
                completionTokens += usage.TryGetProperty("completion_tokens", out var completion) ? completion.GetInt32() : 0;
            }

            if (!response.TryGetProperty("choices", out var choices)
                || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                throw new LlmUnavailableException("The model returned no choices.");
            }

            var message = choices[0].GetProperty("message");
            var toolCalls = message.TryGetProperty("tool_calls", out var calls)
                && calls.ValueKind == JsonValueKind.Array
                    ? calls
                    : default;

            if (toolCalls.ValueKind != JsonValueKind.Array || toolCalls.GetArrayLength() == 0)
            {
                var content = message.TryGetProperty("content", out var contentElement)
                    ? contentElement.GetString()
                    : null;
                return new LlmChatResult(
                    content ?? "I could not produce an answer from the available data.",
                    traces,
                    new LlmUsage(promptTokens, completionTokens, _model));
            }

            conversation.Add(JsonNode.Parse(message.GetRawText()));

            foreach (var call in toolCalls.EnumerateArray())
            {
                var callId = call.TryGetProperty("id", out var id) ? id.GetString() ?? string.Empty : string.Empty;
                var function = call.GetProperty("function");
                var name = function.GetProperty("name").GetString() ?? string.Empty;
                var rawArguments = function.TryGetProperty("arguments", out var argumentsElement)
                    ? argumentsElement.GetString() ?? "{}"
                    : "{}";

                var isError = false;
                var content = string.Empty;
                var durationMs = 0L;
                JsonElement parsedArguments = default;

                try
                {
                    using var argumentsDocument = JsonDocument.Parse(rawArguments);
                    parsedArguments = argumentsDocument.RootElement.Clone();
                    var result = await gateway.CallToolAsync(name, parsedArguments, cancellationToken);
                    durationMs = result.DurationMs;
                    isError = result.IsError;
                    content = BuildToolContent(result.Result, _maxToolResultBytes);
                }
                catch (Exception exception)
                {
                    isError = true;
                    content = exception.Message;
                }

                conversation.Add(new JsonObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = callId,
                    ["content"] = content,
                });

                traces.Add(new LlmToolTrace(name, parsedArguments, isError, durationMs));
            }
        }

        return new LlmChatResult(
            "I reached the tool-call limit before I could finish. Try a narrower question.",
            traces,
            new LlmUsage(promptTokens, completionTokens, _model));
    }

    private static string BuildToolContent(JsonElement result, int maxLength)
    {
        string text;
        if (result.TryGetProperty("structuredContent", out var structured))
        {
            text = structured.GetRawText();
        }
        else if (result.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.Array)
        {
            text = string.Join("\n", content.EnumerateArray()
                .Select(item => item.TryGetProperty("text", out var value) ? value.GetString() : null)
                .Where(value => value is not null));
        }
        else
        {
            text = result.GetRawText();
        }

        return text.Length <= maxLength
            ? text
            : text[..maxLength] + "\n...[truncated]";
    }

    private async Task<JsonElement> PostAsync(JsonObject payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/chat/completions")
        {
            Content = JsonContent.Create(payload),
        };

        if (string.Equals(_apiKeyHeader, "api-key", StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.TryAddWithoutValidation("api-key", _apiKey);
        }
        else
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(_apiKeyPrefix.Trim(), _apiKey);
        }

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new LlmUnavailableException($"The model endpoint returned HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        return body.Clone();
    }

    private void ReserveBudget()
    {
        lock (BudgetLock)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (today != _budgetDay)
            {
                _budgetDay = today;
                _budgetUsed = 0;
            }

            if (_budgetUsed >= _dailyRequestBudget)
            {
                throw new LlmUnavailableException("The daily chat budget has been reached.");
            }

            _budgetUsed++;
        }
    }
}
