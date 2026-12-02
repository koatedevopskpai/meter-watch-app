using System.Text;
using System.Text.Json;

namespace MeterWatch.Mcp;

public static class StdioServer
{
    public static async Task RunAsync(McpServer server, CancellationToken cancellationToken = default)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
        {
            AutoFlush = true,
        };

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await input.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                var response = await server.HandleAsync(document.RootElement, cancellationToken);
                if (response is not null)
                {
                    await output.WriteLineAsync(response.ToJsonString());
                }
            }
            catch (JsonException exception)
            {
                Console.Error.WriteLine($"Invalid JSON-RPC input: {exception.Message}");
                await output.WriteLineAsync("""
                    {"jsonrpc":"2.0","id":null,"error":{"code":-32700,"message":"Parse error."}}
                    """);
            }
        }
    }
}
