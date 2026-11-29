using Azure.Communication.Sms;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed class AcsSmsProvider : ISmsProvider
{
    private readonly SmsClient _smsClient;

    public AcsSmsProvider(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _smsClient = new SmsClient(connectionString);
    }

    public string ProviderName => SmsProviders.Acs;

    public async Task<ProviderDeliveryResult> SendAsync(
        SmsMessagePayload message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var response = await _smsClient.SendAsync(
            from: message.FromPhoneNumber,
            to: message.ToPhoneNumber,
            message: message.Body,
            cancellationToken: cancellationToken);

        var result = response.Value;
        return new ProviderDeliveryResult(
            ProviderName: ProviderName,
            Succeeded: result.Successful,
            ExternalMessageId: result.MessageId,
            ErrorMessage: result.Successful ? null : result.ErrorMessage);
    }
}
