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
}
