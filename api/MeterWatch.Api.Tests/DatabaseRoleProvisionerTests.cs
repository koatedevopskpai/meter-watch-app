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
    public async Task Runtime_role_can_insert_audit_but_cannot_change_or_drop_it()
    {
        var database = $"role_{Guid.NewGuid():N}";
        var role = $"role_{Guid.NewGuid():N}";
        const string password = "TestRuntimePassword123";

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
                ["Seed:Enabled"] = "false",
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

            await ExecuteAsync(
                runtime,
                """
                INSERT INTO audit_events (id, occurred_at, actor, action, entity_type, source)
                VALUES (@id, now(), 'test', 'test', 'test', 'test')
                """,
                ("id", Guid.NewGuid()));

            await AssertDeniedAsync(runtime, "UPDATE audit_events SET actor = 'changed'");
            await AssertDeniedAsync(runtime, "DELETE FROM audit_events");
            await AssertDeniedAsync(runtime, "CREATE TABLE should_fail (id int)");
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
