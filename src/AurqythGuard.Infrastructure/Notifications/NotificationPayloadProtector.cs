using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace AurqythGuard.Infrastructure.Notifications;

public interface INotificationPayloadProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
}

public sealed class NotificationPayloadProtector(IConfiguration configuration) : INotificationPayloadProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public string Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var input = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = new byte[input.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(GetKey(), TagSize))
            aes.Encrypt(nonce, input, ciphertext, tag);

        return $"v1.{Convert.ToBase64String(nonce)}.{Convert.ToBase64String(tag)}.{Convert.ToBase64String(ciphertext)}";
    }

    public string Unprotect(string protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
            throw new CryptographicException("Protected notification payload is empty.");

        var parts = protectedValue.Split('.');
        if (parts.Length != 4 || parts[0] != "v1")
            throw new CryptographicException("Protected notification payload has an unsupported format.");

        var nonce = Convert.FromBase64String(parts[1]);
        var tag = Convert.FromBase64String(parts[2]);
        var ciphertext = Convert.FromBase64String(parts[3]);
        if (nonce.Length != NonceSize || tag.Length != TagSize)
            throw new CryptographicException("Protected notification payload is invalid.");

        var plaintext = new byte[ciphertext.Length];
        using (var aes = new AesGcm(GetKey(), TagSize))
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
        return Encoding.UTF8.GetString(plaintext);
    }

    private byte[] GetKey()
    {
        var configured = configuration["Jwt:SigningKey"] ?? "";
        var bytes = Encoding.UTF8.GetBytes(configured);
        if (bytes.Length < 32)
            throw new InvalidOperationException("A JWT signing key of at least 32 bytes is required to protect notification payloads.");
        return SHA256.HashData(Encoding.UTF8.GetBytes($"AurqythGuard.NotificationPayload.v1:{configured}"));
    }
}
