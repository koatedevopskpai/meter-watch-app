namespace MeterWatch.Api.Domain;

public enum ReadingSource
{
    Manual = 1,
    Import = 2,
}

/// <summary>One consumption value for a meter and billing period.</summary>
public sealed class MeterReading
{
    public Guid Id { get; set; }

    public Guid MeterId { get; set; }

    public Meter? Meter { get; set; }

    public DateOnly ReadingDate { get; set; }

    public decimal Value { get; set; }

    public ReadingSource Source { get; set; }

    public DateTimeOffset RecordedAt { get; set; }
}
