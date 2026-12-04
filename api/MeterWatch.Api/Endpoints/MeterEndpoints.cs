using System.Text.Json;
using MeterWatch.Api.Configuration;
using MeterWatch.Api.Contracts;
using MeterWatch.Api.Data;
using MeterWatch.Api.Domain;
using MeterWatch.Api.Security;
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

        group.MapPost("/{meterId:guid}/readings/preview", async Task<IResult> (
                Guid meterId,
                PreviewReadingRequest request,
                HttpContext context,
                MeterWatchDbContext db,
                IOptions<FeatureOptions> features,
                ConfirmationTokenService tokens,
                TimeProvider clock,
                CancellationToken cancellationToken) =>
            {
                if (!features.Value.WritesEnabled)
                {
                    return WritesDisabled();
                }

                if (features.Value.RequireWriteKey
                    && !ApiKeyAuth.IsAuthorized(context, features.Value.WriteApiKey))
                {
                    return Unauthorized();
                }

                if (RequestIdentity.IsProxyWriteRequest(context) && !features.Value.ProxyWriteKeyEnabled)
                {
                    return ProxyWriteDisabled();
                }

                if (!tokens.IsConfigured)
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Confirmation signing is not configured",
                        detail: "Set Features:ConfirmationSigningKey before previewing a reading.");
                }

                var meter = await db.Meters
                    .AsNoTracking()
                    .Include(m => m.Property)
                    .FirstOrDefaultAsync(m => m.Id == meterId, cancellationToken);

                if (meter is null)
                {
                    return TypedResults.NotFound();
                }

                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                var errors = new List<string>();

                if (request.Value <= 0)
                {
                    errors.Add("Value must be greater than zero.");
                }
                else if (request.Value > ReadingLimits.MaxValue)
                {
                    errors.Add($"Value must be at most {ReadingLimits.MaxValue:0.############################}.");
                }
                else if (!ReadingLimits.HasValidScale(request.Value))
                {
                    errors.Add("Value must have at most 3 decimal places.");
                }

                if (request.ReadingDate > today)
                {
                    errors.Add("Reading date cannot be in the future.");
                }
                else if (request.ReadingDate < meter.InstalledOn)
                {
                    errors.Add($"Reading date cannot be before the meter was installed on {meter.InstalledOn:yyyy-MM-dd}.");
                }

                var source = request.Source ?? ReadingSource.Manual;
                if (!Enum.IsDefined(source))
                {
                    errors.Add("Source must be Manual or Import.");
                }

                var duplicate = await db.Readings
                    .AsNoTracking()
                    .AnyAsync(
                        r => r.MeterId == meterId && r.ReadingDate == request.ReadingDate,
                        cancellationToken);

                if (duplicate)
                {
                    errors.Add($"A reading for {request.ReadingDate:yyyy-MM-dd} already exists for meter {meter.SerialNumber}.");
                }

                var priorReadings = await db.Readings
                    .AsNoTracking()
                    .Where(r => r.MeterId == meterId && r.ReadingDate < request.ReadingDate)
                    .OrderByDescending(r => r.ReadingDate)
                    .Take(3)
                    .Select(r => r.Value)
                    .ToListAsync(cancellationToken);

                var previousReading = priorReadings.Count > 0 ? priorReadings[0] : (decimal?)null;
                var baselineAverage = priorReadings.Count > 0
                    ? Math.Round(priorReadings.Average(), 3, MidpointRounding.AwayFromZero)
                    : (decimal?)null;
                var projectedChange = previousReading is > 0m
                    ? Math.Round((request.Value - previousReading.Value) / previousReading.Value * 100m, 1, MidpointRounding.AwayFromZero)
                    : (decimal?)null;

                var meterDto = new MeterPreviewDto(
                    meter.Id,
                    meter.SerialNumber,
                    meter.Unit,
                    meter.PropertyId,
                    meter.Property?.Name ?? string.Empty);

                if (errors.Count > 0)
                {
                    return TypedResults.Ok(new ReadingPreviewDto(
                        false,
                        errors,
                        meterDto,
                        request.ReadingDate,
                        request.Value,
                        duplicate,
                        previousReading,
                        baselineAverage,
                        projectedChange,
                        null,
                        null,
                        null));
                }

                var proposal = tokens.Create(meterId, request.ReadingDate, request.Value, source);
                var confirmationToken = tokens.Sign(proposal);

                return TypedResults.Ok(new ReadingPreviewDto(
                    true,
                    [],
                    meterDto,
                    proposal.ReadingDate,
                    proposal.Value,
                    false,
                    previousReading,
                    baselineAverage,
                    projectedChange,
                    proposal.ProposalId,
                    confirmationToken,
                    proposal.ExpiresAt));
            })
            .WithName("PreviewMeterReading")
            .WithSummary("Validate a reading and issue a short-lived, idempotent confirmation token.");

        group.MapPost("/{meterId:guid}/readings", async Task<IResult> (
                Guid meterId,
                RecordReadingRequest request,
                HttpContext context,
                MeterWatchDbContext db,
                IOptions<FeatureOptions> features,
                ConfirmationTokenService tokens,
                TimeProvider clock,
                CancellationToken cancellationToken) =>
            {
                if (!features.Value.WritesEnabled)
                {
                    return WritesDisabled();
                }

                if (features.Value.RequireWriteKey
                    && !ApiKeyAuth.IsAuthorized(context, features.Value.WriteApiKey))
                {
                    return Unauthorized();
                }

                if (RequestIdentity.IsProxyWriteRequest(context) && !features.Value.ProxyWriteKeyEnabled)
                {
                    return ProxyWriteDisabled();
                }

                if (string.IsNullOrWhiteSpace(request.ConfirmationToken))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["confirmationToken"] = ["A confirmation token from preview is required."],
                    });
                }

                if (!tokens.TryRead(
                        request.ConfirmationToken,
                        meterId,
                        out var proposal,
                        out var tokenError)
                    || proposal is null)
                {
                    return tokenError switch
                    {
                        ConfirmationTokenError.Expired => Results.Problem(
                            statusCode: StatusCodes.Status410Gone,
                            title: "Confirmation token expired",
                            detail: "Preview the reading again to issue a new token."),
                        ConfirmationTokenError.WrongMeter => Results.Problem(
                            statusCode: StatusCodes.Status400BadRequest,
                            title: "Confirmation token does not match this meter",
                            detail: "Preview the reading for this meter again."),
                        _ => Results.Problem(
                            statusCode: StatusCodes.Status400BadRequest,
                            title: "Invalid confirmation token",
                            detail: "Preview the reading again to issue a new token."),
                    };
                }

                // The connection uses a retrying execution strategy, so the transaction and its
                // idempotency checks must run inside that strategy.
                var strategy = db.Database.CreateExecutionStrategy();
                return await strategy.ExecuteAsync<IResult>(async () =>
                {
                    db.ChangeTracker.Clear();

                    var replay = await FindReplayAsync(db, proposal.ProposalId, cancellationToken);
                    if (replay is not null)
                    {
                        return TypedResults.Ok(replay);
                    }

                    var duplicate = await db.Readings
                        .AsNoTracking()
                        .AnyAsync(
                            r => r.MeterId == meterId && r.ReadingDate == proposal.ReadingDate,
                            cancellationToken);

                    if (duplicate)
                    {
                        return DuplicateReading(meterId, proposal.ReadingDate);
                    }

                    await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

                    var reading = new MeterReading
                    {
                        Id = Guid.NewGuid(),
                        MeterId = meterId,
                        ReadingDate = proposal.ReadingDate,
                        Value = proposal.Value,
                        Source = proposal.Source,
                        RecordedAt = clock.GetUtcNow(),
                    };

                    var auditId = Guid.NewGuid();
                    var actor = ActorFrom(context);
                    var occurredAt = clock.GetUtcNow();

                    db.Readings.Add(reading);
                    db.AuditEvents.Add(new AuditEvent
                    {
                        Id = auditId,
                        OccurredAt = occurredAt,
                        Actor = actor,
                        Action = "reading.created",
                        EntityType = "meter_reading",
                        EntityId = reading.Id,
                        Before = null,
                        After = JsonSerializer.Serialize(new
                        {
                            reading.Id,
                            reading.MeterId,
                            reading.ReadingDate,
                            reading.Value,
                            source = reading.Source.ToString(),
                            reading.RecordedAt,
                        }),
                        IdempotencyKey = proposal.ProposalId,
                        Source = SourceFrom(context),
                        CorrelationId = CorrelationIdFrom(context),
                        Details = JsonSerializer.Serialize(new
                        {
                            proposalId = proposal.ProposalId,
                            proposal.IssuedAt,
                            proposal.ExpiresAt,
                            approvedAt = occurredAt,
                            approvedBy = actor,
                        }),
                    });

                    try
                    {
                        await db.SaveChangesAsync(cancellationToken);
                        await transaction.CommitAsync(cancellationToken);
                    }
                    catch (DbUpdateException exception)
                        when (exception.InnerException is Npgsql.PostgresException { SqlState: "23505" })
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        db.ChangeTracker.Clear();

                        // A concurrent replay may have won the unique idempotency key. Return its result.
                        var concurrentReplay = await FindReplayAsync(db, proposal.ProposalId, cancellationToken);
                        if (concurrentReplay is not null)
                        {
                            return TypedResults.Ok(concurrentReplay);
                        }

                        return DuplicateReading(meterId, proposal.ReadingDate);
                    }

                    var dto = new ReadingDto(
                        reading.Id,
                        reading.ReadingDate,
                        reading.Value,
                        reading.Source,
                        reading.RecordedAt);

                    return Results.Created(
                        $"/api/meters/{meterId}/readings/{reading.Id}",
                        new RecordedReadingDto(dto, auditId, false));
                });
            })
            .WithName("CreateMeterReading")
            .WithSummary("Commit a previewed reading. Requires the idempotent confirmation token and, when configured, the write key.");

        return app;
    }

    private static async Task<RecordedReadingDto?> FindReplayAsync(
        MeterWatchDbContext db,
        string proposalId,
        CancellationToken cancellationToken)
    {
        var existingAudit = await db.AuditEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(
                entry => entry.IdempotencyKey == proposalId && entry.Action == "reading.created",
                cancellationToken);

        if (existingAudit?.EntityId is not Guid readingId)
        {
            return null;
        }

        var existingReading = await db.Readings
            .AsNoTracking()
            .FirstOrDefaultAsync(reading => reading.Id == readingId, cancellationToken);

        return existingReading is null
            ? null
            : new RecordedReadingDto(
                new ReadingDto(
                    existingReading.Id,
                    existingReading.ReadingDate,
                    existingReading.Value,
                    existingReading.Source,
                    existingReading.RecordedAt),
                existingAudit.Id,
                true);
    }

    private static IResult WritesDisabled()
    {
        return Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Writes are disabled",
            detail: "This deployment is a read-only demo. Run the stack locally to add readings.");
    }

    private static IResult Unauthorized()
    {
        return Results.Json(
            new { error = "unauthorized", detail = "A write service key is required." },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    private static IResult ProxyWriteDisabled()
    {
        return Results.Json(
            new
            {
                error = "proxy_write_disabled",
                detail = "Proxy-injected write keys are disabled in this environment.",
            },
            statusCode: StatusCodes.Status403Forbidden);
    }

    private static IResult DuplicateReading(Guid meterId, DateOnly readingDate)
    {
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Reading already exists",
            detail: $"A reading for {readingDate:yyyy-MM-dd} already exists for meter {meterId}.");
    }

    private static string ActorFrom(HttpContext context) => RequestIdentity.ClientLabel(context);

    private static string SourceFrom(HttpContext context) => RequestIdentity.ClientLabel(context);

    private static string CorrelationIdFrom(HttpContext context) => RequestIdentity.CorrelationId(context);
}
