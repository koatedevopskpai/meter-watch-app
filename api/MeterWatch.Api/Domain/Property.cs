namespace MeterWatch.Api.Domain;

/// <summary>A managed building whose utility meters are tracked.</summary>
public sealed class Property
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public required string AddressLine1 { get; set; }

    public string? Postcode { get; set; }

    /// <summary>IANA time zone, used when presenting reading dates to managers.</summary>
    public required string TimeZoneId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<Meter> Meters { get; set; } = [];
}
