namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed record EmailMessagePayload(
    string FromEmail,
    string FromName,
    string ToEmail,
    string? ToName,
    string? ReplyToEmail,
    string Subject,
    string PlainTextBody,
    string HtmlBody);

public sealed record SmsMessagePayload(
    string FromPhoneNumber,
    string ToPhoneNumber,
    string Body);

public sealed record ProviderDeliveryResult(
    string ProviderName,
    bool Succeeded,
    string? ExternalMessageId = null,
    string? ErrorMessage = null);

public sealed record RenderedNotificationTemplate(
    string Subject,
    string PlainTextBody,
    string HtmlBody,
    string SmsBody);

public sealed record TenantNotificationConfig(
    string EmailProvider,
    string SmsProvider,
    string? FromEmail = null,
    string? FromName = null,
    string? ReplyToEmail = null,
    string? FromPhoneNumber = null,
    string? ProtectedAcsConnectionString = null);

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    public string DefaultEmailProvider { get; set; } = "MailDev";
    public string DefaultSmsProvider { get; set; } = "Stub";
    public string SmtpHost { get; set; } = "localhost";
    public int SmtpPort { get; set; } = 1025;
    public string MailDevWebUiUrl { get; set; } = "http://localhost:1080";
    public string DefaultFromEmail { get; set; } = "noreply@zerocoolvenue.local";
    public string DefaultFromName { get; set; } = "ZeroCoolVenue";
    public string DefaultFromPhoneNumber { get; set; } = "+15550000000";
}

public interface IEmailProvider
{
    string ProviderName { get; }
    Task<ProviderDeliveryResult> SendAsync(EmailMessagePayload message, CancellationToken cancellationToken = default);
}

public interface ISmsProvider
{
    string ProviderName { get; }
    Task<ProviderDeliveryResult> SendAsync(SmsMessagePayload message, CancellationToken cancellationToken = default);
}

public interface INotificationProviderFactory
{
    IEmailProvider CreateEmailProvider(TenantNotificationConfig? tenantConfig);
    ISmsProvider CreateSmsProvider(TenantNotificationConfig? tenantConfig);
}

public interface INotificationTemplateRenderer
{
    RenderedNotificationTemplate Render(string templateType, string venueName, IReadOnlyDictionary<string, string> tokens);
}
