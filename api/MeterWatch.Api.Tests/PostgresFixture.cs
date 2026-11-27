using MeterWatch.Api.Data;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace MeterWatch.Api.Tests;

/// <summary>
/// Starts one PostgreSQL 16 container for the whole integration collection and migrates it once.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("meterwatch")
        .WithUsername("meterwatch")
        .WithPassword("localdev")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        var options = new DbContextOptionsBuilder<MeterWatchDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        await using var db = new MeterWatchDbContext(options);
        await db.Database.MigrateAsync();
        await DemoDataSeeder.SeedAsync(db, TimeProvider.System);
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition("api")]
public sealed class ApiTestGroup : ICollectionFixture<PostgresFixture>;
