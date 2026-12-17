namespace AurqythGuard.Infrastructure.Notifications;
public interface INotificationSender
{
    Task SendAsync(string channel, string template, string payload, CancellationToken cancellationToken);
}
