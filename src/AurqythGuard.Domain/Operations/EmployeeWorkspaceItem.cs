using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Operations;

/// <summary>Tenant- and employee-scoped workflow record. Category-specific validation is enforced by the API.</summary>
public sealed class EmployeeWorkspaceItem : Entity
{
    private EmployeeWorkspaceItem() { }
    public EmployeeWorkspaceItem(Guid tenantId, Guid employeeId, Guid? branchId, string category,
        string title, string description, string payloadJson)
    {
        if (tenantId == Guid.Empty || employeeId == Guid.Empty) throw new ArgumentException("Tenant and employee scope are required.");
        if (string.IsNullOrWhiteSpace(category) || category.Length > 48) throw new ArgumentException("A valid category is required.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 180) throw new ArgumentException("Title is required and must not exceed 180 characters.");
        if ((description ?? "").Length > 4000 || (payloadJson ?? "").Length > 16000) throw new ArgumentException("Workspace content exceeds the permitted size.");
        TenantId=tenantId; EmployeeId=employeeId; BranchId=branchId; Category=category.Trim().ToLowerInvariant();
        Title=title.Trim(); Description=(description??"").Trim(); PayloadJson=payloadJson??"{}"; Status="Submitted";
    }
    public Guid TenantId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string Category { get; private set; }="";
    public string Title { get; private set; }="";
    public string Description { get; private set; }="";
    public string PayloadJson { get; private set; }="{}";
    public string Status { get; private set; }="Submitted";
    public DateTimeOffset? CompletedAt { get; private set; }
    public void Assign()\n    {\n        if (Status != "Submitted") throw new InvalidOperationException("Only new workflow records can be assigned.");\n        Status = "Assigned";\n        Touch();\n    }\n\n    public void UpdatePayload(string payloadJson)\n    {\n        if ((payloadJson ?? "").Length > 16000) throw new ArgumentException("Payload exceeds 16 KB.");\n        PayloadJson = payloadJson ?? "{}";\n        Touch();\n    }\n    public void Transition(string next)
    {
        var allowed=(Status,next) switch {
            ("Submitted","InProgress")=>true,("Submitted","Acknowledged")=>true,\n            ("Assigned","Acknowledged")=>true,("Assigned","InProgress")=>true,("Assigned","Cancelled")=>true,
            ("InProgress","Completed")=>true,("Acknowledged","Completed")=>true,
            ("Submitted","Cancelled")=>true,("InProgress","Cancelled")=>true,_=>false
        };
        if(!allowed) throw new InvalidOperationException("The requested workflow transition is not allowed.");
        Status=next; if(next is "Completed" or "Cancelled") CompletedAt=DateTimeOffset.UtcNow; Touch();
    }
}
