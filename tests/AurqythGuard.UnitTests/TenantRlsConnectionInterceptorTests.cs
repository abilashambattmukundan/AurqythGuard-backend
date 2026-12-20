using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AurqythGuard.UnitTests;

public sealed class TenantRlsConnectionInterceptorTests
{
    [Fact]
    public async Task ConnectionOpen_InstallsAuthenticatedTenant_AndClearsItForAnonymousContext()
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxPoolSize = 1,
            MinPoolSize = 0
        };
        var tenantId = Guid.NewGuid();

        await using (var tenantContext = CreateContext(builder.ConnectionString,
            new TestCurrentActor(true, tenantId)))
        {
            await tenantContext.Database.OpenConnectionAsync();
            Assert.Equal(tenantId.ToString("D"), await ReadTenantContext(tenantContext));
        }

        await using (var anonymousContext = CreateContext(builder.ConnectionString,
            new TestCurrentActor(false, null)))
        {
            await anonymousContext.Database.OpenConnectionAsync();
            Assert.Equal(string.Empty, await ReadTenantContext(anonymousContext));
        }
    }

    [Fact]
    public async Task RuntimeRole_SeesOnlyPayrollRowsForAuthenticatedTenant()
    {
        var setupConnection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        var runtimeConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        if (string.IsNullOrWhiteSpace(setupConnection) || string.IsNullOrWhiteSpace(runtimeConnection))
            return;

        var tenantA = new AurqythGuard.Domain.Organization.Tenant(
            "RLS Tenant A", "RA" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant());
        var tenantB = new AurqythGuard.Domain.Organization.Tenant(
            "RLS Tenant B", "RB" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant());
        var branch = new AurqythGuard.Domain.Organization.Branch(tenantA.Id, "RLS Branch", "RB" + Guid.NewGuid().ToString("N")[..8], "UTC");
        var employee = new AurqythGuard.Domain.Employees.Employee(
            tenantA.Id, branch.Id, "R" + Guid.NewGuid().ToString("N")[..8], "RLS", "Employee",
            "rls-" + Guid.NewGuid().ToString("N")[..8] + "@example.test", "000");
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        var payroll = new AurqythGuard.Domain.Operations.PayrollRecord(
            tenantA.Id, employee.Id, 2026, 12, 30000m, 0m, "INR", "RLS-" + Guid.NewGuid().ToString("N")[..8], "{}");

        var ownerOptions = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(setupConnection).Options;
        try
        {
            await using (var owner = new AppDbContext(ownerOptions))
            {
                owner.Tenants.AddRange(tenantA, tenantB);
                await owner.SaveChangesAsync();
                owner.Branches.Add(branch);
                await owner.SaveChangesAsync();
                owner.Employees.Add(employee);
                await owner.SaveChangesAsync();
                owner.PayrollRecords.Add(payroll);
                await owner.SaveChangesAsync();
            }

            var runtimeBuilder = new NpgsqlConnectionStringBuilder(runtimeConnection)
            {
                MaxPoolSize = 1,
                MinPoolSize = 0
            };
            await using (var tenantAContext = CreateContext(runtimeBuilder.ConnectionString,
                new TestCurrentActor(true, tenantA.Id)))
            {
                await tenantAContext.Database.OpenConnectionAsync();
                Assert.Equal(1L, await CountVisiblePayrollRows(tenantAContext));
            }

            await using (var tenantBContext = CreateContext(runtimeBuilder.ConnectionString,
                new TestCurrentActor(true, tenantB.Id)))
            {
                await tenantBContext.Database.OpenConnectionAsync();
                Assert.Equal(0L, await CountVisiblePayrollRows(tenantBContext));
            }

            await using (var anonymousContext = CreateContext(runtimeBuilder.ConnectionString,
                new TestCurrentActor(false, null)))
            {
                await anonymousContext.Database.OpenConnectionAsync();
                Assert.Equal(0L, await CountVisiblePayrollRows(anonymousContext));
            }
        }
        finally
        {
            await using var cleanup = new AppDbContext(ownerOptions);
            await cleanup.PayrollRecords.Where(x => x.TenantId == tenantA.Id).ExecuteDeleteAsync();
            await cleanup.Employees.Where(x => x.TenantId == tenantA.Id).ExecuteDeleteAsync();
            await cleanup.Branches.Where(x => x.TenantId == tenantA.Id).ExecuteDeleteAsync();
            await cleanup.Tenants.Where(x => x.Id == tenantA.Id || x.Id == tenantB.Id).ExecuteDeleteAsync();
        }
    }

    private static async Task<long> CountVisiblePayrollRows(AppDbContext context)
    {
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT count(*) FROM public.payroll_records";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static AppDbContext CreateContext(string connectionString, ICurrentActor actor)
    {
        var interceptor = new TenantRlsConnectionInterceptor(actor);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(interceptor)
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<string> ReadTenantContext(AppDbContext context)
    {
        var connection = context.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT current_setting('app.tenant_id', true)";
        return (string?)await command.ExecuteScalarAsync() ?? string.Empty;
    }

    private sealed class TestCurrentActor(bool isAuthenticated, Guid? tenantId) : ICurrentActor
    {
        public Guid? UserId => null;
        public Guid? TenantId => tenantId;
        public Guid? EmployeeId => null;
        public Guid? CustomerId => null;
        public bool IsAuthenticated => isAuthenticated;
    }
}
