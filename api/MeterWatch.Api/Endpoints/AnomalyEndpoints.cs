using MeterWatch.Api.Configuration;
using MeterWatch.Api.Contracts;
using MeterWatch.Api.Data;
using MeterWatch.Api.Domain;
using MeterWatch.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MeterWatch.Api.Endpoints;

public static class AnomalyEndpoints
{
    public static IEndpointRouteBuilder MapAnomalyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/anomalies", async Task<IResult> (
                Guid? propertyId,
                UtilityType? utility,
                int? limit,
                decimal? threshold,
                IOptions<AnomalyOptions> anomalyOptions,
                MeterWatchDbContext db,
                CancellationToken cancellationToken) =>
            {
                var effectiveThreshold = threshold ?? anomalyOptions.Value.ThresholdPercent / 100m;

                if (effectiveThreshold <= 0m || effectiveThreshold >= 5m)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["threshold"] = ["Threshold must be greater than 0 and less than 5 (for example 0.2 for 20%)."],
                    });
                }

                var metersQuery = db.Meters
                    .AsNoTracking()
                    .Include(m => m.Property)
                    .Include(m => m.Readings
                        .OrderByDescending(r => r.ReadingDate)
                        .Take(AnomalyDetector.BaselineWindow + 1))
                    .AsSplitQuery();

                if (propertyId is not null)
                {
                    metersQuery = metersQuery.Where(m => m.PropertyId == propertyId);
                }

                if (utility is not null)
                {
                    metersQuery = metersQuery.Where(m => m.UtilityType == utility);
                }

                var meters = await metersQuery.ToListAsync(cancellationToken);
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

                var resultLimit = Math.Clamp(limit ?? 50, 1, 100);
                return TypedResults.Ok(anomalies
                    .OrderByDescending(a => a.ChangePercent)
                    .ThenBy(a => a.SerialNumber)
                    .Take(resultLimit)
                    .ToList());
            })
            .WithTags("Anomalies")
            .WithName("ListAnomalies")
            .WithSummary("List meters whose latest reading is above their trailing three-period average.");
        return app;
    }
}
