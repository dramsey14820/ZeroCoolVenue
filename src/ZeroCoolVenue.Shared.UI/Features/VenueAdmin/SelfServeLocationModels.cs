using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

public sealed record SelfServeLocationQuoteResponse(
    bool SelfServeEnabled,
    int CurrentOwnedVenueCount,
    int ProjectedVenueCount,
    SaasPricingQuoteDto Quote,
    string? DisabledReason);

public sealed record SelfServeAddLocationRequest(
    string Name,
    string Slug,
    string? PrimaryHostName = null,
    string? TimeZoneId = null,
    string? ContactPhone = null,
    string? ContactEmail = null,
    string? AddressLine = null,
    string? CityStateZip = null,
    bool AcceptedSaasTerms = false);

public sealed record SelfServeAddLocationResponse(
    string CheckoutSessionId,
    SaasPricingQuoteDto AppliedQuote,
    TenantDetailResponse Venue,
    VenueSubscriptionDto Subscription);

public interface ISelfServeLocationService
{
    bool IsSelfServeEnabled { get; }

    Task<VenueAdminResult<SelfServeLocationQuoteResponse>> GetAddLocationQuoteAsync(
        CancellationToken cancellationToken = default);

    Task<VenueAdminResult<SelfServeAddLocationResponse>> CreateLocationWithSaasCheckoutAsync(
        SelfServeAddLocationRequest request,
        CancellationToken cancellationToken = default);
}
