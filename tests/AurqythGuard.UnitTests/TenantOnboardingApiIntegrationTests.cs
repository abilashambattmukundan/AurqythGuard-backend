using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AurqythGuard.UnitTests;

public sealed class TenantOnboardingApiIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;
    private readonly string? _setupConnectionString;

    public TenantOnboardingApiIntegrationTests(WebApplicationFactory<Program> factory)
    {
        Environment.SetEnvironmentVariable("Jwt__SigningKey", "integration-tests-only-signing-key-at-least-32-bytes");
        Environment.SetEnvironmentVariable("Jwt__Issuer", "AurqythGuard");
        Environment.SetEnvironmentVariable("Jwt__Audience", "AurqythGuardClients");
        _setupConnectionString = Environment.GetEnvironmentVariable("ConnectionStrings__TestSetup");
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task PublicPlans_ExcludeInactivePlans_AndSubmissionRejectsInactivePlan()
    {
        Assert.False(string.IsNullOrWhiteSpace(_setupConnectionString),
            "ConnectionStrings__TestSetup must be configured; PostgreSQL integration tests must not silently pass without executing.");

        var planId = Guid.NewGuid();
        var code = "INACTIVE_" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();

        await using (var setup = new NpgsqlConnection(_setupConnectionString))
        {
            await setup.OpenAsync();
            await using var insert = new NpgsqlCommand("""
                INSERT INTO public.subscription_plans
                    (id, created_at, updated_at, version, code, name, description, currency,
                     monthly_price, annual_price, max_employees, max_branches, trial_days,
                     features_json, is_active)
                VALUES
                    (@id, now(), now(), 1, @code, 'Inactive test plan', 'Integration test only',
                     'INR', 100, 1000, 5, 1, 0, '{}'::jsonb, false)
                """, setup);
            insert.Parameters.AddWithValue("id", planId);
            insert.Parameters.AddWithValue("code", code);
            await insert.ExecuteNonQueryAsync();
        }

        try
        {
            var plansResponse = await _client.GetAsync("/api/v1/onboarding/plans");
            Assert.Equal(HttpStatusCode.OK, plansResponse.StatusCode);
            using var plansJson = JsonDocument.Parse(await plansResponse.Content.ReadAsStringAsync());
            var items = plansJson.RootElement.GetProperty("items").EnumerateArray();
            Assert.DoesNotContain(items, item => item.GetProperty("id").GetGuid() == planId);

            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/onboarding/companies")
            {
                Content = JsonContent.Create(new
                {
                    companyName = "Inactive Plan Test",
                    industry = "Testing",
                    website = (string?)null,
                    ownerName = "Test Owner",
                    ownerEmail = "inactive-plan@example.test",
                    ownerPhone = (string?)null,
                    planId = planId.ToString(),
                    billingCycle = "Monthly"
                })
            };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
            var submitResponse = await _client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, submitResponse.StatusCode);
            var body = await submitResponse.Content.ReadAsStringAsync();
            Assert.Contains("invalid_plan", body);
        }
        finally
        {
            await using var cleanup = new NpgsqlConnection(_setupConnectionString);
            await cleanup.OpenAsync();
            await using var delete = new NpgsqlCommand(
                "DELETE FROM public.subscription_plans WHERE id = @id", cleanup);
            delete.Parameters.AddWithValue("id", planId);
            await delete.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task CompanyApplication_ReplayReturnsOriginalApplicationWithoutCreatingDuplicate()
    {
        Assert.False(string.IsNullOrWhiteSpace(_setupConnectionString),
            "ConnectionStrings__TestSetup must be configured; PostgreSQL integration tests must not silently pass without executing.");

        Guid planId;
        await using (var setup = new NpgsqlConnection(_setupConnectionString))
        {
            await setup.OpenAsync();
            await using var findPlan = new NpgsqlCommand(
                "SELECT id FROM public.subscription_plans WHERE is_active = true ORDER BY code LIMIT 1", setup);
            var value = await findPlan.ExecuteScalarAsync();
            Assert.NotNull(value);
            planId = (Guid)value;
        }

        var idempotencyKey = Guid.NewGuid().ToString("N");
        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey))).ToLowerInvariant();
        var requestBody = new
        {
            companyName = "Idempotency Test " + Guid.NewGuid().ToString("N")[..8],
            industry = "Testing",
            website = "https://example.test",
            ownerName = "Test Owner",
            ownerEmail = "onboarding-" + Guid.NewGuid().ToString("N")[..12] + "@example.test",
            ownerPhone = "+919999999999",
            planId = planId.ToString(),
            billingCycle = "Monthly"
        };

        try
        {
            using var firstRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/onboarding/companies")
            {
                Content = JsonContent.Create(requestBody)
            };
            firstRequest.Headers.Add("Idempotency-Key", idempotencyKey);
            using var firstResponse = await _client.SendAsync(firstRequest);
            Assert.Equal(HttpStatusCode.Accepted, firstResponse.StatusCode);
            using var firstJson = JsonDocument.Parse(await firstResponse.Content.ReadAsStringAsync());
            var applicationId = firstJson.RootElement.GetProperty("applicationId").GetGuid();

            using var replayRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/onboarding/companies")
            {
                Content = JsonContent.Create(requestBody)
            };
            replayRequest.Headers.Add("Idempotency-Key", idempotencyKey);
            using var replayResponse = await _client.SendAsync(replayRequest);
            Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
            using var replayJson = JsonDocument.Parse(await replayResponse.Content.ReadAsStringAsync());
            Assert.Equal(applicationId, replayJson.RootElement.GetProperty("applicationId").GetGuid());
            Assert.True(replayJson.RootElement.GetProperty("replayed").GetBoolean());

            await using var verify = new NpgsqlConnection(_setupConnectionString);
            await verify.OpenAsync();
            await using var count = new NpgsqlCommand(
                "SELECT count(*) FROM public.tenant_onboarding_applications WHERE idempotency_key_hash = @hash", verify);
            count.Parameters.AddWithValue("hash", keyHash);
            Assert.Equal(1L, (long)(await count.ExecuteScalarAsync())!);
        }
        finally
        {
            await using var cleanup = new NpgsqlConnection(_setupConnectionString);
            await cleanup.OpenAsync();
            await using var delete = new NpgsqlCommand(
                "DELETE FROM public.tenant_onboarding_applications WHERE idempotency_key_hash = @hash", cleanup);
            delete.Parameters.AddWithValue("hash", keyHash);
            await delete.ExecuteNonQueryAsync();
        }
    }
}
