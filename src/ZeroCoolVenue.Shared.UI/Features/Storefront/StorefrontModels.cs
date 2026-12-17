using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Shared.UI.Features.Storefront;

public static class SpaceCategories
{
    public const string EventSpace = "EventSpace";
    public const string Suite = "Suite";
}

public sealed record VenueSpaceResponse(
    Guid Id,
    string Slug,
    string Name,
    int CapacityMin,
    int CapacityMax,
    string Description,
    IReadOnlyList<string> Amenities,
    int SortOrder,
    bool IsActive,
    string Category = SpaceCategories.EventSpace,
    string? AvailabilityLabel = null,
    string? BadgeLabel = null,
    string? BestFor = null,
    IReadOnlyList<string>? ImageUrls = null);

public sealed record UpsertVenueSpaceRequest(
    string Slug,
    string Name,
    int CapacityMin,
    int CapacityMax,
    string Description,
    IReadOnlyList<string> Amenities,
    int SortOrder = 0,
    bool IsActive = true,
    string? Category = null,
    string? AvailabilityLabel = null,
    string? BadgeLabel = null,
    string? BestFor = null,
    IReadOnlyList<string>? ImageUrls = null);

public sealed record EventPackageResponse(
    Guid Id,
    string Slug,
    string Name,
    string GuestTierLabel,
    IReadOnlyList<string> IncludedSpaces,
    IReadOnlyList<string> Features,
    string PriceDisplay,
    int? PriceCents,
    int SortOrder,
    bool IsActive,
    string? Summary = null);

public sealed record UpsertEventPackageRequest(
    string Slug,
    string Name,
    string GuestTierLabel,
    IReadOnlyList<string> IncludedSpaces,
    IReadOnlyList<string> Features,
    string PriceDisplay,
    int? PriceCents,
    int SortOrder = 0,
    bool IsActive = true,
    string? Summary = null);

public sealed record StorefrontVenueProfileResponse(
    string VenueName,
    string Slug,
    string Tagline,
    string PrimaryHost,
    string TimeZoneId,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent,
    string TourHoursSummary);

public sealed record StorefrontSnapshotResponse(
    StorefrontVenueProfileResponse Profile,
    IReadOnlyList<VenueSpaceResponse> Spaces,
    IReadOnlyList<EventPackageResponse> Packages,
    IReadOnlyList<GalleryMediaItemResponse> FeaturedGallery);

public sealed record StorefrontResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static StorefrontResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static StorefrontResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static StorefrontResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static StorefrontResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record StorefrontResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IStorefrontCatalogService
{
    Task<StorefrontResult<StorefrontSnapshotResponse>> GetStorefrontSnapshotAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<IReadOnlyList<VenueSpaceResponse>>> GetPublicSpacesAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<IReadOnlyList<EventPackageResponse>>> GetPublicPackagesAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<string>> GenerateSitemapXmlAsync(string scheme, string requestHost, CancellationToken cancellationToken = default);

    Task<StorefrontResult<IReadOnlyList<VenueSpaceResponse>>> GetAdminSpacesAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<VenueSpaceResponse>> CreateSpaceAsync(UpsertVenueSpaceRequest request, CancellationToken cancellationToken = default);
    Task<StorefrontResult<VenueSpaceResponse>> UpdateSpaceAsync(Guid spaceId, UpsertVenueSpaceRequest request, CancellationToken cancellationToken = default);
    Task<StorefrontResult> DeleteSpaceAsync(Guid spaceId, CancellationToken cancellationToken = default);

    Task<StorefrontResult<IReadOnlyList<EventPackageResponse>>> GetAdminPackagesAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<EventPackageResponse>> CreatePackageAsync(UpsertEventPackageRequest request, CancellationToken cancellationToken = default);
    Task<StorefrontResult<EventPackageResponse>> UpdatePackageAsync(Guid packageId, UpsertEventPackageRequest request, CancellationToken cancellationToken = default);
    Task<StorefrontResult> DeletePackageAsync(Guid packageId, CancellationToken cancellationToken = default);
}
