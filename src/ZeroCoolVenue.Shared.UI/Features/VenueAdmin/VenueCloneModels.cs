namespace ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

public sealed record SiblingCloneSourceDto(
    Guid TenantId,
    string Name,
    string Slug,
    string CityStateZip,
    string Role);

public sealed record CloneSettingsFromSiblingRequest(
    Guid SourceTenantId,
    bool CopyBrandingAndTheme = true,
    bool CopyBookingAndPaymentRules = true,
    bool CopyEnabledLanguages = false,
    bool CopyHomepageAndNavigation = false,
    bool CopySpacesAndPackages = false);

public sealed record CloneSettingsFromSiblingResponse(
    Guid SourceTenantId,
    string SourceVenueName,
    Guid TargetTenantId,
    IReadOnlyList<string> SectionsCopied,
    int SpacesCopiedCount,
    int PackagesCopiedCount,
    string IsolationNotice);

public interface IVenueCloneService
{
    Task<VenueAdminResult<IReadOnlyList<SiblingCloneSourceDto>>> GetCloneSourcesAsync(
        CancellationToken cancellationToken = default);

    Task<VenueAdminResult<CloneSettingsFromSiblingResponse>> CloneFromSiblingAsync(
        CloneSettingsFromSiblingRequest request,
        CancellationToken cancellationToken = default);
}
