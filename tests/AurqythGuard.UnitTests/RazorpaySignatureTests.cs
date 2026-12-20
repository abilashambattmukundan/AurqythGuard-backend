using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Api;

namespace AurqythGuard.UnitTests;

public sealed class RazorpaySignatureTests
{
    [Fact]
    public void CheckoutSignature_AcceptsValidOrderAndPaymentPair()
    {
        const string secret = "test-secret-with-sufficient-entropy";
        const string order = "order_123";
        const string payment = "pay_456";
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes($"{order}|{payment}"))).ToLowerInvariant();

        Assert.True(RazorpaySignature.VerifyCheckout(order, payment, secret, signature));
        Assert.False(RazorpaySignature.VerifyCheckout("order_other", payment, secret, signature));
        Assert.False(RazorpaySignature.VerifyCheckout(order, payment, secret, new string('0', 64)));
    }

    [Fact]
    public void WebhookSignature_UsesExactRawRequestBytes()
    {
        const string secret = "webhook-secret";
        var raw = Encoding.UTF8.GetBytes("{ \"event\": \"payment.captured\", \"amount\": 12345 }");
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), raw));

        Assert.True(RazorpaySignature.VerifyWebhook(raw, secret, signature));
        Assert.False(RazorpaySignature.VerifyWebhook(Encoding.UTF8.GetBytes("{\"event\":\"payment.captured\",\"amount\":12345}"), secret, signature));
        Assert.False(RazorpaySignature.VerifyWebhook(raw, secret, "not-hex"));
    }

    [Fact]
    public void Signatures_RejectMissingSecretsAndValues()
    {
        Assert.False(RazorpaySignature.VerifyCheckout("", "pay_1", "secret", "abcd"));
        Assert.False(RazorpaySignature.VerifyWebhook([], "", "abcd"));
    }
}
