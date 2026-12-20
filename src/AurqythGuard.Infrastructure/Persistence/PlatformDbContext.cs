using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Infrastructure.Persistence;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options)
    : AppDbContext(options)
{
}
