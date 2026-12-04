using MeterWatch.Api.Data;
using MeterWatch.Api.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace MeterWatch.Api.Tests;

[Collection("api")]
public sealed class DatabaseChatRequestBudgetTests(PostgresFixture postgres)
{
    private static readonly DateOnly Day = new(1999, 1, 1);

    [Fact]
    public async Task The_daily_budget_is_shared_and_fails_closed()
    {
        await using var db = CreateDb();
        await DeleteRowAsync(db);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LlmChat:DailyRequestBudget"] = "2",
            })
            .Build();
        var clock = new TestTimeProvider(new DateTimeOffset(1999, 1, 1, 12, 0, 0, TimeSpan.Zero));

        var first = new DatabaseChatRequestBudget(db, configuration, clock);
        await first.ReserveAsync(CancellationToken.None);
        await first.ReserveAsync(CancellationToken.None);

        var exception = await Assert.ThrowsAsync<ChatBudgetExhaustedException>(() =>
            first.ReserveAsync(CancellationToken.None));
        Assert.Contains("budget", exception.Message);

        await using var secondDb = CreateDb();
        var second = new DatabaseChatRequestBudget(secondDb, configuration, clock);
        await Assert.ThrowsAsync<ChatBudgetExhaustedException>(() =>
            second.ReserveAsync(CancellationToken.None));

        var used = await secondDb.ChatBudgetDays
            .Where(row => row.Day == Day)
            .Select(row => row.Used)
            .SingleAsync();
        Assert.Equal(2, used);

        await DeleteRowAsync(secondDb);
    }

    private MeterWatchDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<MeterWatchDbContext>()
            .UseNpgsql(postgres.ConnectionString)
            .Options;
        return new MeterWatchDbContext(options);
    }

    private static Task DeleteRowAsync(MeterWatchDbContext db)
    {
        return db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM chat_budget WHERE day = {Day}");
    }
}
