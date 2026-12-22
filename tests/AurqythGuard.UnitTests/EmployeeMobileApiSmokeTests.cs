using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

public sealed class EmployeeMobileApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public EmployeeMobileApiSmokeTests(WebApplicationFactory<Program> factory)
    {
        Environment.SetEnvironmentVariable("Jwt__SigningKey", "integration-tests-only-signing-key-at-least-32-bytes");
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AurqythGuard");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AurqythGuardClients");
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("GET", "/api/v1/mobile/campaigns")]
    [InlineData("GET", "/api/v1/mobile/route-plans")]
    [InlineData("GET", "/api/v1/mobile/support-tickets")]
    [InlineData("GET", "/api/v1/schedules/me")]
    [InlineData("GET", "/api/v1/attendance/exceptions/me")]
    [InlineData("GET", "/api/v1/reimbursements/me")]
    [InlineData("GET", "/api/v1/crm/leads/me")]
    [InlineData("GET", "/api/v1/visits/me/00000000-0000-0000-0000-000000000001/evidence/00000000-0000-0000-0000-000000000002")]
    [InlineData("GET", "/api/v1/expenses/me/00000000-0000-0000-0000-000000000001/evidence/00000000-0000-0000-0000-000000000002")]
    [InlineData("GET", "/api/v1/requests/me")]
    [InlineData("GET", "/api/v1/attendance/me")]
    [InlineData("POST", "/api/v1/attendance/sync")]
    [InlineData("POST", "/api/v1/attendance/events")]
    [InlineData("GET", "/api/v1/visits/me")]
    [InlineData("GET", "/api/v1/expenses/me")]
    [InlineData("GET", "/api/v1/documents/me")]
    [InlineData("GET", "/api/v1/payroll/me")]
    [InlineData("GET", "/api/v1/notifications/inbox")]
    [InlineData("GET", "/api/v1/notifications/preferences")]
    [InlineData("PUT", "/api/v1/notifications/preferences")]
    [InlineData("GET", "/api/v1/schedule-exceptions")]
    [InlineData("POST", "/api/v1/schedule-exceptions/00000000-0000-0000-0000-000000000001/review")]
    [InlineData("POST", "/api/v1/schedule-exceptions")]
    [InlineData("PUT", "/api/v1/schedule-exceptions/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/v1/schedule-exceptions/00000000-0000-0000-0000-000000000001/cancel")]
    [InlineData("GET", "/api/v1/mobile/admin/campaigns")]
    [InlineData("POST", "/api/v1/mobile/admin")]
    [InlineData("PATCH", "/api/v1/mobile/admin/campaigns/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/v1/devices/push-token/me")]
    [InlineData("GET", "/api/v1/privacy/me")]
    public async Task EmployeeSelfServiceRoutes_RequireAuthentication(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/mobile/admin/campaigns")]
    [InlineData("POST", "/api/v1/mobile/admin")]
    [InlineData("PATCH", "/api/v1/mobile/admin/campaigns/00000000-0000-0000-0000-000000000001")]
    public async Task MobileAdminRoutes_RejectAuthenticatedUsersWithoutRequestManagePermission(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method is "POST" or "PATCH"
                ? new StringContent("{}", Encoding.UTF8, "application/json")
                : null
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", CreateAccessToken(new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }


    [Theory]
    [InlineData("GET", "/api/v1/schedule-exceptions")]
    [InlineData("POST", "/api/v1/schedule-exceptions")]
    [InlineData("PUT", "/api/v1/schedule-exceptions/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/v1/schedule-exceptions/00000000-0000-0000-0000-000000000001/cancel")]
    public async Task ScheduleExceptionManagementRoutes_RejectAuthenticatedUsersWithoutScheduleManagePermission(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method is "POST" or "PUT"
                ? new StringContent("{}", Encoding.UTF8, "application/json")
                : null
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", CreateAccessToken(new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())));
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ScheduleExceptionReview_RequiresScheduleReviewPermissionInsteadOfScheduleManage()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            "/api/v1/schedule-exceptions/00000000-0000-0000-0000-000000000001/review")
        {
            Content = new StringContent("{\"approve\":true}", Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", CreateAccessToken(
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                new Claim("permission", "schedule.manage")));
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static string CreateAccessToken(params Claim[] claims)
    {
        const string signingKey = "integration-tests-only-signing-key-at-least-32-bytes";
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "AurqythGuard", audience: "AurqythGuardClients", claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1), expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [Fact]
    public async Task CustomerVerificationChallenge_RequiresAuthentication()
    {
        using var content = new StringContent("{\"customerReference\":\"TEST-001\",\"email\":\"customer@example.test\"}", Encoding.UTF8, "application/json");
        var response = await _client.PostAsync("/api/v1/customer-verifications/challenges", content);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task VisitLocationEvidence_RequiresAuthentication()
    {
        var payload = System.Text.Json.JsonSerializer.Serialize(new { latitude = 11.25, longitude = 75.78,
            accuracyMeters = 10, capturedAt = DateTimeOffset.UtcNow, @event = "start" });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        var response = await _client.PostAsync($"/api/v1/visits/me/{Guid.NewGuid()}/location", content);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
