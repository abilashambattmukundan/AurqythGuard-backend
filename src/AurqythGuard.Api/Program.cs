using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using AurqythGuard.Api;
using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentActor, CurrentActor>();
builder.Services.AddInfrastructure(builder.Configuration);
var jwt = new JwtOptions
{
    Issuer = builder.Configuration["Jwt:Issuer"] ?? "",
    Audience = builder.Configuration["Jwt:Audience"] ?? "",
    SigningKey = builder.Configuration["Jwt:SigningKey"] ?? "",
    AccessTokenMinutes = int.TryParse(builder.Configuration["Jwt:AccessTokenMinutes"], out var minutes) ? Math.Clamp(minutes, 1, 60) : 15,
    RefreshTokenDays = int.TryParse(builder.Configuration["Jwt:RefreshTokenDays"], out var days) ? Math.Clamp(days, 1, 90) : 30
};
builder.Services.AddSingleton(jwt);
if (Encoding.UTF8.GetByteCount(jwt.SigningKey) >= 32)
{
    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = jwt.Issuer,
            ValidateAudience = true, ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimTypes.NameIdentifier, RoleClaimType = ClaimTypes.Role
        });
}
else
{
    // The service will start for health diagnostics but cannot validate bearer tokens until configured.
    builder.Services.AddAuthentication();
}
builder.Services.AddAuthorization(options =>
{
    foreach (var permission in new[] { "tenant.manage", "branch.manage", "employee.manage", "employee.read", "attendance.record", "attendance.qr.issue" })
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
});
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");
var app = builder.Build();
app.UseExceptionHandler(handler => handler.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/problem+json";
    await context.Response.WriteAsJsonAsync(new { title = "An unexpected error occurred.", status = 500, traceId = context.TraceIdentifier });
}));
app.Use(async (context, next) =>\n{\n    context.Response.Headers["X-Content-Type-Options"] = "nosniff";\n    context.Response.Headers["X-Frame-Options"] = "DENY";\n    context.Response.Headers["Referrer-Policy"] = "no-referrer";\n    await next();\n});\napp.UseRouting();\napp.UseRateLimiter();\napp.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health/ready");
app.MapAurqythGuardEndpoints();
app.Run();

public partial class Program;
