using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using MeterWatch.Api.Configuration;
using MeterWatch.Api.Data;
using MeterWatch.Api.Endpoints;
using MeterWatch.Api.Health;
using MeterWatch.Api.Mcp;
using MeterWatch.Api.Security;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

const string LocalConnectionString =
    "Host=localhost;Port=5434;Database=meterwatch;Username=meterwatch;Password=localdev";

var connectionString = builder.Configuration.GetConnectionString("MeterWatch");
if (string.IsNullOrWhiteSpace(connectionString))
{
    if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
    {
        connectionString = LocalConnectionString;
    }
    else
    {
        throw new InvalidOperationException(
            "ConnectionStrings:MeterWatch is required outside Development/Testing.");
    }
}

builder.Services.AddDbContext<MeterWatchDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(3)));

builder.Services.Configure<FeatureOptions>(builder.Configuration.GetSection(FeatureOptions.SectionName));
builder.Services.Configure<AnomalyOptions>(builder.Configuration.GetSection(AnomalyOptions.SectionName));
builder.Services.Configure<RateLimitingOptions>(builder.Configuration.GetSection(RateLimitingOptions.SectionName));
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddMemoryCache();
builder.Services.AddScoped<IChatRequestBudget, DatabaseChatRequestBudget>();
builder.Services.AddScoped<IAuditWriter, DatabaseAuditWriter>();
builder.Services.AddSingleton<ConfirmationTokenService>();
builder.Services.AddHttpClient<McpGateway>(client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHttpClient<LlmChatService>(client => client.Timeout = TimeSpan.FromSeconds(60));
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Process the whole trusted chain (Container Apps ingress -> nginx -> API). A limit of one
    // would stop at the ingress address and collapse every visitor into one rate-limit bucket.
    options.ForwardLimit = null;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();

    // Test/local direct callers arrive on loopback. Private networks cover the Docker bridge and
    // the Azure Container Apps subnet; only these proxies may supply X-Forwarded-For.
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Loopback, 8));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.IPv6Loopback, 128));

    foreach (var network in builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
    {
        var parts = network.Split('/');
        if (parts.Length == 2
            && IPAddress.TryParse(parts[0], out var address)
            && int.TryParse(parts[1], out var prefixLength))
        {
            options.KnownNetworks.Add(
                new Microsoft.AspNetCore.HttpOverrides.IPNetwork(address, prefixLength));
        }
    }
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.Headers.RetryAfter = "60";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { error = "rate_limited", detail = "Too many requests. Try again shortly." },
            cancellationToken);
    };

    var limitOptions = builder.Configuration
        .GetSection(RateLimitingOptions.SectionName)
        .Get<RateLimitingOptions>() ?? new RateLimitingOptions();

    // Coarse edge limit for every /api route, including the MCP gateway. Health checks are exempt.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        if (!httpContext.Request.Path.StartsWithSegments("/api"))
        {
            return RateLimitPartition.GetNoLimiter("non-api");
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            $"api:{McpRateLimitKey.From(httpContext)}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limitOptions.ApiPermitLimit,
                Window = TimeSpan.FromSeconds(limitOptions.ApiWindowSeconds),
                QueueLimit = 0,
            });
    });

    options.AddPolicy("mcp", httpContext =>
    {
        // ForwardedHeaders has already resolved the trusted client address.
        return RateLimitPartition.GetFixedWindowLimiter(
            $"mcp:{McpRateLimitKey.From(httpContext)}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limitOptions.McpPermitLimit,
                Window = TimeSpan.FromSeconds(limitOptions.McpWindowSeconds),
                QueueLimit = 0,
            });
    });
});
builder.Services.AddProblemDetails();

if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddApplicationInsightsTelemetry();
}

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Meter Watch API",
        Version = "v1",
        Description = "Read-only meter anomaly console for property managers. Writes are disabled in the public demo.",
    });
});

builder.Services
    .AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<PostgresReadinessCheck>("postgres", tags: ["ready"]);

builder.Services.AddCors(options =>
    options.AddPolicy("web-dev", policy => policy
        .WithOrigins("http://localhost:5173")
        .AllowAnyHeader()
        .AllowAnyMethod()));

var app = builder.Build();

var features = app.Services.GetRequiredService<IOptions<FeatureOptions>>().Value;
FeatureGuard.Validate(features, app.Environment);

if (args.Contains("--bootstrap", StringComparer.OrdinalIgnoreCase))
{
    await DatabaseBootstrapper.RunAsync(app.Services, app.Configuration, app.Logger);
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/api/config")
    {
        var key = McpRateLimitKey.From(context);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12];
        context.Response.Headers["X-Debug-Remote"] = context.Connection.RemoteIpAddress?.ToString() ?? "null";
        context.Response.Headers["X-Debug-Xff"] = context.Request.Headers["X-Forwarded-For"].ToString();
        context.Response.Headers["X-Debug-Key"] = hash;
    }

    await next();
});
app.UseRateLimiter();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    app.UseCors("web-dev");
}

if (app.Configuration.GetValue<bool>("Database:AutoMigrate"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<MeterWatchDbContext>();
    await db.Database.MigrateAsync();
}

if (app.Configuration.GetValue<bool>("Seed:Enabled"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<MeterWatchDbContext>();
    await DemoDataSeeder.SeedAsync(db, app.Services.GetRequiredService<TimeProvider>());
}

app.MapSystemEndpoints();
app.MapPropertyEndpoints();
app.MapMeterEndpoints();
app.MapAnomalyEndpoints();
app.MapAuditEndpoints();
app.MapMcpEndpoints();

app.Run();

/// <summary>Entry point marker so integration tests can boot the real pipeline.</summary>
public partial class Program;
