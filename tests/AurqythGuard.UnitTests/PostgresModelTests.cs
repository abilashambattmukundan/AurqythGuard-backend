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

        _ = await db.Tenants.CountAsync();
        Assert.Equal(4, await db.SubscriptionPlans.IgnoreQueryFilters().CountAsync());
        _ = await db.TenantSubscriptions.CountAsync();
        _ = await db.PlatformAuditEntries.CountAsync();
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
    }
}
