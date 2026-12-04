using System.Globalization;
using MeterWatch.Api.Mcp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeterWatch.Api.Tests;

public sealed class MeterWatchAppFactory(
    string connectionString,
    bool writesEnabled = true,
    bool requireWriteKey = false,
    string writeApiKey = "test-write-key",
    bool requireChatKey = false,
    string chatApiKey = "test-chat-key",
    bool chatEnabled = false,
    bool? explorerWritesEnabled = null,
    bool mcpEnabled = false,
    bool proxyWriteKeyEnabled = false,
    int chatDailyBudget = 50,
    string investigatorServiceKey = "",
    int apiPermitLimit = 300,
    int mcpPermitLimit = 120,
    int serviceApiPermitLimit = 600,
    int serviceMcpPermitLimit = 300,
    IAuditWriter? auditWriter = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:MeterWatch", connectionString);
        builder.UseSetting("Features:WritesEnabled", writesEnabled.ToString());
        builder.UseSetting("Features:AllowUnsafeLocalOverrides", "true");
        builder.UseSetting("Features:ExplorerWritesEnabled", (explorerWritesEnabled ?? writesEnabled).ToString());
        builder.UseSetting("Features:ProxyWriteKeyEnabled", proxyWriteKeyEnabled.ToString());
        builder.UseSetting("Features:RequireWriteKey", requireWriteKey.ToString());
        builder.UseSetting("Features:WriteApiKey", writeApiKey);
        builder.UseSetting("Features:RequireChatKey", requireChatKey.ToString());
        builder.UseSetting("Features:ChatApiKey", chatApiKey);
        builder.UseSetting("Features:ConfirmationSigningKey", "test-confirmation-signing-key-32-characters");
        builder.UseSetting("Features:ConfirmationTokenMinutes", "5");
        builder.UseSetting("Database:AutoMigrate", "false");
        builder.UseSetting("Seed:Enabled", "false");
        builder.UseSetting("LlmChat:Enabled", chatEnabled.ToString());
        builder.UseSetting("LlmChat:ApiKey", chatEnabled ? "test-model-key" : string.Empty);
        builder.UseSetting("LlmChat:BaseUrl", "http://127.0.0.1:1/v1");
        builder.UseSetting("LlmChat:MaxAttempts", "1");
        builder.UseSetting("LlmChat:RetryDelayMs", "0");
        builder.UseSetting("LlmChat:DailyRequestBudget", chatDailyBudget.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("Mcp:Enabled", mcpEnabled.ToString());
        builder.UseSetting("Mcp:ServerUrl", "http://127.0.0.1:1/mcp");
        builder.UseSetting("Features:InvestigatorServiceKey", investigatorServiceKey);
        builder.UseSetting("RateLimiting:ApiPermitLimit", apiPermitLimit.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("RateLimiting:McpPermitLimit", mcpPermitLimit.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting(
            "RateLimiting:ServiceApiPermitLimit",
            serviceApiPermitLimit.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting(
            "RateLimiting:ServiceMcpPermitLimit",
            serviceMcpPermitLimit.ToString(CultureInfo.InvariantCulture));

        if (auditWriter is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAuditWriter>();
                services.AddSingleton(auditWriter);
            });
        }
    }
}
