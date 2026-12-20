using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace AurqythGuard.UnitTests;

public sealed class PostgresConcurrencyTests
{
    [Fact]
    public async Task PasswordResetToken_ConcurrentConsumptionAllowsOnlyOneWriter()
    {
        var connectionString=Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        if(string.IsNullOrWhiteSpace(connectionString))return;
        await using var connection=new NpgsqlConnection(connectionString);
        var options=new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options;
        await using var firstDb=new AppDbContext(options);
        await using var transaction=await firstDb.Database.BeginTransactionAsync();

        var tenant=new Tenant("Concurrency Tenant","CT"+Guid.NewGuid().ToString("N")[..10].ToUpperInvariant());
        var branch=new Branch(tenant.Id,"Concurrency Branch","CB","UTC");
        var employee=new Employee(tenant.Id,branch.Id,"C"+Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),"Test","User","concurrency@example.test","000");
        var user=new User(tenant.Id,employee.Id,employee.Email,"test-hash","Concurrency Test");
        var token=new PasswordResetToken(tenant.Id,user.Id,Guid.NewGuid().ToString("N"),DateTimeOffset.UtcNow.AddMinutes(10));
        firstDb.Tenants.Add(tenant);
        await firstDb.SaveChangesAsync();
        firstDb.Branches.Add(branch);
        await firstDb.SaveChangesAsync();
        firstDb.Employees.Add(employee);
        await firstDb.SaveChangesAsync();
        firstDb.Users.Add(user);
        await firstDb.SaveChangesAsync();
        firstDb.PasswordResetTokens.Add(token);
        await firstDb.SaveChangesAsync();

        await using var secondDb=new AppDbContext(options);
        await secondDb.Database.UseTransactionAsync(transaction.GetDbTransaction());
        var firstCopy=await firstDb.PasswordResetTokens.SingleAsync(x=>x.Id==token.Id);
        var secondCopy=await secondDb.PasswordResetTokens.SingleAsync(x=>x.Id==token.Id);
        var now=DateTimeOffset.UtcNow;
        Assert.True(firstCopy.Consume(now));
        await firstDb.SaveChangesAsync();
        Assert.True(secondCopy.Consume(now));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(()=>secondDb.SaveChangesAsync());
        await transaction.RollbackAsync();
    }
}
