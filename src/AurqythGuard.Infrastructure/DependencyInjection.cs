using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Security;
using AurqythGuard.Infrastructure.Notifications;
using AurqythGuard.Infrastructure.Storage;
using Azure.Identity;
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
                options.UseNpgsql(connection).AddInterceptors(sp.GetRequiredService<TenantSessionInterceptor>()));

        var workerConnection = configuration.GetConnectionString("NotificationWorker");
        if (string.IsNullOrWhiteSpace(workerConnection)) workerConnection = connection;
        if (!string.IsNullOrWhiteSpace(workerConnection))
            services.AddDbContext<NotificationWorkerDbContext>(options => options.UseNpgsql(workerConnection));

        var platformConnection = configuration.GetConnectionString("Platform");
        if (string.IsNullOrWhiteSpace(platformConnection)) platformConnection = connection;
        if (!string.IsNullOrWhiteSpace(platformConnection))
            services.AddDbContext<PlatformDbContext>(options => options.UseNpgsql(platformConnection));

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
        var documentProvider = configuration["Documents:Provider"] ?? "local";
        if (string.Equals(documentProvider, "azure", StringComparison.OrdinalIgnoreCase))
        {
            var serviceUri = configuration["Documents:Azure:ServiceUri"];
            if (!Uri.TryCreate(serviceUri, UriKind.Absolute, out var blobServiceUri) ||
                blobServiceUri.Scheme != Uri.UriSchemeHttps ||
                !blobServiceUri.Host.EndsWith(".blob.core.windows.net", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Documents:Azure:ServiceUri must be the HTTPS URI of the approved Azure Blob account.");
            // Use the workload's managed identity (or another DefaultAzureCredential
            // source in development). No storage account key or connection string
            // is accepted by the production document-storage path.
            services.AddSingleton(new Azure.Storage.Blobs.BlobServiceClient(
                blobServiceUri, new DefaultAzureCredential()));
            services.AddSingleton<IEmployeeDocumentStorageBackend, AzureBlobEmployeeDocumentStorage>();
        }
        else if (string.Equals(documentProvider, "local", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IEmployeeDocumentStorageBackend, LocalEmployeeDocumentStorage>();
        }
        else
        {
            throw new InvalidOperationException("Documents:Provider must be 'azure' or 'local'.");
        }

        services.AddSingleton<IEmployeeDocumentScanner>(sp =>
        {
            var scannerHost = configuration["Documents:MalwareScan:Host"];
            if (!string.IsNullOrWhiteSpace(scannerHost))
                return new ClamAvEmployeeDocumentScanner(configuration);
            if (sp.GetRequiredService<IHostEnvironment>().IsProduction())
                throw new InvalidOperationException("Documents:MalwareScan:Host is required in production.");
            return new DevelopmentDocumentScanner();
        });
        services.AddSingleton<IEmployeeDocumentStorage, ScanningEmployeeDocumentStorage>();
        services.AddHttpClient("Razorpay", client => { client.BaseAddress = new Uri("https://api.razorpay.com/v1/"); client.Timeout = TimeSpan.FromSeconds(20); });
        services.AddHttpClient<WebhookNotificationSender>(client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddTransient<INotificationSender>(sp => sp.GetRequiredService<WebhookNotificationSender>());
        services.AddSingleton<INotificationPayloadProtector, NotificationPayloadProtector>();
        services.AddHostedService<NotificationOutboxWorker>();
        services.AddHostedService<EmployeeDocumentRetentionWorker>();
        return services;
    }
}
