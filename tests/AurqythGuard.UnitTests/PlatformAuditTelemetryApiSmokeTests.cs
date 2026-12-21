using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

public sealed class PlatformAuditTelemetryApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    public PlatformAuditTelemetryApiSmokeTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    [Theory]
    [InlineData("/api/v1/platform/audit/events")]
    [InlineData("/api/v1/platform/audit/summary")]
    public async Task PlatformAuditTelemetry_RequiresPlatformAuthentication(string path)
    {
        var response = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
