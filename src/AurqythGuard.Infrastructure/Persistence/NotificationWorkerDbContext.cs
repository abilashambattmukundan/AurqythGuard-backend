using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Infrastructure.Persistence;

/// <summary>
/// Separate EF Core context for the cross-tenant notification dispatcher.
/// It deliberately does not receive the request-scoped tenant session interceptor.
/// Its database login must be a dedicated, least-privilege worker role.
/// </summary>
public sealed class NotificationWorkerDbContext(DbContextOptions<NotificationWorkerDbContext> options)
    : AppDbContext(options)
{
}
