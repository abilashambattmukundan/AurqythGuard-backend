using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AurqythGuard.UnitTests;

[Collection("PostgreSQL shared database")]
public sealed class AttendanceOfflineSyncIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string SigningKey = "integration-tests-only-signing-key-at-least-32-bytes";
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string? _setupConnection;
    private readonly string? _runtimeConnection;

    public AttendanceOfflineSyncIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
        _setupConnection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        _runtimeConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        Environment.SetEnvironmentVariable("Jwt__SigningKey", SigningKey);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AurqythGuard");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AurqythGuardClients");
    }

    [Fact]
    public async Task OfflineAttendanceSync_IsIdempotentAcrossReplay_AndPreservesOrderedTransitions()
    {
        Assert.False(string.IsNullOrWhiteSpace(_setupConnection),
            "ConnectionStrings__TestSetup must be configured; offline attendance acceptance tests must execute against PostgreSQL.");
        Assert.False(string.IsNullOrWhiteSpace(_runtimeConnection),
            "ConnectionStrings__Default must be configured; offline attendance acceptance tests must execute against PostgreSQL.");

        var tenant = new Tenant("Offline Attendance Tenant", "OAT" + Guid.NewGuid().ToString("N")[..8]);
        var branch = new Branch(tenant.Id, "Offline Attendance Branch", "OAB" + Guid.NewGuid().ToString("N")[..6], "UTC");
        var employee = new Employee(tenant.Id, branch.Id, "OAE" + Guid.NewGuid().ToString("N")[..6],
            "Offline", "Employee", "offline-" + Guid.NewGuid().ToString("N")[..8] + "@example.test", "000");
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        var user = new User(tenant.Id, employee.Id, employee.Email, "integration-test-hash", "Offline Attendance User");
        var setupOptions = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_setupConnection).Options;
        var checkInKey = "offline-checkin-" + Guid.NewGuid().ToString("N");
        var checkOutKey = "offline-checkout-" + Guid.NewGuid().ToString("N");
        var occurredAt = DateTimeOffset.UtcNow.AddHours(-8);

        try
        {
            await using (var setup = new AppDbContext(setupOptions))
            {
                var plan = await setup.SubscriptionPlans.IgnoreQueryFilters().OrderBy(x => x.Code).FirstAsync();
                setup.Tenants.Add(tenant);
                await setup.SaveChangesAsync();
                setup.Branches.Add(branch);
                await setup.SaveChangesAsync();
                setup.Employees.Add(employee);
                await setup.SaveChangesAsync();
                setup.Users.Add(user);
                setup.TenantSubscriptions.Add(new TenantSubscription(tenant.Id, plan.Id,
                    SubscriptionBillingCycle.Monthly, DateTimeOffset.UtcNow.AddDays(-1),
                    DateTimeOffset.UtcNow.AddDays(30), null));
                await setup.SaveChangesAsync();
            }

            using var client = CreateClientFor(user, tenant.Id, employee.Id, "attendance.record");
            var batch = new
            {
                events = new[]
                {
                    new { eventType = "CheckIn", occurredAt, source = "OfflineSync", idempotencyKey = checkInKey,
                        latitude = (double?)null, longitude = (double?)null, accuracyMeters = (double?)null, evidenceReference = (string?)null },
                    new { eventType = "CheckOut", occurredAt = occurredAt.AddHours(8), source = "OfflineSync", idempotencyKey = checkOutKey,
                        latitude = (double?)null, longitude = (double?)null, accuracyMeters = (double?)null, evidenceReference = (string?)null }
                }
            };

            var first = await client.PostAsJsonAsync("/api/v1/attendance/sync", batch);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var firstBody = await first.Content.ReadFromJsonAsync<SyncResponse>();
            Assert.NotNull(firstBody);
            Assert.Equal(2, firstBody.Accepted);
            Assert.Equal(0, firstBody.Duplicate);
            Assert.Equal(0, firstBody.Rejected);

            var replay = await client.PostAsJsonAsync("/api/v1/attendance/sync", batch);
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            var replayBody = await replay.Content.ReadFromJsonAsync<SyncResponse>();
            Assert.NotNull(replayBody);
            Assert.Equal(0, replayBody.Accepted);
            Assert.Equal(2, replayBody.Duplicate);
            Assert.Equal(0, replayBody.Rejected);

            // Two independent API requests race with the same idempotency key.
            // PostgreSQL's unique constraint must collapse the race to one row.
            var concurrentKey = "offline-concurrent-" + Guid.NewGuid().ToString("N");
            var concurrentEvent = new
            {
                events = new[]
                {
                    new { eventType = "CheckIn", occurredAt = occurredAt.AddHours(8).AddSeconds(1),
                        source = "OfflineSync", idempotencyKey = concurrentKey,
                        latitude = (double?)null, longitude = (double?)null, accuracyMeters = (double?)null,
                        evidenceReference = (string?)null }
                }
            };
            var concurrent = await Task.WhenAll(
                client.PostAsJsonAsync("/api/v1/attendance/sync", concurrentEvent),
                client.PostAsJsonAsync("/api/v1/attendance/sync", concurrentEvent));
            foreach (var response in concurrent) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var concurrentBodies = await Task.WhenAll(concurrent.Select(x => x.Content.ReadFromJsonAsync<SyncResponse>()));
            Assert.All(concurrentBodies, x => Assert.NotNull(x));
            Assert.Equal(1, concurrentBodies.Sum(x => x!.Accepted));
            Assert.Equal(1, concurrentBodies.Sum(x => x!.Duplicate));

            await using var verify = new AppDbContext(setupOptions);
            var rows = await verify.AttendanceRecords.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenant.Id && x.EmployeeId == employee.Id)
                .OrderBy(x => x.OccurredAt).ToListAsync();
            Assert.Equal(3, rows.Count);
            Assert.Equal(new[] { "CheckIn", "CheckOut", "CheckIn" }, rows.Select(x => x.EventType.ToString()).ToArray());
            Assert.Equal(new[] { checkInKey, checkOutKey, concurrentKey }, rows.Select(x => x.IdempotencyKey).ToArray());
        }
        finally
        {
            await using var cleanup = new AppDbContext(setupOptions);
            await cleanup.AttendanceRecords.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenant.Id).ExecuteDeleteAsync();
            await cleanup.TenantSubscriptions.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenant.Id).ExecuteDeleteAsync();
            await cleanup.Users.IgnoreQueryFilters().Where(x => x.TenantId == tenant.Id).ExecuteDeleteAsync();
            await cleanup.Employees.IgnoreQueryFilters().Where(x => x.TenantId == tenant.Id).ExecuteDeleteAsync();
            await cleanup.Branches.IgnoreQueryFilters().Where(x => x.TenantId == tenant.Id).ExecuteDeleteAsync();
            await cleanup.Tenants.IgnoreQueryFilters().Where(x => x.Id == tenant.Id).ExecuteDeleteAsync();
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

    private sealed record SyncResponse(int Accepted, int Duplicate, int Rejected,
        IReadOnlyList<SyncItem> Results);
    private sealed record SyncItem(string IdempotencyKey, string Outcome, Guid? AttendanceId,
        string? ErrorCode, string? Message);
}
