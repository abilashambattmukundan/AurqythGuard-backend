using AurqythGuard.Infrastructure.Notifications;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class NotificationPayloadProtectorTests
{
    [Fact]
    public void ProtectAndUnprotect_RoundTripsWithoutPersistingPlaintext()
    {
        var configuration = new ConfigurationManager();
        configuration["Jwt:SigningKey"] = new string('K', 48);
        var protector = new NotificationPayloadProtector(configuration);
        const string payload = "{\"destination\":\"customer@example.com\",\"code\":\"123456\"}";

        var protectedValue = protector.Protect(payload);

        Assert.DoesNotContain("123456", protectedValue);
        Assert.Equal(payload, protector.Unprotect(protectedValue));
    }

    [Fact]
    public void Unprotect_RejectsTamperedCiphertext()
    {
        var configuration = new ConfigurationManager();
        configuration["Jwt:SigningKey"] = new string('K', 48);
        var protector = new NotificationPayloadProtector(configuration);
        var protectedValue = protector.Protect("sensitive-payload");
        var parts = protectedValue.Split('.');
        var bytes = Convert.FromBase64String(parts[3]);
        bytes[0] ^= 0x01;
        parts[3] = Convert.ToBase64String(bytes);

        // .NET may throw a specific CryptographicException subtype
        // (AuthenticationTagMismatchException) for AES-GCM tag failures.
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(
            () => protector.Unprotect(string.Join('.', parts)));
    }
}
