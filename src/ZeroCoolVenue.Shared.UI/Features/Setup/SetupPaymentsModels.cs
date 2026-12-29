namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public static class SetupPaymentsCopy
{
    public const string CallbackPath = "/admin/setup/payments/callback";
    public const string SetupPaymentsPath = "/admin/setup/payments";

    public const string MoneyFlowDisclosure =
        "Your venue is 100% the merchant of record. Customer deposits and balances go directly into your venue's Stripe account with zero commission, zero split payouts, and zero application fees. ZeroCoolVenue's software subscription fee is billed separately.";

    public const string TestModeWarning =
        "Test Mode is active. No real customer cards will be charged until live Stripe credentials are connected.";

    public const string StubModeWarning =
        "Local Stub (Test Mode) is active because platform Stripe Connect credentials are not configured in this environment. Use this to test onboarding locally—no real customer cards will be charged.";

    public const string LiveModeNotice =
        "Live Mode is active. Customer deposits and balances will process directly on your live Stripe account.";
}

public sealed record SetupStripeStatusDto(
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string State,
    string? StripeAccountId,
    bool ChargesEnabled,
    bool PayoutsEnabled,
    bool DetailsSubmitted,
    IReadOnlyList<string> RequirementsDue,
    bool IsLiveMode,
    bool IsStubMode,
    string EnvironmentModeLabel,
    string EnvironmentWarning,
    string MoneyFlowDisclosure,
    bool CanManageConnection,
    bool IsOwner,
    bool CanEdit,
    bool BlocksGoLive,
    string StatusGuidance,
    DateTimeOffset? ConnectedAtUtc,
    DateTimeOffset? DisconnectedAtUtc,
    DateTimeOffset? LastRefreshedAtUtc);

public sealed record StartStripeConnectRequest(string? ReturnBaseUrl = null);

public sealed record StartStripeConnectResponse(
    string StripeAccountId,
    string OnboardingUrl,
    string State,
    bool IsLiveMode,
    bool IsStubMode,
    DateTimeOffset ExpiresAtUtc);

public sealed record DisconnectStripeRequest(string? Reason = null);

public sealed record StripeConnectWebhookResultDto(
    bool Processed,
    string EventType,
    string? StripeAccountId,
    Guid? TenantId,
    string? NewState,
    bool ChargesEnabled);

public interface ISetupPaymentsService
{
    Task<SetupResult<SetupStripeStatusDto>> GetStatusAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<StartStripeConnectResponse>> StartOrContinueConnectAsync(
        StartStripeConnectRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupStripeStatusDto>> SyncStatusAsync(
        bool fromCallback = false,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupStripeStatusDto>> DisconnectAsync(
        DisconnectStripeRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<StripeConnectWebhookResultDto>> ProcessConnectWebhookAsync(
        string payload,
        string signatureHeader,
        CancellationToken cancellationToken = default);
}
