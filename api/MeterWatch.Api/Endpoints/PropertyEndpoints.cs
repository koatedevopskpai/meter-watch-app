using MeterWatch.Api.Contracts;
using MeterWatch.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace MeterWatch.Api.Endpoints;

public static class PropertyEndpoints
{
    public static IEndpointRouteBuilder MapPropertyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/properties").WithTags("Properties");

        group.MapGet("/", async (
                string? query,
                int? limit,
                MeterWatchDbContext db,
                CancellationToken cancellationToken) =>
            {
                var resultLimit = Math.Clamp(limit ?? 100, 1, 200);
                var propertiesQuery = db.Properties.AsNoTracking();

                if (!string.IsNullOrWhiteSpace(query))
                {
                    var term = query.Trim();
                    propertiesQuery = propertiesQuery.Where(p =>
                        EF.Functions.ILike(p.Name, $"%{term}%")
                        || EF.Functions.ILike(p.AddressLine1, $"%{term}%"));
                }

                var properties = await propertiesQuery
                    .OrderBy(p => p.Name)
                    .Take(resultLimit)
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
            .WithSummary("List managed properties with meter counts, optionally filtered by query.");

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
