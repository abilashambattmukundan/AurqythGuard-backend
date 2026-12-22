using System.Net.Http.Json;
using System.Net;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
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
        Assert.False(
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ConnectionStrings__Default")),
            "ConnectionStrings__Default must use the dedicated application database role.");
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

    [Theory]
    [InlineData("GET", "/api/v1/notifications/preferences")]
    [InlineData("PUT", "/api/v1/notifications/preferences")]
    [InlineData("POST", "/api/v1/notifications/inbox/00000000-0000-0000-0000-000000000001/acknowledgement")]
    public async Task NotificationPreferenceAndAcknowledgementEndpoints_RequireAuthentication(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "PUT" ? JsonContent.Create(new { emailEnabled = true, pushEnabled = true, inAppEnabled = true, categories = new { support = true } }) : null
        };
        var response = await _client.SendAsync(request);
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
    [InlineData("/api/v1/payroll?page=1&pageSize=25")]
    [InlineData("/api/v1/payroll/employees")]
    public async Task PayrollReadEndpoints_RequireAuthentication(string path)
    {
        var response = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PayrollCalculation_RequiresAuthentication()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/payroll/calculate", new
        {
            employeeId = Guid.NewGuid(), year = 2026, month = 12,
            monthlyBasic = 30000m, paidDays = 30, payableDays = 30,
            currency = "INR", reference = "TEST-2026-12", components = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PayrollPublication_RequiresAuthentication()
    {
        var response = await _client.PostAsync($"/api/v1/payroll/{Guid.NewGuid()}/publish", content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/payroll?page=1&pageSize=25")]
    [InlineData("/api/v1/payroll/employees")]
    public async Task PayrollReadEndpoints_RejectAuthenticatedUsersWithoutPermission(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateAccessToken(
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PayrollCalculation_RejectsAuthenticatedUsersWithoutPermission()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payroll/calculate")
        {
            Content = JsonContent.Create(new
            {
                employeeId = Guid.NewGuid(), year = 2026, month = 12,
                monthlyBasic = 30000m, paidDays = 30, payableDays = 30,
                currency = "INR", reference = "TEST-2026-12", components = Array.Empty<object>()
            })
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateAccessToken(
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PayrollPublication_RejectsAuthenticatedUsersWithoutPermission()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payroll/{Guid.NewGuid()}/publish")
        {
            Content = JsonContent.Create(new { })
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateAccessToken(
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }


    [Fact]
    public async Task PublicOnboardingPlans_AreRateLimited()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var allowed = await _client.GetAsync("/api/v1/onboarding/plans");
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        var limited = await _client.GetAsync("/api/v1/onboarding/plans");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task OnboardingOwnerVerification_RequiresEntraAuthentication()
    {
        var response = await _client.PostAsJsonAsync(
            $"/api/v1/onboarding/applications/{Guid.NewGuid()}/verify-owner", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/platform/onboarding/applications")]
    [InlineData("POST", "/api/v1/platform/onboarding/applications/00000000-0000-0000-0000-000000000001/approve")]
    [InlineData("POST", "/api/v1/platform/onboarding/applications/00000000-0000-0000-0000-000000000001/reject")]
    public async Task PlatformOnboardingReview_RequiresPlatformAdminAuthentication(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "POST"
                ? JsonContent.Create(new { reason = "test", tenantCode = "TEST", branchName = "Main", branchCode = "MAIN", timeZoneId = "UTC", employeeCode = "OWN-001" })
                : null
        };
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PlatformUsage_RequiresPlatformAdminAuthentication()
    {
        var response = await _client.GetAsync("/api/v1/platform/usage");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/identity/sessions")]
    [InlineData("DELETE", "/api/v1/identity/sessions/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/v1/identity/sessions/revoke-all")]
    public async Task IdentitySessionHistory_RequiresAuthentication(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static string CreateAccessToken(params Claim[] claims)
    {
        const string signingKey = "integration-tests-only-signing-key-at-least-32-bytes";
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "AurqythGuard", audience: "AurqythGuardClients", claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1), expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }


    [Theory]
    [InlineData("PATCH", "/api/v1/support/investigations/00000000-0000-0000-0000-000000000001/close")]
    [InlineData("PATCH", "/api/v1/support/investigations/00000000-0000-0000-0000-000000000001/reopen")]
    [InlineData("POST", "/api/v1/support/investigation-explanations/00000000-0000-0000-0000-000000000001/cancel")]
    [InlineData("POST", "/api/v1/support/investigation-confirmations/00000000-0000-0000-0000-000000000001/cancel")]
    public async Task InvestigationGovernanceEndpoints_AreMappedAndRequireAuthentication(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = JsonContent.Create(new { disposition = "Resolved", rationale = "Integration contract test rationale.", reason = "Integration contract test cancellation reason." })
        };
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
