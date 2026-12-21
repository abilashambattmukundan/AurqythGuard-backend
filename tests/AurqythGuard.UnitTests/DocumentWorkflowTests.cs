using AurqythGuard.Domain.Operations;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class DocumentWorkflowTests
{
    [Fact]
    public void Template_rejects_invalid_retention_period()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DocumentTemplate(Guid.NewGuid(), "POLICY", "Policy", 1, "Content", 0, false));
    }

    [Fact]
    public void Assignment_snapshots_template_version_and_content()
    {
        var tenant = Guid.NewGuid();
        var template = new DocumentTemplate(tenant, "CODE", "Policy", 2, "Version two", 365, true);
        var assignment = new EmployeeDocumentAssignment(tenant, Guid.NewGuid(), Guid.NewGuid(), template, null);
        Assert.Equal(2, assignment.TemplateVersion);
        Assert.Equal("Version two", assignment.ContentSnapshot);
        Assert.True(assignment.RequiresSignature);
    }

    [Fact]
    public void Acknowledgement_is_one_time_and_persists_hashed_evidence()
    {
        var template = new DocumentTemplate(Guid.NewGuid(), "CODE", "Policy", 1, "Content", 365, true);
        var assignment = new EmployeeDocumentAssignment(template.TenantId, Guid.NewGuid(), Guid.NewGuid(), template, null);
        assignment.Acknowledge(Guid.NewGuid(), "Employee Name", "I acknowledge receipt.");
        Assert.Equal("Acknowledged", assignment.State);
        Assert.NotNull(assignment.SignatureEvidenceHash);
        Assert.Equal(64, assignment.SignatureEvidenceHash!.Length);
        Assert.Throws<InvalidOperationException>(() =>
            assignment.Acknowledge(Guid.NewGuid(), "Employee Name", "I acknowledge again."));
    }

    [Fact]
    public void Deactivated_template_cannot_be_assigned_again()
    {
        var template = new DocumentTemplate(Guid.NewGuid(), "CODE", "Policy", 1, "Immutable content", 365, false);
        template.Deactivate();
        Assert.False(template.IsActive);
        Assert.Throws<InvalidOperationException>(() =>
            new EmployeeDocumentAssignment(template.TenantId, Guid.NewGuid(), Guid.NewGuid(), template, null));
    }

    [Fact]
    public void Assignment_cannot_be_archived_before_retention_expires()
    {
        var template = new DocumentTemplate(Guid.NewGuid(), "CODE", "Policy", 1, "Content", 365, false);
        var assignment = new EmployeeDocumentAssignment(
    template.TenantId,
    Guid.NewGuid(), // BranchId
    Guid.NewGuid(), // EmployeeId
    template,
    null);
        Assert.Throws<InvalidOperationException>(() => assignment.Archive(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Expired_assignment_can_be_archived()
    {
        var template = new DocumentTemplate(Guid.NewGuid(), "CODE", "Policy", 1, "Content", 1, false);
        var assignment = new EmployeeDocumentAssignment(
    template.TenantId,
    Guid.NewGuid(), // BranchId
    Guid.NewGuid(), // EmployeeId
    template,
    null);
        assignment.Archive(DateTimeOffset.UtcNow.AddDays(2));
        Assert.Equal("Archived", assignment.State);
        Assert.NotNull(assignment.ArchivedAt);
    }
}
