using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MeterWatch.Api.Data;

/// <summary>
/// Prepares a private PostgreSQL server from inside the Container Apps network:
/// ensures the application database exists, applies migrations and optionally seeds.
/// </summary>
public static partial class DatabaseBootstrapper
{
    public static async Task RunAsync(
        IServiceProvider services,
        IConfiguration configuration,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString("MeterWatch")
            ?? throw new InvalidOperationException("ConnectionStrings:MeterWatch is required.");

        var target = new NpgsqlConnectionStringBuilder(connectionString);
        var database = target.Database ?? "meterwatch";

        if (!DatabaseNamePattern().IsMatch(database))
        {
            throw new InvalidOperationException(
                $"Database name '{database}' must contain only lowercase letters, digits and underscores.");
        }

        var adminBuilder = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" };

        await using (var connection = new NpgsqlConnection(adminBuilder.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken);

            await using var exists = new NpgsqlCommand(
                "select 1 from pg_database where datname = @name",
                connection);
            exists.Parameters.AddWithValue("name", database);

            var present = await exists.ExecuteScalarAsync(cancellationToken) is not null;
            if (!present)
            {
                LogCreatingDatabase(logger, database);
                await using var create = new NpgsqlCommand($"create database \"{database}\"", connection);
                await create.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MeterWatchDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        if (configuration.GetValue<bool>("Seed:Enabled"))
        {
            var seeded = await DemoDataSeeder.SeedAsync(
                db,
                services.GetRequiredService<TimeProvider>(),
                cancellationToken);
            LogSeedResult(logger, seeded ? "applied" : "already present");
        }

        var runtimeUser = configuration["Database:RuntimeUser"];
        var runtimePassword = configuration["Database:RuntimePassword"];
        if (!string.IsNullOrWhiteSpace(runtimeUser) && !string.IsNullOrWhiteSpace(runtimePassword))
        {
            await DatabaseRoleProvisioner.ProvisionAsync(
                db,
                runtimeUser,
                runtimePassword,
                database,
                cancellationToken);
            LogRuntimeRole(logger, runtimeUser);
        }

        LogDatabaseReady(logger, database);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Creating database {Database}.")]
    private static partial void LogCreatingDatabase(ILogger logger, string database);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo seed {Result}.")]
    private static partial void LogSeedResult(ILogger logger, string result);

    [LoggerMessage(Level = LogLevel.Information, Message = "Runtime database role {Role} provisioned.")]
    private static partial void LogRuntimeRole(ILogger logger, string role);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database {Database} is ready.")]
    private static partial void LogDatabaseReady(ILogger logger, string database);

    [GeneratedRegex("^[a-z0-9_]+$")]
    private static partial Regex DatabaseNamePattern();
}
