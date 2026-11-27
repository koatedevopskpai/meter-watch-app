using MeterWatch.Api.Domain;
using MeterWatch.Api.Services;

namespace MeterWatch.Api.Tests;

public sealed class AnomalyDetectorTests
{
    [Fact]
    public void Flags_a_latest_reading_above_the_threshold()
    {
        var readings = Series(100m, 100m, 100m, 130m);

        var result = AnomalyDetector.Evaluate(readings);

        Assert.NotNull(result);
        Assert.Equal(130m, result.LatestValue);
        Assert.Equal(100m, result.BaselineAverage);
        Assert.Equal(0.3m, result.ChangeRatio);
        Assert.Equal(3, result.BaselineSampleCount);
    }

    [Fact]
    public void Does_not_flag_a_reading_exactly_at_the_threshold()
    {
        var readings = Series(100m, 100m, 100m, 120m);

        Assert.Null(AnomalyDetector.Evaluate(readings));
    }

    [Fact]
    public void Uses_only_the_trailing_three_readings_as_the_baseline()
    {
        var readings = Series(50m, 100m, 100m, 100m, 130m);

        var result = AnomalyDetector.Evaluate(readings);

        Assert.NotNull(result);
        Assert.Equal(100m, result.BaselineAverage);
        Assert.Equal(3, result.BaselineSampleCount);
    }

    [Fact]
    public void Sorts_readings_by_date_before_evaluating()
    {
        var readings = Series(100m, 100m, 100m, 130m).Reverse().ToArray();

        var result = AnomalyDetector.Evaluate(readings);

        Assert.NotNull(result);
        Assert.Equal(130m, result.LatestValue);
    }

    [Fact]
    public void Returns_null_with_fewer_than_two_readings()
    {
        Assert.Null(AnomalyDetector.Evaluate([]));
        Assert.Null(AnomalyDetector.Evaluate(Series(100m)));
    }

    [Fact]
    public void Does_not_flag_a_decrease()
    {
        Assert.Null(AnomalyDetector.Evaluate(Series(100m, 100m, 100m, 70m)));
    }

    [Fact]
    public void Does_not_flag_when_the_baseline_is_zero()
    {
        Assert.Null(AnomalyDetector.Evaluate(Series(0m, 0m, 0m, 10m)));
    }

    [Fact]
    public void Rejects_a_non_positive_threshold()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AnomalyDetector.Evaluate(Series(100m, 120m), 0m));
    }

    private static MeterReading[] Series(params decimal[] values)
    {
        var start = new DateOnly(2026, 1, 1);

        return values
            .Select((value, index) => new MeterReading
            {
                Id = Guid.NewGuid(),
                MeterId = Guid.Empty,
                ReadingDate = start.AddMonths(index),
                Value = value,
                Source = ReadingSource.Import,
                RecordedAt = DateTimeOffset.UnixEpoch,
            })
            .ToArray();
    }
}
