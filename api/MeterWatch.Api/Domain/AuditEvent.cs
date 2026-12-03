namespace MeterWatch.Api.Domain;

/// <summary>
/// Append-only record of a consequential action. Tool calls and confirmed writes are recorded here
/// so the boundary is inspectable after the fact.
/// </summary>
public sealed class AuditEvent
{
    public Guid Id { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Who acted. This is an operator/service label, not an authenticated user identity.</summary>
    public required string Actor { get; set; }

    /// <summary>For example <c>mcp.tool.called</c> or <c>reading.created</c>.</summary>
    public required string Action { get; set; }

    public required string EntityType { get; set; }

    public Guid? EntityId { get; set; }

    public string? Before { get; set; }

    public string? After { get; set; }

    /// <summary>Proposal/request idempotency key. A unique index prevents duplicates; replay returns the original result.</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>Explorer, chat, web or seed.</summary>
    public required string Source { get; set; }

    public string? CorrelationId { get; set; }

    /// <summary>Structured detail such as tool name, argument hash, status and latency.</summary>
    public string? Details { get; set; }
}
