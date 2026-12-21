using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace AurqythGuard.UnitTests;

[Collection("PostgreSQL shared database")]
public sealed class TenantOnboardingLifecycleIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string SigningKey = "integration-tests-only-entra-signing-key-at-least-32-bytes";
    private static readonly Guid EntraTenantId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid PlatformAdminId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private readonly HttpClient _client;
    private readonly string _setupConnectionString;

    public TenantOnboardingLifecycleIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _setupConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup")
            ?? throw new InvalidOperationException("ConnectionStrings__TestSetup is required for PostgreSQL onboarding lifecycle tests.");
        Environment.SetEnvironmentVariable("Jwt__SigningKey", "integration-tests-only-signing-key-at-least-32-bytes");
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AurqythGuard");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AurqythGuardClients");

        var testFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Entra:TenantId"] = EntraTenantId.ToString("D"),
                    ["Entra:ApiClientId"] = "aurqythguard-api",
                    ["PlatformAdmin:EntraObjectIds:0"] = PlatformAdminId.ToString("D")
                }));
            builder.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>("Entra", options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = "https://entra.integration.test",
                    ValidateAudience = true,
                    ValidAudience = "aurqythguard-api",
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(5)
                };
            }));
        });
        _client = testFactory.CreateClient();
    }

    [Fact]
    public async Task OwnerVerification_AndPlatformApproval_ProvisionTenantAtomically()
    {
        var planId = await GetActivePlanIdAsync();
        var ownerEmail = "owner-" + Guid.NewGuid().ToString("N")[..12] + "@example.test";
        var applicationId = await SubmitApplicationAsync(planId, ownerEmail);
        var ownerObjectId = Guid.NewGuid();

        using var wrongOwner = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/onboarding/applications/{applicationId}/verify-owner");
        wrongOwner.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(Guid.NewGuid(), "different-owner@example.test"));
        using var wrongOwnerResponse = await _client.SendAsync(wrongOwner);
        Assert.Equal(HttpStatusCode.Forbidden, wrongOwnerResponse.StatusCode);

        using var verifyOwner = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/onboarding/applications/{applicationId}/verify-owner");
        verifyOwner.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(ownerObjectId, ownerEmail));
        using var verifyResponse = await _client.SendAsync(verifyOwner);
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        var tenantCode = "IT_" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        using var approve = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/onboarding/applications/{applicationId}/approve")
        {
            Content = JsonContent.Create(new { tenantCode, branchName = "Integration Branch", branchCode = "MAIN", timeZoneId = "UTC", employeeCode = "OWNER" })
        };
        approve.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(PlatformAdminId));
        using var approveResponse = await _client.SendAsync(approve);
        var approvalBody = await approveResponse.Content.ReadAsStringAsync();
        Assert.True(approveResponse.StatusCode == HttpStatusCode.Created,
            $"Expected tenant provisioning to return 201 Created, received {(int)approveResponse.StatusCode} ({approveResponse.StatusCode}). Response: {approvalBody}");
        using var result = JsonDocument.Parse(await approveResponse.Content.ReadAsStringAsync());
        var tenantId = result.RootElement.GetProperty("tenantId").GetGuid();
        var branchId = result.RootElement.GetProperty("branchId").GetGuid();
        var ownerUserId = result.RootElement.GetProperty("ownerUserId").GetGuid();

        await using var db = new NpgsqlConnection(_setupConnectionString);
        await db.OpenAsync();
        await using var verify = new NpgsqlCommand(
            "SELECT " +
            "(SELECT count(*) FROM public.tenants WHERE id=@tenant AND code=@code)," +
            "(SELECT count(*) FROM public.branches WHERE id=@branch AND tenant_id=@tenant)," +
            "(SELECT count(*) FROM public.users WHERE id=@owner AND tenant_id=@tenant AND entra_tenant_id=@entra_tenant AND entra_object_id=@entra_object)," +
            "(SELECT count(*) FROM public.tenant_subscriptions WHERE tenant_id=@tenant)," +
            "(SELECT count(*) FROM public.tenant_onboarding_applications WHERE id=@application AND status='Approved' AND provisioned_tenant_id=@tenant)", db);
        verify.Parameters.AddWithValue("tenant", tenantId);
        verify.Parameters.AddWithValue("code", tenantCode);
        verify.Parameters.AddWithValue("branch", branchId);
        verify.Parameters.AddWithValue("owner", ownerUserId);
        verify.Parameters.AddWithValue("entra_tenant", EntraTenantId.ToString("D"));
        verify.Parameters.AddWithValue("entra_object", ownerObjectId.ToString("D"));
        verify.Parameters.AddWithValue("application", applicationId);
        await using var reader = await verify.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        for (var i = 0; i < 5; i++) Assert.Equal(1L, reader.GetInt64(i));

        // Approval is intentionally non-replayable: retrying after a successful
        // transaction must not create another tenant or a second subscription.
        using var replayApproval = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/onboarding/applications/{applicationId}/approve")
        {
            Content = JsonContent.Create(new { tenantCode, branchName = "Integration Branch", branchCode = "MAIN", timeZoneId = "UTC", employeeCode = "OWNER" })
        };
        replayApproval.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(PlatformAdminId));
        using var replayResponse = await _client.SendAsync(replayApproval);
        Assert.Equal(HttpStatusCode.Conflict, replayResponse.StatusCode);
        Assert.Contains("application_already_reviewed", await replayResponse.Content.ReadAsStringAsync());

        await using var replayDb = new NpgsqlConnection(_setupConnectionString);
        await replayDb.OpenAsync();
        await using var replayCounts = new NpgsqlCommand(
            "SELECT " +
            "(SELECT count(*) FROM public.tenants WHERE code=@tenant_code)," +
            "(SELECT count(*) FROM public.tenant_subscriptions s JOIN public.tenants t ON t.id=s.tenant_id WHERE t.code=@tenant_code)," +
            "(SELECT count(*) FROM public.tenant_onboarding_applications WHERE id=@application AND status='Approved' AND provisioned_tenant_id=@tenant_id)", replayDb);
        replayCounts.Parameters.AddWithValue("tenant_code", tenantCode);
        replayCounts.Parameters.AddWithValue("application", applicationId);
        replayCounts.Parameters.AddWithValue("tenant_id", tenantId);
        await using var replayReader = await replayCounts.ExecuteReaderAsync();
        Assert.True(await replayReader.ReadAsync());
        Assert.Equal(1L, replayReader.GetInt64(0));
        Assert.Equal(1L, replayReader.GetInt64(1));
        Assert.Equal(1L, replayReader.GetInt64(2));
    }

    [Fact]
    public async Task ConcurrentPlatformApprovals_ProvisionExactlyOneTenant()
    {
        var planId = await GetActivePlanIdAsync();
        var ownerEmail = "concurrent-" + Guid.NewGuid().ToString("N")[..12] + "@example.test";
        var applicationId = await SubmitApplicationAsync(planId, ownerEmail);
        using var verifyOwner = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/onboarding/applications/{applicationId}/verify-owner");
        verifyOwner.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(Guid.NewGuid(), ownerEmail));
        using var verifyResponse = await _client.SendAsync(verifyOwner);
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        var tenantCode = "CC_" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        async Task<HttpResponseMessage> ApproveAsync()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/onboarding/applications/{applicationId}/approve")
            {
                Content = JsonContent.Create(new { tenantCode, branchName = "Concurrent Branch", branchCode = "MAIN", timeZoneId = "UTC", employeeCode = "OWNER" })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(PlatformAdminId));
            return await _client.SendAsync(request);
        }

        var responses = await Task.WhenAll(ApproveAsync(), ApproveAsync());
        using var first = responses[0];
        using var second = responses[1];
        var statuses = new[] { first.StatusCode, second.StatusCode };
        Assert.Single(statuses, status => status == HttpStatusCode.Created);
        Assert.Single(statuses, status => status == HttpStatusCode.Conflict);
        var conflict = first.StatusCode == HttpStatusCode.Conflict ? first : second;
        Assert.Contains("application_already_reviewed", await conflict.Content.ReadAsStringAsync());

        await using var db = new NpgsqlConnection(_setupConnectionString);
        await db.OpenAsync();
        await using var counts = new NpgsqlCommand(
            "SELECT " +
            "(SELECT count(*) FROM public.tenants WHERE code=@tenant_code)," +
            "(SELECT count(*) FROM public.tenant_subscriptions s JOIN public.tenants t ON t.id=s.tenant_id WHERE t.code=@tenant_code)," +
            "(SELECT count(*) FROM public.tenant_onboarding_applications WHERE id=@application AND status='Approved')", db);
        counts.Parameters.AddWithValue("tenant_code", tenantCode);
        counts.Parameters.AddWithValue("application", applicationId);
        await using var reader = await counts.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(1L, reader.GetInt64(0));
        Assert.Equal(1L, reader.GetInt64(1));
        Assert.Equal(1L, reader.GetInt64(2));
    }

    [Fact]
    public async Task PlatformApproval_RequiresVerifiedOwner_AndRejectionIsPersisted()
    {
        var planId = await GetActivePlanIdAsync();
        var ownerEmail = "reject-" + Guid.NewGuid().ToString("N")[..12] + "@example.test";
        var applicationId = await SubmitApplicationAsync(planId, ownerEmail);
        var adminToken = CreateToken(PlatformAdminId);

        using var premature = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/onboarding/applications/{applicationId}/approve")
        {
            Content = JsonContent.Create(new { tenantCode = "UNVERIFIED_" + Guid.NewGuid().ToString("N")[..8], branchName = "Branch", branchCode = "MAIN", timeZoneId = "UTC", employeeCode = "OWNER" })
        };
        premature.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        using var prematureResponse = await _client.SendAsync(premature);
        Assert.Equal(HttpStatusCode.Conflict, prematureResponse.StatusCode);
        Assert.Contains("owner_identity_not_verified", await prematureResponse.Content.ReadAsStringAsync());

        var ownerObjectId = Guid.NewGuid();
        using var verifyOwner = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/onboarding/applications/{applicationId}/verify-owner");
        verifyOwner.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(ownerObjectId, ownerEmail));
        using var verifyResponse = await _client.SendAsync(verifyOwner);
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        using var reject = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/onboarding/applications/{applicationId}/reject")
        {
            Content = JsonContent.Create(new { reason = "Integration test rejection" })
        };
        reject.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        using var rejectResponse = await _client.SendAsync(reject);
        Assert.Equal(HttpStatusCode.OK, rejectResponse.StatusCode);

        await using var db = new NpgsqlConnection(_setupConnectionString);
        await db.OpenAsync();
        await using var state = new NpgsqlCommand("SELECT status, review_reason, provisioned_tenant_id FROM public.tenant_onboarding_applications WHERE id=@id", db);
        state.Parameters.AddWithValue("id", applicationId);
        await using var reader = await state.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("Rejected", reader.GetString(0));
        Assert.Equal("Integration test rejection", reader.GetString(1));
        Assert.True(reader.IsDBNull(2));
    }

    [Fact]
    public async Task ProvisioningDatabaseFailure_RollsBackAllTenantRecords_AndLeavesApplicationPending()
    {
        var planId = await GetActivePlanIdAsync();
        var ownerEmail = "rollback-" + Guid.NewGuid().ToString("N")[..12] + "@example.test";
        var applicationId = await SubmitApplicationAsync(planId, ownerEmail);
        var ownerObjectId = Guid.NewGuid();
        using var verifyOwner = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/onboarding/applications/{applicationId}/verify-owner");
        verifyOwner.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(ownerObjectId, ownerEmail));
        using var verifyResponse = await _client.SendAsync(verifyOwner);
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        var tenantCode = "RB_" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var triggerSuffix = Guid.NewGuid().ToString("N")[..12];
        var functionName = "test_fail_onboarding_subscription_" + triggerSuffix;
        var triggerName = "test_fail_onboarding_subscription_trigger_" + triggerSuffix;
        await using var setup = new NpgsqlConnection(_setupConnectionString);
        await setup.OpenAsync();
        await using (var install = new NpgsqlCommand(
            $"CREATE FUNCTION public.{functionName}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'intentional onboarding rollback test failure'; END; $$; " +
            $"CREATE TRIGGER {triggerName} BEFORE INSERT ON public.tenant_subscriptions FOR EACH ROW EXECUTE FUNCTION public.{functionName}()", setup))
        {
            await install.ExecuteNonQueryAsync();
        }

        try
        {
            using var approve = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/platform/onboarding/applications/{applicationId}/approve")
            {
                Content = JsonContent.Create(new { tenantCode, branchName = "Rollback Branch", branchCode = "MAIN", timeZoneId = "UTC", employeeCode = "OWNER" })
            };
            approve.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(PlatformAdminId));
            using var response = await _client.SendAsync(approve);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("tenant_onboarding_provisioning_conflict", await response.Content.ReadAsStringAsync());
        }
        finally
        {
            await using var remove = new NpgsqlCommand(
                $"DROP TRIGGER IF EXISTS {triggerName} ON public.tenant_subscriptions; DROP FUNCTION IF EXISTS public.{functionName}()", setup);
            await remove.ExecuteNonQueryAsync();
        }

        await using var verifyDb = new NpgsqlConnection(_setupConnectionString);
        await verifyDb.OpenAsync();
        await using var counts = new NpgsqlCommand(
            "SELECT " +
            "(SELECT count(*) FROM public.tenants WHERE code=@tenant_code)," +
            "(SELECT count(*) FROM public.tenant_onboarding_applications WHERE id=@application AND status='Pending' AND provisioned_tenant_id IS NULL)," +
            "(SELECT count(*) FROM public.branches b JOIN public.tenants t ON t.id=b.tenant_id WHERE t.code=@tenant_code)," +
            "(SELECT count(*) FROM public.employees e JOIN public.tenants t ON t.id=e.tenant_id WHERE t.code=@tenant_code)," +
            "(SELECT count(*) FROM public.users u JOIN public.tenants t ON t.id=u.tenant_id WHERE t.code=@tenant_code)," +
            "(SELECT count(*) FROM public.roles r JOIN public.tenants t ON t.id=r.tenant_id WHERE t.code=@tenant_code)," +
            "(SELECT count(*) FROM public.tenant_subscriptions s JOIN public.tenants t ON t.id=s.tenant_id WHERE t.code=@tenant_code)", verifyDb);
        counts.Parameters.AddWithValue("tenant_code", tenantCode);
        counts.Parameters.AddWithValue("application", applicationId);
        await using var reader = await counts.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0L, reader.GetInt64(0));
        Assert.Equal(1L, reader.GetInt64(1));
        for (var i = 2; i < 7; i++) Assert.Equal(0L, reader.GetInt64(i));
    }

    private async Task<Guid> GetActivePlanIdAsync()
    {
        await using var db = new NpgsqlConnection(_setupConnectionString);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT id FROM public.subscription_plans WHERE is_active=true ORDER BY code LIMIT 1", db);
        var value = await command.ExecuteScalarAsync();
        Assert.NotNull(value);
        return (Guid)value;
    }

    private async Task<Guid> SubmitApplicationAsync(Guid planId, string email)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/onboarding/companies")
        {
            Content = JsonContent.Create(new { companyName = "Lifecycle Test " + Guid.NewGuid().ToString("N")[..8], industry = "Testing", website = "https://example.test", ownerName = "Lifecycle Owner", ownerEmail = email, ownerPhone = "+919999999999", planId = planId.ToString(), billingCycle = "Monthly" })
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("applicationId").GetGuid();
    }

    private static string CreateToken(Guid objectId, string? email = null)
    {
        var claims = new List<Claim> { new("tid", EntraTenantId.ToString("D")), new("oid", objectId.ToString("D")), new("scp", "access_as_user") };
        if (email is not null) claims.Add(new Claim("preferred_username", email));
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(issuer: "https://entra.integration.test", audience: "aurqythguard-api", claims: claims, notBefore: DateTime.UtcNow.AddSeconds(-5), expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
