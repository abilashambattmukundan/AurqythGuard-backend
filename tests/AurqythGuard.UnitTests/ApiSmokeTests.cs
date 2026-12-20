using System.Net.Http.Json;
using System.Net;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;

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

    [Fact]
    public async Task PayrollEmployeeLookup_RequiresPayrollManagementPermission()
    {
        var response = await _client.GetAsync("/api/v1/payroll/employees");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }


    [Fact]
    public async Task PayrollEmployeeLookup_AuthenticatedWithoutPermission_IsForbidden()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/payroll/employees");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", CreateAccessToken(
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }


    [Fact]
    public async Task PayrollEmployeeLookup_WithPermissionButNoTenant_IsForbidden()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/payroll/employees");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", CreateAccessToken(
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim("permission", "payroll.manage")));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static string CreateAccessToken(params Claim[] claims)
    {
        const string signingKey = "integration-tests-only-signing-key-at-least-32-bytes";
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "AurqythGuard",
            audience: "AurqythGuardClients",
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [Fact]
    public async Task PayrollRegister_RequiresPayrollManagementPermission()
    {
        var response = await _client.GetAsync("/api/v1/payroll?page=1&pageSize=25");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PayrollCalculation_RequiresPayrollManagementPermission()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/payroll/calculate", new
        {
            employeeId = Guid.NewGuid(),
            year = 2026,
            month = 12,
            monthlyBasic = 30000m,
            paidDays = 30,
            payableDays = 30,
            currency = "INR",
            reference = "TEST-2026-12",
            components = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PayrollPublication_RequiresPayrollManagementPermission()
    {
        var response = await _client.PostAsync($"/api/v1/payroll/{Guid.NewGuid()}/publish", content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PayrollRegister_AuthenticatedWithoutPermission_IsForbidden()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/payroll?page=1&pageSize=25");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", CreateAccessToken(new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PayrollCalculation_AuthenticatedWithoutPermission_IsForbidden()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payroll/calculate")
        {
            Content = JsonContent.Create(new
            {
                employeeId = Guid.NewGuid(),
                year = 2026,
                month = 12,
                monthlyBasic = 30000m,
                paidDays = 30,
                payableDays = 30,
                currency = "INR",
                reference = "TEST-2026-12",
                components = Array.Empty<object>()
            })
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", CreateAccessToken(new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PayrollPublication_AuthenticatedWithoutPermission_IsForbidden()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payroll/{Guid.NewGuid()}/publish")
        {
            Content = JsonContent.Create(new { })
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", CreateAccessToken(new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

}
