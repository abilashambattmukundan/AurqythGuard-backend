using System.Security.Cryptography;
using System.Text;

namespace AurqythGuard.Api;

public static class RazorpaySignature
{
    public static bool VerifyCheckout(string orderId, string paymentId, string secret, string signature)
    {
        if (string.IsNullOrWhiteSpace(orderId) || string.IsNullOrWhiteSpace(paymentId)) return false;
        return Verify(Encoding.UTF8.GetBytes($"{orderId}|{paymentId}"), secret, signature);
    }

    public static bool VerifyWebhook(ReadOnlySpan<byte> rawBody, string secret, string signature) =>
        Verify(rawBody, secret, signature);

    private static bool Verify(ReadOnlySpan<byte> message, string secret, string supplied)
    {
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(supplied)) return false;
        try
        {
            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), message);
            var actual = Convert.FromHexString(supplied);
            return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException) { return false; }
    }
}
