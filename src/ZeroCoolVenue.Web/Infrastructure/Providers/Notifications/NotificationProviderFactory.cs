using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Notifications;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed class NotificationProviderFactory : INotificationProviderFactory
{
    public const string SecretProtectorPurpose = "ZeroCoolVenue.TenantNotificationSecrets.v1";

    private readonly NotificationOptions _options;
    private readonly IDataProtector _protector;
    private readonly ILoggerFactory _loggerFactory;

    public NotificationProviderFactory(
        IOptions<NotificationOptions> options,
        IDataProtectionProvider dataProtectionProvider,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _options = options.Value;
        _protector = dataProtectionProvider.CreateProtector(SecretProtectorPurpose);
        _loggerFactory = loggerFactory;
    }

    public IEmailProvider CreateEmailProvider(TenantNotificationConfig? tenantConfig)
    {
        var providerName = string.IsNullOrWhiteSpace(tenantConfig?.EmailProvider)
            ? _options.DefaultEmailProvider
            : tenantConfig.EmailProvider.Trim();

        return providerName switch
        {
            EmailProviders.MailDev => new MailDevSmtpEmailProvider(_options.SmtpHost, _options.SmtpPort),
            EmailProviders.Stub => new StubEmailProvider(_loggerFactory.CreateLogger<StubEmailProvider>()),
            EmailProviders.Acs => CreateAcsEmailProvider(tenantConfig),
            _ => throw new ArgumentException($"Unsupported email provider '{providerName}'.", nameof(tenantConfig))
        };
    }

    public ISmsProvider CreateSmsProvider(TenantNotificationConfig? tenantConfig)
    {
        var providerName = string.IsNullOrWhiteSpace(tenantConfig?.SmsProvider)
            ? _options.DefaultSmsProvider
            : tenantConfig.SmsProvider.Trim();

        return providerName switch
        {
            SmsProviders.Stub => new StubSmsProvider(_loggerFactory.CreateLogger<StubSmsProvider>()),
            SmsProviders.Acs => CreateAcsSmsProvider(tenantConfig),
            _ => throw new ArgumentException($"Unsupported SMS provider '{providerName}'.", nameof(tenantConfig))
        };
    }

    private AcsEmailProvider CreateAcsEmailProvider(TenantNotificationConfig? config)
    {
        if (config is null || string.IsNullOrWhiteSpace(config.ProtectedAcsConnectionString))
        {
            throw new InvalidOperationException("ACS email provider requires a configured ACS connection string.");
        }

        var connectionString = _protector.Unprotect(config.ProtectedAcsConnectionString);
        return new AcsEmailProvider(connectionString);
    }

    private AcsSmsProvider CreateAcsSmsProvider(TenantNotificationConfig? config)
    {
        if (config is null || string.IsNullOrWhiteSpace(config.ProtectedAcsConnectionString))
        {
            throw new InvalidOperationException("ACS SMS provider requires a configured ACS connection string.");
        }

        var connectionString = _protector.Unprotect(config.ProtectedAcsConnectionString);
        return new AcsSmsProvider(connectionString);
    }
}
