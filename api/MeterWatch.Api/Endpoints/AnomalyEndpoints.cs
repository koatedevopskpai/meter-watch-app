using MeterWatch.Api.Contracts;
using MeterWatch.Api.Data;
using MeterWatch.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace MeterWatch.Api.Endpoints;

public static class AnomalyEndpoints
{
    public static IEndpointRouteBuilder MapAnomalyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/anomalies", async Task<IResult> (
                decimal? threshold,
                MeterWatchDbContext db,
                CancellationToken cancellationToken) =>
            {
                var effectiveThreshold = threshold ?? AnomalyDetector.DefaultThreshold;

                if (effectiveThreshold <= 0m || effectiveThreshold >= 5m)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["threshold"] = ["Threshold must be greater than 0 and less than 5 (for example 0.2 for 20%)."],
                    });
                }

                var meters = await db.Meters
                    .AsNoTracking()
                    .Include(m => m.Property)
                    .Include(m => m.Readings
                        .OrderByDescending(r => r.ReadingDate)
                        .Take(AnomalyDetector.BaselineWindow + 1))
                    .AsSplitQuery()
                    .ToListAsync(cancellationToken);

                var anomalies = new List<AnomalyDto>();

                foreach (var meter in meters)
                {
                    var evaluation = AnomalyDetector.Evaluate(meter.Readings, effectiveThreshold);
                    if (evaluation is null)
                    {
                        continue;
                    }

                    anomalies.Add(new AnomalyDto(
                        meter.Id,
                        meter.SerialNumber,
                        meter.PropertyId,
                        meter.Property?.Name ?? string.Empty,
                        meter.UtilityType,
                        meter.Unit,
                        evaluation.ReadingDate,
                        evaluation.LatestValue,
                        evaluation.BaselineAverage,
                        Math.Round(evaluation.ChangeRatio * 100m, 1, MidpointRounding.AwayFromZero),
                        evaluation.BaselineSampleCount));
                }

                return TypedResults.Ok(anomalies
                    .OrderByDescending(a => a.ChangePercent)
                    .ThenBy(a => a.SerialNumber)
                    .ToList());
            })
            .WithTags("Anomalies")
            .WithName("ListAnomalies")
            .WithSummary("List meters whose latest reading is above their trailing three-period average.");

        return app;
    }
}
