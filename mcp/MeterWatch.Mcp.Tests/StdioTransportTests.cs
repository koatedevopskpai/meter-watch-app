using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace MeterWatch.Mcp.Tests;

public sealed class StdioTransportTests
{
    [Fact]
    public async Task Stdio_transport_completes_initialize_and_lists_tools()
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "MeterWatch.Mcp.dll");
        Assert.True(File.Exists(dll), $"MCP assembly not found at {dll}.");

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = AppContext.BaseDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        process.StartInfo.ArgumentList.Add(dll);
        process.StartInfo.ArgumentList.Add("--stdio");
        process.StartInfo.Environment["METERWATCH_API_URL"] = "http://127.0.0.1:9";

        Assert.True(process.Start());

        try
        {
            await process.StandardInput.WriteLineAsync(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"stdio-test","version":"1"}}}""");
            await process.StandardInput.WriteLineAsync(
                """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            await process.StandardInput.WriteLineAsync(
                """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
            await process.StandardInput.FlushAsync();

            var initializeLine = await ReadLineAsync(process);
            var toolsLine = await ReadLineAsync(process);

            using var initialize = JsonDocument.Parse(initializeLine);
            using var tools = JsonDocument.Parse(toolsLine);

            Assert.Equal(
                "2025-06-18",
                initialize.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
            Assert.Equal(
                5,
                tools.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength());
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    private static async Task<string> ReadLineAsync(Process process)
    {
        var read = process.StandardOutput.ReadLineAsync();
        var completed = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10)));
        if (completed != read || read.Result is null)
        {
            var error = await process.StandardError.ReadToEndAsync();
            throw new InvalidOperationException($"MCP stdio process did not respond. stderr: {error}");
        }

        return read.Result;
    }
}
