using System.Data.Common;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using AurqythGuard.Api;
using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Security;
using AurqythGuard.Infrastructure.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
if(builder.Environment.IsProduction())
{
    if(!Guid.TryParse(builder.Configuration["Entra:TenantId"],out _)||string.IsNullOrWhiteSpace(builder.Configuration["Entra:ApiClientId"])) throw new InvalidOperationException("A single Entra directory GUID and Entra API client ID are required in production.");
    var platformAdmins=builder.Configuration.GetSection("PlatformAdmin:EntraObjectIds").Get<string[]>() ?? Array.Empty<string>();
    if(platformAdmins.Length==0||platformAdmins.Any(x=>!Guid.TryParse(x,out _))) throw new InvalidOperationException("Configure at least one valid Entra object ID in PlatformAdmin:EntraObjectIds for platform administration.");
    var connectionString=builder.Configuration.GetConnectionString("Default") ?? "";
    if(string.IsNullOrWhiteSpace(connectionString)||connectionString.Contains("replace",StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("A real ConnectionStrings:Default value is required in production.");
    var workerConnection=builder.Configuration.GetConnectionString("NotificationWorker") ?? "";
    var platformConnection=builder.Configuration.GetConnectionString("Platform") ?? "";
    if(string.IsNullOrWhiteSpace(workerConnection)||workerConnection.Contains("replace",StringComparison.OrdinalIgnoreCase)||string.Equals(workerConnection,connectionString,StringComparison.Ordinal))
        throw new InvalidOperationException("A separately credentialed ConnectionStrings:NotificationWorker value is required in production.");
    if(string.IsNullOrWhiteSpace(platformConnection)||platformConnection.Contains("replace",StringComparison.OrdinalIgnoreCase)||
       string.Equals(platformConnection,connectionString,StringComparison.Ordinal)||string.Equals(platformConnection,workerConnection,StringComparison.Ordinal))
        throw new InvalidOperationException("A separately credentialed ConnectionStrings:Platform value is required in production.");
    var apiDbConnection=new DbConnectionStringBuilder { ConnectionString=connectionString };
    var workerDbConnection=new DbConnectionStringBuilder { ConnectionString=workerConnection };
    var platformDbConnection=new DbConnectionStringBuilder { ConnectionString=platformConnection };
    if(!apiDbConnection.TryGetValue("Username",out var apiDbUser)||!string.Equals(apiDbUser?.ToString(),"aurqythguard_app",StringComparison.Ordinal)||
       !workerDbConnection.TryGetValue("Username",out var workerDbUser)||!string.Equals(workerDbUser?.ToString(),"aurqythguard_worker",StringComparison.Ordinal)||
       !platformDbConnection.TryGetValue("Username",out var platformDbUser)||!string.Equals(platformDbUser?.ToString(),"aurqythguard_platform",StringComparison.Ordinal))
        throw new InvalidOperationException("Production database connections must use aurqythguard_app, aurqythguard_worker and aurqythguard_platform respectively.");
    var configuredSigningKey=builder.Configuration["Jwt:SigningKey"] ?? "";
    if(Encoding.UTF8.GetByteCount(configuredSigningKey)<32||configuredSigningKey.Contains("replace",StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("A non-placeholder production JWT signing key of at least 32 bytes is required.");
    if(string.IsNullOrWhiteSpace(builder.Configuration["Jwt:Issuer"])||string.IsNullOrWhiteSpace(builder.Configuration["Jwt:Audience"])) throw new InvalidOperationException("JWT issuer and audience are required in production.");
    var bootstrapEnabled=builder.Configuration.GetValue<bool>("Bootstrap:Enabled");
    var bootstrapKey=builder.Configuration["Bootstrap:EnrollmentKey"] ?? "";
    if(bootstrapEnabled&&(bootstrapKey.Length<32||bootstrapKey.Contains("replace",StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("A non-placeholder production bootstrap enrollment key of at least 32 characters is required while bootstrap is enabled.");
    if(string.IsNullOrWhiteSpace(builder.Configuration["DataProtection:KeysPath"])) throw new InvalidOperationException("A persistent DataProtection:KeysPath is required in production.");
    var allowedOrigins=builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
    if(allowedOrigins.Length==0||allowedOrigins.Any(x=>x.Contains("example",StringComparison.OrdinalIgnoreCase)||!Uri.TryCreate(x,UriKind.Absolute,out var origin)||origin.Scheme!=Uri.UriSchemeHttps))
        throw new InvalidOperationException("Production CORS must contain at least one HTTPS origin.");
    var trustedProxies=builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? Array.Empty<string>();
    if(trustedProxies.Length==0||trustedProxies.Any(x=>!IPAddress.TryParse(x,out _)))
        throw new InvalidOperationException("Configure the exact reverse-proxy IPs in ForwardedHeaders:KnownProxies.");
    var webhookUrl=builder.Configuration["Notifications:WebhookUrl"];
    var webhookSecret=builder.Configuration["Notifications:WebhookSecret"];
    if(!Uri.TryCreate(webhookUrl,UriKind.Absolute,out var webhookUri)||webhookUri.Scheme!=Uri.UriSchemeHttps||((webhookSecret??"").Length<32||(webhookSecret??"").Contains("replace",StringComparison.OrdinalIgnoreCase)))
        throw new InvalidOperationException("A production HTTPS notification webhook and 32+ character shared secret are required.");
    if(!string.Equals(builder.Configuration["Documents:Provider"],"azure",StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Production employee document storage must use Documents:Provider=azure.");
    var blobServiceUri=builder.Configuration["Documents:Azure:ServiceUri"] ?? "";
    var blobContainer=builder.Configuration["Documents:Azure:Container"] ?? "";
    if(!Uri.TryCreate(blobServiceUri,UriKind.Absolute,out var blobUri)||blobUri.Scheme!=Uri.UriSchemeHttps||
       !blobUri.Host.EndsWith(".blob.core.windows.net",StringComparison.OrdinalIgnoreCase)||string.IsNullOrWhiteSpace(blobContainer))
        throw new InvalidOperationException("A production HTTPS Azure Blob service URI and pre-provisioned private container name are required; managed identity provides authentication.");
    if(string.IsNullOrWhiteSpace(builder.Configuration["Documents:MalwareScan:Host"]))
        throw new InvalidOperationException("A production ClamAV malware scanner host is required.");
    if(!int.TryParse(builder.Configuration["Documents:RetentionDays"],out var documentRetentionDays)||
       documentRetentionDays is < 1 or > 3650)
        throw new InvalidOperationException("Documents:RetentionDays must be configured between 1 and 3650 days in production.");
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
                               Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    options.KnownProxies.Clear();
    foreach(var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? Array.Empty<string>())
        if(IPAddress.TryParse(proxy,out var address)) options.KnownProxies.Add(address);
});
builder.Services.AddHttpContextAccessor();
var keyPath=builder.Configuration["DataProtection:KeysPath"];
var dataProtection=builder.Services.AddDataProtection().SetApplicationName("AurqythGuard");
if(!string.IsNullOrWhiteSpace(keyPath))
{
    Directory.CreateDirectory(keyPath);
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
}
builder.Services.AddScoped<ICurrentActor, CurrentActor>();
var jwt = new JwtOptions
{
    Issuer = builder.Configuration["Jwt:Issuer"] ?? "",
    Audience = builder.Configuration["Jwt:Audience"] ?? "",
    SigningKey = builder.Configuration["Jwt:SigningKey"] ?? "",
    AccessTokenMinutes = int.TryParse(builder.Configuration["Jwt:AccessTokenMinutes"], out var minutes) ? Math.Clamp(minutes, 1, 60) : 15,
    RefreshTokenDays = int.TryParse(builder.Configuration["Jwt:RefreshTokenDays"], out var days) ? Math.Clamp(days, 1, 90) : 30
};
builder.Services.AddSingleton(jwt);
builder.Services.AddInfrastructure(builder.Configuration);
var authentication = builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
});
// Always register the default bearer handler. In non-production environments where
// no signing key is configured, use an ephemeral key so anonymous requests receive
// a normal 401 challenge instead of an authentication-handler 500. Production
// startup validation above still requires the configured persistent signing key.
var effectiveSigningKey = Encoding.UTF8.GetByteCount(jwt.SigningKey) >= 32
    ? jwt.SigningKey
    : Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
authentication.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = jwt.Issuer,
        ValidateAudience = true, ValidAudience = jwt.Audience,
        ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(effectiveSigningKey)),
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = ClaimTypes.NameIdentifier, RoleClaimType = ClaimTypes.Role
    };
});
var entraTenantId = builder.Configuration["Entra:TenantId"] ?? "organizations";
var entraApiClientId = builder.Configuration["Entra:ApiClientId"] ?? "missing-client-id";
authentication.AddJwtBearer("Entra", options =>
{
    options.Authority = $"https://login.microsoftonline.com/{entraTenantId}/v2.0";
    options.Audience = entraApiClientId;
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidateAudience = true, ValidAudience = entraApiClientId,
        ValidateLifetime = true, ValidateIssuerSigningKey = true, NameClaimType = "name"
    };
});
builder.Services.AddCors(options =>
{
    var origins=builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
    options.AddPolicy("ApiCors", policy =>
    {
        if(origins.Length>0) policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    });
});
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("customer-portal", policy => policy.RequireAuthenticatedUser()
        .RequireClaim("customer_portal", "true")
        .RequireClaim("customer_id"));
    options.AddPolicy("entra-admin", policy => policy.AddAuthenticationSchemes("Entra").RequireAuthenticatedUser().RequireClaim("oid").RequireClaim("tid").RequireAssertion(context => context.User.FindFirst("scp")?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("access_as_user", StringComparer.Ordinal) == true));
    var platformAdminIds = builder.Configuration.GetSection("PlatformAdmin:EntraObjectIds").Get<string[]>() ?? Array.Empty<string>();
    options.AddPolicy("platform-admin", policy => policy.AddAuthenticationSchemes("Entra").RequireAuthenticatedUser().RequireClaim("oid").RequireClaim("tid").RequireAssertion(context =>
        context.User.FindFirst("scp")?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("access_as_user", StringComparer.Ordinal) == true &&
        platformAdminIds.Contains(context.User.FindFirst("oid")?.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase)));
    options.AddPolicy("branch.directory.read", policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.HasClaim("permission", "branch.manage") ||
            context.User.HasClaim("permission", "branch.access.manage") ||
            context.User.HasClaim("permission", "branch.access.all")));
    options.AddPolicy("permission:audit.read", policy => policy.RequireAuthenticatedUser()
        .RequireClaim("permission", "audit.read")
        .RequireClaim("permission", "branch.access.all"));
    foreach (var permission in new[] { "branch.access.manage", "branch.access.all", "tenant.manage", "branch.manage", "employee.manage", "employee.read", "attendance.record", "attendance.qr.issue", "attendance.review", "leave.review", "task.manage", "schedule.manage", "schedule.review", "visit.manage", "request.manage", "expense.manage", "payroll.manage", "payroll.structure.manage", "payroll.tax.manage", "customer.manage", "customer.read", "customer.verify", "campaign.manage", "campaign.read", "route.manage", "route.read", "hr.manage", "hr.read", "documents.manage", "documents.read", "support.read", "support.manage", "support.investigate", "notifications.read", "notifications.manage", "reports.read", "reports.export" })
    {
        var code = permission;
        options.AddPolicy("permission:" + code, policy => policy.RequireAuthenticatedUser().RequireClaim("permission", code));
    }
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("public-plans", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("bootstrap", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 2,
            Window = TimeSpan.FromMinutes(10),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("qr", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 12,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("notification-receipt", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 60,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
});
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");
var app = builder.Build();
app.UseForwardedHeaders();
app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerPathFeature>()?.Error;
    if (exception is not null)
    {
        context.RequestServices.GetRequiredService<ILogger<Program>>().LogError(
            exception,
            "Unhandled request exception for {Method} {Path}. TraceId {TraceId}",
            context.Request.Method,
            context.Request.Path,
            context.TraceIdentifier);
    }

    var status = exception switch
    {
        DocumentMalwareDetectedException => StatusCodes.Status422UnprocessableEntity,
        DocumentScannerUnavailableException => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError
    };
    context.Response.StatusCode = status;
    context.Response.ContentType = "application/problem+json";
    var title = status switch
    {
        StatusCodes.Status422UnprocessableEntity => "The uploaded document failed malware screening.",
        StatusCodes.Status503ServiceUnavailable => "Document malware screening is temporarily unavailable.",
        _ => "An unexpected error occurred."
    };
    var diagnosticDetail = app.Environment.IsEnvironment("Testing") ? exception?.Message : null;
    await context.Response.WriteAsJsonAsync(new { title, status, traceId = context.TraceIdentifier, detail = diagnosticDetail });
}));
if(!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
app.UseRouting();
app.UseCors("ApiCors");
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<TenantSubscriptionMiddleware>();
app.UseAuthorization();
app.MapHealthChecks("/health/ready");
app.MapAurqythGuardEndpoints();
app.MapScheduleExceptionEndpoints();
app.MapWorkModePolicyEndpoints();
app.MapCrmLeadEndpoints();
app.MapCustomerVerificationEndpoints();
app.MapCustomerSelfServiceEndpoints();
app.MapCustomerPortalEndpoints();
app.MapCrmCampaignEndpoints();
app.MapRoutePlanningEndpoints();
app.MapHrLifecycleEndpoints();
app.MapPayrollEndpoints();
app.MapDocumentManagementEndpoints();
app.MapEmployeeDocumentEndpoints();
app.MapSupportEndpoints();
app.MapInvestigationLifecycleEndpoints();
app.MapInvestigationGovernanceEndpoints();
app.MapNotificationEndpoints();
app.MapReportingEndpoints();
app.MapBranchAccessEndpoints();
app.MapTenantSubscriptionEndpoints();
app.MapPlatformSupportEndpoints();
app.MapPlatformAuditTelemetryEndpoints();
app.MapPlatformBillingEndpoints();
app.MapRazorpayPaymentEndpoints();
app.MapTenantOnboardingEndpoints();
app.MapAttendanceExceptionEndpoints();
app.MapGeofenceAlertEndpoints();
app.MapEmployeeMobileEndpoints();
app.Run();

public partial class Program;
