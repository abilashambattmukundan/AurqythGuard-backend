using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Domain.Employees;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.UnitTests;

public sealed class PostgresModelTests
{
    [Fact]
    public async Task EfModel_CanQueryMigratedPostgresTables()
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        if (string.IsNullOrWhiteSpace(connection))
            return; // Local test runs may omit PostgreSQL; CI always supplies it.

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connection)
            .Options;

        await using var db = new AppDbContext(options);
        Assert.True(await db.Database.CanConnectAsync());

        Assert.Equal(0, await db.Tenants.CountAsync());
        Assert.Equal(4, await db.SubscriptionPlans.IgnoreQueryFilters().CountAsync());
        Assert.Equal(0, await db.TenantSubscriptions.CountAsync());
        Assert.Equal(0, await db.PlatformAuditEntries.CountAsync());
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
    }
}
