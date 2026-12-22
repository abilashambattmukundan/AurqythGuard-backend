using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

/// <summary>
/// Verifies that the reporting and investigation lifecycle routes consumed by
/// the frontend are actually mapped and protected by the expected auth pipeline.
/// Successful tenant/branch-scoped workflows are covered by database-backed
/// integration tests and deployed acceptance tests, not by anonymous smoke tests.
/// </summary>
public sealed class CrossApplicationContractSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public CrossApplicationContractSmokeTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Theory]
    [InlineData("GET", "/api/v1/reports/overview")]
    [InlineData("GET", "/api/v1/reports/attendance")]
    [InlineData("GET", "/api/v1/reports/crm")]
    [InlineData("GET", "/api/v1/reports/visits")]
    [InlineData("GET", "/api/v1/reports/performance")]
    [InlineData("GET", "/api/v1/reports/territories")]
    [InlineData("GET", "/api/v1/exports/attendance.csv")]
    [InlineData("GET", "/api/v1/exports/employees.csv")]
    [InlineData("GET", "/api/v1/exports/crm-leads.csv")]
    [InlineData("GET", "/api/v1/exports/visits.csv")]
    [InlineData("GET", "/api/v1/exports/expenses.csv")]
    [InlineData("GET", "/api/v1/exports/attendance.xlsx")]
    [InlineData("GET", "/api/v1/exports/employees.xlsx")]
    [InlineData("GET", "/api/v1/exports/crm-leads.xlsx")]
    [InlineData("GET", "/api/v1/exports/visits.xlsx")]
    [InlineData("GET", "/api/v1/exports/expenses.xlsx")]
    [InlineData("GET", "/api/v1/support/investigations/00000000-0000-0000-0000-000000000001/risk-signals")]
    [InlineData("GET", "/api/v1/support/investigations/00000000-0000-0000-0000-000000000001/explanation-requests")]
    [InlineData("GET", "/api/v1/support/investigations/00000000-0000-0000-0000-000000000001/customer-confirmations")]
    [InlineData("GET", "/api/v1/support/investigations/00000000-0000-0000-0000-000000000001/appeals")]
    [InlineData("PATCH", "/api/v1/support/investigations/00000000-0000-0000-0000-000000000001/close")]
    [InlineData("PATCH", "/api/v1/support/investigations/00000000-0000-0000-0000-000000000001/reopen")]
    [InlineData("POST", "/api/v1/support/investigation-explanations/00000000-0000-0000-0000-000000000001/cancel")]
    [InlineData("POST", "/api/v1/support/investigation-confirmations/00000000-0000-0000-0000-000000000001/cancel")]
    public async Task FrontendConsumedRoutes_AreMappedAndRequireAuthentication(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is "POST" or "PATCH")
            request.Content = JsonContent.Create(new { reason = "contract smoke test", rationale = "contract smoke test", disposition = "NoAction" });

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
