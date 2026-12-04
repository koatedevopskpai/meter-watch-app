namespace MeterWatch.Api.Domain;

/// <summary>Limits that match the numeric(18,3) storage column.</summary>
public static class ReadingLimits
{
    public const int Scale = 3;

    public const decimal MaxValue = 999_999_999_999_999.999m;

    public static bool HasValidScale(decimal value) => decimal.Round(value, Scale) == value;
}
