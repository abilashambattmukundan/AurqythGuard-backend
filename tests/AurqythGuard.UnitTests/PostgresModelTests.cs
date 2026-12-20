using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.UnitTests;

public sealed class PostgresModelTests
{
    [Fact]
    public async Task EfModel_CanQueryMigratedPostgresTables()
    {
        var appConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(appConnection))
            return;

        var platformConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Platform");
        Assert.False(string.IsNullOrWhiteSpace(platformConnection),
            "ConnectionStrings__Platform is required when PostgreSQL integration tests are enabled.");

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(appConnection)
            .Options;

        await using var db = new AppDbContext(options);
        Assert.True(await db.Database.CanConnectAsync());

        // No tenant context: tenant-owned data must remain invisible.
        _ = await db.Tenants.CountAsync();
        Assert.Equal(4, await db.SubscriptionPlans.IgnoreQueryFilters().CountAsync());
        _ = await db.TenantSubscriptions.CountAsync();
        _ = await db.Branches.CountAsync();
        _ = await db.Employees.CountAsync();
        _ = await db.Users.CountAsync();
        _ = await db.AttendanceRecords.CountAsync();
        _ = await db.QrChallenges.CountAsync();
        _ = await db.WorkSchedules.CountAsync();
        _ = await db.RefreshTokens.CountAsync();
        _ = await db.Geofences.CountAsync();
        _ = await db.AttendanceCorrectionRequests.CountAsync();
        _ = await db.TaskAssignments.CountAsync();
        _ = await db.LeaveRequests.CountAsync();
        _ = await db.DeviceRegistrations.CountAsync();
        _ = await db.NotificationOutbox.CountAsync();
        _ = await db.NotificationInbox.CountAsync();
        _ = await db.NotificationDeliveryReceipts.CountAsync();
        _ = await db.AuditEntries.CountAsync();
        _ = await db.PasswordResetTokens.CountAsync();
        _ = await db.EmployeeInvitations.CountAsync();
        _ = await db.MfaRecoveryCodes.CountAsync();
        _ = await db.PayrollRecords.CountAsync();
        _ = await db.EmployeeDocuments.CountAsync();
        _ = await db.Customers.CountAsync();
        _ = await db.CustomerVerificationChallenges.CountAsync();
        _ = await db.CrmCampaigns.CountAsync();
        _ = await db.CrmCampaignRecipients.CountAsync();
        _ = await db.Territories.CountAsync();
        _ = await db.RoutePlans.CountAsync();
        _ = await db.RouteStops.CountAsync();
        _ = await db.EmployeeEmploymentEvents.CountAsync();
        _ = await db.SupportTickets.CountAsync();
        _ = await db.SupportTicketMessages.CountAsync();
        _ = await db.SupportInvestigations.CountAsync();
        _ = await db.SupportInvestigationEntries.CountAsync();

        // Platform-only table must be queried using the dedicated platform login.
        var platformOptions = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(platformConnection)
            .Options;

        await using var platformDb = new PlatformDbContext(platformOptions);
        Assert.True(await platformDb.Database.CanConnectAsync());
        _ = await platformDb.PlatformAuditEntries.CountAsync();
    }
}
