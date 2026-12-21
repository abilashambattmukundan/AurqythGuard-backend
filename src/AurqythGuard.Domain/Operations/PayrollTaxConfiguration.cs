using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Operations;

/// <summary>Tenant-configured statutory employee deductions effective for a payroll period.</summary>
public sealed class PayrollTaxConfiguration : Entity
{
    private PayrollTaxConfiguration() { }

    public PayrollTaxConfiguration(Guid tenantId, Guid branchId, string name, DateOnly effectiveFrom,
        DateOnly? effectiveTo, string componentsJson, Guid createdBy)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || createdBy == Guid.Empty)
            throw new ArgumentException("Tenant, branch and creator are required.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120)
            throw new ArgumentException("A tax configuration name of at most 120 characters is required.", nameof(name));
        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
            throw new ArgumentException("Effective end date cannot precede the start date.");
        if (string.IsNullOrWhiteSpace(componentsJson))
            throw new ArgumentException("Tax components are required.", nameof(componentsJson));
        using var document = System.Text.Json.JsonDocument.Parse(componentsJson);
        if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
            throw new ArgumentException("Tax components must be a JSON array.", nameof(componentsJson));

        var components = System.Text.Json.JsonSerializer.Deserialize<List<PayrollComponentInput>>(componentsJson) ?? [];
        if (components.Count == 0 || components.Any(x => x.Kind != PayrollComponentKind.Deduction || !x.IsStatutory))
            throw new ArgumentException("Tax configuration must contain statutory employee-deduction components only.", nameof(componentsJson));

        TenantId = tenantId; BranchId = branchId; Name = name.Trim();
        EffectiveFrom = effectiveFrom; EffectiveTo = effectiveTo;
        ComponentsJson = componentsJson; CreatedBy = createdBy; IsActive = true;
    }

    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string Name { get; private set; } = "";
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public string ComponentsJson { get; private set; } = "[]";
    public Guid CreatedBy { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsEffectiveOn(DateOnly date) => IsActive && EffectiveFrom <= date && (EffectiveTo is null || EffectiveTo >= date);
    public void Deactivate() { if (!IsActive) return; IsActive = false; Touch(); }
}
