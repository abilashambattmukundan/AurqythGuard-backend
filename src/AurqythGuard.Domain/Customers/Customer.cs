using System.Net.Mail;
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
        ValidateContact(fullName, email, phone);
        if (customerCode.Trim().Length > 40)
            throw new ArgumentException("Customer code exceeds its maximum length.");

        TenantId = tenantId;
        BranchId = branchId;
        CustomerCode = customerCode.Trim().ToUpperInvariant();
        FullName = fullName.Trim();
        Email = NormalizeEmail(email);
        Phone = NormalizePhone(phone);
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

    public void UpdateContact(string fullName, string? email, string? phone)
    {
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(phone))
            throw new ArgumentException("At least one customer contact method is required.");
        ValidateContact(fullName, email, phone);
        var normalizedEmail = NormalizeEmail(email);
        var normalizedPhone = NormalizePhone(phone);
        if (!string.Equals(Email, normalizedEmail, StringComparison.OrdinalIgnoreCase))
            EmailVerifiedAt = null;
        if (!string.Equals(Phone, normalizedPhone, StringComparison.Ordinal))
            PhoneVerifiedAt = null;
        FullName = fullName.Trim();
        Email = normalizedEmail;
        Phone = normalizedPhone;
        Touch();
    }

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

    private static void ValidateContact(string fullName, string? email, string? phone)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length > 160 ||
            (!string.IsNullOrWhiteSpace(email) && email.Trim().Length > 254) ||
            (!string.IsNullOrWhiteSpace(phone) && phone.Trim().Length > 32))
            throw new ArgumentException("One or more customer contact fields are invalid or too long.");
        if (!string.IsNullOrWhiteSpace(email) &&
            (!MailAddress.TryCreate(email.Trim(), out var parsedEmail) ||
             !string.Equals(parsedEmail.Address, email.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("A valid email address is required.");
    }

    private static string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    private static string? NormalizePhone(string? phone) =>
        string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
}