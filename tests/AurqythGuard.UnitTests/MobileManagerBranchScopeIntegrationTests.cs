using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Domain.Scheduling;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AurqythGuard.UnitTests;

[Collection("PostgreSQL shared database")]
public sealed class MobileManagerBranchScopeIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string SigningKey = "integration-tests-only-signing-key-at-least-32-bytes";
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string? _setupConnection;
    private readonly string? _runtimeConnection;

    public MobileManagerBranchScopeIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
        _setupConnection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        _runtimeConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        Environment.SetEnvironmentVariable("Jwt__SigningKey", SigningKey);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AurqythGuard");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AurqythGuardClients");
    }

    [Fact]
    public async Task ManagerMobileWorkflows_EnforceTenantAndBranchScope_AndAuditScheduleExceptionCreation()
    {
        Assert.False(string.IsNullOrWhiteSpace(_setupConnection),
            "ConnectionStrings__TestSetup must be configured; branch-scope integration tests must not silently pass without executing.");
        Assert.False(string.IsNullOrWhiteSpace(_runtimeConnection),
            "ConnectionStrings__Default must be configured; branch-scope integration tests must not silently pass without executing.");

        var tenantA = new Tenant("Mobile Scope Tenant A", "MSA" + Guid.NewGuid().ToString("N")[..8]);
        var tenantB = new Tenant("Mobile Scope Tenant B", "MSB" + Guid.NewGuid().ToString("N")[..8]);
        var branchA = new Branch(tenantA.Id, "Manager Home Branch", "MHA" + Guid.NewGuid().ToString("N")[..5], "UTC");
        var branchA2 = new Branch(tenantA.Id, "Restricted Branch", "MRA" + Guid.NewGuid().ToString("N")[..5], "UTC");
        var branchB = new Branch(tenantB.Id, "Other Tenant Branch", "MOB" + Guid.NewGuid().ToString("N")[..5], "UTC");
        var managerEmployee = NewActiveEmployee(tenantA.Id, branchA.Id, "Manager");
        var targetEmployee = NewActiveEmployee(tenantA.Id, branchA.Id, "Target");
        var restrictedEmployee = NewActiveEmployee(tenantA.Id, branchA2.Id, "Restricted");
        var otherTenantEmployee = NewActiveEmployee(tenantB.Id, branchB.Id, "Other");
        var manager = new User(tenantA.Id, managerEmployee.Id, managerEmployee.Email, "integration-test-hash", "Branch Manager");
        var otherTenantUser = new User(tenantB.Id, otherTenantEmployee.Id, otherTenantEmployee.Email, "integration-test-hash", "Other Tenant User");
        var seededBranchItem = new EmployeeWorkspaceItem(tenantA.Id, restrictedEmployee.Id, branchA2.Id,
            "campaigns", "Restricted branch campaign", "", "{}");
        seededBranchItem.Assign();
        var otherTenantItem = new EmployeeWorkspaceItem(tenantB.Id, otherTenantEmployee.Id, branchB.Id,
            "campaigns", "Other tenant campaign", "", "{}");
        otherTenantItem.Assign();
        var restrictedBranchException = new ScheduleException(tenantA.Id, branchA2.Id, restrictedEmployee.Id,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3)), ScheduleExceptionType.DayOff, "Restricted branch test");
        restrictedBranchException.SetCreatedBy(manager.Id);
        var otherTenantException = new ScheduleException(tenantB.Id, branchB.Id, otherTenantEmployee.Id,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(4)), ScheduleExceptionType.DayOff, "Other tenant test");
        otherTenantException.SetCreatedBy(otherTenantUser.Id);

        var setupOptions = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_setupConnection).Options;
        try
        {
            await using (var setup = new AppDbContext(setupOptions))
            {
                var plan = await setup.SubscriptionPlans.IgnoreQueryFilters().OrderBy(x => x.Code).FirstAsync();
                setup.Tenants.AddRange(tenantA, tenantB);
                await setup.SaveChangesAsync();
                setup.Branches.AddRange(branchA, branchA2, branchB);
                await setup.SaveChangesAsync();
                setup.Employees.AddRange(managerEmployee, targetEmployee, restrictedEmployee, otherTenantEmployee);
                await setup.SaveChangesAsync();
                setup.Users.AddRange(manager, otherTenantUser);
                setup.TenantSubscriptions.AddRange(
                    new TenantSubscription(tenantA.Id, plan.Id, SubscriptionBillingCycle.Monthly,
                        DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), null),
                    new TenantSubscription(tenantB.Id, plan.Id, SubscriptionBillingCycle.Monthly,
                        DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), null));
                await setup.SaveChangesAsync();
                setup.EmployeeWorkspaceItems.AddRange(seededBranchItem, otherTenantItem);
                setup.ScheduleExceptions.AddRange(restrictedBranchException, otherTenantException);
                await setup.SaveChangesAsync();
            }

            using var managerClient = CreateClientFor(manager, tenantA.Id, managerEmployee.Id,
                "request.manage", "schedule.manage");

            var visibleAssignments = await managerClient.GetAsync("/api/v1/mobile/admin/campaigns");
            Assert.Equal(HttpStatusCode.OK, visibleAssignments.StatusCode);
            var visibleAssignmentBody = await visibleAssignments.Content.ReadAsStringAsync();
            Assert.DoesNotContain(seededBranchItem.Id.ToString(), visibleAssignmentBody);
            Assert.DoesNotContain(otherTenantItem.Id.ToString(), visibleAssignmentBody);

            var deniedAssignment = await managerClient.PostAsJsonAsync("/api/v1/mobile/admin", new
            {
                employeeId = restrictedEmployee.Id,
                category = "campaigns",
                title = "Must not cross branch",
                description = "Branch scope integration test",
                payload = new { }
            });
            Assert.Equal(HttpStatusCode.NotFound, deniedAssignment.StatusCode);

            var allowedAssignment = await managerClient.PostAsJsonAsync("/api/v1/mobile/admin", new
            {
                employeeId = targetEmployee.Id,
                category = "campaigns",
                title = "Allowed home branch assignment",
                description = "Branch scope integration test",
                payload = new { }
            });
            Assert.Equal(HttpStatusCode.Created, allowedAssignment.StatusCode);
            var allowedAssignmentBody = await allowedAssignment.Content.ReadAsStringAsync();
            Assert.Contains(targetEmployee.Id.ToString(), allowedAssignmentBody);

            var deniedTransition = await managerClient.PatchAsJsonAsync(
                $"/api/v1/mobile/admin/campaigns/{seededBranchItem.Id}", new { status = "InProgress" });
            Assert.Equal(HttpStatusCode.NotFound, deniedTransition.StatusCode);

            var visibleExceptions = await managerClient.GetAsync("/api/v1/schedule-exceptions");
            Assert.Equal(HttpStatusCode.OK, visibleExceptions.StatusCode);
            var visibleExceptionBody = await visibleExceptions.Content.ReadAsStringAsync();
            Assert.DoesNotContain(restrictedBranchException.Id.ToString(), visibleExceptionBody);
            Assert.DoesNotContain(otherTenantException.Id.ToString(), visibleExceptionBody);

            var deniedExceptionUpdate = await managerClient.PutAsJsonAsync(
                $"/api/v1/schedule-exceptions/{restrictedBranchException.Id}", new
                {
                    date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(8)),
                    type = "DayOff",
                    reason = "Must not amend another branch"
                });
            Assert.Equal(HttpStatusCode.NotFound, deniedExceptionUpdate.StatusCode);

            var deniedException = await managerClient.PostAsJsonAsync("/api/v1/schedule-exceptions", new
            {
                branchId = branchA2.Id,
                employeeId = restrictedEmployee.Id,
                date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
                type = "DayOff",
                reason = "Must not cross branch"
            });
            Assert.Equal(HttpStatusCode.NotFound, deniedException.StatusCode);

            var createdException = await managerClient.PostAsJsonAsync("/api/v1/schedule-exceptions", new
            {
                branchId = branchA.Id,
                employeeId = targetEmployee.Id,
                date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(6)),
                type = "DayOff",
                reason = "Approved integration test path"
            });
            Assert.Equal(HttpStatusCode.Created, createdException.StatusCode);
            var createdExceptionBody = await createdException.Content.ReadAsStringAsync();
            Assert.Contains("Pending", createdExceptionBody);
            using var createdExceptionJson = JsonDocument.Parse(createdExceptionBody);
            var createdExceptionId = createdExceptionJson.RootElement.GetProperty("id").GetGuid();

            using var otherTenantClient = CreateClientFor(otherTenantUser, tenantB.Id, otherTenantEmployee.Id,
                "request.manage", "schedule.manage", "branch.access.all");
            var crossTenantTransition = await otherTenantClient.PatchAsJsonAsync(
                $"/api/v1/mobile/admin/campaigns/{seededBranchItem.Id}", new { status = "InProgress" });
            Assert.Equal(HttpStatusCode.NotFound, crossTenantTransition.StatusCode);
            var crossTenantExceptionUpdate = await otherTenantClient.PutAsJsonAsync(
                $"/api/v1/schedule-exceptions/{createdExceptionId}", new
                {
                    date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
                    type = "DayOff",
                    reason = "Cross-tenant update must be hidden"
                });
            Assert.Equal(HttpStatusCode.NotFound, crossTenantExceptionUpdate.StatusCode);

            await using var verify = new AppDbContext(setupOptions);
            var auditCount = await verify.AuditEntries.IgnoreQueryFilters().CountAsync(x =>
                x.TenantId == tenantA.Id && x.Action == "schedule_exception.created" &&
                x.ResourceType == "ScheduleException");
            Assert.True(auditCount >= 1, "A successful schedule-exception creation must persist its audit entry.");
        }
        finally
        {
            await using var cleanup = new AppDbContext(setupOptions);
            await cleanup.AuditEntries.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.ScheduleExceptions.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.EmployeeWorkspaceItems.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.TenantSubscriptions.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.UserBranchAccesses.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Users.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Employees.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Branches.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Tenants.IgnoreQueryFilters()
                .Where(x => x.Id == tenantA.Id || x.Id == tenantB.Id).ExecuteDeleteAsync();
        }
    }

    private HttpClient CreateClientFor(User user, Guid tenantId, Guid employeeId, params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new("tenant_id", tenantId.ToString()),
            new("employee_id", employeeId.ToString()),
            new("security_stamp", user.SecurityStamp)
        };
        claims.AddRange(permissions.Select(permission => new Claim("permission", permission)));
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken("AurqythGuard", "AurqythGuardClients", claims,
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), credentials);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    private static Employee NewActiveEmployee(Guid tenantId, Guid branchId, string suffix)
    {
        var employee = new Employee(tenantId, branchId,
            "MS" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            "Mobile", suffix,
            "mobile-" + suffix.ToLowerInvariant() + "-" + Guid.NewGuid().ToString("N")[..8] + "@example.test",
            "000");
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        return employee;
    }
}
