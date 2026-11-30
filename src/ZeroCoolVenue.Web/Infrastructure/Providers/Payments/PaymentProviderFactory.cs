using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Payments;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

public sealed class PaymentProviderFactory : IPaymentProviderFactory
{
    public const string SecretProtectorPurpose = "ZeroCoolVenue.TenantPaymentSecrets.v1";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly PaymentOptions _options;
    private readonly IDataProtector _protector;
    private readonly ILoggerFactory _loggerFactory;

    public PaymentProviderFactory(
        IHttpClientFactory httpClientFactory,
        IOptions<PaymentOptions> options,
        IDataProtectionProvider dataProtectionProvider,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _protector = dataProtectionProvider.CreateProtector(SecretProtectorPurpose);
        _loggerFactory = loggerFactory;
    }

    public IPaymentProvider CreateProvider(TenantPaymentProviderConfig? tenantConfig)
    {
        var provider = string.IsNullOrWhiteSpace(tenantConfig?.Provider)
            ? _options.DefaultProvider
            : tenantConfig.Provider.Trim();

        return provider switch
        {
            PaymentProviders.Stub => new StubPaymentProvider(
                UnprotectSecret(tenantConfig?.ProtectedWebhookSecret) ?? _options.StubWebhookSecret,
                _loggerFactory.CreateLogger<StubPaymentProvider>()),

            PaymentProviders.StripeConnect => CreateStripeConnectProvider(tenantConfig),

            PaymentProviders.StripeApiKeys => CreateStripeApiKeysProvider(tenantConfig),

            _ => throw new InvalidOperationException($"Unsupported payment provider '{provider}'.")
        };
    }

    private StripePaymentProvider CreateStripeConnectProvider(TenantPaymentProviderConfig? tenantConfig)
    {
        var connectedAccountId = tenantConfig?.ConnectedAccountId?.Trim();
        var secretKey = _options.PlatformStripeSecretKey?.Trim();
        var webhookSecret = UnprotectSecret(tenantConfig?.ProtectedWebhookSecret)
                            ?? _options.PlatformStripeWebhookSecret?.Trim();

        if (string.IsNullOrWhiteSpace(connectedAccountId)
            || string.IsNullOrWhiteSpace(secretKey)
            || string.IsNullOrWhiteSpace(webhookSecret))
        {
            throw new InvalidOperationException(
                "StripeConnect requires ConnectedAccountId and platform Stripe secret & webhook keys.");
        }

        var client = _httpClientFactory.CreateClient(StripePaymentProvider.HttpClientName);
        return new StripePaymentProvider(client, PaymentProviders.StripeConnect, secretKey, webhookSecret, connectedAccountId);
    }

    private StripePaymentProvider CreateStripeApiKeysProvider(TenantPaymentProviderConfig? tenantConfig)
    {
        var secretKey = UnprotectSecret(tenantConfig?.ProtectedSecretKey);
        var webhookSecret = UnprotectSecret(tenantConfig?.ProtectedWebhookSecret);

        if (string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(webhookSecret))
        {
            throw new InvalidOperationException(
                "StripeApiKeys requires encrypted per-tenant SecretKey and WebhookSecret.");
        }

        var client = _httpClientFactory.CreateClient(StripePaymentProvider.HttpClientName);
        return new StripePaymentProvider(client, PaymentProviders.StripeApiKeys, secretKey, webhookSecret);
    }

    private string? UnprotectSecret(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        return _protector.Unprotect(protectedValue);
    }
}
