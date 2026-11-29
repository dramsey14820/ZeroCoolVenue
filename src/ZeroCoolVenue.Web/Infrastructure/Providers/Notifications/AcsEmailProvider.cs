using Azure;
using Azure.Communication.Email;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed class AcsEmailProvider : IEmailProvider
{
    private readonly EmailClient _emailClient;

    public AcsEmailProvider(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _emailClient = new EmailClient(connectionString);
    }

    public string ProviderName => EmailProviders.Acs;

    public async Task<ProviderDeliveryResult> SendAsync(
        EmailMessagePayload message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var content = new EmailContent(message.Subject)
        {
            PlainText = message.PlainTextBody,
            Html = message.HtmlBody
        };

        var recipient = string.IsNullOrWhiteSpace(message.ToName)
            ? new EmailAddress(message.ToEmail)
            : new EmailAddress(message.ToEmail, message.ToName);

        var emailMessage = new EmailMessage(
            senderAddress: message.FromEmail,
            recipients: new EmailRecipients([recipient]),
            content: content);

        if (!string.IsNullOrWhiteSpace(message.ReplyToEmail))
        {
            emailMessage.ReplyTo.Add(new EmailAddress(message.ReplyToEmail));
        }

        var operation = await _emailClient.SendAsync(WaitUntil.Started, emailMessage, cancellationToken);

        return new ProviderDeliveryResult(
            ProviderName: ProviderName,
            Succeeded: true,
            ExternalMessageId: operation.Id);
    }
}
