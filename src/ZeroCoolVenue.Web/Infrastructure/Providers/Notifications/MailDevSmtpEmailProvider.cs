using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed class MailDevSmtpEmailProvider : IEmailProvider
{
    private readonly string _smtpHost;
    private readonly int _smtpPort;

    public MailDevSmtpEmailProvider(string smtpHost, int smtpPort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(smtpHost);
        if (smtpPort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(smtpPort), "SMTP port must be between 1 and 65535.");
        }

        _smtpHost = smtpHost.Trim();
        _smtpPort = smtpPort;
    }

    public string ProviderName => EmailProviders.MailDev;

    public async Task<ProviderDeliveryResult> SendAsync(
        EmailMessagePayload message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var messageId = $"maildev-{Guid.NewGuid():N}";
        using var mailMessage = new MailMessage
        {
            From = new MailAddress(message.FromEmail, message.FromName),
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8,
            Body = message.PlainTextBody,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false
        };

        mailMessage.To.Add(string.IsNullOrWhiteSpace(message.ToName)
            ? new MailAddress(message.ToEmail)
            : new MailAddress(message.ToEmail, message.ToName));

        if (!string.IsNullOrWhiteSpace(message.ReplyToEmail))
        {
            mailMessage.ReplyToList.Add(new MailAddress(message.ReplyToEmail));
        }

        mailMessage.Headers.Add("X-ZeroCoolVenue-Message-Id", messageId);

        var htmlView = AlternateView.CreateAlternateViewFromString(
            message.HtmlBody,
            Encoding.UTF8,
            MediaTypeNames.Text.Html);
        mailMessage.AlternateViews.Add(htmlView);

        using var client = new SmtpClient(_smtpHost, _smtpPort)
        {
            EnableSsl = false,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false
        };

        await client.SendMailAsync(mailMessage, cancellationToken);

        return new ProviderDeliveryResult(
            ProviderName: ProviderName,
            Succeeded: true,
            ExternalMessageId: messageId);
    }
}
