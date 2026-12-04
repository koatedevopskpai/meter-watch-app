using MeterWatch.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace MeterWatch.Api.Mcp;

public interface IChatRequestBudget
{
    Task ReserveAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Per-process daily request budget. Used by unit tests and as a fallback when no shared store is
/// configured. The database-backed implementation is the production path.
/// </summary>
public sealed class InMemoryChatRequestBudget(IConfiguration configuration, TimeProvider? clock = null)
    : IChatRequestBudget
{
    private readonly int _limit = configuration.GetValue("LlmChat:DailyRequestBudget", 50);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _lock = new();
    private DateOnly _day = DateOnly.FromDateTime((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
    private int _used;

    public Task ReserveAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_lock)
        {
            var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
            if (today != _day)
            {
                _day = today;
                _used = 0;
            }

            if (_used >= _limit)
            {
                throw new ChatBudgetExhaustedException("The daily chat budget has been reached.");
            }

            _used++;
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Shared daily budget. The upsert increments only while the limit has not been reached, so two
/// replicas cannot both spend the last request.
/// </summary>
public sealed class DatabaseChatRequestBudget(
    MeterWatchDbContext db,
    IConfiguration configuration,
    TimeProvider clock) : IChatRequestBudget
{
    private readonly int _limit = configuration.GetValue("LlmChat:DailyRequestBudget", 50);

    public async Task ReserveAsync(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        var rows = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO chat_budget (day, used) VALUES ({today}, 1)
            ON CONFLICT (day) DO UPDATE SET used = chat_budget.used + 1
            WHERE chat_budget.used < {_limit}
            """, cancellationToken);

        if (rows == 0)
        {
            throw new ChatBudgetExhaustedException("The daily chat budget has been reached.");
        }
    }
}
