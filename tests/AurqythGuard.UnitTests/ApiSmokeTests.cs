using System.Net.Http.Json;
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

public sealed class ApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ApiSmokeTests(WebApplicationFactory<Program> factory)
    {
        Environment.SetEnvironmentVariable("Jwt__SigningKey", "integration-tests-only-signing-key-at-least-32-bytes");
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AurqythGuard");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AurqythGuardClients");
        Environment.SetEnvironmentVariable("ConnectionStrings__Default",
            "Host=localhost;Port=5432;Database=aurqythguard;Username=aurqythguard;Password=ci-password");
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task HealthEndpoint_IsAnonymousAndHealthy()
    {
        var response = await _client.GetAsync("/api/v1/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task IdentityMe_RequiresBearerAuthentication()
    {
        var response = await _client.GetAsync("/api/v1/identity/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AttendanceHistory_RequiresBearerAuthentication()
    {
        var response = await _client.GetAsync("/api/v1/attendance/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }


    [Fact]
    public async Task PasswordResetRequest_DoesNotRevealUnknownAccount()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/identity/password-reset/request",
            new { tenantCode = "UNKNOWN", email = "unknown@example.test" });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("If the account exists", body);
    }

    [Fact]
    public async Task InvitationAcceptance_RejectsUnknownToken()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/identity/invitations/accept",
            new { token = "invalid-token", password = "long-enough-password-123", displayName = "Test" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SecurityHeaders_ArePresent()
    {
        var response = await _client.GetAsync("/api/v1/health");
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }
    [Theory]
    [InlineData("GET", "/api/v1/mobile/campaigns")]
    [InlineData("GET", "/api/v1/mobile/route-plans")]
    [InlineData("GET", "/api/v1/mobile/support-tickets")]
    [InlineData("GET", "/api/v1/attendance/exceptions/me")]
    [InlineData("GET", "/api/v1/reimbursements/me")]
    [InlineData("GET", "/api/v1/devices/push-token/me")]
    [InlineData("GET", "/api/v1/requests")]
    public async Task EmployeeMobileAndManagerRoutes_RequireAuthentication(string method,string path)
    {
        using var request=new HttpRequestMessage(new HttpMethod(method),path);
        var response=await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized,response.StatusCode);
    }

    [Fact]
    public async Task CustomerVerificationChallenge_RequiresAuthentication()
    {
        var response=await _client.PostAsJsonAsync("/api/v1/customer-verifications/challenges",
            new { customerReference="TEST-001",email="customer@example.test" });
        Assert.Equal(HttpStatusCode.Unauthorized,response.StatusCode);
    }

    [Fact]
    public async Task VisitLocationEvidence_RequiresAuthentication()
    {
        var response=await _client.PostAsJsonAsync($"/api/v1/visits/me/{Guid.NewGuid()}/location",
            new { latitude=11.25,longitude=75.78,accuracyMeters=10,capturedAt=DateTimeOffset.UtcNow,@event="start" });
        Assert.Equal(HttpStatusCode.Unauthorized,response.StatusCode);
    }

}
