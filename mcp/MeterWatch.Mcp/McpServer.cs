using System.Text.Json;
using System.Text.Json.Nodes;

namespace MeterWatch.Mcp;

/// <summary>
/// Minimal MCP JSON-RPC server surface. The same dispatcher is used by the stdio transport
/// and the internal HTTP transport used by the API gateway.
/// </summary>
public sealed class McpServer(McpTools tools)
{
    public const string ProtocolVersion = "2025-06-18";
    public const string ServerName = "meter-watch";
    public const string ServerVersion = "0.1.0";

    private static readonly string[] SupportedProtocolVersions =
    [
        ProtocolVersion,
        "2025-03-26",
        "2024-11-05",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<JsonNode?> HandleAsync(
        JsonElement request,
        CancellationToken cancellationToken,
        string auditSource = "stdio",
        bool auditToolCalls = true)
    {
        if (request.ValueKind != JsonValueKind.Object
            || !request.TryGetProperty("method", out var methodElement)
            || methodElement.ValueKind != JsonValueKind.String)
        {
            return Error(null, -32600, "Invalid JSON-RPC request.");
        }

        var method = methodElement.GetString()!;

        // JSON-RPC notifications have no id and must never receive a response.
        if (!request.TryGetProperty("id", out var idElement))
        {
            return null;
        }

        var id = JsonNode.Parse(idElement.GetRawText())!;

        try
        {
            switch (method)
            {
                case "initialize":
                    return Response(id, new JsonObject
                    {
                        ["protocolVersion"] = NegotiateVersion(request),
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                        ["serverInfo"] = new JsonObject
                        {
                            ["name"] = ServerName,
                            ["version"] = ServerVersion,
                        },
                        ["instructions"] = "Read-only Meter Watch property, meter, reading and anomaly tools.",
                    });

                case "notifications/initialized":
                case "notifications/cancelled":
                    return null;

                case "ping":
                    return Response(id, new JsonObject());

                case "tools/list":
                    return Response(id, new JsonObject
                    {
                        ["tools"] = new JsonArray(tools.Descriptors.Select(ToToolNode).ToArray()),
                    });

                case "tools/call":
                    return await CallToolAsync(id, request, cancellationToken, auditSource, auditToolCalls);

                default:
                    return Error(id, -32601, $"Method '{method}' was not found.");
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"MCP request '{method}' failed: {exception}");
            return Error(id, -32603, "Internal error.");
        }
    }

    private async Task<JsonNode> CallToolAsync(
        JsonNode id,
        JsonElement request,
        CancellationToken cancellationToken,
        string auditSource,
        bool auditToolCalls)
    {
        if (!request.TryGetProperty("params", out var parameters)
            || !parameters.TryGetProperty("name", out var nameElement)
            || nameElement.ValueKind != JsonValueKind.String)
        {
            return Error(id, -32602, "tools/call requires params.name.");
        }

        var name = nameElement.GetString()!;
        var arguments = parameters.TryGetProperty("arguments", out var argumentElement)
            ? argumentElement
            : default;

        if (arguments.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object))
        {
            return Error(id, -32602, "tools/call params.arguments must be an object.");
        }

        try
        {
            var result = await tools.CallAsync(
                name,
                arguments,
                cancellationToken,
                auditToolCalls,
                auditSource);
            var structured = JsonSerializer.SerializeToNode(result, JsonOptions);
            var text = BuildSummary(name, structured);

            return Response(id, new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text,
                }),
                ["structuredContent"] = structured,
                ["isError"] = false,
            });
        }
        catch (McpInvalidParamsException exception)
        {
            return Error(id, -32602, exception.Message);
        }
        catch (McpApiException exception)
        {
            Console.Error.WriteLine($"MCP tool '{name}' API failure: {exception.Code} HTTP {exception.StatusCode}");
            var detail = exception.Code == "api_unavailable"
                ? "The Meter Watch API is unavailable. Try again shortly."
                : exception.Message;
            return ToolError(id, exception.Code, detail);
        }
        catch (McpUpstreamException exception)
        {
            Console.Error.WriteLine($"MCP tool '{name}' upstream failure: {exception}");
            return ToolError(id, "api_unavailable", "The Meter Watch API is unavailable. Try again shortly.");
        }
        catch (KeyNotFoundException exception)
        {
            return ToolError(id, "not_found", exception.Message);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"MCP tool '{name}' failed: {exception}");
            return ToolError(id, "tool_failed", "The tool failed. Try a narrower request.");
        }
    }

    private static string NegotiateVersion(JsonElement request)
    {
        if (request.TryGetProperty("params", out var parameters)
            && parameters.TryGetProperty("protocolVersion", out var versionElement)
            && versionElement.ValueKind == JsonValueKind.String)
        {
            var requested = versionElement.GetString();
            if (requested is not null && SupportedProtocolVersions.Contains(requested))
            {
                return requested;
            }
        }

        return ProtocolVersion;
    }

    private static string BuildSummary(string name, JsonNode? structured)
    {
        if (structured is JsonObject result)
        {
            if (result["count"] is JsonValue count)
            {
                return $"{name} returned {count.ToJsonString()} result(s).";
            }

            if (result["properties"] is JsonValue properties && result["anomalies"] is JsonValue anomalies)
            {
                return $"{name}: {properties.ToJsonString()} properties, {anomalies.ToJsonString()} anomalies.";
            }
        }

        return $"{name} completed.";
    }

    private static JsonObject ToToolNode(ToolDescriptor tool)
    {
        return new JsonObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["inputSchema"] = tool.InputSchema.DeepClone(),
            ["outputSchema"] = tool.OutputSchema.DeepClone(),
            ["annotations"] = new JsonObject
            {
                ["readOnlyHint"] = tool.ReadOnly,
                ["destructiveHint"] = tool.Destructive,
                ["idempotentHint"] = tool.Idempotent,
                ["openWorldHint"] = false,
            },
        };
    }

    private static JsonObject Response(JsonNode id, JsonNode result)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result,
        };
    }

    private static JsonObject ToolError(JsonNode id, string code, string message)
    {
        return Response(id, new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject
            {
                ["type"] = "text",
                ["text"] = message,
            }),
            ["structuredContent"] = new JsonObject
            {
                ["errorCode"] = code,
                ["detail"] = message,
            },
            ["isError"] = true,
        });
    }

    private static JsonObject Error(JsonNode? id, int code, string message)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
            },
        };
    }
}
