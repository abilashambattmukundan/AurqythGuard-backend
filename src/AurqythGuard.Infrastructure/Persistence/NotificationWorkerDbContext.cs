using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Infrastructure.Persistence;

public sealed class NotificationWorkerDbContext(DbContextOptions<NotificationWorkerDbContext> options)
    : AppDbContext(options)
{
}
