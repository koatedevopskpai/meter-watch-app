using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace MeterWatch.Api.Mcp;

public static class McpEndpoints
{
    public static IEndpointRouteBuilder MapMcpEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/mcp").RequireRateLimiting("mcp");

        group.MapGet("/tools", async (
            McpGateway gateway,
            IConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            if (!gateway.IsEnabled)
            {
                return McpUnavailable();
            }

            try
            {
                var tools = await gateway.ListToolsAsync(cancellationToken);
                return Results.Ok(new
                {
                    server = new
                    {
                        name = "meter-watch",
                        version = "0.1.0",
                        transport = "internal-json-rpc",
                        protocolVersion = gateway.ServerProtocolVersion,
                    },
                    tools = tools.Select(tool => new
                    {
                        tool.Name,
                        tool.Description,
                        inputSchema = tool.InputSchema,
                        outputSchema = tool.OutputSchema,
                        tool.Annotations,
                        available = true,
                        tool.ReadOnly,
                    }),
                    writesEnabled = configuration.GetValue<bool>("Features:WritesEnabled"),
                    chatEnabled = LlmChatService.IsEnabled(configuration),
                });
            }
            catch (McpUnavailableException exception)
            {
                return McpUnavailable(exception.Message);
            }
        });

        group.MapPost("/tools/{name}/invoke", async (
            string name,
            JsonElement body,
            McpGateway gateway,
            CancellationToken cancellationToken) =>
        {
            if (!gateway.IsEnabled)
            {
                return McpUnavailable();
            }

            var arguments = body.ValueKind == JsonValueKind.Object
                && body.TryGetProperty("arguments", out var argumentElement)
                && argumentElement.ValueKind == JsonValueKind.Object
                    ? argumentElement
                    : JsonDocument.Parse("{}").RootElement;

            try
            {
                var result = await gateway.CallToolAsync(name, arguments, cancellationToken);
                return Results.Ok(new
                {
                    tool = result.Tool,
                    isError = result.IsError,
                    durationMs = result.DurationMs,
                    result = result.Result,
                    transcript = new
                    {
                        request = result.TranscriptRequest,
                        response = result.TranscriptResponse,
                    },
                });
            }
            catch (McpToolNotAllowedException exception)
            {
                return Results.Json(
                    new { error = "tool_not_allowed", detail = exception.Message },
                    statusCode: StatusCodes.Status403Forbidden);
            }
            catch (McpProtocolException exception)
            {
                return Results.Json(
                    new
                    {
                        error = "mcp_protocol_error",
                        code = exception.Code,
                        detail = exception.Message,
                    },
                    statusCode: StatusCodes.Status400BadRequest);
            }
            catch (McpUnavailableException exception)
            {
                return McpUnavailable(exception.Message);
            }
        });

        group.MapPost("/chat", async (
            JsonElement body,
            LlmChatService chat,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            if (!LlmChatService.IsEnabled(configuration))
            {
                return Results.Json(
                    new { error = "chat_disabled", detail = "Chat is private mode only." },
                    statusCode: StatusCodes.Status404NotFound);
            }

            if (body.ValueKind != JsonValueKind.Object
                || !body.TryGetProperty("messages", out var messagesElement)
                || messagesElement.ValueKind != JsonValueKind.Array
                || messagesElement.GetArrayLength() == 0)
            {
                return Results.BadRequest(new { error = "validation_failed", detail = "messages are required." });
            }

            var messages = messagesElement.EnumerateArray()
                .Take(8)
                .Select(message => new LlmChatMessage(
                    message.TryGetProperty("role", out var role) ? role.GetString() ?? "user" : "user",
                    message.TryGetProperty("content", out var content) ? content.GetString() ?? string.Empty : string.Empty))
                .Where(message => !string.IsNullOrWhiteSpace(message.Content))
                .ToList();

            if (messages.Count == 0)
            {
                return Results.BadRequest(new { error = "validation_failed", detail = "messages are empty." });
            }

            try
            {
                var result = await chat.ChatAsync(messages, cancellationToken);
                return Results.Ok(new
                {
                    message = result.Message,
                    toolCalls = result.ToolCalls.Select(call => new
                    {
                        call.Name,
                        call.Arguments,
                        call.IsError,
                        call.DurationMs,
                    }),
                    usage = result.Usage,
                });
            }
            catch (LlmUnavailableException exception)
            {
                return Results.Json(
                    new { error = "llm_unavailable", detail = exception.Message },
                    statusCode: StatusCodes.Status502BadGateway);
            }
            catch (Exception exception)
            {
                loggerFactory.CreateLogger("McpChat").LogError(exception, "Chat failed.");
                return Results.Json(
                    new { error = "llm_unavailable", detail = "The chat request failed." },
                    statusCode: StatusCodes.Status502BadGateway);
            }
        });

        return app;
    }

    private static IResult McpUnavailable(string? detail = null)
    {
        return Results.Json(
            new
            {
                error = "mcp_unavailable",
                detail = detail ?? "The MCP sidecar is not available.",
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}
