using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Customers;

public enum CustomerStatus { Active, Inactive }

public sealed class Customer : Entity
{
    private Customer() { }

    public Customer(Guid tenantId, Guid branchId, string customerCode, string fullName, string? email, string? phone)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty)
            throw new ArgumentException("Tenant and branch are required.");
        if (string.IsNullOrWhiteSpace(customerCode) || string.IsNullOrWhiteSpace(fullName))
            throw new ArgumentException("Customer code and full name are required.");
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(phone))
            throw new ArgumentException("At least one customer contact method is required.");

        TenantId = tenantId;
        BranchId = branchId;
        CustomerCode = customerCode.Trim().ToUpperInvariant();
        FullName = fullName.Trim();
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        Status = CustomerStatus.Active;
    }

    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string CustomerCode { get; private set; } = "";
    public string FullName { get; private set; } = "";
    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public CustomerStatus Status { get; private set; }
    public DateTimeOffset? EmailVerifiedAt { get; private set; }
    public DateTimeOffset? PhoneVerifiedAt { get; private set; }

    public void MarkContactVerified(string channel, DateTimeOffset verifiedAt)
    {
        if (string.Equals(channel, "email", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(Email))
            EmailVerifiedAt = verifiedAt;
        else if (string.Equals(channel, "sms", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(Phone))
            PhoneVerifiedAt = verifiedAt;
        else
            throw new InvalidOperationException("The requested customer contact method is not available.");
        Touch();
    }

    public void Deactivate()
    {
        Status = CustomerStatus.Inactive;
        Touch();
    }
}
