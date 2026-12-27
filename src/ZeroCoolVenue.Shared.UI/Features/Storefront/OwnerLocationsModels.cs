namespace ZeroCoolVenue.Shared.UI.Features.Storefront;

public sealed record PublicOwnerLocationCardDto(
    Guid TenantId,
    string Name,
    string Slug,
    string Tagline,
    string AddressLine,
    string CityStateZip,
    string PrimaryUrl,
    bool IsCurrentVenue);

public sealed record PublicOwnerLocationsDirectoryResponse(
    bool IsEnabled,
    string CurrentVenueName,
    IReadOnlyList<PublicOwnerLocationCardDto> Locations);

public interface IOwnerLocationsDirectoryService
{
    Task<PublicOwnerLocationsDirectoryResponse> GetPublicLocationsForCurrentVenueAsync(
        CancellationToken cancellationToken = default);
}
