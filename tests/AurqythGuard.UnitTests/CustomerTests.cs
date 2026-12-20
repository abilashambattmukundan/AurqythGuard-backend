using AurqythGuard.Domain.Customers;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class CustomerTests
{
    [Fact]
    public void Constructor_NormalizesCustomerCodeAndEmail()
    {
        var customer = new Customer(Guid.NewGuid(), Guid.NewGuid(), " c-100 ", "Ada Lovelace",
            "ADA@example.com", "+919876543210");
        Assert.Equal("C-100", customer.CustomerCode);
        Assert.Equal("ada@example.com", customer.Email);
        Assert.Equal(CustomerStatus.Active, customer.Status);
    }

    [Fact]
    public void Constructor_RequiresAtLeastOneContactMethod()
    {
        Assert.Throws<ArgumentException>(() =>
            new Customer(Guid.NewGuid(), Guid.NewGuid(), "C-101", "Grace Hopper", null, null));
    }

    [Fact]
    public void MarkContactVerified_UpdatesOnlySelectedContact()
    {
        var customer = new Customer(Guid.NewGuid(), Guid.NewGuid(), "C-102", "Katherine Johnson",
            "katherine@example.com", "+919876543210");
        var now = DateTimeOffset.UtcNow;
        customer.MarkContactVerified("email", now);
        Assert.Equal(now, customer.EmailVerifiedAt);
        Assert.Null(customer.PhoneVerifiedAt);
    }

    [Fact]
    public void UpdateContact_NormalizesValuesAndResetsVerificationForChangedContact()
    {
        var customer = new Customer(Guid.NewGuid(), Guid.NewGuid(), "C-103", "Grace Hopper",
            "grace@example.com", "+919876543210");
        customer.MarkContactVerified("email", DateTimeOffset.UtcNow);
        customer.MarkContactVerified("sms", DateTimeOffset.UtcNow);

        customer.UpdateContact("Grace Brewster Hopper", "NEW@example.com", "+919876543210");

        Assert.Equal("Grace Brewster Hopper", customer.FullName);
        Assert.Equal("new@example.com", customer.Email);
        Assert.Null(customer.EmailVerifiedAt);
        Assert.NotNull(customer.PhoneVerifiedAt);
    }

    [Fact]
    public void UpdateContact_RejectsRemovingEveryContactMethod()
    {
        var customer = new Customer(Guid.NewGuid(), Guid.NewGuid(), "C-104", "Grace Hopper",
            "grace@example.com", null);
        Assert.Throws<ArgumentException>(() => customer.UpdateContact("Grace Hopper", null, null));
    }

    [Fact]
    public void UpdateContact_RejectsInvalidEmail()
    {
        var customer = new Customer(Guid.NewGuid(), Guid.NewGuid(), "C-105", "Grace Hopper",
            "grace@example.com", null);
        Assert.Throws<ArgumentException>(() => customer.UpdateContact("Grace Hopper", "not-an-email", null));
    }
    [Fact]
    public void CustomerRefreshToken_RotatesOnlyOnce()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new CustomerRefreshToken(Guid.NewGuid(), Guid.NewGuid(), new string('A', 64),
            now.AddDays(10), "device-1", "test-agent", "127.0.0.1");
        Assert.True(token.IsActive(now));
        Assert.True(token.Revoke(new string('B', 64), now));
        Assert.False(token.IsActive(now));
        Assert.Equal(new string('B', 64), token.ReplacedByTokenHash);
        Assert.False(token.Revoke(null, now.AddSeconds(1)));
    }

    [Fact]
    public void CustomerRefreshToken_RequiresTenantCustomerAndHash()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentException>(() => new CustomerRefreshToken(Guid.Empty, Guid.NewGuid(),
            new string('A', 64), now.AddDays(1), null, null, null));
        Assert.Throws<ArgumentException>(() => new CustomerRefreshToken(Guid.NewGuid(), Guid.NewGuid(),
            "plaintext", now.AddDays(1), null, null, null));
    }

}