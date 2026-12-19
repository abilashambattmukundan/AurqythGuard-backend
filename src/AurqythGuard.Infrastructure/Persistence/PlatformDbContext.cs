using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Infrastructure.Persistence;

/// <summary>
/// Separate database context for explicitly authorized platform-administration workflows.
/// It uses a dedicated database login with cross-tenant policies and must never be injected
/// into tenant-facing endpoints.
/// </summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options)
    : AppDbContext(options)
{
}
