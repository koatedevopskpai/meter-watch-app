using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeterWatch.Api.Data;
using MeterWatch.Api.Domain;

namespace MeterWatch.Api.Mcp;

public sealed record ToolCallAudit(
    string Actor,
    string Tool,
    string ArgumentsJson,
    string Status,
    long DurationMs,
    string Source,
    string? CorrelationId,
    string? ErrorCode = null);

public interface IAuditWriter
{
    Task RecordToolCallAsync(ToolCallAudit record, CancellationToken cancellationToken);
}

/// <summary>Writes the per-call audit event. Never record raw secrets or full tool payloads here.</summary>
public sealed class DatabaseAuditWriter(MeterWatchDbContext db, TimeProvider clock) : IAuditWriter
{
    public async Task RecordToolCallAsync(ToolCallAudit record, CancellationToken cancellationToken)
    {
        var details = JsonSerializer.Serialize(new
        {
            tool = record.Tool,
            argumentHash = Hash(record.ArgumentsJson),
            status = record.Status,
            durationMs = record.DurationMs,
            errorCode = record.ErrorCode,
        });

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            OccurredAt = clock.GetUtcNow(),
            Actor = Truncate(record.Actor, 120),
            Action = "mcp.tool.called",
            EntityType = "mcp_tool",
            EntityId = null,
            Before = null,
            After = null,
            IdempotencyKey = null,
            Source = Truncate(record.Source, 32),
            CorrelationId = Truncate(record.CorrelationId, 120),
            Details = details,
        });

        await db.SaveChangesAsync(cancellationToken);
    }

    private static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "unknown";
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}

/// <summary>Used by unit tests that do not boot a database.</summary>
public sealed class NullAuditWriter : IAuditWriter
{
    public Task RecordToolCallAsync(ToolCallAudit record, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
