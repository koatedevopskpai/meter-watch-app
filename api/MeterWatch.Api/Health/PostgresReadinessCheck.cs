using Microsoft.Extensions.Diagnostics.HealthChecks;
using MeterWatch.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace MeterWatch.Api.Health;

/// <summary>Readiness check that proves the API can reach PostgreSQL, not just that the process is up.</summary>
public sealed class PostgresReadinessCheck(IServiceScopeFactory scopeFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MeterWatchDbContext>();

        try
        {
            var canConnect = await db.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? HealthCheckResult.Healthy("PostgreSQL is reachable.")
                : HealthCheckResult.Unhealthy("PostgreSQL did not accept a connection.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL readiness check failed.", ex);
        }
    }
}
