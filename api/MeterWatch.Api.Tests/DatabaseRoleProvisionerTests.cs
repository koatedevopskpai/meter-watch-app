using MeterWatch.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace MeterWatch.Api.Tests;

[Collection("api")]
public sealed class DatabaseRoleProvisionerTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Runtime_role_can_run_the_real_queries_and_cannot_tamper()
    {
        var database = $"role_{Guid.NewGuid():N}";
        var role = $"role_{Guid.NewGuid():N}";
        const string password = "TestRuntimePassword123";
        const string newPassword = "TestRuntimePassword456";

        var adminConnectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = database,
        }.ConnectionString;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<MeterWatchDbContext>(options => options.UseNpgsql(adminConnectionString));
        services.AddSingleton(TimeProvider.System);

        await using var provider = services.BuildServiceProvider();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MeterWatch"] = adminConnectionString,
                ["Seed:Enabled"] = "true",
            })
            .Build();

        try
        {
            await DatabaseBootstrapper.RunAsync(
                provider,
                configuration,
                NullLogger.Instance);

            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MeterWatchDbContext>();
                await DatabaseRoleProvisioner.ProvisionAsync(db, role, password, database);
            }

            var runtimeConnectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
            {
                Database = database,
                Username = role,
                Password = password,
            }.ConnectionString;

            await using var runtime = new NpgsqlConnection(runtimeConnectionString);
            await runtime.OpenAsync();

            // Real read paths.
            Assert.True(Convert.ToInt64(await ScalarAsync(runtime, "SELECT count(*) FROM properties")) >= 3);
            Assert.True(Convert.ToInt64(await ScalarAsync(runtime, "SELECT count(*) FROM meters")) >= 7);
            var meterId = (Guid)(await ScalarAsync(runtime, "SELECT id FROM meters ORDER BY serial_number LIMIT 1"))!;

            // The reading insert path.
            await ExecuteAsync(
                runtime,
                """
                INSERT INTO meter_readings (id, meter_id, reading_date, value, source, recorded_at)
                VALUES (@id, @meter, @date, @value, 1, now())
                """,
                ("id", Guid.NewGuid()),
                ("meter", meterId),
                ("date", new DateOnly(2025, 1, 15)),
                ("value", 10.123m));

            // The chat budget upsert path, twice.
            var budgetDay = new DateOnly(2025, 1, 15);
            for (var index = 0; index < 2; index++)
            {
                await ExecuteAsync(
                    runtime,
                    """
                    INSERT INTO chat_budget (day, used) VALUES (@day, 1)
                    ON CONFLICT (day) DO UPDATE SET used = chat_budget.used + 1
                    WHERE chat_budget.used < 50
                    """,
                    ("day", budgetDay));
            }

            Assert.Equal(2, Convert.ToInt32(await ScalarAsync(
                runtime,
                "SELECT used FROM chat_budget WHERE day = @day",
                ("day", budgetDay))));

            // The audit insert path, then the append-only boundary.
            await ExecuteAsync(
                runtime,
                """
                INSERT INTO audit_events (id, occurred_at, actor, action, entity_type, source)
                VALUES (@id, now(), 'test', 'test', 'test', 'test')
                """,
                ("id", Guid.NewGuid()));

            await AssertDeniedAsync(runtime, "UPDATE audit_events SET actor = 'changed'");
            await AssertDeniedAsync(runtime, "DELETE FROM audit_events");
            await AssertDeniedAsync(runtime, "UPDATE meter_readings SET value = 1");
            await AssertDeniedAsync(runtime, "DELETE FROM meter_readings");
            await AssertDeniedAsync(runtime, "CREATE TABLE should_fail (id int)");

            // Rerunning the provisioner resets the password and keeps the grants.
            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MeterWatchDbContext>();
                await DatabaseRoleProvisioner.ProvisionAsync(db, role, newPassword, database);
            }

            var newPasswordConnectionString = new NpgsqlConnectionStringBuilder(runtimeConnectionString)
            {
                Password = newPassword,
            }.ConnectionString;
            await using (var newPasswordConnection = new NpgsqlConnection(newPasswordConnectionString))
            {
                await newPasswordConnection.OpenAsync();
                Assert.Equal(1, Convert.ToInt32(await ScalarAsync(newPasswordConnection, "SELECT 1")));
            }

            var oldPasswordConnectionString = new NpgsqlConnectionStringBuilder(runtimeConnectionString)
            {
                Password = password,
            }.ConnectionString;
            await using (var oldPasswordConnection = new NpgsqlConnection(oldPasswordConnectionString))
            {
                var exception = await Assert.ThrowsAsync<PostgresException>(() => oldPasswordConnection.OpenAsync());
                Assert.Equal("28P01", exception.SqlState);
            }
        }
        finally
        {
            await CleanupAsync(database, role);
        }
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(
        NpgsqlConnection connection,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync();
    }

    private static async Task AssertDeniedAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal("42501", exception.SqlState);
    }

    private async Task CleanupAsync(string database, string role)
    {
        var quotedRole = new NpgsqlCommandBuilder().QuoteIdentifier(role);

        try
        {
            await using var connection = new NpgsqlConnection(
                new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
                {
                    Database = database,
                }.ConnectionString);
            await connection.OpenAsync();
            await ExecuteAsync(connection, $"DROP OWNED BY {quotedRole}");
        }
        catch
        {
            // The database may already be gone.
        }

        await DropDatabase(database);

        await using var postgresConnection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
            {
                Database = "postgres",
            }.ConnectionString);
        await postgresConnection.OpenAsync();
        await ExecuteAsync(postgresConnection, $"DROP ROLE IF EXISTS {quotedRole}");
    }

    private async Task DropDatabase(string database)
    {
        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
            {
                Database = "postgres",
            }.ConnectionString);
        await connection.OpenAsync();
        await ExecuteAsync(
            connection,
            $"DROP DATABASE IF EXISTS {new NpgsqlCommandBuilder().QuoteIdentifier(database)} WITH (FORCE)");
    }
}
