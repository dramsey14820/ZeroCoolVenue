using Microsoft.Extensions.Logging;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed partial class StubSmsProvider : ISmsProvider
{
    private readonly ILogger<StubSmsProvider> _logger;

    public StubSmsProvider(ILogger<StubSmsProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public string ProviderName => SmsProviders.Stub;

    public Task<ProviderDeliveryResult> SendAsync(
        SmsMessagePayload message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        var externalId = $"stub-sms-{Guid.NewGuid():N}";
        LogStubSmsSent(_logger, message.ToPhoneNumber, message.FromPhoneNumber, externalId);

        return Task.FromResult(new ProviderDeliveryResult(
            ProviderName: ProviderName,
            Succeeded: true,
            ExternalMessageId: externalId));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "StubSmsProvider captured SMS to {ToPhone} from {FromPhone} (MessageId: {MessageId})")]
    private static partial void LogStubSmsSent(ILogger logger, string toPhone, string fromPhone, string messageId);
}
