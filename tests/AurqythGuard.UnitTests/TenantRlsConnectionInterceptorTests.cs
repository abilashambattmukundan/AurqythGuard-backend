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
