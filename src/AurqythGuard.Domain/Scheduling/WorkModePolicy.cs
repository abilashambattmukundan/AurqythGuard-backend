using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Scheduling;

public enum WorkMode { OnSite, Remote, Hybrid }

public sealed class WorkModePolicy : Entity
{
    private WorkModePolicy() { }

    public WorkModePolicy(Guid tenantId, Guid? branchId, Guid? employeeId, WorkMode mode,
        int remoteDaysPerWeek, DateOnly effectiveFrom, DateOnly? effectiveTo, string reason, Guid createdBy)
    {
        if (tenantId == Guid.Empty || createdBy == Guid.Empty) throw new ArgumentException("Tenant and creator are required.");
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (branchId == Guid.Empty || employeeId == Guid.Empty) throw new ArgumentException("Optional scope identifiers cannot be empty.");
        if (effectiveTo is not null && effectiveTo < effectiveFrom) throw new ArgumentException("Effective end date must not precede start date.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 1000) throw new ArgumentException("A reason of at most 1000 characters is required.");
        if (remoteDaysPerWeek is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(remoteDaysPerWeek));
        if (mode == WorkMode.OnSite && remoteDaysPerWeek != 0) throw new ArgumentException("On-site policies cannot allow remote days.");
        if (mode == WorkMode.Remote && remoteDaysPerWeek != 7) throw new ArgumentException("Remote policies must allow seven remote days.");
        if (mode == WorkMode.Hybrid && remoteDaysPerWeek is < 1 or > 6) throw new ArgumentException("Hybrid policies require one to six remote days.");
        TenantId = tenantId; BranchId = branchId; EmployeeId = employeeId; Mode = mode;
        RemoteDaysPerWeek = remoteDaysPerWeek; EffectiveFrom = effectiveFrom; EffectiveTo = effectiveTo;
        Reason = reason.Trim(); CreatedBy = createdBy;
    }

    public Guid TenantId { get; private set; }
    public Guid? BranchId { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public WorkMode Mode { get; private set; }
    public int RemoteDaysPerWeek { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public string Reason { get; private set; } = "";
    public Guid CreatedBy { get; private set; }
}
