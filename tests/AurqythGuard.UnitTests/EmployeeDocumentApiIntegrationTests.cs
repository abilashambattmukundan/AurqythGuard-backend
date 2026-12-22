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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using AurqythGuard.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AurqythGuard.UnitTests;

[Collection("PostgreSQL shared database")]
public sealed class EmployeeDocumentApiIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string SigningKey = "integration-tests-only-signing-key-at-least-32-bytes";
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string? _setupConnection;
    private readonly string? _runtimeConnection;

    public EmployeeDocumentApiIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
        _setupConnection = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        _runtimeConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        Environment.SetEnvironmentVariable("Jwt__SigningKey", SigningKey);
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AurqythGuard");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AurqythGuardClients");
    }

    [Fact]
    public async Task EmployeeDocuments_ValidateUploads_EnforceTenantAndBranchScope_AndAllowAuthorizedDownload()
    {
        Assert.False(string.IsNullOrWhiteSpace(_setupConnection),
            "ConnectionStrings__TestSetup must be configured; PostgreSQL integration tests must not silently pass without executing.");
        Assert.False(string.IsNullOrWhiteSpace(_runtimeConnection),
            "ConnectionStrings__Default must be configured; PostgreSQL integration tests must not silently pass without executing.");

        var storageRoot = Path.Combine(Path.GetTempPath(), "aurqythguard-document-tests", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("Documents__Root", storageRoot);

        var tenantA = new Tenant("Document API Tenant A", "DA" + Guid.NewGuid().ToString("N")[..10]);
        var tenantB = new Tenant("Document API Tenant B", "DB" + Guid.NewGuid().ToString("N")[..10]);
        var branchA = new Branch(tenantA.Id, "Document Branch A", "DCA" + Guid.NewGuid().ToString("N")[..6], "UTC");
        var branchA2 = new Branch(tenantA.Id, "Document Branch A2", "DCB" + Guid.NewGuid().ToString("N")[..6], "UTC");
        var branchB = new Branch(tenantB.Id, "Document Branch B", "DCC" + Guid.NewGuid().ToString("N")[..6], "UTC");
        var employeeA = NewActiveEmployee(tenantA.Id, branchA.Id, "A");
        var employeeA2 = NewActiveEmployee(tenantA.Id, branchA2.Id, "A2");
        var employeeB = NewActiveEmployee(tenantB.Id, branchB.Id, "B");
        var userA = new User(tenantA.Id, employeeA.Id, employeeA.Email, "integration-test-hash", "Document Admin A");
        var userB = new User(tenantB.Id, employeeB.Id, employeeB.Email, "integration-test-hash", "Document Admin B");
        Guid documentId = Guid.Empty;
        string? storedStorageKey = null;

        var setupOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_setupConnection)
            .Options;

        try
        {
            await using (var setup = new AppDbContext(setupOptions))
            {
                var plan = await setup.SubscriptionPlans.IgnoreQueryFilters().OrderBy(x => x.Code).FirstAsync();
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

            using var adminA = CreateClientFor(userA, tenantA.Id, employeeA.Id, "documents.read", "documents.manage", "employee.manage", "branch.access.all");
            using var scopedAdminA = CreateClientFor(userA, tenantA.Id, employeeA.Id, "documents.read", "documents.manage");
            using var adminB = CreateClientFor(userB, tenantB.Id, employeeB.Id, "documents.read", "documents.manage", "branch.access.all");

            using var invalidContent = new MultipartFormDataContent();
            invalidContent.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("not a PDF")),
                "file", "invalid.pdf");
            // Set the declared media type explicitly; the signature check must reject the content.
            invalidContent.First().Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            var invalidUpload = await adminA.PostAsync($"/api/v1/employees/{employeeA.Id}/documents", invalidContent);
            var invalidUploadBody = await invalidUpload.Content.ReadAsStringAsync();
            Assert.True(invalidUpload.StatusCode == HttpStatusCode.BadRequest,
                $"Invalid-signature upload returned {(int)invalidUpload.StatusCode} ({invalidUpload.StatusCode}): {invalidUploadBody}");
            Assert.Contains("invalid_document_signature", invalidUploadBody);

            var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nDocument integration test\n%%EOF");
            using var uploadContent = new MultipartFormDataContent();
            var pdfPart = new ByteArrayContent(pdf);
            pdfPart.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            uploadContent.Add(pdfPart, "file", "employment-contract.pdf");
            var upload = await adminA.PostAsync($"/api/v1/employees/{employeeA.Id}/documents", uploadContent);
            Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
            var uploaded = await upload.Content.ReadFromJsonAsync<UploadedDocument>();
            Assert.NotNull(uploaded);
            documentId = uploaded.Id;

            var mine = await adminA.GetAsync("/api/v1/documents/me");
            Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
            Assert.Contains(documentId.ToString(), await mine.Content.ReadAsStringAsync());

            var download = await adminA.GetAsync($"/api/v1/documents/{documentId}");
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal(new[] { "no-store", "private" }, download.Headers.CacheControl?.ToString()?.Split(", ", StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal(pdf, await download.Content.ReadAsByteArrayAsync());

            var crossTenantDownload = await adminB.GetAsync($"/api/v1/documents/{documentId}");
            Assert.Equal(HttpStatusCode.NotFound, crossTenantDownload.StatusCode);

            var crossBranchUpload = await scopedAdminA.PostAsync($"/api/v1/employees/{employeeA2.Id}/documents",
                CreatePdfUpload());
            Assert.Equal(HttpStatusCode.NotFound, crossBranchUpload.StatusCode);

            // Soft deletion hides the document immediately but preserves its
            // private blob until the configured retention deadline.
            var deleted = await adminA.DeleteAsync($"/api/v1/documents/{documentId}");
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            var hiddenAfterDelete = await adminA.GetAsync($"/api/v1/documents/{documentId}");
            Assert.Equal(HttpStatusCode.NotFound, hiddenAfterDelete.StatusCode);
            await using (var retentionCheck = new AppDbContext(setupOptions))
            {
                var retained = await retentionCheck.EmployeeDocuments.IgnoreQueryFilters()
                    .SingleAsync(x => x.Id == documentId && x.TenantId == tenantA.Id);
                storedStorageKey = retained.StorageKey;
                Assert.NotNull(retained.DeletedAt);
                Assert.True(retained.RetentionUntil > DateTimeOffset.UtcNow);
                Assert.True(File.Exists(Path.Combine(storageRoot, retained.StorageKey)),
                    "The private blob must remain until the retention deadline.");
            }

            // Force the approved deadline to elapse, execute one real worker
            // batch against PostgreSQL + the configured local storage adapter,
            // and verify both blob and metadata are purged. A second run proves
            // the batch is safe to retry after successful completion.
            await using (var expire = new AppDbContext(setupOptions))
            {
                await expire.EmployeeDocuments.IgnoreQueryFilters()
                    .Where(x => x.Id == documentId && x.TenantId == tenantA.Id)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(
                        x => x.RetentionUntil, DateTimeOffset.UtcNow.AddMinutes(-1)));
            }

            var worker = new EmployeeDocumentRetentionWorker(
                _factory.Services.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<EmployeeDocumentRetentionWorker>.Instance);
            await worker.PurgeExpiredBatchAsync();
            await using (var purged = new AppDbContext(setupOptions))
            {
                Assert.False(await purged.EmployeeDocuments.IgnoreQueryFilters()
                    .AnyAsync(x => x.Id == documentId && x.TenantId == tenantA.Id));
                Assert.NotNull(storedStorageKey);
                Assert.False(File.Exists(Path.Combine(storageRoot, storedStorageKey!)),
                    "The expired private blob must be deleted by the retention worker.");
            }
            await worker.PurgeExpiredBatchAsync();
        }
        finally
        {
            await using var cleanup = new AppDbContext(setupOptions);
            await cleanup.AuditEntries.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.EmployeeDocuments.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.TenantSubscriptions.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Users.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Employees.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Branches.IgnoreQueryFilters()
                .Where(x => x.TenantId == tenantA.Id || x.TenantId == tenantB.Id).ExecuteDeleteAsync();
            await cleanup.Tenants.IgnoreQueryFilters()
                .Where(x => x.Id == tenantA.Id || x.Id == tenantB.Id).ExecuteDeleteAsync();
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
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

    private static MultipartFormDataContent CreatePdfUpload()
    {
        var content = new MultipartFormDataContent();
        var part = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.7\nbranch scope test"));
        part.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Add(part, "file", "branch-test.pdf");
        return content;
    }

    private static Employee NewActiveEmployee(Guid tenantId, Guid branchId, string suffix)
    {
        var employee = new Employee(tenantId, branchId,
            "D" + suffix + Guid.NewGuid().ToString("N")[..7],
            "Document", "Employee " + suffix,
            "document-" + suffix.ToLowerInvariant() + "-" + Guid.NewGuid().ToString("N")[..8] + "@example.test",
            "000");
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        return employee;
    }

    private sealed record UploadedDocument(Guid Id);
}
