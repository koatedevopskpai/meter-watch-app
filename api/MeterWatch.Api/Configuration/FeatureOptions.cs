namespace MeterWatch.Api.Configuration;

/// <summary>Feature switches that differ between the local demo and the public read-only deployment.</summary>
public sealed class FeatureOptions
{
    public const string SectionName = "Features";

    public bool WritesEnabled { get; set; }
}
