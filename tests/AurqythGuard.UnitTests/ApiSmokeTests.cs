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
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ConnectionStrings__Default")))
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__Default",
                "Host=localhost;Port=5432;Database=aurqythguard;Username=aurqythguard;Password=ci-password");
        }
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
    public async Task CustomerDirectory_RequiresAuthentication()
    {
        var response = await _client.GetAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CustomerOtpConfirmation_RejectsUnknownChallenge()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/customer-verification/confirm-otp",
            new { challengeId = Guid.NewGuid(), code = "123456" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SecurityHeaders_ArePresent()
    {
        var response = await _client.GetAsync("/api/v1/health");
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }
}
