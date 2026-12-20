using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class PlatformBillingEndpoints
{
    public static IEndpointRouteBuilder MapPlatformBillingEndpoints(this IEndpointRouteBuilder app)
    {
        var platform = app.MapGroup("/api/v1/platform/billing").RequireAuthorization("platform-admin");
        platform.MapGet("/invoices", ListInvoices);
        platform.MapPost("/invoices", CreateInvoice);
        platform.MapGet("/invoices/{invoiceId:guid}", GetInvoice);
        platform.MapPost("/invoices/{invoiceId:guid}/void", VoidInvoice);

        app.MapGet("/api/v1/billing/invoices", ListTenantInvoices).RequireAuthorization("permission:tenant.manage");
        app.MapGet("/api/v1/billing/invoices/{invoiceId:guid}", GetTenantInvoice).RequireAuthorization("permission:tenant.manage");
        return app;
    }

    private static async Task<IResult> ListInvoices(PlatformDbContext db, Guid? tenantId,
        string? status, int? page, int? pageSize, CancellationToken ct)
    {
        var number = Math.Clamp(page ?? 1, 1, 100000);
        var size = Math.Clamp(pageSize ?? 25, 1, 100);
        var query = db.BillingInvoices.AsNoTracking();
        if (tenantId is Guid id) query = query.Where(x => x.TenantId == id);
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<AurqythGuard.Domain.Organization.BillingInvoiceStatus>(status, true, out var parsed))
            query = query.Where(x => x.Status == parsed);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.IssuedAt).ThenByDescending(x => x.Id)
            .Skip((number - 1) * size).Take(size)
            .Join(db.Tenants.AsNoTracking(), invoice => invoice.TenantId, tenant => tenant.Id,
                (invoice, tenant) => new { invoice, tenant })
            .Select(x => new
            {
                x.invoice.Id, x.invoice.TenantId, tenantName = x.tenant.Name, tenantCode = x.tenant.Code,
                x.invoice.InvoiceNumber, x.invoice.Currency, x.invoice.Description, x.invoice.Subtotal,
                x.invoice.TaxAmount, x.invoice.Total, x.invoice.PaidAmount,
                outstandingAmount = x.invoice.Total - x.invoice.PaidAmount,
                x.invoice.IssuedAt, x.invoice.DueAt, x.invoice.PaidAt, status = x.invoice.Status.ToString()
            }).ToListAsync(ct);
        return Results.Ok(new { page = number, pageSize = size, total, items });
    }

    private static async Task<IResult> CreateInvoice(CreateBillingInvoiceRequest request, PlatformDbContext db,
        HttpContext http, CancellationToken ct)
    {
        if (request.TenantId == Guid.Empty) return Results.BadRequest(new { code = "tenant_required" });
        if (request.DueDays is < 1 or > 90) return Results.BadRequest(new { code = "invalid_due_days", message = "Due days must be between 1 and 90." });
        if (request.TaxAmount < 0 || request.TaxAmount > 1000000000m)
            return Results.BadRequest(new { code = "invalid_tax_amount" });
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length is < 16 or > 200)
            return Results.BadRequest(new { code = "idempotency_key_required", message = "Supply an idempotency key between 16 and 200 characters." });

        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.IdempotencyKey)));
        var existing = await db.BillingInvoices.AsNoTracking().FirstOrDefaultAsync(x => x.IdempotencyKeyHash == keyHash, ct);
        if (existing is not null)
        {
            if (existing.TenantId != request.TenantId || existing.SubscriptionId != request.SubscriptionId)
                return Results.Conflict(new { code = "idempotency_key_reused", message = "The idempotency key was already used for a different invoice." });
            return Results.Ok(new { existing.Id, existing.InvoiceNumber, status = existing.Status.ToString(), existing.Total, existing.Currency, replayed = true });
        }

        var subscription = await db.TenantSubscriptions.AsNoTracking()
            .Where(x => x.TenantId == request.TenantId && (request.SubscriptionId == null || x.Id == request.SubscriptionId))
            .Join(db.SubscriptionPlans.AsNoTracking(), s => s.PlanId, p => p.Id,
                (s, p) => new { Subscription = s, Plan = p }).FirstOrDefaultAsync(ct);
        if (subscription is null) return Results.NotFound(new { code = "subscription_not_found" });
        if (subscription.Subscription.Status is AurqythGuard.Domain.Organization.TenantSubscriptionStatus.Cancelled or AurqythGuard.Domain.Organization.TenantSubscriptionStatus.Expired)
            return Results.Conflict(new { code = "subscription_not_billable", message = "A cancelled or expired subscription cannot be invoiced." });

        var subtotal = subscription.Subscription.BillingCycle == AurqythGuard.Domain.Organization.SubscriptionBillingCycle.Annual
            ? subscription.Plan.AnnualPrice : subscription.Plan.MonthlyPrice;
        if (subtotal <= 0)
            return Results.Conflict(new { code = "plan_not_billable", message = "A zero-priced trial plan does not produce a payable invoice." });
        var now = DateTimeOffset.UtcNow;
        var number = $"AG-{now:yyyyMM}-{Guid.NewGuid():N}"[..24].ToUpperInvariant();
        var invoice = new AurqythGuard.Domain.Organization.BillingInvoice(request.TenantId, subscription.Subscription.Id,
            number, subscription.Plan.Currency, $"{subscription.Plan.Name} subscription - {subscription.Subscription.BillingCycle}",
            subtotal, request.TaxAmount, keyHash, now, now.AddDays(request.DueDays));
        db.BillingInvoices.Add(invoice);
        db.PlatformAuditEntries.Add(new AurqythGuard.Domain.Organization.PlatformAuditEntry(
            http.User.FindFirst("tid")?.Value ?? throw new InvalidOperationException("Platform administrator tenant ID is missing."),
            http.User.FindFirst("oid")?.Value ?? throw new InvalidOperationException("Platform administrator object ID is missing."),
            "billing_invoice.issued", "billing_invoice", invoice.Id.ToString(),
            System.Text.Json.JsonSerializer.Serialize(new { invoice.InvoiceNumber, invoice.Total, invoice.Currency, request.TenantId }),
            http.TraceIdentifier));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            var raced = await db.BillingInvoices.AsNoTracking().FirstOrDefaultAsync(x => x.IdempotencyKeyHash == keyHash, ct);
            if (raced is not null) return Results.Ok(new { raced.Id, raced.InvoiceNumber, status = raced.Status.ToString(), raced.Total, raced.Currency, replayed = true });
            throw;
        }
        return Results.Created($"/api/v1/platform/billing/invoices/{invoice.Id}",
            new { invoice.Id, invoice.InvoiceNumber, status = invoice.Status.ToString(), invoice.Subtotal,
                invoice.TaxAmount, invoice.Total, invoice.Currency, invoice.IssuedAt, invoice.DueAt });
    }

    private static async Task<IResult> GetInvoice(Guid invoiceId, PlatformDbContext db, CancellationToken ct)
    {
        var invoice = await db.BillingInvoices.AsNoTracking().Where(x => x.Id == invoiceId)
            .Join(db.Tenants.AsNoTracking(), item => item.TenantId, tenant => tenant.Id,
                (item, tenant) => new { item, tenant })
            .Select(x => new
            {
                x.item.Id, x.item.TenantId, tenantName = x.tenant.Name, tenantCode = x.tenant.Code,
                x.item.SubscriptionId, x.item.InvoiceNumber, x.item.Currency, x.item.Description,
                x.item.Subtotal, x.item.TaxAmount, x.item.Total, x.item.PaidAmount,
                outstandingAmount = x.item.Total - x.item.PaidAmount,
                x.item.IssuedAt, x.item.DueAt, x.item.PaidAt, x.item.VoidedAt, status = x.item.Status.ToString()
            }).FirstOrDefaultAsync(ct);
        return invoice is null ? Results.NotFound() : Results.Ok(invoice);
    }

    private static async Task<IResult> VoidInvoice(Guid invoiceId, PlatformDbContext db,
        HttpContext http, CancellationToken ct)
    {
        var invoice = await db.BillingInvoices.FirstOrDefaultAsync(x => x.Id == invoiceId, ct);
        if (invoice is null) return Results.NotFound();
        try { invoice.Void(DateTimeOffset.UtcNow); }
        catch (InvalidOperationException ex) { return Results.Conflict(new { code = "invoice_cannot_be_voided", message = ex.Message }); }
        db.PlatformAuditEntries.Add(new AurqythGuard.Domain.Organization.PlatformAuditEntry(
            http.User.FindFirst("tid")?.Value ?? throw new InvalidOperationException("Platform administrator tenant ID is missing."),
            http.User.FindFirst("oid")?.Value ?? throw new InvalidOperationException("Platform administrator object ID is missing."),
            "billing_invoice.voided", "billing_invoice", invoice.Id.ToString(), "{}", http.TraceIdentifier));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { invoice.Id, status = invoice.Status.ToString(), invoice.VoidedAt });
    }

    private static async Task<IResult> ListTenantInvoices(AppDbContext db, ICurrentActor actor,
        int? page, int? pageSize, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var number = Math.Clamp(page ?? 1, 1, 100000);
        var size = Math.Clamp(pageSize ?? 25, 1, 100);
        var query = db.BillingInvoices.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.IssuedAt).Skip((number - 1) * size).Take(size)
            .Select(x => new { x.Id, x.InvoiceNumber, x.Currency, x.Description, x.Subtotal, x.TaxAmount,
                x.Total, x.PaidAmount, outstandingAmount = x.Total - x.PaidAmount,
                x.IssuedAt, x.DueAt, x.PaidAt, status = x.Status.ToString() }).ToListAsync(ct);
        return Results.Ok(new { page = number, pageSize = size, total, items });
    }

    private static async Task<IResult> GetTenantInvoice(Guid invoiceId, AppDbContext db,
        ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var invoice = await db.BillingInvoices.AsNoTracking()
            .Where(x => x.Id == invoiceId && x.TenantId == actor.TenantId)
            .Select(x => new { x.Id, x.InvoiceNumber, x.Currency, x.Description, x.Subtotal, x.TaxAmount,
                x.Total, x.PaidAmount, outstandingAmount = x.Total - x.PaidAmount,
                x.IssuedAt, x.DueAt, x.PaidAt, status = x.Status.ToString() }).FirstOrDefaultAsync(ct);
        return invoice is null ? Results.NotFound() : Results.Ok(invoice);
    }
}

public sealed record CreateBillingInvoiceRequest(Guid TenantId, Guid? SubscriptionId, int DueDays,
    decimal TaxAmount, string IdempotencyKey);
