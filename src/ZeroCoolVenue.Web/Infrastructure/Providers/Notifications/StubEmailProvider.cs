using Microsoft.Extensions.Logging;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed partial class StubEmailProvider : IEmailProvider
{
    private readonly ILogger<StubEmailProvider> _logger;

    public StubEmailProvider(ILogger<StubEmailProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public string ProviderName => EmailProviders.Stub;

    public Task<ProviderDeliveryResult> SendAsync(
        EmailMessagePayload message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        var externalId = $"stub-email-{Guid.NewGuid():N}";
        LogStubEmailSent(_logger, message.ToEmail, message.Subject, externalId);

        return Task.FromResult(new ProviderDeliveryResult(
            ProviderName: ProviderName,
            Succeeded: true,
            ExternalMessageId: externalId));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "StubEmailProvider captured email to {ToEmail} with subject {Subject} (MessageId: {MessageId})")]
    private static partial void LogStubEmailSent(ILogger logger, string toEmail, string subject, string messageId);
}
