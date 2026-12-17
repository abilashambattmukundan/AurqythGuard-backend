using Microsoft.Extensions.Logging;
namespace AurqythGuard.Infrastructure.Notifications;
public sealed class LoggingNotificationSender(ILogger<LoggingNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(Guid idempotencyKey, string channel, string template, string payload, CancellationToken cancellationToken)
    {
        logger.LogInformation("Notification queued for external delivery. Channel={Channel}, Template={Template}, PayloadLength={PayloadLength}",
            channel, template, payload.Length);
        return Task.CompletedTask;
    }
}
