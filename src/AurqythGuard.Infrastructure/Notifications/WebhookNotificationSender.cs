using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.Net.Http;

namespace AurqythGuard.Infrastructure.Notifications;

public sealed class WebhookNotificationSender(IHttpClientFactory clients,IConfiguration configuration,ILogger<WebhookNotificationSender> logger) : INotificationSender
{
    public async Task SendAsync(Guid idempotencyKey,string channel,string template,string payload,CancellationToken cancellationToken)
    {
        var endpoint=configuration["Notifications:WebhookUrl"];
        var secret=configuration["Notifications:WebhookSecret"];
        if(string.IsNullOrWhiteSpace(endpoint)||string.IsNullOrWhiteSpace(secret))
        {
            logger.LogWarning("Notification delivery is not configured. Channel={Channel}, Template={Template}",channel,template);
            throw new InvalidOperationException("Notification webhook is not configured.");
        }
        if(!Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)||uri.Scheme!=Uri.UriSchemeHttps)
            throw new InvalidOperationException("Notification webhook must be an HTTPS URL.");
        var body=System.Text.Json.JsonSerializer.Serialize(new{idempotencyKey,channel,template,payload,occurredAt=DateTimeOffset.UtcNow});
        var signature=Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret),Encoding.UTF8.GetBytes(body)));
        using var request=new HttpRequestMessage(HttpMethod.Post,uri)
        {
            Content=new StringContent(body,Encoding.UTF8,"application/json")
        };
        request.Headers.Add("X-Aurqyth-Signature",signature);\n        request.Headers.Add("Idempotency-Key",idempotencyKey.ToString("N"));
        using var response=await clients.CreateClient(nameof(WebhookNotificationSender)).SendAsync(request,cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
