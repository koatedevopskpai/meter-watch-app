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

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<JsonNode?> HandleAsync(JsonElement request, CancellationToken cancellationToken)
    {
        if (request.ValueKind != JsonValueKind.Object
            || !request.TryGetProperty("method", out var methodElement)
            || methodElement.ValueKind != JsonValueKind.String)
        {
            return Error(null, -32600, "Invalid JSON-RPC request.");
        }

        var method = methodElement.GetString()!;
        var id = request.TryGetProperty("id", out var idElement) ? JsonNode.Parse(idElement.GetRawText()) : null;

        try
        {
            switch (method)
            {
                case "initialize":
                    return Response(id, new JsonObject
                    {
                        ["protocolVersion"] = ProtocolVersion,
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                        ["serverInfo"] = new JsonObject
                        {
                            ["name"] = ServerName,
                            ["version"] = ServerVersion,
                        },
                        ["instructions"] = "Read-only Meter Watch property, meter, reading and anomaly tools.",
                    });

                case "notifications/initialized":
                    return null;

                case "ping":
                    return Response(id, new JsonObject());

                case "tools/list":
                    return Response(id, new JsonObject
                    {
                        ["tools"] = new JsonArray(tools.Descriptors.Select(ToToolNode).ToArray()),
                    });

                case "tools/call":
                    return await CallToolAsync(id, request, cancellationToken);

                default:
                    return Error(id, -32601, $"Method '{method}' was not found.");
            }
        }
        catch (Exception exception)
        {
            return Error(id, -32603, exception.Message);
        }
    }

    private async Task<JsonNode?> CallToolAsync(JsonNode? id, JsonElement request, CancellationToken cancellationToken)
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

        try
        {
            var result = await tools.CallAsync(name, arguments, cancellationToken);
            var text = JsonSerializer.Serialize(result, JsonOptions);
            var structured = JsonSerializer.SerializeToNode(result, JsonOptions);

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
        catch (Exception exception)
        {
            return Response(id, new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = exception.Message,
                }),
                ["isError"] = true,
            });
        }
    }

    private static JsonObject ToToolNode(ToolDescriptor tool)
    {
        return new JsonObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["inputSchema"] = tool.InputSchema.DeepClone(),
            ["annotations"] = new JsonObject
            {
                ["readOnlyHint"] = tool.ReadOnly,
                ["destructiveHint"] = false,
                ["idempotentHint"] = true,
                ["openWorldHint"] = false,
            },
        };
    }

    private static JsonObject Response(JsonNode? id, JsonNode result)
    {
        return new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = result,
        };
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
