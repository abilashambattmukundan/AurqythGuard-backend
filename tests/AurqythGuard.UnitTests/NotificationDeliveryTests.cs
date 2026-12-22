using System.Net;
using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace AurqythGuard.UnitTests;

public sealed class NotificationDeliveryTests
{
    [Fact]
    public async Task WebhookSender_SignsBodyAndCarriesStableIdempotencyKey()
    {
        const string secret = "integration-webhook-secret-with-more-than-32-bytes";
        var handler = new CaptureHandler(_ => new HttpResponseMessage(HttpStatusCode.Accepted));
        using var client = new HttpClient(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Notifications:WebhookUrl"] = "https://notifications.example.test/accept",
            ["Notifications:WebhookSecret"] = secret
        }).Build();
        var sender = new WebhookNotificationSender(client, configuration,
            NullLogger<WebhookNotificationSender>.Instance);
        var idempotencyKey = Guid.NewGuid();

        await sender.SendAsync(idempotencyKey, "email", "employee-update",
            "{\"message\":\"Your request was approved.\"}", CancellationToken.None);

        Assert.NotNull(handler.Request);
        Assert.Equal("https://notifications.example.test/accept", handler.Request!.RequestUri!.ToString());
        Assert.Equal(idempotencyKey.ToString("N"), handler.Request.Headers.GetValues("Idempotency-Key").Single());
        var body = await handler.Body!;
        var expected = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body)));
        Assert.Equal(expected, handler.Request.Headers.GetValues("X-Aurqyth-Signature").Single());
        Assert.Contains(idempotencyKey.ToString(), body);
    }

    [Fact]
    public async Task WebhookSender_RejectsNonHttpsEndpointBeforeSending()
    {
        var handler = new CaptureHandler(_ => new HttpResponseMessage(HttpStatusCode.Accepted));
        using var client = new HttpClient(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Notifications:WebhookUrl"] = "http://notifications.example.test/accept",
            ["Notifications:WebhookSecret"] = "integration-webhook-secret-with-more-than-32-bytes"
        }).Build();
        var sender = new WebhookNotificationSender(client, configuration,
            NullLogger<WebhookNotificationSender>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendAsync(Guid.NewGuid(),
            "email", "employee-update", "{}", CancellationToken.None));
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task WebhookSender_PropagatesProviderFailureForOutboxRetry()
    {
        var handler = new CaptureHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var client = new HttpClient(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Notifications:WebhookUrl"] = "https://notifications.example.test/accept",
            ["Notifications:WebhookSecret"] = "integration-webhook-secret-with-more-than-32-bytes"
        }).Build();
        var sender = new WebhookNotificationSender(client, configuration,
            NullLogger<WebhookNotificationSender>.Instance);

        await Assert.ThrowsAsync<HttpRequestException>(() => sender.SendAsync(Guid.NewGuid(),
            "push", "employee-update", "{}", CancellationToken.None));
    }

    [Fact]
    public void NotificationOutbox_FailedDeliveryUsesExponentialRetryAndCanBeClaimedAgain()
    {
        var message = new NotificationOutbox(Guid.NewGuid(), Guid.NewGuid(), "email",
            "employee-update", "{}");
        var firstAttempt = DateTimeOffset.UtcNow;
        message.MarkProcessing();
        message.MarkFailed("provider unavailable");

        Assert.Equal(1, message.AttemptCount);
        Assert.Equal(OutboxState.Failed, message.State);
        Assert.True(message.NextAttemptAt > firstAttempt);
        Assert.Equal("provider unavailable", message.LastError);

        message.MarkProcessing();
        Assert.Equal(2, message.AttemptCount);
        Assert.Equal(OutboxState.Processing, message.State);
    }

    [Fact]
    public async Task WebhookSender_RejectsMissingConfigurationWithoutNetworkCall()
    {
        var handler = new CaptureHandler(_ => new HttpResponseMessage(HttpStatusCode.Accepted));
        using var client = new HttpClient(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>()).Build();
        var sender = new WebhookNotificationSender(client, configuration,
            NullLogger<WebhookNotificationSender>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendAsync(
            Guid.NewGuid(), "email", "employee-update", "{}", CancellationToken.None));
        Assert.Null(handler.Request);
    }

    [Fact]
    public void NotificationOutbox_RetryDelayIsExponentialAndCappedAtOneHour()
    {
        var message = new NotificationOutbox(Guid.NewGuid(), null, "email", "employee-update", "{}");
        TimeSpan? finalDelay = null;

        for (var attempt = 1; attempt <= 10; attempt++)
        {
            var before = DateTimeOffset.UtcNow;
            message.MarkProcessing();
            message.MarkFailed("provider unavailable");
            var delay = message.NextAttemptAt - before;

            Assert.True(delay > TimeSpan.Zero);
            Assert.True(delay <= TimeSpan.FromMinutes(61)); // includes execution time before MarkFailed records the retry timestamp
            if (attempt == 1) Assert.InRange(delay, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3));
            if (attempt >= 7) Assert.InRange(delay, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(61));
            finalDelay = delay;
        }

        Assert.Equal(10, message.AttemptCount);
        Assert.Equal(OutboxState.Failed, message.State);
        Assert.InRange(finalDelay!.Value, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(61));
    }

    [Fact]
    public void NotificationOutbox_DeliveredMessageCannotBeRetried()
    {
        var message = new NotificationOutbox(Guid.NewGuid(), null, "email", "employee-update", "{}");
        message.MarkProcessing();
        message.MarkDelivered();

        Assert.Equal(OutboxState.Delivered, message.State);
        Assert.Throws<InvalidOperationException>(() => message.MarkProcessing());
    }

    private sealed class CaptureHandler(Func<HttpRequestMessage, HttpResponseMessage> response)
        : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public Task<string>? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content!.ReadAsStringAsync(cancellationToken);
            await Body;
            return response(request);
        }
    }
}
