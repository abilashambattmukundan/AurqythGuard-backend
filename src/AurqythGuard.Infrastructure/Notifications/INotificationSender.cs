namespace AurqythGuard.Infrastructure.Notifications;
public interface INotificationSender
{
    Task SendAsync(Guid idempotencyKey, string channel, string template, string payload, CancellationToken cancellationToken);
}
