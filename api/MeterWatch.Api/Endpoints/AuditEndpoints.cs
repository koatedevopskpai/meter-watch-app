using System.Text.Json;
using MeterWatch.Api.Configuration;
using MeterWatch.Api.Contracts;
using MeterWatch.Api.Data;
using MeterWatch.Api.Mcp;
using MeterWatch.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MeterWatch.Api.Endpoints;

public static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/audit/tool-calls", async (
                ToolCallAuditRequest request,
                HttpContext context,
                IOptions<FeatureOptions> features,
                IAuditWriter audit,
                CancellationToken cancellationToken) =>
            {
                // The sidecar reports direct stdio/HTTP tool calls here. The public demo keeps this
                // private; the Explorer gateway audits in-process instead.
                if (!features.Value.WritesEnabled && !features.Value.RequireWriteKey)
                {
                    return Results.NotFound();
                }

                if (features.Value.RequireWriteKey
                    && !ApiKeyAuth.IsAuthorized(context, features.Value.WriteApiKey))
                {
                    return Results.Json(
                        new { error = "unauthorized", detail = "A write service key is required." },
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                if (string.IsNullOrWhiteSpace(request.Tool) || string.IsNullOrWhiteSpace(request.Source))
                {
                    return Results.BadRequest(new
                    {
                        error = "validation_failed",
                        detail = "tool and source are required.",
                    });
                }

                await audit.RecordToolCallAsync(
                    new ToolCallAudit(
                        RequestIdentity.ClientLabel(context),
                        request.Tool,
                        request.ArgumentsJson ?? "{}",
                        request.Status ?? "unknown",
                        request.DurationMs,
                        request.Source,
                        RequestIdentity.CorrelationId(context),
                        request.ErrorCode),
                    cancellationToken);

                return Results.Accepted();
            })
            .WithTags("Audit")
            .WithName("RecordToolCallAudit")
            .WithSummary("Record a direct MCP tool call from the sidecar. Private/operator surface.");

        app.MapGet("/api/audit/events", async (
                Guid? entityId,
                string? action,
                int? limit,
                HttpContext context,
                IOptions<FeatureOptions> features,
                MeterWatchDbContext db,
                CancellationToken cancellationToken) =>
            {
                // Audit is a private/operator surface. It is not exposed by the public read-only demo.
                if (!features.Value.WritesEnabled && !features.Value.RequireWriteKey)
                {
                    return Results.NotFound();
                }

                if (features.Value.RequireWriteKey
                    && !ApiKeyAuth.IsAuthorized(context, features.Value.WriteApiKey))
                {
                    return Results.Json(
                        new { error = "unauthorized", detail = "A write service key is required." },
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                var query = db.AuditEvents.AsNoTracking();

                if (entityId is not null)
                {
                    query = query.Where(entry => entry.EntityId == entityId);
                }

                if (!string.IsNullOrWhiteSpace(action))
                {
                    query = query.Where(entry => entry.Action == action);
                }

                var rows = await query
                    .OrderByDescending(entry => entry.OccurredAt)
                    .Take(Math.Clamp(limit ?? 50, 1, 100))
                    .ToListAsync(cancellationToken);

                return Results.Ok(rows.Select(entry => new
                {
                    entry.Id,
                    entry.OccurredAt,
                    entry.Actor,
                    entry.Action,
                    entry.EntityType,
                    entry.EntityId,
                    before = ParseJson(entry.Before),
                    after = ParseJson(entry.After),
                    entry.IdempotencyKey,
                    entry.Source,
                    entry.CorrelationId,
                    details = ParseJson(entry.Details),
                }));
            })
            .WithTags("Audit")
            .WithName("ListAuditEvents")
            .WithSummary("List capped audit events. Private/operator surface; requires the write key when configured.");

        return app;
    }

    private static JsonElement? ParseJson(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
