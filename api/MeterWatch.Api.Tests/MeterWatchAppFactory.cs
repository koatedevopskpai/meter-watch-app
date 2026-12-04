using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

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
    int chatDailyBudget = 50)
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
    }
}
