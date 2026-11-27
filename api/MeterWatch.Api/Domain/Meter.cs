namespace MeterWatch.Api.Domain;

public enum UtilityType
{
    Electricity = 1,
    Gas = 2,
    Water = 3,
}

/// <summary>A physical utility meter installed at a property.</summary>
public sealed class Meter
{
    public Guid Id { get; set; }

    public Guid PropertyId { get; set; }

    public Property? Property { get; set; }

    public required string SerialNumber { get; set; }

    public UtilityType UtilityType { get; set; }

    /// <summary>Billing unit for this meter, for example kWh or m3.</summary>
    public required string Unit { get; set; }

    public DateOnly InstalledOn { get; set; }

    public List<MeterReading> Readings { get; set; } = [];
}
