using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Operations;

public sealed class DocumentTemplate : Entity
{
    private DocumentTemplate() { }

    public DocumentTemplate(Guid tenantId, string code, string title, int version, string content,
        int retentionDays, bool requiresSignature)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 64) throw new ArgumentException("A document code up to 64 characters is required.", nameof(code));
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) throw new ArgumentException("A title up to 200 characters is required.", nameof(title));
        if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
        if (string.IsNullOrWhiteSpace(content) || content.Length > 100_000) throw new ArgumentException("Document content is required and must not exceed 100 KB.", nameof(content));
        if (retentionDays is < 1 or > 36500) throw new ArgumentOutOfRangeException(nameof(retentionDays));
        TenantId = tenantId; Code = code.Trim().ToUpperInvariant(); Title = title.Trim();
        VersionNumber = version; Content = content; RetentionDays = retentionDays;
        RequiresSignature = requiresSignature; IsActive = true;
    }

    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";
    public int VersionNumber { get; private set; }
    public string Content { get; private set; } = "";
    public int RetentionDays { get; private set; }
    public bool RequiresSignature { get; private set; }
    public bool IsActive { get; private set; }
    public void Deactivate() { IsActive = false; Touch(); }
}

public sealed class EmployeeDocumentAssignment : Entity
{
    private EmployeeDocumentAssignment() { }

    public EmployeeDocumentAssignment(Guid tenantId, Guid branchId, Guid employeeId, DocumentTemplate template, DateTimeOffset? dueAt)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || employeeId == Guid.Empty) throw new ArgumentException("Tenant and employee are required.");
        if (template.TenantId != tenantId || !template.IsActive) throw new InvalidOperationException("The document template is unavailable for this tenant.");
        TenantId = tenantId; BranchId = branchId; EmployeeId = employeeId; TemplateId = template.Id;
        TemplateCode = template.Code; Title = template.Title; TemplateVersion = template.VersionNumber;
        ContentSnapshot = template.Content; RequiresSignature = template.RequiresSignature;
        AssignedAt = DateTimeOffset.UtcNow; DueAt = dueAt;
        RetentionUntil = AssignedAt.AddDays(template.RetentionDays);
        State = "Assigned";
    }

    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid EmployeeId { get; private set; }
    public Guid TemplateId { get; private set; }
    public string TemplateCode { get; private set; } = "";
    public string Title { get; private set; } = "";
    public int TemplateVersion { get; private set; }
    public string ContentSnapshot { get; private set; } = "";
    public bool RequiresSignature { get; private set; }
    public DateTimeOffset AssignedAt { get; private set; }
    public DateTimeOffset? DueAt { get; private set; }
    public DateTimeOffset RetentionUntil { get; private set; }
    public string State { get; private set; } = "Assigned";
    public DateTimeOffset? AcknowledgedAt { get; private set; }
    public Guid? AcknowledgedByUserId { get; private set; }
    public string? SignatoryName { get; private set; }
    public string? SignatureEvidenceHash { get; private set; }
    public string? AcknowledgementText { get; private set; }
    public DateTimeOffset? ArchivedAt { get; private set; }

    public void Acknowledge(Guid userId, string signatoryName, string acknowledgementText)
    {
        if (State != "Assigned") throw new InvalidOperationException("Only an assigned document can be acknowledged.");
        if (userId == Guid.Empty) throw new ArgumentException("Acknowledging user is required.", nameof(userId));
        if (string.IsNullOrWhiteSpace(signatoryName) || signatoryName.Trim().Length > 160)
            throw new ArgumentException("A signatory name up to 160 characters is required.", nameof(signatoryName));
        if (string.IsNullOrWhiteSpace(acknowledgementText) || acknowledgementText.Trim().Length > 1000)
            throw new ArgumentException("Acknowledgement text up to 1000 characters is required.", nameof(acknowledgementText));
        var now = DateTimeOffset.UtcNow;
        var evidence = $"{Id:N}|{userId:N}|{now:O}|{signatoryName.Trim()}|{acknowledgementText.Trim()}|{TemplateVersion}";
        SignatureEvidenceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(evidence)));
        SignatoryName = signatoryName.Trim(); AcknowledgementText = acknowledgementText.Trim();
        AcknowledgedByUserId = userId; AcknowledgedAt = now; State = "Acknowledged"; Touch();
    }

    public void Archive(DateTimeOffset now)
    {
        if (State == "Archived") return;
        if (now < RetentionUntil) throw new InvalidOperationException("The document retention period has not expired.");
        State = "Archived"; ArchivedAt = now; Touch();
    }
}
