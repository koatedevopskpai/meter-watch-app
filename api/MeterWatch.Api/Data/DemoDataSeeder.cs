using MeterWatch.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace MeterWatch.Api.Data;

/// <summary>
/// Deterministic demo data: three properties, seven meters, twelve monthly readings each.
/// Two meters end on a deliberate spike so the anomaly view has something to show.
/// </summary>
public static class DemoDataSeeder
{
    private static readonly decimal[] Seasonal =
    [
        1.00m, 0.96m, 1.05m, 0.92m, 1.01m, 1.08m, 0.95m, 1.03m, 0.99m, 1.06m, 1.02m, 1.00m,
    ];

    public static async Task<bool> SeedAsync(
        MeterWatchDbContext db,
        TimeProvider clock,
        CancellationToken cancellationToken = default)
    {
        if (await db.Properties.AnyAsync(cancellationToken))
        {
            return false;
        }

        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        var months = Enumerable.Range(0, Seasonal.Length)
            .Select(offset => currentMonth.AddMonths(offset - (Seasonal.Length - 1)))
            .ToArray();

        var northgate = new Property
        {
            Id = Guid.NewGuid(),
            Name = "Northgate Court",
            AddressLine1 = "18 Northgate Road, Leeds",
            Postcode = "LS1 4AB",
            TimeZoneId = "Europe/London",
            CreatedAt = now.AddYears(-3),
        };

        var riverside = new Property
        {
            Id = Guid.NewGuid(),
            Name = "Riverside Wharf",
            AddressLine1 = "4 Wharf Street, Manchester",
            Postcode = "M1 2PQ",
            TimeZoneId = "Europe/London",
            CreatedAt = now.AddYears(-2),
        };

        var elmHouse = new Property
        {
            Id = Guid.NewGuid(),
            Name = "Elm House",
            AddressLine1 = "77 Elm Grove, Bristol",
            Postcode = "BS1 5TT",
            TimeZoneId = "Europe/London",
            CreatedAt = now.AddMonths(-18),
        };

        var seeds = new[]
        {
            new MeterSeed(northgate, "E-1001", UtilityType.Electricity, "kWh", new DateOnly(2023, 4, 1), 4200m, 1.34m),
            new MeterSeed(northgate, "G-2001", UtilityType.Gas, "m3", new DateOnly(2023, 4, 1), 980m, 1.00m),
            new MeterSeed(northgate, "W-3001", UtilityType.Water, "m3", new DateOnly(2023, 4, 1), 210m, 1.00m),
            new MeterSeed(riverside, "E-1002", UtilityType.Electricity, "kWh", new DateOnly(2022, 11, 15), 3150m, 1.00m),
            new MeterSeed(riverside, "W-3002", UtilityType.Water, "m3", new DateOnly(2022, 11, 15), 165m, 1.26m),
            new MeterSeed(elmHouse, "E-1003", UtilityType.Electricity, "kWh", new DateOnly(2024, 2, 1), 1880m, 1.00m),
            new MeterSeed(elmHouse, "G-2003", UtilityType.Gas, "m3", new DateOnly(2024, 2, 1), 640m, 1.00m),
        };

        foreach (var seed in seeds)
        {
            var meter = new Meter
            {
                Id = Guid.NewGuid(),
                PropertyId = seed.Property.Id,
                SerialNumber = seed.SerialNumber,
                UtilityType = seed.UtilityType,
                Unit = seed.Unit,
                InstalledOn = seed.InstalledOn,
            };

            for (var i = 0; i < months.Length; i++)
            {
                var factor = Seasonal[i] * (i == months.Length - 1 ? seed.AnomalyFactor : 1m);
                meter.Readings.Add(new MeterReading
                {
                    Id = Guid.NewGuid(),
                    MeterId = meter.Id,
                    ReadingDate = months[i],
                    Value = Math.Round(seed.BaseValue * factor, 3, MidpointRounding.AwayFromZero),
                    Source = ReadingSource.Import,
                    RecordedAt = new DateTimeOffset(months[i].ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                });
            }

            seed.Property.Meters.Add(meter);
        }

        db.Properties.AddRange(northgate, riverside, elmHouse);
        await db.SaveChangesAsync(cancellationToken);

        return true;
    }

    private sealed record MeterSeed(
        Property Property,
        string SerialNumber,
        UtilityType UtilityType,
        string Unit,
        DateOnly InstalledOn,
        decimal BaseValue,
        decimal AnomalyFactor);
}
