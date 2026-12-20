using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Customers;

public enum CustomerVisitResponseType { Rejection, Feedback, Report }

public sealed class CustomerVisitResponse : Entity
{
    private CustomerVisitResponse() { }
    public CustomerVisitResponse(Guid tenantId, Guid customerId, Guid visitId, CustomerVisitResponseType type, string message)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty || visitId == Guid.Empty)
            throw new ArgumentException("Tenant, customer and visit are required.");
        if (string.IsNullOrWhiteSpace(message) || message.Trim().Length < 3 || message.Trim().Length > 2000)
            throw new ArgumentException("A response between 3 and 2000 characters is required.");
        TenantId = tenantId; CustomerId = customerId; VisitId = visitId; Type = type; Message = message.Trim();
    }
    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid VisitId { get; private set; }
    public CustomerVisitResponseType Type { get; private set; }
    public string Message { get; private set; } = "";
}