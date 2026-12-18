using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Customers;

public enum CustomerVerificationMethod { Otp, Qr }
public enum CustomerVerificationState { Pending, Verified, Locked, Expired, Revoked }

public sealed class CustomerVerificationChallenge : Entity
{
    private CustomerVerificationChallenge() { }

    public CustomerVerificationChallenge(
        Guid id,
        Guid tenantId,
        Guid customerId,
        Guid? visitId,
        CustomerVerificationMethod method,
        string channel,
        string secretHash,
        DateTimeOffset expiresAt)
    {
        if (id == Guid.Empty || tenantId == Guid.Empty || customerId == Guid.Empty)
            throw new ArgumentException("Challenge, tenant and customer identifiers are required.");
        if (string.IsNullOrWhiteSpace(secretHash) || secretHash.Length != 64)
            throw new ArgumentException("A SHA-256 HMAC hash is required.");
        if (expiresAt <= DateTimeOffset.UtcNow)
            throw new ArgumentException("Challenge expiry must be in the future.");
        if (method == CustomerVerificationMethod.Qr && visitId is null)
            throw new ArgumentException("A visit is required for QR confirmation.");

        Id = id;
        TenantId = tenantId;
        CustomerId = customerId;
        VisitId = visitId;
        Method = method;
        Channel = channel.Trim().ToLowerInvariant();
        SecretHash = secretHash;
        ExpiresAt = expiresAt;
        State = CustomerVerificationState.Pending;
    }

    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid? VisitId { get; private set; }
    public CustomerVerificationMethod Method { get; private set; }
    public string Channel { get; private set; } = "";
    public string SecretHash { get; private set; } = "";
    public CustomerVerificationState State { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? VerifiedAt { get; private set; }
    public int FailedAttempts { get; private set; }

    public bool TryVerify(string suppliedHash, DateTimeOffset now)
    {
        if (State != CustomerVerificationState.Pending)
            return false;

        if (now >= ExpiresAt)
        {
            State = CustomerVerificationState.Expired;
            Touch();
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(SecretHash);
        var supplied = Encoding.ASCII.GetBytes(suppliedHash ?? "");
        var matches = expected.Length == supplied.Length &&
                      CryptographicOperations.FixedTimeEquals(expected, supplied);

        if (!matches)
        {
            FailedAttempts++;
            if (FailedAttempts >= 5)
                State = CustomerVerificationState.Locked;
            Touch();
            return false;
        }

        State = CustomerVerificationState.Verified;
        VerifiedAt = now;
        Touch();
        return true;
    }

    public void Revoke()
    {
        if (State == CustomerVerificationState.Pending)
        {
            State = CustomerVerificationState.Revoked;
            Touch();
        }
    }
}
