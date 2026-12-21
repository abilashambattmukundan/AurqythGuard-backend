using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AurqythGuard.UnitTests;

[Collection("PostgreSQL shared database")]
public sealed class PayrollApiIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string SigningKey = "integration-tests-only-signing-key-at-least-32-bytes";
    private readonly HttpClient _client;
    private readonly string? _setupConnection;
    private readonly string? _runtimeConnection;

    public PayrollApiIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _setupConnection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        _runtimeConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");

        if (!string.IsNullOrWhiteSpace(_runtimeConnection))
        {
            Environment.SetEnvironmentVariable("Jwt__SigningKey", SigningKey);
            Environment.SetEnvironmentVariable("Jwt__Issuer", "AurqythGuard");
            Environment.SetEnvironmentVariable("Jwt__Audience", "AurqythGuardClients");
        }

        _client = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Testing")).CreateClient();
    }

    [Fact]
    public async Task PayrollApi_EnforcesTenantAndBranchScope_AndCompletesCalculatePublishFlow()
    {
        if (string.IsNullOrWhiteSpace(_setupConnection) || string.IsNullOrWhiteSpace(_runtimeConnection))
            return;

        var tenantA = new Tenant("Payroll API Tenant A", "PA" + Guid.NewGuid().ToString("N")[..10]);
        var tenantB = new Tenant("Payroll API Tenant B", "PB" + Guid.NewGuid().ToString("N")[..10]);
        var branchA = new Branch(tenantA.Id, "Payroll Branch A", "PBA" + Guid.NewGuid().ToString("N")[..6], "UTC");
        var branchA2 = new Branch(tenantA.Id, "Payroll Branch A2", "PBB" + Guid.NewGuid().ToString("N")[..6], "UTC");
        var branchB = new Branch(tenantB.Id, "Payroll Branch B", "PBC" + Guid.NewGuid().ToString("N")[..6], "UTC");
        var employeeA = NewActiveEmployee(tenantA.Id, branchA.Id, "A");
        var employeeA2 = NewActiveEmployee(tenantA.Id, branchA2.Id, "A2");
        var employeeB = NewActiveEmployee(tenantB.Id, branchB.Id, "B");
        var userA = new User(tenantA.Id, employeeA.Id, employeeA.Email, "integration-test-hash", "Payroll Admin A");
        var userB = new User(tenantB.Id, employeeB.Id, employeeB.Email, "integration-test-hash", "Payroll Admin B");
        Guid payrollId = Guid.Empty;

        var setupOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_setupConnection)
            .Options;

        try
        {
            await using (var setup = new AppDbContext(setupOptions))
            {
                var plan = await setup.SubscriptionPlans.IgnoreQueryFilters()
                    .OrderBy(x => x.Code).FirstAsync();

                setup.Tenants.AddRange(tenantA, tenantB);
                await setup.SaveChangesAsync();

                setup.Branches.AddRange(branchA, branchA2, branchB);
                await setup.SaveChangesAsync();

                setup.Employees.AddRange(employeeA, employeeA2, employeeB);
                await setup.SaveChangesAsync();
                setup.Users.AddRange(userA, userB);
                setup.TenantSubscriptions.AddRange(
                    new TenantSubscription(tenantA.Id, plan.Id, SubscriptionBillingCycle.Monthly,
                        DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), null),
                    new TenantSubscription(tenantB.Id, plan.Id, SubscriptionBillingCycle.Monthly,
                        DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), null));
                await setup.SaveChangesAsync();
            }

            var adminA = CreateClientFor(userA, tenantA.Id, employeeA.Id, "payroll.manage", "payroll.structure.manage", "payroll.tax.manage", "branch.access.all");

            var createStructure = await adminA.PostAsJsonAsync("/api/v1/payroll/salary-structures", new
            {
                branchId = branchA.Id,
                employeeId = employeeA.Id,
                name = "Integration salary structure",
                monthlyBasic = 42000m,
                currency = "INR",
                effectiveFrom = "2026-11-01",
                effectiveTo = (string?)null,
                components = Array.Empty<object>()
            });
            Assert.Equal(HttpStatusCode.Created, createStructure.StatusCode);
            var structureBody = await createStructure.Content.ReadAsStringAsync();
            Assert.Contains("42000", structureBody, StringComparison.Ordinal);
            var createTaxConfiguration = await adminA.PostAsJsonAsync("/api/v1/payroll/tax-configurations", new
            {
                branchId = branchA.Id,
                name = "Integration statutory deductions",
                effectiveFrom = "2026-11-01",
                effectiveTo = (string?)null,
                components = new[]
                {
                    new { code = "TEST_TAX", name = "Test statutory deduction", kind = "Deduction",
                        method = "Fixed", value = 1000m, isStatutory = true, isTaxable = false }
                }
            });
            Assert.Equal(HttpStatusCode.Created, createTaxConfiguration.StatusCode);
            var taxConfigurationBody = await createTaxConfiguration.Content.ReadAsStringAsync();
            Assert.Contains("TEST_TAX", taxConfigurationBody, StringComparison.Ordinal);

            var calculate = await adminA.PostAsJsonAsync("/api/v1/payroll/calculate", new
            {
                employeeId = employeeA.Id,
                year = 2026,
                month = 11,
                monthlyBasic = 30000m,
                paidDays = 30,
                payableDays = 30,
                currency = "INR",
                reference = "PAYROLL-API-" + Guid.NewGuid().ToString("N")[..8],
                components = Array.Empty<object>()
            });
            Assert.Equal(HttpStatusCode.Created, calculate.StatusCode);
            var calculateBody = await calculate.Content.ReadAsStringAsync();
            var created = await calculate.Content.ReadFromJsonAsync<PayrollCreatedResponse>();
            Assert.NotNull(created);
            payrollId = created.Id;

            var duplicate = await adminA.PostAsJsonAsync("/api/v1/payroll/calculate", new
            {
                employeeId = employeeA.Id,
                year = 2026,
                month = 11,
                monthlyBasic = 30000m,
                paidDays = 30,
                payableDays = 30,
                currency = "INR",
                reference = "PAYROLL-DUPLICATE-" + Guid.NewGuid().ToString("N")[..8],
                components = Array.Empty<object>()
            });
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

            var register = await adminA.GetAsync("/api/v1/payroll?year=2026&month=11&page=1&pageSize=20");
            Assert.Equal(HttpStatusCode.OK, register.StatusCode);
            var registerBody = await register.Content.ReadAsStringAsync();
            Assert.Contains(payrollId.ToString(), registerBody, StringComparison.OrdinalIgnoreCase);

            var breakdown = await adminA.GetAsync($"/api/v1/payroll/{payrollId}/breakdown");
            Assert.Equal(HttpStatusCode.OK, breakdown.StatusCode);
            var breakdownBody = await breakdown.Content.ReadAsStringAsync();
            Assert.Contains("salaryStructureId", breakdownBody, StringComparison.Ordinal);
            Assert.Contains("42000", breakdownBody, StringComparison.Ordinal);
            Assert.Contains("taxConfigurationId", breakdownBody, StringComparison.Ordinal);
            Assert.Contains("TEST_TAX", breakdownBody, StringComparison.Ordinal);
            Assert.Contains("1000", breakdownBody, StringComparison.Ordinal);

            var payslipBeforePublish = await adminA.GetAsync($"/api/v1/payroll/{payrollId}/payslip.pdf");
            Assert.Equal(HttpStatusCode.NotFound, payslipBeforePublish.StatusCode);

            // Two simultaneous publish attempts must never both report success.
            var publishAttempts = await Task.WhenAll(
                adminA.PostAsync($"/api/v1/payroll/{payrollId}/publish", content: null),
                adminA.PostAsync($"/api/v1/payroll/{payrollId}/publish", content: null));
            Assert.Single(publishAttempts, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(publishAttempts, response => response.StatusCode == HttpStatusCode.Conflict);
            var employeePayroll = await adminA.GetAsync("/api/v1/payroll/me");
            var employeePayrollBody = await employeePayroll.Content.ReadAsStringAsync();
            Assert.True(employeePayroll.StatusCode == HttpStatusCode.OK,
                $"GET /api/v1/payroll/me returned {(int)employeePayroll.StatusCode} ({employeePayroll.StatusCode}). Response: {employeePayrollBody}");
            Assert.Contains(payrollId.ToString(), employeePayrollBody, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"netAmount\"", employeePayrollBody, StringComparison.Ordinal);
            var employeePayslip = await adminA.GetAsync($"/api/v1/payroll/me/{payrollId}/pdf");
            var employeePayslipResponse = await employeePayslip.Content.ReadAsStringAsync();
            Assert.True(employeePayslip.StatusCode == HttpStatusCode.OK,
                $"GET /api/v1/payroll/me/{payrollId}/pdf returned {(int)employeePayslip.StatusCode} ({employeePayslip.StatusCode}). Response: {employeePayslipResponse}");
            Assert.Equal("application/pdf", employeePayslip.Content.Headers.ContentType?.MediaType);
            var employeePayslipBytes = await employeePayslip.Content.ReadAsByteArrayAsync();
            Assert.True(employeePayslipBytes.Length > 100);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(employeePayslipBytes, 0, 5));

            var payslip = await adminA.GetAsync($"/api/v1/payroll/{payrollId}/payslip.pdf");
            Assert.Equal(HttpStatusCode.OK, payslip.StatusCode);
            Assert.Equal("application/pdf", payslip.Content.Headers.ContentType?.MediaType);
            var payslipBytes = await payslip.Content.ReadAsByteArrayAsync();
            Assert.True(payslipBytes.Length > 100);
            Assert.Equal("%PDF-", Encoding.ASCII.GetString(payslipBytes, 0, 5));
            Assert.Contains("PAYSLIP", Encoding.ASCII.GetString(payslipBytes), StringComparison.Ordinal);
            var publishAgain = await adminA.PostAsync($"/api/v1/payroll/{payrollId}/publish", content: null);
            Assert.Equal(HttpStatusCode.Conflict, publishAgain.StatusCode);

            var employeeScopedAdmin = CreateClientFor(userA, tenantA.Id, employeeA.Id, "payroll.manage");
            var otherBranchEmployee = await employeeScopedAdmin.PostAsJsonAsync("/api/v1/payroll/calculate", new
            {
                employeeId = employeeA2.Id,
                year = 2026,
                month = 12,
                monthlyBasic = 30000m,
                paidDays = 30,
                payableDays = 30,
                currency = "INR",
                reference = "BRANCH-SCOPE-" + Guid.NewGuid().ToString("N")[..8],
                components = Array.Empty<object>()
            });
            Assert.Equal(HttpStatusCode.NotFound, otherBranchEmployee.StatusCode);

            var adminB = CreateClientFor(userB, tenantB.Id, employeeB.Id, "payroll.manage", "branch.access.all");
            var crossTenantBreakdown = await adminB.GetAsync($"/api/v1/payroll/{payrollId}/breakdown");
            Assert.Equal(HttpStatusCode.NotFound, crossTenantBreakdown.StatusCode);
            var crossTenantSelfServicePayslip = await adminB.GetAsync($"/api/v1/payroll/me/{payrollId}/pdf");
            Assert.Equal(HttpStatusCode.NotFound, crossTenantSelfServicePayslip.StatusCode);
            var crossTenantPayslip = await adminB.GetAsync($"/api/v1/payroll/{payrollId}/payslip.pdf");
            Assert.Equal(HttpStatusCode.NotFound, crossTenantPayslip.StatusCode);
        }
        finally
        {
            await using var cleanup = new AppDbContext(setupOptions);
            await cleanup.AuditEntries.IgnoreQueryFilters().Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.PayrollTaxConfigurations.IgnoreQueryFilters().Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.PayrollSalaryStructures.IgnoreQueryFilters().Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.PayrollRecords.IgnoreQueryFilters().Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.TenantSubscriptions.IgnoreQueryFilters().Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Users.IgnoreQueryFilters().Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Employees.IgnoreQueryFilters().Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Branches.IgnoreQueryFilters().Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Tenants.IgnoreQueryFilters().Where(x => x.Id == tenantA.Id || x.Id == tenantB.Id).ExecuteDeleteAsync();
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

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "AurqythGuard",
            audience: "AurqythGuardClients",
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: credentials);
        var client = _client;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    private static Employee NewActiveEmployee(Guid tenantId, Guid branchId, string suffix)
    {
        var employee = new Employee(
            tenantId,
            branchId,
            "P" + suffix + Guid.NewGuid().ToString("N")[..7],
            "Payroll",
            "Employee " + suffix,
            "payroll-" + suffix.ToLowerInvariant() + "-" + Guid.NewGuid().ToString("N")[..8] + "@example.test",
            "000");
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        return employee;
    }

    private sealed record PayrollCreatedResponse(Guid Id);
}
