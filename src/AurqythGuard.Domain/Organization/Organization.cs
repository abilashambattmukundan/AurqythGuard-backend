using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Organization;

public sealed class Tenant : Entity
{
    private Tenant() { }
    public Tenant(string name, string code)
    {
        Name = string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("Name required.") : name.Trim();
        Code = string.IsNullOrWhiteSpace(code) ? throw new ArgumentException("Code required.") : code.Trim().ToUpperInvariant();
        IsActive = true;
    }
    public string Name { get; private set; } = "";
    public string Code { get; private set; } = "";
    public bool IsActive { get; private set; }
}

public sealed class Branch : Entity
{
    private Branch() { }
    public Branch(Guid tenantId, string name, string code, string timeZoneId)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("Tenant required.");
        TenantId = tenantId;
        Name = name.Trim();
        Code = code.Trim().ToUpperInvariant();
        TimeZoneId = timeZoneId;
        IsActive = true;
    }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = "";
    public string Code { get; private set; } = "";
    public string TimeZoneId { get; private set; } = "UTC";
    public bool IsActive { get; private set; }
}
