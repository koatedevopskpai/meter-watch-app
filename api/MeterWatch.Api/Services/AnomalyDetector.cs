using MeterWatch.Api.Domain;

namespace MeterWatch.Api.Services;

/// <summary>
/// Result of comparing a meter's latest reading with its trailing baseline.
/// </summary>
public sealed record AnomalyEvaluation(
    DateOnly ReadingDate,
    decimal LatestValue,
    decimal BaselineAverage,
    decimal ChangeRatio,
    int BaselineSampleCount);

/// <summary>
/// Flags a reading when it is more than a configurable percentage above the average of the
/// previous three readings for the same meter. Deliberately simple, deterministic and unit-tested;
/// a real deployment would swap in seasonal or weather-normalised models behind the same seam.
/// </summary>
public static class AnomalyDetector
{
    public const int BaselineWindow = 3;

    public const decimal DefaultThreshold = 0.20m;

    public static AnomalyEvaluation? Evaluate(
        IReadOnlyList<MeterReading> readings,
        decimal threshold = DefaultThreshold)
    {
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(threshold);

        if (readings.Count < 2)
        {
            return null;
        }

        var ordered = readings.OrderBy(r => r.ReadingDate).ToArray();
        var latest = ordered[^1];

        var baseline = ordered
            .Skip(Math.Max(0, ordered.Length - 1 - BaselineWindow))
            .Take(BaselineWindow)
            .ToArray();

        if (baseline.Length == 0)
        {
            return null;
        }

        var baselineAverage = Math.Round(baseline.Average(r => r.Value), 3, MidpointRounding.AwayFromZero);
        if (baselineAverage <= 0)
        {
            return null;
        }

        var changeRatio = Math.Round(
            (latest.Value - baselineAverage) / baselineAverage,
            4,
            MidpointRounding.AwayFromZero);

        return changeRatio > threshold
            ? new AnomalyEvaluation(latest.ReadingDate, latest.Value, baselineAverage, changeRatio, baseline.Length)
            : null;
    }
}
