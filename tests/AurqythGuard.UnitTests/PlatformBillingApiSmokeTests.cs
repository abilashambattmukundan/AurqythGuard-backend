using System.Net.Http.Json;
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

public sealed class PlatformBillingApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public PlatformBillingApiSmokeTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    [Theory]
    [InlineData("/api/v1/platform/billing/invoices")]
    [InlineData("/api/v1/platform/billing/invoices/" + "00000000-0000-0000-0000-000000000001")]
    public async Task PlatformInvoiceRead_RequiresPlatformAdmin(string path)
    {
        var response = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PlatformInvoiceCreate_RequiresPlatformAdmin()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/platform/billing/invoices",
            new { tenantId = Guid.NewGuid(), subscriptionId = (Guid?)null, dueDays = 14, taxAmount = 0, idempotencyKey = "test-idempotency-key-12345" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TenantInvoiceRead_RequiresAuthentication()
    {
        var response = await _client.GetAsync("/api/v1/billing/invoices");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
