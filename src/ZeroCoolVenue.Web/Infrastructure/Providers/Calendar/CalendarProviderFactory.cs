using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Calendar;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;

public sealed class CalendarProviderFactory : ICalendarProviderFactory
{
    public const string SecretProtectorPurpose = "ZeroCoolVenue.TenantCalendarSecrets.v1";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly StubCalendarStore _stubStore;
    private readonly CalendarOptions _options;
    private readonly IDataProtector _protector;
    private readonly ILoggerFactory _loggerFactory;

    public CalendarProviderFactory(
        IHttpClientFactory httpClientFactory,
        StubCalendarStore stubStore,
        IOptions<CalendarOptions> options,
        IDataProtectionProvider dataProtectionProvider,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(stubStore);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _httpClientFactory = httpClientFactory;
        _stubStore = stubStore;
        _options = options.Value;
        _protector = dataProtectionProvider.CreateProtector(SecretProtectorPurpose);
        _loggerFactory = loggerFactory;
    }

    public ICalendarProvider CreateProvider(TenantCalendarConfig? tenantConfig)
    {
        var providerName = string.IsNullOrWhiteSpace(tenantConfig?.Provider)
            ? _options.DefaultProvider
            : tenantConfig.Provider.Trim();

        return providerName switch
        {
            CalendarProviders.Stub => new StubCalendarProvider(
                _stubStore,
                tenantConfig?.CalendarId,
                _loggerFactory.CreateLogger<StubCalendarProvider>()),

            CalendarProviders.GoogleCalendar => CreateGoogleProvider(tenantConfig),

            CalendarProviders.MicrosoftGraph => CreateMicrosoftGraphProvider(tenantConfig),

            _ => throw new InvalidOperationException($"Unsupported calendar provider '{providerName}'.")
        };
    }

    private GoogleCalendarProvider CreateGoogleProvider(TenantCalendarConfig? tenantConfig)
    {
        var calendarId = tenantConfig?.CalendarId?.Trim();
        var accessToken = UnprotectSecret(tenantConfig?.ProtectedAccessToken);

        if (string.IsNullOrWhiteSpace(calendarId) || string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException("GoogleCalendar provider requires CalendarId and an encrypted AccessToken.");
        }

        var client = _httpClientFactory.CreateClient(GoogleCalendarProvider.HttpClientName);
        return new GoogleCalendarProvider(client, calendarId, accessToken);
    }

    private MicrosoftGraphCalendarProvider CreateMicrosoftGraphProvider(TenantCalendarConfig? tenantConfig)
    {
        var calendarId = tenantConfig?.CalendarId?.Trim();
        var accessToken = UnprotectSecret(tenantConfig?.ProtectedAccessToken);

        if (string.IsNullOrWhiteSpace(calendarId) || string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException("MicrosoftGraph provider requires CalendarId and an encrypted AccessToken.");
        }

        var client = _httpClientFactory.CreateClient(MicrosoftGraphCalendarProvider.HttpClientName);
        return new MicrosoftGraphCalendarProvider(client, calendarId, accessToken);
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
