using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

public sealed class EmployeeMobileApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public EmployeeMobileApiSmokeTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData(HttpMethod.Get, "/api/v1/mobile/campaigns")]
    [InlineData(HttpMethod.Get, "/api/v1/mobile/route-plans")]
    [InlineData(HttpMethod.Get, "/api/v1/mobile/support-tickets")]
    [InlineData(HttpMethod.Get, "/api/v1/schedules/me")]
    [InlineData(HttpMethod.Get, "/api/v1/attendance/exceptions/me")]
    [InlineData(HttpMethod.Get, "/api/v1/reimbursements/me")]
    [InlineData(HttpMethod.Get, "/api/v1/crm/leads/me")]
    [InlineData(HttpMethod.Get, "/api/v1/requests/me")]
    [InlineData(HttpMethod.Get, "/api/v1/devices/push-token/me")]
    [InlineData(HttpMethod.Get, "/api/v1/privacy/me")]
    public async Task EmployeeSelfServiceRoutes_RequireAuthentication(HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CustomerVerificationChallenge_RequiresAuthentication()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/customer-verifications/challenges",
            new { customerReference = "TEST-001", email = "customer@example.test" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task VisitLocationEvidence_RequiresAuthentication()
    {
        var response = await _client.PostAsJsonAsync($"/api/v1/visits/me/{Guid.NewGuid()}/location",
            new { latitude = 11.25, longitude = 75.78, accuracyMeters = 10,
                capturedAt = DateTimeOffset.UtcNow, @event = "start" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
