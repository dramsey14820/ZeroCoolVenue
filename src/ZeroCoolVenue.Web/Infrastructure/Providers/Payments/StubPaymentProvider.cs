using ZeroCoolVenue.Shared.UI.Features.Payments;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

public sealed partial class StubPaymentProvider : IPaymentProvider
{
    private readonly string _webhookSecret;
    private readonly ILogger<StubPaymentProvider> _logger;

    public StubPaymentProvider(string webhookSecret, ILogger<StubPaymentProvider> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookSecret);
        ArgumentNullException.ThrowIfNull(logger);

        _webhookSecret = webhookSecret;
        _logger = logger;
    }

    public string ProviderName => PaymentProviders.Stub;

    public Task<ProviderCheckoutResult> CreateCheckoutSessionAsync(
        ProviderCheckoutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var checkoutId = $"cs_stub_{Guid.NewGuid():N}";
        var checkoutUrl = $"{request.SuccessUrl}{(request.SuccessUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?")}session_id={checkoutId}&stub=true";
        LogStubCheckoutCreated(_logger, checkoutId, request.AmountCents, request.Currency);

        return Task.FromResult(new ProviderCheckoutResult(ProviderName, checkoutId, checkoutUrl));
    }

    public bool TryVerifyAndParseWebhook(
        string payload,
        string signatureHeader,
        DateTimeOffset utcNow,
        out VerifiedWebhookEvent? webhookEvent,
        out string? errorMessage)
    {
        webhookEvent = null;

        if (!StripeSignatureVerifier.TryVerify(payload, signatureHeader, _webhookSecret, utcNow, out errorMessage))
        {
            return false;
        }

        return StripeSignatureVerifier.TryParseStripeEvent(payload, out webhookEvent, out errorMessage);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "StubPaymentProvider created checkout {CheckoutId} for {AmountCents} {Currency}")]
    private static partial void LogStubCheckoutCreated(ILogger logger, string checkoutId, int amountCents, string currency);
}
