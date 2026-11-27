using MeterWatch.Api.Contracts;
using MeterWatch.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace MeterWatch.Api.Endpoints;

public static class PropertyEndpoints
{
    public static IEndpointRouteBuilder MapPropertyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/properties").WithTags("Properties");

        group.MapGet("/", async (MeterWatchDbContext db, CancellationToken cancellationToken) =>
            {
                var properties = await db.Properties
                    .AsNoTracking()
                    .OrderBy(p => p.Name)
                    .Select(p => new PropertySummary(
                        p.Id,
                        p.Name,
                        p.AddressLine1,
                        p.Postcode,
                        p.Meters.Count))
                    .ToListAsync(cancellationToken);

                return TypedResults.Ok(properties);
            })
            .WithName("ListProperties")
            .WithSummary("List managed properties with meter counts.");

        group.MapGet("/{propertyId:guid}", async Task<IResult> (
                Guid propertyId,
                MeterWatchDbContext db,
                CancellationToken cancellationToken) =>
            {
                var property = await db.Properties
                    .AsNoTracking()
                    .Where(p => p.Id == propertyId)
                    .Select(p => new PropertyDetail(
                        p.Id,
                        p.Name,
                        p.AddressLine1,
                        p.Postcode,
                        p.TimeZoneId,
                        p.Meters
                            .OrderBy(m => m.SerialNumber)
                            .Select(m => new MeterSummary(
                                m.Id,
                                m.SerialNumber,
                                m.UtilityType,
                                m.Unit,
                                m.InstalledOn,
                                m.Readings.OrderByDescending(r => r.ReadingDate)
                                    .Select(r => (decimal?)r.Value)
                                    .FirstOrDefault(),
                                m.Readings.OrderByDescending(r => r.ReadingDate)
                                    .Select(r => (DateOnly?)r.ReadingDate)
                                    .FirstOrDefault(),
                                m.Readings.OrderByDescending(r => r.ReadingDate)
                                    .Skip(1)
                                    .Select(r => (decimal?)r.Value)
                                    .FirstOrDefault(),
                                m.Readings.OrderByDescending(r => r.ReadingDate)
                                    .Skip(1)
                                    .Select(r => (DateOnly?)r.ReadingDate)
                                    .FirstOrDefault()))
                            .ToList()))
                    .FirstOrDefaultAsync(cancellationToken);

                return property is null ? TypedResults.NotFound() : TypedResults.Ok(property);
            })
            .WithName("GetProperty")
            .WithSummary("Get a property with its meters and latest two readings per meter.");

        return app;
    }
}
