using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MeterWatch.Api.Tests;

public sealed class MeterWatchAppFactory(string connectionString, bool writesEnabled = true)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:MeterWatch", connectionString);
        builder.UseSetting("Features:WritesEnabled", writesEnabled.ToString());
        builder.UseSetting("Database:AutoMigrate", "false");
        builder.UseSetting("Seed:Enabled", "false");
    }
}
