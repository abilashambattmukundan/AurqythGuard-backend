using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class RazorpayPaymentEndpoints
{
    private const string Provider = "razorpay";

    public static IEndpointRouteBuilder MapRazorpayPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var billing = app.MapGroup("/api/v1/billing").RequireAuthorization("permission:tenant.manage");
        billing.MapPost("/invoices/{invoiceId:guid}/razorpay/order", CreateOrder);
        billing.MapPost("/razorpay/verify", VerifyCheckout);
        billing.MapGet("/invoices/{invoiceId:guid}/payments", ListPayments);
        app.MapPost("/api/v1/webhooks/razorpay", ReceiveWebhook).AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(1_048_576));
        return app;
    }

    private static async Task<IResult> CreateOrder(Guid invoiceId, CreateRazorpayOrderRequest request,
        PlatformDbContext db, ICurrentActor actor, IHttpClientFactory clients, IConfiguration config,
        CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (!Configured(config)) return Results.Problem("Razorpay is not configured. Contact the platform administrator.", statusCode: 503);
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length is < 16 or > 200)
            return Results.BadRequest(new { code = "idempotency_key_required" });

        var invoice = await db.BillingInvoices.FirstOrDefaultAsync(x => x.Id == invoiceId && x.TenantId == actor.TenantId, ct);
        if (invoice is null) return Results.NotFound();
        if (invoice.Status is BillingInvoiceStatus.Void or BillingInvoiceStatus.Paid || invoice.OutstandingAmount <= 0)
            return Results.Conflict(new { code = "invoice_not_payable" });
        if (!string.Equals(invoice.Currency, "INR", StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { code = "unsupported_currency", message = "Razorpay checkout is currently configured for INR invoices only." });

        var amountMinorDecimal = decimal.Round(invoice.OutstandingAmount * 100m, 0, MidpointRounding.AwayFromZero);
        if (amountMinorDecimal <= 0 || amountMinorDecimal > long.MaxValue)
            return Results.Conflict(new { code = "invalid_invoice_amount" });
        var amountMinor = decimal.ToInt64(amountMinorDecimal);
        var keyHash = Sha256(request.IdempotencyKey);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var invoiceLockKey = invoice.Id.ToString("N");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({invoiceLockKey}))", ct);
        await db.Entry(invoice).ReloadAsync(ct);
        if (invoice.Status is BillingInvoiceStatus.Void or BillingInvoiceStatus.Paid || invoice.OutstandingAmount <= 0)
            return Results.Conflict(new { code = "invoice_not_payable" });
        amountMinorDecimal = decimal.Round(invoice.OutstandingAmount * 100m, 0, MidpointRounding.AwayFromZero);
        if (amountMinorDecimal <= 0 || amountMinorDecimal > long.MaxValue)
            return Results.Conflict(new { code = "invalid_invoice_amount" });
        amountMinor = decimal.ToInt64(amountMinorDecimal);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({keyHash}))", ct);
        var existing = await db.RazorpayPaymentOrders.AsNoTracking()
            .FirstOrDefaultAsync(x => x.IdempotencyKeyHash == keyHash, ct);
        if (existing is not null)
        {
            if (existing.InvoiceId != invoice.Id) return Results.Conflict(new { code = "idempotency_key_reused" });
            return Results.Ok(new { keyId = config["Razorpay:KeyId"], orderId = existing.RazorpayOrderId,
                amount = existing.AmountMinor, currency = existing.Currency, status = existing.Status.ToString(), replayed = true });
        }
        var activeOrder = await db.RazorpayPaymentOrders.AsNoTracking()
            .FirstOrDefaultAsync(x => x.InvoiceId == invoice.Id && x.Status == RazorpayOrderStatus.Created, ct);
        if (activeOrder is not null)
            return Results.Ok(new { keyId = config["Razorpay:KeyId"], orderId = activeOrder.RazorpayOrderId,
                amount = activeOrder.AmountMinor, currency = activeOrder.Currency, status = activeOrder.Status.ToString(), replayed = true });

        var receipt = $"ag{invoice.Id:N}"[..32];
        using var client = clients.CreateClient("Razorpay");
        using var message = new HttpRequestMessage(HttpMethod.Post, "orders");
        SetBasicAuth(message, config);
        message.Content = JsonContent.Create(new { amount = amountMinor, currency = invoice.Currency, receipt,
            notes = new Dictionary<string, string> { ["invoice_id"] = invoice.Id.ToString(), ["tenant_id"] = actor.TenantId.Value.ToString() } });
        HttpResponseMessage response;
        try { response = await client.SendAsync(message, ct); }
        catch (HttpRequestException) { return Results.Problem("Razorpay order service is temporarily unavailable.", statusCode: 502); }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
                return Results.Problem("Razorpay could not create a payment order.", statusCode: 502);
            using var payload = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var root = payload.RootElement;
            var providerOrderId = root.GetProperty("id").GetString();
            var providerAmount = root.GetProperty("amount").GetInt64();
            var providerCurrency = root.GetProperty("currency").GetString();
            if (string.IsNullOrWhiteSpace(providerOrderId) || providerAmount != amountMinor ||
                !string.Equals(providerCurrency, invoice.Currency, StringComparison.OrdinalIgnoreCase))
                return Results.Problem("Razorpay returned an order that did not match the invoice amount and currency.", statusCode: 502);
            var order = new RazorpayPaymentOrder(invoice.Id, providerOrderId, amountMinor, invoice.Currency, keyHash);
            db.RazorpayPaymentOrders.Add(order);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Created($"/api/v1/billing/razorpay/orders/{order.RazorpayOrderId}",
                new { keyId = config["Razorpay:KeyId"], orderId = order.RazorpayOrderId, amount = amountMinor,
                    currency = order.Currency, invoiceId = invoice.Id, invoiceNumber = invoice.InvoiceNumber });
        }
    }

    private static async Task<IResult> VerifyCheckout(VerifyRazorpayPaymentRequest request, PlatformDbContext db,
        ICurrentActor actor, IHttpClientFactory clients, IConfiguration config, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (!Configured(config)) return Results.Problem("Razorpay is not configured.", statusCode: 503);
        if (string.IsNullOrWhiteSpace(request.OrderId) || string.IsNullOrWhiteSpace(request.PaymentId) ||
            string.IsNullOrWhiteSpace(request.Signature)) return Results.BadRequest(new { code = "invalid_payment_verification" });

        var order = await db.RazorpayPaymentOrders.AsNoTracking()
            .Join(db.BillingInvoices.AsNoTracking(), o => o.InvoiceId, i => i.Id, (o, i) => new { Order = o, Invoice = i })
            .FirstOrDefaultAsync(x => x.Order.RazorpayOrderId == request.OrderId && x.Invoice.TenantId == actor.TenantId, ct);
        if (order is null) return Results.NotFound();
        var message = $"{order.Order.RazorpayOrderId}|{request.PaymentId}";
        if (!RazorpaySignature.VerifyCheckout(order.Order.RazorpayOrderId, request.PaymentId, config["Razorpay:KeySecret"]!, request.Signature))
            return Results.BadRequest(new { code = "invalid_payment_signature" });

        using var client = clients.CreateClient("Razorpay");
        using var fetch = new HttpRequestMessage(HttpMethod.Get, $"payments/{Uri.EscapeDataString(request.PaymentId)}");
        SetBasicAuth(fetch, config);
        using var response = await client.SendAsync(fetch, ct);
        if (!response.IsSuccessStatusCode) return Results.Conflict(new { code = "payment_status_unavailable" });
        using var payload = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var payment = payload.RootElement;
        if (payment.GetProperty("status").GetString() != "captured" ||
            payment.GetProperty("order_id").GetString() != order.Order.RazorpayOrderId ||
            payment.GetProperty("amount").GetInt64() != order.Order.AmountMinor ||
            payment.GetProperty("currency").GetString() != order.Order.Currency)
            return Results.Conflict(new { code = "payment_not_captured_or_mismatched" });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var result = await CapturePayment(db, order.Order.RazorpayOrderId, request.PaymentId, order.Order.AmountMinor,
            order.Order.Currency, ct);
        if (!result) return Results.Conflict(new { code = "payment_reconciliation_conflict" });
        await tx.CommitAsync(ct);
        return Results.Ok(new { status = "captured", paymentId = request.PaymentId });
    }

    private static async Task<IResult> ListPayments(Guid invoiceId, PlatformDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var invoiceExists = await db.BillingInvoices.AsNoTracking().AnyAsync(x => x.Id == invoiceId && x.TenantId == actor.TenantId, ct);
        if (!invoiceExists) return Results.NotFound();
        var items = await db.BillingPayments.AsNoTracking().Where(x => x.InvoiceId == invoiceId)
            .OrderByDescending(x => x.CreatedAtProvider)
            .Select(x => new { provider = x.Provider, x.Amount, x.Currency, status = x.Status.ToString(),
                x.CreatedAtProvider, x.CapturedAt, x.FailedAt, x.FailureCode })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> ReceiveWebhook(HttpRequest request, PlatformDbContext db,
        IConfiguration config, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config["Razorpay:WebhookSecret"]))
            return Results.Problem("Razorpay webhook is not configured.", statusCode: 503);
        if (!request.Headers.TryGetValue("X-Razorpay-Signature", out var signature) ||
            !request.Headers.TryGetValue("x-razorpay-event-id", out var eventId) ||
            string.IsNullOrWhiteSpace(signature) || string.IsNullOrWhiteSpace(eventId))
            return Results.BadRequest(new { code = "missing_webhook_headers" });
        if (request.ContentLength is > 1_048_576) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        await using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, ct);
        var raw = buffer.ToArray();
        if (raw.Length == 0 || raw.Length > 1_048_576 ||
            !RazorpaySignature.VerifyWebhook(raw, config["Razorpay:WebhookSecret"]!, signature.ToString()))
            return Results.Unauthorized();

        using var document = JsonDocument.Parse(raw);
        var root = document.RootElement;
        var eventType = root.TryGetProperty("event", out var eventValue) ? eventValue.GetString() : null;
        if (string.IsNullOrWhiteSpace(eventType)) return Results.BadRequest(new { code = "invalid_webhook_event" });

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var stored = await db.RazorpayWebhookEvents.FirstOrDefaultAsync(x => x.EventId == eventId.ToString(), ct);
        if (stored?.ProcessedAt is not null) return Results.Ok(new { received = true, duplicate = true });
        var payloadHash = Convert.ToHexString(SHA256.HashData(raw));
        if (stored is not null && !string.Equals(stored.PayloadSha256, payloadHash, StringComparison.Ordinal))
            return Results.Conflict(new { code = "webhook_event_id_payload_mismatch" });
        if (stored is null)
        {
            stored = new RazorpayWebhookEvent(eventId.ToString(), eventType, payloadHash, DateTimeOffset.UtcNow);
            db.RazorpayWebhookEvents.Add(stored);
            await db.SaveChangesAsync(ct);
        }
        try
        {
            if (eventType is "payment.captured" or "order.paid")
            {
                var paymentEntity = root.GetProperty("payload").GetProperty("payment").GetProperty("entity");
                var paymentId = paymentEntity.GetProperty("id").GetString()!;
                var orderId = paymentEntity.GetProperty("order_id").GetString()!;
                var amount = paymentEntity.GetProperty("amount").GetInt64();
                var currency = paymentEntity.GetProperty("currency").GetString()!;
                if (paymentEntity.GetProperty("status").GetString() != "captured" ||
                    !await CapturePayment(db, orderId, paymentId, amount, currency, ct))
                    throw new InvalidOperationException("payment_reconciliation_conflict");
            }
            else if (eventType == "payment.failed")
            {
                var paymentEntity = root.GetProperty("payload").GetProperty("payment").GetProperty("entity");
                var orderId = paymentEntity.GetProperty("order_id").GetString();
                if (!string.IsNullOrWhiteSpace(orderId))
                {
                    var order = await db.RazorpayPaymentOrders.AsNoTracking().FirstOrDefaultAsync(x => x.RazorpayOrderId == orderId, ct);
                    var paymentId = paymentEntity.GetProperty("id").GetString();
                    var amountMinor = paymentEntity.GetProperty("amount").GetInt64();
                    var currency = paymentEntity.GetProperty("currency").GetString();
                    if (order is not null && !string.IsNullOrWhiteSpace(paymentId) && amountMinor > 0 &&
                        !string.IsNullOrWhiteSpace(currency) &&
                        !await db.BillingPayments.AnyAsync(x => x.Provider == Provider && x.ProviderPaymentReference == paymentId, ct))
                    {
                        var failed = new BillingPayment(order.InvoiceId, Provider, paymentId, amountMinor / 100m,
                            currency, DateTimeOffset.UtcNow, orderId);
                        var reason = paymentEntity.TryGetProperty("error_code", out var errorCode) ? errorCode.GetString() : "payment_failed";
                        failed.Fail(reason, DateTimeOffset.UtcNow);
                        db.BillingPayments.Add(failed);
                    }
                }
            }
            stored.MarkProcessed(DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { received = true, duplicate = false });
        }
        catch (Exception ex) when (ex is InvalidOperationException or DbUpdateException or KeyNotFoundException or FormatException)
        {
            stored.MarkFailed(ex is InvalidOperationException ? "payment_reconciliation_conflict" : "webhook_processing_failed");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Problem("Webhook could not be reconciled. Razorpay may retry this delivery.", statusCode: 500);
        }
    }

    private static async Task<bool> CapturePayment(PlatformDbContext db, string orderId, string paymentId,
        long amountMinor, string currency, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({orderId}))", ct);
        var order = await db.RazorpayPaymentOrders.FirstOrDefaultAsync(x => x.RazorpayOrderId == orderId, ct);
        if (order is null || order.AmountMinor != amountMinor ||
            !string.Equals(order.Currency, currency, StringComparison.OrdinalIgnoreCase)) return false;
        var invoice = await db.BillingInvoices.FirstOrDefaultAsync(x => x.Id == order.InvoiceId, ct);
        if (invoice is null || invoice.Status == BillingInvoiceStatus.Void) return false;
        var amount = amountMinor / 100m;
        var existing = await db.BillingPayments.FirstOrDefaultAsync(x =>
            x.Provider == Provider && x.ProviderPaymentReference == paymentId, ct);
        if (existing is not null)
            return existing.InvoiceId == invoice.Id && existing.ProviderOrderReference == orderId &&
                existing.Status == BillingPaymentStatus.Captured;
        if (order.Status == RazorpayOrderStatus.Paid) return order.RazorpayPaymentId == paymentId;
        var payment = new BillingPayment(invoice.Id, Provider, paymentId, amount, currency, DateTimeOffset.UtcNow, orderId);
        payment.Capture(DateTimeOffset.UtcNow);
        invoice.RecordCapturedPayment(amount, DateTimeOffset.UtcNow);
        order.MarkPaid(paymentId, DateTimeOffset.UtcNow);
        db.BillingPayments.Add(payment);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static bool Configured(IConfiguration config) =>
        !string.IsNullOrWhiteSpace(config["Razorpay:KeyId"]) &&
        !string.IsNullOrWhiteSpace(config["Razorpay:KeySecret"]);

    private static void SetBasicAuth(HttpRequestMessage request, IConfiguration config)
    {
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{config["Razorpay:KeyId"]}:{config["Razorpay:KeySecret"]}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
    }

    private static string Sha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

}

public sealed record CreateRazorpayOrderRequest(string IdempotencyKey);
public sealed record VerifyRazorpayPaymentRequest(string OrderId, string PaymentId, string Signature);
