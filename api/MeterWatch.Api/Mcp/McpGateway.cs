using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;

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
    JsonElement OutputSchema,
    JsonElement Annotations,
    bool ReadOnly,
    bool Destructive = false,
    bool Idempotent = true);

public sealed record McpCallResult(
    string Tool,
    bool IsError,
    long DurationMs,
    JsonElement Result,
    JsonObject TranscriptRequest,
    JsonElement TranscriptResponse);

public sealed class McpGateway(HttpClient http, IConfiguration configuration, IMemoryCache cache)
{
    private const string ToolsCacheKey = "mcp:tools";
    private const string SessionCacheKey = "mcp:session";
    private const string ClientProtocolVersion = "2025-06-18";

    private static readonly HashSet<string> SupportedProtocolVersions =
    [
        ClientProtocolVersion,
        "2025-03-26",
        "2024-11-05",
    ];

    // The server's readOnlyHint is necessary but not sufficient. Keep a fixed second gate so a
    // mislabelled tool cannot become callable.
    private static readonly HashSet<string> AllowedReadToolNames =
    [
        "list_properties",
        "get_property",
        "get_meter_readings",
        "find_abnormal_use",
        "get_portfolio_summary",
    ];

    private static readonly HashSet<string> AllowedWriteToolNames =
    [
        "preview_reading",
        "record_reading",
    ];

    private static readonly SemaphoreSlim InitLock = new(1, 1);

    private readonly string _serverUrl = configuration["Mcp:ServerUrl"] ?? "http://localhost:8081/mcp";
    private readonly bool _writesEnabled = configuration.GetValue<bool>("Features:WritesEnabled");
    private readonly bool _explorerWritesEnabled = configuration.GetValue<bool>("Features:ExplorerWritesEnabled");
    private long _requestId;

    public bool IsEnabled => configuration.GetValue<bool>("Mcp:Enabled");

    public bool WritesEnabled => _writesEnabled;

    public bool ExplorerWritesEnabled => _explorerWritesEnabled;

    /// <summary>The five read tools the chat loop is allowed to expose and execute.</summary>
    public static bool IsReadTool(string name) => AllowedReadToolNames.Contains(name);

    public string? ServerProtocolVersion =>
        cache.TryGetValue(SessionCacheKey, out string? version) ? version : null;

    public async Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(ToolsCacheKey, out IReadOnlyList<McpToolInfo>? cached) && cached is not null)
        {
            return cached;
        }

        await EnsureInitializedAsync(cancellationToken);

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

        var allowed = tools.EnumerateArray()
            .Where(tool => IsAllowed(tool, _writesEnabled, _explorerWritesEnabled))
            .Select(tool => new McpToolInfo(
                tool.GetProperty("name").GetString()!,
                tool.TryGetProperty("description", out var description)
                    ? description.GetString() ?? string.Empty
                    : string.Empty,
                tool.TryGetProperty("inputSchema", out var schema)
                    ? schema.Clone()
                    : JsonDocument.Parse("""{"type":"object"}""").RootElement.Clone(),
                tool.TryGetProperty("outputSchema", out var outputSchema)
                    ? outputSchema.Clone()
                    : JsonDocument.Parse("{}").RootElement.Clone(),
                tool.TryGetProperty("annotations", out var annotations)
                    ? annotations.Clone()
                    : JsonDocument.Parse("{}").RootElement.Clone(),
                IsReadOnly(tool),
                IsDestructive(tool),
                IsIdempotent(tool)))
            .ToList();

        cache.Set(ToolsCacheKey, allowed, TimeSpan.FromSeconds(60));
        return allowed;
    }

    public async Task<McpCallResult> CallToolAsync(
        string tool,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var tools = await ListToolsAsync(cancellationToken);
        if (!tools.Any(candidate => string.Equals(candidate.Name, tool, StringComparison.Ordinal)))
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

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(SessionCacheKey, out string? _))
        {
            return;
        }

        await InitLock.WaitAsync(cancellationToken);
        try
        {
            if (cache.TryGetValue(SessionCacheKey, out string? _))
            {
                return;
            }

            var response = await PostAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = Interlocked.Increment(ref _requestId),
                ["method"] = "initialize",
                ["params"] = new JsonObject
                {
                    ["protocolVersion"] = ClientProtocolVersion,
                    ["capabilities"] = new JsonObject(),
                    ["clientInfo"] = new JsonObject
                    {
                        ["name"] = "meter-watch-api",
                        ["version"] = "1.0.0",
                    },
                },
            }, cancellationToken);

            if (!response.TryGetProperty("result", out var result)
                || !result.TryGetProperty("protocolVersion", out var versionElement)
                || versionElement.ValueKind != JsonValueKind.String)
            {
                throw new McpUnavailableException("The MCP server returned an invalid initialize response.");
            }

            var version = versionElement.GetString()!;
            if (!SupportedProtocolVersions.Contains(version))
            {
                throw new McpUnavailableException($"The MCP server negotiated unsupported version '{version}'.");
            }

            await PostNotificationAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "notifications/initialized",
            }, cancellationToken);

            cache.Set(SessionCacheKey, version, TimeSpan.FromMinutes(10));
        }
        finally
        {
            InitLock.Release();
        }
    }

    private async Task PostNotificationAsync(JsonObject notification, CancellationToken cancellationToken)
    {
        using var content = new StringContent(notification.ToJsonString(), Encoding.UTF8, "application/json");
        using var message = new HttpRequestMessage(HttpMethod.Post, _serverUrl)
        {
            Content = content,
        };
        message.Headers.TryAddWithoutValidation("X-Mcp-Gateway", "true");

        using var response = await http.SendAsync(message, cancellationToken);
        if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.Accepted or HttpStatusCode.NoContent))
        {
            throw new McpUnavailableException($"The MCP server rejected the notification with HTTP {(int)response.StatusCode}.");
        }
    }

    private async Task<JsonElement> PostAsync(JsonObject request, CancellationToken cancellationToken)
    {
        using var content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json");
        using var message = new HttpRequestMessage(HttpMethod.Post, _serverUrl)
        {
            Content = content,
        };
        message.Headers.TryAddWithoutValidation("X-Mcp-Gateway", "true");

        using var response = await http.SendAsync(message, cancellationToken);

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

    private static bool IsAllowed(JsonElement tool, bool writesEnabled, bool explorerWritesEnabled)
    {
        if (!tool.TryGetProperty("name", out var nameElement)
            || nameElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var name = nameElement.GetString()!;
        if (AllowedReadToolNames.Contains(name))
        {
            return IsReadOnly(tool);
        }

        if (!writesEnabled || !explorerWritesEnabled || !AllowedWriteToolNames.Contains(name))
        {
            return false;
        }

        // Preview is read-only; record must be explicitly destructive.
        return name == "preview_reading" ? IsReadOnly(tool) : IsDestructive(tool);
    }

    private static bool IsReadOnly(JsonElement tool)
    {
        return GetAnnotation(tool, "readOnlyHint") == JsonValueKind.True;
    }

    private static bool IsDestructive(JsonElement tool)
    {
        return GetAnnotation(tool, "destructiveHint") == JsonValueKind.True;
    }

    private static bool IsIdempotent(JsonElement tool)
    {
        return GetAnnotation(tool, "idempotentHint") != JsonValueKind.False;
    }

    private static JsonValueKind GetAnnotation(JsonElement tool, string name)
    {
        return tool.TryGetProperty("annotations", out var annotations)
            && annotations.ValueKind == JsonValueKind.Object
            && annotations.TryGetProperty(name, out var value)
                ? value.ValueKind
                : JsonValueKind.Undefined;
    }
}
