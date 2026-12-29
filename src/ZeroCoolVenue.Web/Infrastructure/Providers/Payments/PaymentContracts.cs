using ZeroCoolVenue.Shared.UI.Features.Payments;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

public sealed record TenantPaymentProviderConfig(
    string Provider,
    string? PublishableKey = null,
    string? ConnectedAccountId = null,
    string? ProtectedSecretKey = null,
    string? ProtectedWebhookSecret = null);

public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    public string DefaultProvider { get; set; } = PaymentProviders.Stub;
    public string StripeApiBaseUrl { get; set; } = "https://api.stripe.com/v1/";
    public string? PlatformStripeSecretKey { get; set; }
    public string? PlatformStripeWebhookSecret { get; set; }
    public string? PlatformStripeConnectWebhookSecret { get; set; }
    public string StubWebhookSecret { get; set; } = "whsec_stub_zerocoolvenue_local";
    public string DefaultCurrency { get; set; } = "usd";
}

public sealed record ProviderCheckoutLineItem(
    string Name,
    int UnitAmountCents,
    int Quantity = 1,
    string? Description = null);

public sealed record ProviderCheckoutRequest(
    string PaymentType,
    int AmountCents,
    string Currency,
    string Description,
    string CustomerEmail,
    string SuccessUrl,
    string CancelUrl,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<ProviderCheckoutLineItem>? LineItems = null);

public sealed record ProviderCheckoutResult(
    string ProviderName,
    string ExternalCheckoutId,
    string CheckoutUrl);

public sealed record VerifiedWebhookEvent(
    string EventType,
    string ExternalCheckoutId,
    string? ExternalPaymentId,
    bool PaymentSucceeded);

public sealed record ProviderRefundRequest(
    string ExternalPaymentId,
    int AmountCents,
    string IdempotencyKey,
    string? Reason = null);

public sealed record ProviderRefundResult(
    string ProviderName,
    string ExternalRefundId,
    int AmountCents,
    string Status);

public interface IPaymentProvider
{
    string ProviderName { get; }

    Task<ProviderCheckoutResult> CreateCheckoutSessionAsync(
        ProviderCheckoutRequest request,
        CancellationToken cancellationToken = default);

    Task<ProviderRefundResult> CreateRefundAsync(
        ProviderRefundRequest request,
        CancellationToken cancellationToken = default);

    bool TryVerifyAndParseWebhook(
        string payload,
        string signatureHeader,
        DateTimeOffset utcNow,
        out VerifiedWebhookEvent? webhookEvent,
        out string? errorMessage);
}

public interface IPaymentProviderFactory
{
    IPaymentProvider CreateProvider(TenantPaymentProviderConfig? tenantConfig);
}
