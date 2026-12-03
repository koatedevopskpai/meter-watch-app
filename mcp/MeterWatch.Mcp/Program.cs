using System.Text.Json;
using System.Text.Json.Nodes;
using MeterWatch.Mcp;
using Microsoft.Extensions.Configuration;

if (args.Contains("--stdio", StringComparer.OrdinalIgnoreCase))
{
    var configuration = new ConfigurationBuilder()
        .AddEnvironmentVariables()
        .Build();

    var api = new MeterWatchApiClient(new HttpClient(), configuration);
    var server = new McpServer(new McpTools(api, configuration));
    await StdioServer.RunAsync(server);
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<MeterWatchApiClient>(services =>
    new MeterWatchApiClient(new HttpClient(), services.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<McpTools>();
builder.Services.AddSingleton<McpServer>();

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", server = McpServer.ServerName }));

app.MapPost("/mcp", async (HttpRequest request, McpServer server, CancellationToken cancellationToken) =>
{
    JsonDocument document;
    try
    {
        document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
    }
    catch (JsonException exception)
    {
        var error = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = null,
            ["error"] = new JsonObject
            {
                ["code"] = -32700,
                ["message"] = exception.Message,
            },
        };

        return Results.Text(
            error.ToJsonString(),
            "application/json",
            statusCode: StatusCodes.Status400BadRequest);
    }

    using (document)
    {
        var response = await server.HandleAsync(document.RootElement, cancellationToken);
        return response is null
            ? Results.Accepted()
            : Results.Text(response.ToJsonString(), "application/json");
    }
});

app.Run();
