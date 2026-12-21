using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Operations;

/// <summary>
/// Versioned salary policy for either one employee or the default for a branch.
/// Payroll calculations copy the selected values into their immutable breakdown snapshot.
/// </summary>
public sealed class PayrollSalaryStructure : Entity
{
    private PayrollSalaryStructure() { }

    public PayrollSalaryStructure(
        Guid tenantId,
        Guid branchId,
        Guid? employeeId,
        string name,
        decimal monthlyBasic,
        string currency,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        string componentsJson,
        Guid createdBy)
    {
        if (tenantId == Guid.Empty || branchId == Guid.Empty || createdBy == Guid.Empty)
            throw new ArgumentException("Tenant, branch and creator are required.");
        if (employeeId == Guid.Empty)
            throw new ArgumentException("Employee identifier cannot be empty.", nameof(employeeId));
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120)
            throw new ArgumentException("A salary structure name of at most 120 characters is required.", nameof(name));
        if (monthlyBasic < 0)
            throw new ArgumentOutOfRangeException(nameof(monthlyBasic));
        if (string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3 || !currency.Trim().All(char.IsAsciiLetter))
            throw new ArgumentException("Currency must be a three-letter ISO code.", nameof(currency));
        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
            throw new ArgumentException("Effective end date cannot precede the start date.");
        if (string.IsNullOrWhiteSpace(componentsJson))
            throw new ArgumentException("Component configuration is required.", nameof(componentsJson));

        using var document = System.Text.Json.JsonDocument.Parse(componentsJson);
        if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
            throw new ArgumentException("Component configuration must be a JSON array.", nameof(componentsJson));

        TenantId = tenantId;
        BranchId = branchId;
        EmployeeId = employeeId;
        Name = name.Trim();
        MonthlyBasic = decimal.Round(monthlyBasic, 2, MidpointRounding.AwayFromZero);
        Currency = currency.Trim().ToUpperInvariant();
        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
        ComponentsJson = componentsJson;
        CreatedBy = createdBy;
        IsActive = true;
    }

    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public string Name { get; private set; } = "";
    public decimal MonthlyBasic { get; private set; }
    public string Currency { get; private set; } = "INR";
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public string ComponentsJson { get; private set; } = "[]";
    public Guid CreatedBy { get; private set; }
    public bool IsActive { get; private set; }

    public bool IsEffectiveOn(DateOnly date) =>
        IsActive && EffectiveFrom <= date && (EffectiveTo is null || EffectiveTo >= date);

    public void Deactivate()
    {
        if (!IsActive) return;
        IsActive = false;
        Touch();
    }
}
