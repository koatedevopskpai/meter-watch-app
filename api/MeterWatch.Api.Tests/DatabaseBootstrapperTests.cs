using MeterWatch.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace MeterWatch.Api.Tests;

[Collection("api")]
public sealed class DatabaseBootstrapperTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Bootstrap_creates_the_database_migrates_and_seeds()
    {
        var database = $"bootstrap_{Guid.NewGuid():N}";
        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = database,
        }.ConnectionString;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<MeterWatchDbContext>(options => options.UseNpgsql(connectionString));
        services.AddSingleton(TimeProvider.System);

        await using var provider = services.BuildServiceProvider();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MeterWatch"] = connectionString,
                ["Seed:Enabled"] = "true",
            })
            .Build();

        try
        {
            await DatabaseBootstrapper.RunAsync(
                provider,
                configuration,
                NullLogger.Instance);

            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MeterWatchDbContext>();

            Assert.Equal(3, await db.Properties.CountAsync());
            Assert.Equal(7, await db.Meters.CountAsync());
            Assert.Equal(84, await db.Readings.CountAsync());
        }
        finally
        {
            await DropDatabase(database);
        }
    }

    private async Task DropDatabase(string database)
    {
        var adminConnectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = "postgres",
        }.ConnectionString;

        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync();

        await using var drop = new NpgsqlCommand(
            $"drop database if exists \"{database}\" with (force)",
            connection);
        await drop.ExecuteNonQueryAsync();
    }
}
