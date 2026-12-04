using System.Text.Json;
using MeterWatch.Api.Configuration;
using MeterWatch.Api.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
                        tool.Destructive,
                        tool.Idempotent,
                    }),
                    writesEnabled = gateway.WritesEnabled && gateway.ExplorerWritesEnabled,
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
            HttpContext context,
            McpGateway gateway,
            IOptions<FeatureOptions> features,
            IAuditWriter audit,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken) =>
        {
            if (!gateway.IsEnabled)
            {
                return McpUnavailable();
            }

            var identity = ServiceIdentity.Authenticate(context, features.Value.InvestigatorServiceKey);
            if (identity == ServiceIdentityResult.Invalid)
            {
                return Results.Json(
                    new { error = "unauthorized", detail = "A valid service key is required." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            JsonElement arguments;
            if (body.ValueKind == JsonValueKind.Object
                && body.TryGetProperty("arguments", out var argumentElement)
                && argumentElement.ValueKind == JsonValueKind.Object)
            {
                arguments = argumentElement;
            }
            else
            {
                using var empty = JsonDocument.Parse("{}");
                arguments = empty.RootElement.Clone();
            }

            var actor = identity == ServiceIdentityResult.Valid ? "investigator" : ActorFrom(context);
            var source = identity == ServiceIdentityResult.Valid ? "investigator" : "explorer";
            var correlationId = CorrelationIdFrom(context);
            var status = "error";
            string? errorCode = null;
            var durationMs = 0L;

            try
            {
                // The Explorer is a browser surface. Even when the API/MCP write path is enabled
                // for a private client, browser writes need a second explicit gate and, when
                // configured, the service key.
                if (name is "preview_reading" or "record_reading")
                {
                    if (!features.Value.WritesEnabled || !features.Value.ExplorerWritesEnabled)
                    {
                        status = "denied";
                        errorCode = "explorer_writes_disabled";
                        return Results.Json(
                            new
                            {
                                error = "tool_not_allowed",
                                detail = "Explorer writes are disabled in this environment.",
                            },
                            statusCode: StatusCodes.Status403Forbidden);
                    }

                    if (features.Value.RequireWriteKey
                        && !ApiKeyAuth.IsAuthorized(context, features.Value.WriteApiKey))
                    {
                        status = "denied";
                        errorCode = "unauthorized";
                        return Results.Json(
                            new { error = "unauthorized", detail = "A write service key is required." },
                            statusCode: StatusCodes.Status401Unauthorized);
                    }

                    if (RequestIdentity.IsProxyWriteRequest(context)
                        && !features.Value.ProxyWriteKeyEnabled)
                    {
                        status = "denied";
                        errorCode = "proxy_write_disabled";
                        return Results.Json(
                            new
                            {
                                error = "proxy_write_disabled",
                                detail = "Proxy-injected write keys are disabled in this environment.",
                            },
                            statusCode: StatusCodes.Status403Forbidden);
                    }
                }

                var result = await gateway.CallToolAsync(name, arguments, cancellationToken);
                durationMs = result.DurationMs;
                status = result.IsError ? "error" : "ok";
                errorCode = result.IsError ? "tool_error" : null;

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
                status = "denied";
                errorCode = "tool_not_allowed";
                return Results.Json(
                    new { error = "tool_not_allowed", detail = exception.Message },
                    statusCode: StatusCodes.Status403Forbidden);
            }
            catch (McpProtocolException exception)
            {
                status = "rejected";
                errorCode = "mcp_protocol_error";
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
                status = "unavailable";
                errorCode = "mcp_unavailable";
                return McpUnavailable(exception.Message);
            }
            catch (Exception exception)
            {
                status = "error";
                errorCode = "tool_failed";
                loggerFactory.CreateLogger("McpInvoke").LogError(exception, "MCP tool invocation failed.");
                return Results.Json(
                    new { error = "tool_failed", detail = "The tool call failed." },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
            finally
            {
                await AuditAsync(audit, new ToolCallAudit(
                    actor,
                    name,
                    arguments.GetRawText(),
                    status,
                    durationMs,
                    source,
                    correlationId,
                    errorCode), loggerFactory, cancellationToken);
            }
        });

        group.MapPost("/chat", async (
            JsonElement body,
            HttpContext context,
            LlmChatService chat,
            IOptions<FeatureOptions> features,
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

            if (features.Value.RequireChatKey
                && !ApiKeyAuth.IsAuthorized(context, features.Value.ChatApiKey))
            {
                return Results.Json(
                    new { error = "unauthorized", detail = "A chat service key is required." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            var messages = ChatRequestReader.ReadMessages(body);
            if (messages.Count == 0)
            {
                return Results.BadRequest(new
                {
                    error = "validation_failed",
                    detail = "messages are required and must not be empty.",
                });
            }

            try
            {
                var result = await chat.ChatAsync(
                    messages,
                    cancellationToken,
                    CorrelationIdFrom(context));

                return Results.Ok(new
                {
                    message = result.Message,
                    abstain = result.Abstain,
                    stopReason = result.StopReason.ToString().ToLowerInvariant(),
                    sources = result.Sources.Select(source => new
                    {
                        source.Tool,
                        source.EntityType,
                        source.EntityId,
                        source.Label,
                    }),
                    toolCalls = result.ToolCalls.Select(call => new
                    {
                        call.Name,
                        call.Arguments,
                        call.IsError,
                        call.DurationMs,
                        call.ErrorCode,
                    }),
                    usage = result.Usage,
                });
            }
            catch (ChatBudgetExhaustedException exception)
            {
                context.Response.Headers.RetryAfter = "60";
                return Results.Json(
                    new { error = "chat_budget_exhausted", detail = exception.Message },
                    statusCode: StatusCodes.Status429TooManyRequests);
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

    private static async Task AuditAsync(
        IAuditWriter audit,
        ToolCallAudit record,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            await audit.RecordToolCallAsync(record, cancellationToken);
        }
        catch (Exception exception)
        {
            loggerFactory.CreateLogger("McpAudit").LogWarning(exception, "Could not write the tool-call audit event.");
        }
    }

    private static string ActorFrom(HttpContext context) => "public-explorer";

    private static string CorrelationIdFrom(HttpContext context) => RequestIdentity.CorrelationId(context);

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
