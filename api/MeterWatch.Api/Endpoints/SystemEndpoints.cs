using MeterWatch.Api.Configuration;
using MeterWatch.Api.Contracts;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace MeterWatch.Api.Endpoints;

public static class SystemEndpoints
{
    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/", () => TypedResults.Ok(new
        {
            name = "Meter Watch API",
            version = "1.0.0",
            docs = "/swagger",
        }))
        .ExcludeFromDescription();

        app.MapGet("/api/config", (
                    IOptions<FeatureOptions> features,
                    IOptions<AnomalyOptions> anomaly,
                    IHostEnvironment environment) =>
                TypedResults.Ok(new AppConfigDto(
                    features.Value.WritesEnabled,
                    environment.EnvironmentName,
                    anomaly.Value.ThresholdPercent)))
            .WithTags("System")
            .WithName("GetAppConfig")
            .WithSummary("Expose non-secret client configuration such as whether writes are enabled.");

        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("live"),
            ResponseWriter = WriteHealthResponse,
        }).ExcludeFromDescription();

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = registration => registration.Tags.Contains("ready"),
            ResponseWriter = WriteHealthResponse,
        }).ExcludeFromDescription();

        return app;
    }

    private static Task WriteHealthResponse(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";

        return context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.Status.ToString()),
            durationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
        });
    }
}
