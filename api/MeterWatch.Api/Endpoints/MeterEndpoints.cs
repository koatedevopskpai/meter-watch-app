using MeterWatch.Api.Configuration;
using MeterWatch.Api.Contracts;
using MeterWatch.Api.Data;
using MeterWatch.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MeterWatch.Api.Endpoints;

public static class MeterEndpoints
{
    public static IEndpointRouteBuilder MapMeterEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/meters").WithTags("Meters");

        group.MapGet("/{meterId:guid}/readings", async Task<IResult> (
                Guid meterId,
                int? take,
                DateOnly? from,
                DateOnly? to,
                MeterWatchDbContext db,
                CancellationToken cancellationToken) =>
            {
                if (from is not null && to is not null && from > to)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["from"] = ["'from' must be earlier than or equal to 'to'."],
                    });
                }

                var meterExists = await db.Meters
                    .AsNoTracking()
                    .AnyAsync(m => m.Id == meterId, cancellationToken);

                if (!meterExists)
                {
                    return TypedResults.NotFound();
                }

                var limit = Math.Clamp(take ?? 12, 1, 120);
                var readingsQuery = db.Readings
                    .AsNoTracking()
                    .Where(r => r.MeterId == meterId);

                if (from is not null)
                {
                    readingsQuery = readingsQuery.Where(r => r.ReadingDate >= from);
                }

                if (to is not null)
                {
                    readingsQuery = readingsQuery.Where(r => r.ReadingDate <= to);
                }

                var readings = await readingsQuery
                    .OrderByDescending(r => r.ReadingDate)
                    .Take(limit)
                    .Select(r => new ReadingDto(r.Id, r.ReadingDate, r.Value, r.Source, r.RecordedAt))
                    .ToListAsync(cancellationToken);

                return TypedResults.Ok(readings);
            })
            .WithName("ListMeterReadings")
            .WithSummary("List a meter's readings, newest first, optionally filtered by date range.");

        group.MapPost("/{meterId:guid}/readings", async Task<IResult> (
                Guid meterId,
                CreateReadingRequest request,
                MeterWatchDbContext db,
                IOptions<FeatureOptions> features,
                TimeProvider clock,
                CancellationToken cancellationToken) =>
            {
                if (!features.Value.WritesEnabled)
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "Writes are disabled",
                        detail: "This deployment is a read-only demo. Run the stack locally to add readings.");
                }

                var meter = await db.Meters
                    .AsNoTracking()
                    .FirstOrDefaultAsync(m => m.Id == meterId, cancellationToken);

                if (meter is null)
                {
                    return TypedResults.NotFound();
                }

                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                var errors = new Dictionary<string, string[]>();

                if (request.Value <= 0)
                {
                    errors["value"] = ["Value must be greater than zero."];
                }

                if (request.ReadingDate > today)
                {
                    errors["readingDate"] = ["Reading date cannot be in the future."];
                }
                else if (request.ReadingDate < meter.InstalledOn)
                {
                    errors["readingDate"] = [$"Reading date cannot be before the meter was installed on {meter.InstalledOn:yyyy-MM-dd}."];
                }

                if (errors.Count > 0)
                {
                    return Results.ValidationProblem(errors);
                }

                var duplicate = await db.Readings
                    .AnyAsync(r => r.MeterId == meterId && r.ReadingDate == request.ReadingDate, cancellationToken);

                if (duplicate)
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "Reading already exists",
                        detail: $"A reading for {request.ReadingDate:yyyy-MM-dd} already exists for meter {meter.SerialNumber}.");
                }

                var reading = new MeterReading
                {
                    Id = Guid.NewGuid(),
                    MeterId = meterId,
                    ReadingDate = request.ReadingDate,
                    Value = request.Value,
                    Source = ReadingSource.Manual,
                    RecordedAt = clock.GetUtcNow(),
                };

                db.Readings.Add(reading);

                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException)
                {
                    // A concurrent request can win the unique (meter_id, reading_date) race.
                    return Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "Reading already exists",
                        detail: $"A reading for {request.ReadingDate:yyyy-MM-dd} already exists for meter {meter.SerialNumber}.");
                }

                var dto = new ReadingDto(reading.Id, reading.ReadingDate, reading.Value, reading.Source, reading.RecordedAt);
                return Results.Created($"/api/meters/{meterId}/readings/{reading.Id}", dto);
            })
            .WithName("CreateMeterReading")
            .WithSummary("Add a manual reading. Enabled locally and in end-to-end tests only.");

        return app;
    }
}
