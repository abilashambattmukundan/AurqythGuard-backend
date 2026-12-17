namespace AurqythGuard.Domain.Identity;

/// <summary>Defines roles that must authenticate through the organisation's Entra directory.</summary>
public static class AuthenticationPolicy
{
    private static readonly HashSet<string> EntraRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Owner", "Company Owner", "Company Admin", "HR Admin", "Super Admin", "FieldGuard Super Admin"
    };
    public static bool RequiresEntra(IEnumerable<string> roles) => roles.Any(role => EntraRoles.Contains(role.Trim()));
}
