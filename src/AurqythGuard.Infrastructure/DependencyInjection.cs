using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Security;
using AurqythGuard.Infrastructure.Notifications;
using AurqythGuard.Infrastructure.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AurqythGuard.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connection = configuration.GetConnectionString("Default");
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantSessionInterceptor>();

        if (!string.IsNullOrWhiteSpace(connection))
            services.AddDbContext<AppDbContext>((sp, options) =>
                options.UseNpgsql(connection)
                    .AddInterceptors(sp.GetRequiredService<TenantSessionInterceptor>()));

        // The notification dispatcher is intentionally isolated from the request DbContext.
        // In Development/Test it may fall back to Default for compatibility; Production
        // startup requires a separately credentialed NotificationWorker connection string.
        var workerConnection = configuration.GetConnectionString("NotificationWorker");
        if (string.IsNullOrWhiteSpace(workerConnection))
            workerConnection = connection;

        if (!string.IsNullOrWhiteSpace(workerConnection))
            services.AddDbContext<NotificationWorkerDbContext>(options =>
                options.UseNpgsql(workerConnection));

        // Platform administration uses a distinct login with explicit cross-tenant RLS
        // policies. In Development/Test only, retain the default connection fallback.
        var platformConnection = configuration.GetConnectionString("Platform");
        if (string.IsNullOrWhiteSpace(platformConnection))
            platformConnection = connection;

        if (!string.IsNullOrWhiteSpace(platformConnection))
            services.AddDbContext<PlatformDbContext>(options =>
                options.UseNpgsql(platformConnection));

        var section = configuration.GetSection(JwtOptions.SectionName);
        var jwt = new JwtOptions
        {
            Issuer = section["Issuer"] ?? "",
            Audience = section["Audience"] ?? "",
            SigningKey = section["SigningKey"] ?? "",
            AccessTokenMinutes = int.TryParse(section["AccessTokenMinutes"], out var minutes) ? Math.Clamp(minutes, 1, 60) : 15,
            RefreshTokenDays = int.TryParse(section["RefreshTokenDays"], out var days) ? Math.Clamp(days, 1, 90) : 30
        };
        services.AddSingleton(jwt);
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<SessionService>();
        services.AddScoped<AuditWriter>();
        services.AddSingleton<IEmployeeDocumentStorage, LocalEmployeeDocumentStorage>();
        services.AddSingleton<HttpClient>();
        services.AddSingleton<INotificationSender, WebhookNotificationSender>();
        services.AddSingleton<INotificationPayloadProtector, NotificationPayloadProtector>();
        services.AddHostedService<NotificationOutboxWorker>();
        return services;
    }
}
