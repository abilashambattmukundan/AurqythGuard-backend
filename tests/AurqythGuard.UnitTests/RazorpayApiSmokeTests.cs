using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

public sealed class RazorpayApiSmokeTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    public RazorpayApiSmokeTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

    [Fact]
    public async Task TenantOrderCreation_RequiresAuthentication()
    {
        var response = await _client.PostAsJsonAsync($"/api/v1/billing/invoices/{Guid.NewGuid()}/razorpay/order",
            new { idempotencyKey = "test-idempotency-key-00001" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CheckoutVerification_RequiresAuthentication()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/billing/razorpay/verify",
            new { orderId = "order_test", paymentId = "pay_test", signature = new string('a', 64) });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PaymentHistory_RequiresAuthentication()
    {
        var response = await _client.GetAsync($"/api/v1/billing/invoices/{Guid.NewGuid()}/payments");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WebhookWithoutConfiguredSecret_IsUnavailableRatherThanAccepted()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/webhooks/razorpay", new { @event = "payment.captured" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
