using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MeterWatch.Api.Data;

/// <summary>
/// Provisions the least-privilege runtime login. Runs only from the bootstrap job, using the
/// admin connection.
/// </summary>
public static partial class DatabaseRoleProvisioner
{
    public static async Task ProvisionAsync(
        MeterWatchDbContext db,
        string runtimeUser,
        string runtimePassword,
        string database,
        CancellationToken cancellationToken = default)
    {
        if (!RuntimeUserPattern().IsMatch(runtimeUser))
        {
            throw new InvalidOperationException(
                $"Runtime user '{runtimeUser}' must contain only lowercase letters, digits and underscores.");
        }

        if (!DatabaseNamePattern().IsMatch(database))
        {
            throw new InvalidOperationException(
                $"Database name '{database}' must contain only lowercase letters, digits and underscores.");
        }

        if (string.IsNullOrWhiteSpace(runtimePassword))
        {
            throw new InvalidOperationException("Database:RuntimePassword is required.");
        }

        var commandBuilder = new NpgsqlCommandBuilder();
        var role = commandBuilder.QuoteIdentifier(runtimeUser);
        var databaseName = commandBuilder.QuoteIdentifier(database);
        var password = await db.Database
            .SqlQueryRaw<string>("""SELECT quote_literal({0}) AS "Value" """, runtimePassword)
            .SingleAsync(cancellationToken);

        var exists = await db.Database
            .SqlQueryRaw<int>("""SELECT 1 AS "Value" FROM pg_roles WHERE rolname = {0}""", runtimeUser)
            .AnyAsync(cancellationToken);

        if (!exists)
        {
            await db.Database.ExecuteSqlRawAsync(
                $"CREATE ROLE {role} LOGIN PASSWORD {password}",
                cancellationToken);
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync(
                $"ALTER ROLE {role} PASSWORD {password}",
                cancellationToken);
        }

        var grants = $"""
            GRANT CONNECT ON DATABASE {databaseName} TO {role};
            GRANT USAGE ON SCHEMA public TO {role};
            GRANT SELECT ON properties, meters, meter_readings, audit_events, chat_budget TO {role};
            GRANT INSERT ON meter_readings TO {role};
            GRANT INSERT ON audit_events TO {role};
            GRANT INSERT, UPDATE ON chat_budget TO {role};
            REVOKE UPDATE, DELETE ON audit_events FROM {role};
            """;

        await db.Database.ExecuteSqlRawAsync(grants, cancellationToken);
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]*$")]
    private static partial Regex RuntimeUserPattern();

    [GeneratedRegex("^[a-z0-9_]+$")]
    private static partial Regex DatabaseNamePattern();
}
