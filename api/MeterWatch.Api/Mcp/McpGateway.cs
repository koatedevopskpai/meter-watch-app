using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MeterWatch.Api.Mcp;

public sealed class McpUnavailableException(string message) : Exception(message);

public sealed class McpToolNotAllowedException(string tool) : Exception($"Tool '{tool}' is not allowed.");

public sealed class McpProtocolException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

public sealed record McpToolInfo(
    string Name,
    string Description,
    JsonElement InputSchema,
    JsonElement Annotations,
    bool ReadOnly);

public sealed record McpCallResult(
    string Tool,
    bool IsError,
    long DurationMs,
    JsonElement Result,
    JsonObject TranscriptRequest,
    JsonElement TranscriptResponse);

public sealed class McpGateway(HttpClient http, IConfiguration configuration)
{
    private static readonly HashSet<string> AllowedTools =
    [
        "list_properties",
        "get_property",
        "get_meter_readings",
        "find_abnormal_use",
        "get_portfolio_summary",
    ];

    private readonly string _serverUrl = configuration["Mcp:ServerUrl"] ?? "http://localhost:8081/mcp";
    private long _requestId;

    public bool IsEnabled => configuration.GetValue<bool>("Mcp:Enabled");

    public async Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken cancellationToken)
    {
        var response = await PostAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Interlocked.Increment(ref _requestId),
            ["method"] = "tools/list",
            ["params"] = new JsonObject(),
        }, cancellationToken);

        if (!response.TryGetProperty("result", out var result)
            || !result.TryGetProperty("tools", out var tools)
            || tools.ValueKind != JsonValueKind.Array)
        {
            throw new McpUnavailableException("The MCP server returned an invalid tools/list response.");
        }

        return tools.EnumerateArray()
            .Where(tool => tool.TryGetProperty("name", out var name)
                && name.ValueKind == JsonValueKind.String
                && AllowedTools.Contains(name.GetString()!))
            .Select(tool => new McpToolInfo(
                tool.GetProperty("name").GetString()!,
                tool.TryGetProperty("description", out var description)
                    ? description.GetString() ?? string.Empty
                    : string.Empty,
                tool.TryGetProperty("inputSchema", out var schema)
                    ? schema.Clone()
                    : JsonDocument.Parse("""{"type":"object"}""").RootElement.Clone(),
                tool.TryGetProperty("annotations", out var annotations)
                    ? annotations.Clone()
                    : JsonDocument.Parse("{}").RootElement.Clone(),
                !tool.TryGetProperty("annotations", out var annotation)
                    || !annotation.TryGetProperty("readOnlyHint", out var readOnly)
                    || readOnly.ValueKind != JsonValueKind.False))
            .ToList();
    }

    public async Task<McpCallResult> CallToolAsync(
        string tool,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        if (!AllowedTools.Contains(tool))
        {
            throw new McpToolNotAllowedException(tool);
        }

        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Interlocked.Increment(ref _requestId),
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = tool,
                ["arguments"] = arguments.ValueKind == JsonValueKind.Object
                    ? JsonNode.Parse(arguments.GetRawText())
                    : new JsonObject(),
            },
        };

        var started = System.Diagnostics.Stopwatch.StartNew();
        var response = await PostAsync(request, cancellationToken);
        started.Stop();

        if (response.TryGetProperty("error", out var error))
        {
            var code = error.TryGetProperty("code", out var codeElement)
                && codeElement.TryGetInt32(out var parsedCode)
                    ? parsedCode
                    : -32603;
            var message = error.TryGetProperty("message", out var errorMessage)
                ? errorMessage.GetString()
                : "The MCP server returned an error.";

            throw new McpProtocolException(code, message ?? "The MCP server returned an error.");
        }

        if (!response.TryGetProperty("result", out var result))
        {
            throw new McpUnavailableException("The MCP server returned no result.");
        }

        var isError = result.TryGetProperty("isError", out var isErrorElement)
            && isErrorElement.ValueKind == JsonValueKind.True;

        return new McpCallResult(
            tool,
            isError,
            started.ElapsedMilliseconds,
            result.Clone(),
            request,
            response.Clone());
    }

    private async Task<JsonElement> PostAsync(JsonObject request, CancellationToken cancellationToken)
    {
        using var content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(_serverUrl, content, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new McpUnavailableException($"The MCP server returned HTTP {(int)response.StatusCode}.");
        }

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw new McpUnavailableException("The MCP server returned an invalid JSON-RPC response.");
        }

        return body.Clone();
    }
}
