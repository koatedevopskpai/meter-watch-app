using System.Text.Json;
using MeterWatch.Api.Data;
using MeterWatch.Api.Mcp;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MeterWatch.Api.Tests;

[Collection("api")]
public sealed class DatabaseAuditWriterTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_tool_call_writes_one_audit_event_with_a_hash_not_the_raw_arguments()
    {
        var options = new DbContextOptionsBuilder<MeterWatchDbContext>()
            .UseNpgsql(postgres.ConnectionString)
            .Options;
        await using var db = new MeterWatchDbContext(options);
        var writer = new DatabaseAuditWriter(db, TimeProvider.System);

        await writer.RecordToolCallAsync(
            new ToolCallAudit(
                "public-explorer",
                "find_abnormal_use",
                """{"utility":"Water"}""",
                "ok",
                42,
                "explorer",
                "test-correlation"),
            CancellationToken.None);

        var entry = await db.AuditEvents
            .AsNoTracking()
            .Where(item => item.CorrelationId == "test-correlation")
            .SingleAsync();

        Assert.Equal("mcp.tool.called", entry.Action);
        Assert.Equal("mcp_tool", entry.EntityType);
        Assert.Equal("public-explorer", entry.Actor);
        Assert.Equal("explorer", entry.Source);
        Assert.NotNull(entry.Details);

        using var details = JsonDocument.Parse(entry.Details);
        Assert.Equal("find_abnormal_use", details.RootElement.GetProperty("tool").GetString());
        Assert.Equal("ok", details.RootElement.GetProperty("status").GetString());
        Assert.Equal(42, details.RootElement.GetProperty("durationMs").GetInt64());
        Assert.DoesNotContain("Water", entry.Details);
        Assert.Equal(64, details.RootElement.GetProperty("argumentHash").GetString()!.Length);

        await db.AuditEvents
            .Where(item => item.CorrelationId == "test-correlation")
            .ExecuteDeleteAsync();
    }
}
