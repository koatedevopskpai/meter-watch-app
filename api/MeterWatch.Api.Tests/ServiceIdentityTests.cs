using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MeterWatch.Api.Configuration;
using MeterWatch.Api.Mcp;
using MeterWatch.Api.Security;
using Microsoft.AspNetCore.Http;

namespace MeterWatch.Api.Tests;

[Collection("api")]
public sealed class ServiceIdentityTests(PostgresFixture postgres)
{
    private const string ServiceKey = "investigator-service-key-32-characters-minimum";
    private const string WriteKey = "write-service-key-32-characters-minimum-value";

    [Fact]
    public void A_valid_bearer_matches_the_configured_key()
    {
        var context = Context($"Bearer {ServiceKey}");

        Assert.Equal(ServiceIdentityResult.Valid, ServiceIdentity.Authenticate(context, ServiceKey));
        Assert.True(ServiceIdentity.Matches(context, ServiceKey));
        Assert.Equal(("investigator", "investigator"), ServiceIdentity.AuditIdentity(context, Features(ServiceKey)));
    }

    [Fact]
    public void A_wrong_bearer_is_invalid()
    {
        var context = Context("Bearer not-the-service-key");

        Assert.Equal(ServiceIdentityResult.Invalid, ServiceIdentity.Authenticate(context, ServiceKey));
        Assert.False(ServiceIdentity.Matches(context, ServiceKey));
    }

    [Fact]
    public void A_missing_header_is_none()
    {
        var context = Context(null);

        Assert.Equal(ServiceIdentityResult.None, ServiceIdentity.Authenticate(context, ServiceKey));
    }

    [Fact]
    public void An_unset_key_ignores_a_bearer_header()
    {
        var context = Context($"Bearer {ServiceKey}");

        Assert.Equal(ServiceIdentityResult.None, ServiceIdentity.Authenticate(context, string.Empty));
        Assert.Equal(("public-explorer", "explorer"), ServiceIdentity.AuditIdentity(context, Features(string.Empty)));
    }

    [Fact]
    public void The_x_api_key_header_is_not_a_service_identity()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Api-Key"] = ServiceKey;

        Assert.Equal(ServiceIdentityResult.None, ServiceIdentity.Authenticate(context, ServiceKey));
    }

    [Fact]
    public void A_short_service_key_is_rejected_even_with_the_local_override()
    {
        var features = Features("short-key");
        features.AllowUnsafeLocalOverrides = true;

        var exception = Assert.Throws<InvalidOperationException>(() => FeatureGuard.Validate(features));
        Assert.Contains("32 characters", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_valid_key_is_audited_as_the_investigator()
    {
        var recorder = new RecordingAuditWriter();
        using var factory = Factory(recorder);
        using var client = factory.CreateClient();

        await InvokeAsync(client, "find_abnormal_use", ServiceKey);

        var record = Assert.IsType<ToolCallAudit>(recorder.Last);
        Assert.Equal("investigator", record.Actor);
        Assert.Equal("investigator", record.Source);
    }

    [Fact]
    public async Task A_wrong_key_is_rejected_without_a_tool_call()
    {
        var recorder = new RecordingAuditWriter();
        using var factory = Factory(recorder);
        using var client = factory.CreateClient();

        var response = await InvokeAsync(client, "find_abnormal_use", "wrong-service-key");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(recorder.Last);
    }

    [Fact]
    public async Task No_key_keeps_the_public_actor()
    {
        var recorder = new RecordingAuditWriter();
        using var factory = Factory(recorder);
        using var client = factory.CreateClient();

        await InvokeAsync(client, "find_abnormal_use", null);

        var record = Assert.IsType<ToolCallAudit>(recorder.Last);
        Assert.Equal("public-explorer", record.Actor);
        Assert.Equal("explorer", record.Source);
    }

    [Fact]
    public async Task An_unset_key_ignores_a_bearer_header_on_the_endpoint()
    {
        var recorder = new RecordingAuditWriter();
        using var factory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            mcpEnabled: true,
            investigatorServiceKey: string.Empty,
            auditWriter: recorder);
        using var client = factory.CreateClient();

        var response = await InvokeAsync(client, "find_abnormal_use", ServiceKey);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        var record = Assert.IsType<ToolCallAudit>(recorder.Last);
        Assert.Equal("public-explorer", record.Actor);
    }

    [Fact]
    public async Task A_service_key_does_not_authorize_a_write_tool()
    {
        using var factory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            writesEnabled: true,
            explorerWritesEnabled: true,
            requireWriteKey: true,
            writeApiKey: WriteKey,
            mcpEnabled: true,
            investigatorServiceKey: ServiceKey);
        using var client = factory.CreateClient();

        var response = await InvokeAsync(client, "preview_reading", ServiceKey);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_service_burst_does_not_drain_the_public_bucket()
    {
        using var factory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            mcpEnabled: true,
            investigatorServiceKey: ServiceKey,
            apiPermitLimit: 1_000,
            serviceApiPermitLimit: 1_000,
            mcpPermitLimit: 2,
            serviceMcpPermitLimit: 2);
        using var client = factory.CreateClient();

        await InvokeAsync(client, "find_abnormal_use", ServiceKey);
        await InvokeAsync(client, "find_abnormal_use", ServiceKey);
        var serviceThird = await InvokeAsync(client, "find_abnormal_use", ServiceKey);
        var publicCall = await InvokeAsync(client, "find_abnormal_use", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, serviceThird.StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, publicCall.StatusCode);
    }

    [Fact]
    public async Task A_public_burst_does_not_drain_the_service_bucket()
    {
        using var factory = new MeterWatchAppFactory(
            postgres.ConnectionString,
            mcpEnabled: true,
            investigatorServiceKey: ServiceKey,
            apiPermitLimit: 1_000,
            serviceApiPermitLimit: 1_000,
            mcpPermitLimit: 2,
            serviceMcpPermitLimit: 2);
        using var client = factory.CreateClient();

        await InvokeAsync(client, "find_abnormal_use", null);
        await InvokeAsync(client, "find_abnormal_use", null);
        var publicThird = await InvokeAsync(client, "find_abnormal_use", null);
        var serviceCall = await InvokeAsync(client, "find_abnormal_use", ServiceKey);

        Assert.Equal(HttpStatusCode.TooManyRequests, publicThird.StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, serviceCall.StatusCode);
    }

    private MeterWatchAppFactory Factory(IAuditWriter audit)
    {
        return new MeterWatchAppFactory(
            postgres.ConnectionString,
            mcpEnabled: true,
            investigatorServiceKey: ServiceKey,
            auditWriter: audit);
    }

    private static FeatureOptions Features(string key)
    {
        return new FeatureOptions { InvestigatorServiceKey = key };
    }

    private static DefaultHttpContext Context(string? authorization)
    {
        var context = new DefaultHttpContext();
        if (authorization is not null)
        {
            context.Request.Headers["Authorization"] = authorization;
        }

        return context;
    }

    private static async Task<HttpResponseMessage> InvokeAsync(
        HttpClient client,
        string tool,
        string? bearer)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/mcp/tools/{tool}/invoke")
        {
            Content = JsonContent.Create(new { arguments = new { } }),
        };

        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return await client.SendAsync(request);
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public ToolCallAudit? Last { get; private set; }

        public Task RecordToolCallAsync(ToolCallAudit record, CancellationToken cancellationToken)
        {
            Last = record;
            return Task.CompletedTask;
        }
    }
}
