using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

public sealed record StripeConnectAccountStatus(
    string AccountId,
    bool ChargesEnabled,
    bool PayoutsEnabled,
    bool DetailsSubmitted,
    bool IsLiveMode,
    IReadOnlyList<string> RequirementsCurrentlyDue);

public sealed record StripeConnectAccountLinkResult(
    string AccountId,
    string OnboardingUrl,
    DateTimeOffset ExpiresAtUtc,
    bool IsLiveMode,
    bool IsStubMode);

public interface IStripeConnectClient
{
    bool IsStubMode { get; }
    bool IsLiveKeyMode { get; }

    Task<StripeConnectAccountStatus> CreateStandardAccountAsync(
        string venueName,
        string? contactEmail,
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<StripeConnectAccountLinkResult> CreateAccountLinkAsync(
        string accountId,
        string returnUrl,
        string refreshUrl,
        CancellationToken cancellationToken = default);

    Task<StripeConnectAccountStatus> GetAccountStatusAsync(
        string accountId,
        CancellationToken cancellationToken = default);

    Task DeauthorizeOrDisconnectAsync(
        string accountId,
        CancellationToken cancellationToken = default);
}

public sealed partial class StripeConnectClient : IStripeConnectClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly PaymentOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<StripeConnectClient> _logger;

    public StripeConnectClient(
        IHttpClientFactory httpClientFactory,
        IOptions<PaymentOptions> options,
        TimeProvider timeProvider,
        ILogger<StripeConnectClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public bool IsStubMode => string.IsNullOrWhiteSpace(_options.PlatformStripeSecretKey);

    public bool IsLiveKeyMode =>
        !IsStubMode
        && _options.PlatformStripeSecretKey!.Trim().StartsWith("sk_live_", StringComparison.Ordinal);

    public async Task<StripeConnectAccountStatus> CreateStandardAccountAsync(
        string venueName,
        string? contactEmail,
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(venueName);

        if (IsStubMode)
        {
            var stubAccountId = $"acct_stub_{tenantId:N}"[..24];
            LogStubConnectAction(_logger, "CreateStandardAccount", stubAccountId);
            return new StripeConnectAccountStatus(
                AccountId: stubAccountId,
                ChargesEnabled: false,
                PayoutsEnabled: false,
                DetailsSubmitted: false,
                IsLiveMode: false,
                RequirementsCurrentlyDue: []);
        }

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("type", "standard"),
            new("business_profile[name]", venueName.Trim()),
            new("metadata[tenant_id]", tenantId.ToString("D"))
        };

        if (!string.IsNullOrWhiteSpace(contactEmail))
        {
            formFields.Add(new KeyValuePair<string, string>("email", contactEmail.Trim()));
        }

        using var request = CreateAuthorizedRequest(HttpMethod.Post, "accounts");
        request.Content = new FormUrlEncodedContent(formFields);

        var client = _httpClientFactory.CreateClient(StripePaymentProvider.HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return ParseAccountStatus(doc.RootElement, IsLiveKeyMode);
    }

    public async Task<StripeConnectAccountLinkResult> CreateAccountLinkAsync(
        string accountId,
        string returnUrl,
        string refreshUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(returnUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshUrl);

        var trimmedAccount = accountId.Trim();
        var nowUtc = _timeProvider.GetUtcNow();

        if (IsStubMode)
        {
            var separator = returnUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?";
            var stubOnboardingUrl = $"{returnUrl}{separator}stub=1&account={Uri.EscapeDataString(trimmedAccount)}";
            LogStubConnectAction(_logger, "CreateAccountLink", trimmedAccount);
            return new StripeConnectAccountLinkResult(
                AccountId: trimmedAccount,
                OnboardingUrl: stubOnboardingUrl,
                ExpiresAtUtc: nowUtc.AddMinutes(15),
                IsLiveMode: false,
                IsStubMode: true);
        }

        var formFields = new List<KeyValuePair<string, string>>
        {
            new("account", trimmedAccount),
            new("type", "account_onboarding"),
            new("return_url", returnUrl.Trim()),
            new("refresh_url", refreshUrl.Trim())
        };

        using var request = CreateAuthorizedRequest(HttpMethod.Post, "account_links");
        request.Content = new FormUrlEncodedContent(formFields);

        var client = _httpClientFactory.CreateClient(StripePaymentProvider.HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = doc.RootElement;

        var url = root.TryGetProperty("url", out var urlProp) ? urlProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException("Stripe Account Link response did not include 'url'.");
        }

        var expiresAtUtc = root.TryGetProperty("expires_at", out var expProp) && expProp.TryGetInt64(out var expUnix)
            ? DateTimeOffset.FromUnixTimeSeconds(expUnix)
            : nowUtc.AddMinutes(15);

        return new StripeConnectAccountLinkResult(
            AccountId: trimmedAccount,
            OnboardingUrl: url,
            ExpiresAtUtc: expiresAtUtc,
            IsLiveMode: IsLiveKeyMode,
            IsStubMode: false);
    }

    public async Task<StripeConnectAccountStatus> GetAccountStatusAsync(
        string accountId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        var trimmedAccount = accountId.Trim();

        if (IsStubMode)
        {
            LogStubConnectAction(_logger, "GetAccountStatus", trimmedAccount);
            return new StripeConnectAccountStatus(
                AccountId: trimmedAccount,
                ChargesEnabled: true,
                PayoutsEnabled: true,
                DetailsSubmitted: true,
                IsLiveMode: false,
                RequirementsCurrentlyDue: []);
        }

        using var request = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"accounts/{Uri.EscapeDataString(trimmedAccount)}");

        var client = _httpClientFactory.CreateClient(StripePaymentProvider.HttpClientName);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return ParseAccountStatus(doc.RootElement, IsLiveKeyMode);
    }

    public Task DeauthorizeOrDisconnectAsync(
        string accountId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        // Standard Stripe accounts belong 100% to the venue owner; disconnecting locally
        // stops charging and webhook sync without destructively deleting the owner's Stripe account.
        var trimmedAccount = accountId.Trim();
        LogDisconnectLocalRecorded(_logger, trimmedAccount, IsStubMode);
        return Task.CompletedTask;
    }

    private HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string relativePath)
    {
        var request = new HttpRequestMessage(method, relativePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.PlatformStripeSecretKey!.Trim());
        return request;
    }

    internal static StripeConnectAccountStatus ParseAccountStatus(JsonElement accountElement, bool defaultLiveMode)
    {
        var accountId = accountElement.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(accountId))
        {
            throw new InvalidOperationException("Stripe account payload did not include 'id'.");
        }

        var chargesEnabled = accountElement.TryGetProperty("charges_enabled", out var chargesProp)
                             && chargesProp.ValueKind == JsonValueKind.True;
        var payoutsEnabled = accountElement.TryGetProperty("payouts_enabled", out var payoutsProp)
                             && payoutsProp.ValueKind == JsonValueKind.True;
        var detailsSubmitted = accountElement.TryGetProperty("details_submitted", out var detailsProp)
                               && detailsProp.ValueKind == JsonValueKind.True;

        var isLiveMode = accountElement.TryGetProperty("livemode", out var liveProp)
                         && liveProp.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? liveProp.GetBoolean()
            : defaultLiveMode;

        var requirementsDue = new List<string>();
        if (accountElement.TryGetProperty("requirements", out var reqObj)
            && reqObj.ValueKind == JsonValueKind.Object
            && reqObj.TryGetProperty("currently_due", out var dueArr)
            && dueArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dueArr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var text = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        requirementsDue.Add(text);
                    }
                }
            }
        }

        return new StripeConnectAccountStatus(
            AccountId: accountId.Trim(),
            ChargesEnabled: chargesEnabled,
            PayoutsEnabled: payoutsEnabled,
            DetailsSubmitted: detailsSubmitted,
            IsLiveMode: isLiveMode,
            RequirementsCurrentlyDue: requirementsDue);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Stripe Connect Stub mode handled {Action} for account {AccountId}")]
    private static partial void LogStubConnectAction(ILogger logger, string action, string accountId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recorded Stripe Connect disconnect for Standard account {AccountId} (StubMode={IsStubMode})")]
    private static partial void LogDisconnectLocalRecorded(ILogger logger, string accountId, bool isStubMode);
}
