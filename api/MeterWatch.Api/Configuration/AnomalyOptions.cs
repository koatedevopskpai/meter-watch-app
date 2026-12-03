namespace MeterWatch.Api.Configuration;

public sealed class AnomalyOptions
{
    public const string SectionName = "Anomaly";

    public decimal ThresholdPercent { get; set; } = 20m;
}
