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
        Assert.Equal(0, await db.Tenants.CountAsync());
        Assert.Equal(4, await db.SubscriptionPlans.CountAsync());
        Assert.Equal(0, await db.TenantSubscriptions.CountAsync());
        Assert.Equal(0, await db.Branches.CountAsync());
        Assert.Equal(0, await db.Employees.CountAsync());
        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.AttendanceRecords.CountAsync());
        Assert.Equal(0, await db.QrChallenges.CountAsync());
        Assert.Equal(0, await db.WorkSchedules.CountAsync());
        Assert.Equal(0, await db.RefreshTokens.CountAsync());
        Assert.Equal(0, await db.Geofences.CountAsync());
        Assert.Equal(0, await db.AttendanceCorrectionRequests.CountAsync());
        Assert.Equal(0, await db.TaskAssignments.CountAsync());
        Assert.Equal(0, await db.LeaveRequests.CountAsync());
        Assert.Equal(0, await db.DeviceRegistrations.CountAsync());
        Assert.Equal(0, await db.NotificationOutbox.CountAsync());
        Assert.Equal(0, await db.NotificationInbox.CountAsync());
        Assert.Equal(0, await db.NotificationDeliveryReceipts.CountAsync());
        Assert.Equal(0, await db.AuditEntries.CountAsync());
        Assert.Equal(0, await db.PasswordResetTokens.CountAsync());
        Assert.Equal(0, await db.EmployeeInvitations.CountAsync());
        Assert.Equal(0, await db.MfaRecoveryCodes.CountAsync());
        Assert.Equal(0, await db.PayrollRecords.CountAsync());
        Assert.Equal(0, await db.EmployeeDocuments.CountAsync());
        Assert.Equal(0, await db.Customers.CountAsync());
        Assert.Equal(0, await db.CustomerVerificationChallenges.CountAsync());
        Assert.Equal(0, await db.CrmCampaigns.CountAsync());
        Assert.Equal(0, await db.CrmCampaignRecipients.CountAsync());
        Assert.Equal(0, await db.Territories.CountAsync());
        Assert.Equal(0, await db.RoutePlans.CountAsync());
        Assert.Equal(0, await db.RouteStops.CountAsync());
        Assert.Equal(0, await db.EmployeeEmploymentEvents.CountAsync());
        Assert.Equal(0, await db.SupportTickets.CountAsync());
        Assert.Equal(0, await db.SupportTicketMessages.CountAsync());
        Assert.Equal(0, await db.SupportInvestigations.CountAsync());
        Assert.Equal(0, await db.SupportInvestigationEntries.CountAsync());

        // Platform-only table must be queried using the dedicated platform login.
        var platformOptions = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(platformConnection)
            .Options;

        await using var platformDb = new PlatformDbContext(platformOptions);
        Assert.True(await platformDb.Database.CanConnectAsync());
        _ = await platformDb.PlatformAuditEntries.CountAsync();
    }
}
