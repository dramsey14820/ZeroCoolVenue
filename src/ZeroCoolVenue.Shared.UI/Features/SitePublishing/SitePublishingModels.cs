using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Shared.UI.Features.SitePublishing;

public static class SitePublishingConstants
{
    public const int MaxRetainedVersions = 10;
    public const string PreviewCookieName = "ZeroCoolVenue.SitePreview";
    public const string PreviewQueryParam = "preview";
}

public sealed record SiteMediaStateDto(
    Guid MediaId,
    string Title,
    string Category,
    string AltText,
    int SortOrder,
    bool IsPublished,
    string UsageScope);

public sealed record SiteSnapshotPayload(
    string VenueName,
    string TimeZoneId,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    HomePageStyleDto Style,
    bool IncludeInOwnerPublicDirectory,
    VenueBookingRulesDto BookingRules,
    VenuePaymentRulesDto PaymentRules,
    HomePageContentDto HomePageContent,
    SiteNavigationConfigDto Navigation,
    IReadOnlyList<SiteMediaStateDto> MediaStates);

public sealed record SitePublishingStatusDto(
    Guid TenantId,
    string TenantSlug,
    bool IsSitePublished,
    bool HasUnpublishedDraft,
    DateTimeOffset? DraftUpdatedAtUtc,
    DateTimeOffset? LastPublishedAtUtc,
    int SavedVersionCount,
    int? LatestVersionNumber,
    int MaxRetainedVersions = SitePublishingConstants.MaxRetainedVersions);

public sealed record SiteDraftResponse(
    Guid TenantId,
    bool HasUnpublishedDraft,
    DateTimeOffset? DraftUpdatedAtUtc,
    SiteSnapshotPayload Payload);

public sealed record SaveSiteDraftRequest(
    UpdateVenueSettingsRequest? VenueSettings = null,
    HomePageStyleDto? HomePageStyle = null,
    HomePageContentDto? HomePageContent = null,
    SiteNavigationConfigDto? Navigation = null,
    IReadOnlyList<SiteMediaStateDto>? MediaStates = null);

public sealed record PublishSiteDraftRequest(
    string? Label = null);

public sealed record SiteVersionSummaryDto(
    Guid Id,
    int VersionNumber,
    string Label,
    Guid? CreatedByUserId,
    string? CreatedByName,
    DateTimeOffset CreatedAtUtc,
    string PrimaryColor,
    string HeadingFont,
    string BodyFont,
    int MediaItemCount);

public sealed record SiteVersionDetailDto(
    Guid Id,
    int VersionNumber,
    string Label,
    Guid? CreatedByUserId,
    string? CreatedByName,
    DateTimeOffset CreatedAtUtc,
    SiteSnapshotPayload Payload);

public sealed record SitePublishingResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static SitePublishingResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static SitePublishingResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static SitePublishingResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static SitePublishingResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record SitePublishingResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ISitePreviewContext
{
    bool IsPreviewActive { get; }
    bool HasDraft { get; }
    SiteSnapshotPayload? DraftSnapshot { get; }
    TenantThemeSnapshot? DraftTheme { get; }
    HomePageResponse? DraftHomePage { get; }
    void SetPreview(SiteSnapshotPayload? draftSnapshot, TenantThemeSnapshot? draftTheme, HomePageResponse? draftHomePage);
    void Clear();
}

public interface ISitePublishingService
{
    Task<SitePublishingResult<SitePublishingStatusDto>> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteDraftResponse>> GetDraftAsync(CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteDraftResponse>> SaveDraftAsync(SaveSiteDraftRequest request, CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SitePublishingStatusDto>> DiscardDraftAsync(CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteVersionSummaryDto>> PublishDraftAsync(PublishSiteDraftRequest? request = null, CancellationToken cancellationToken = default);
    Task<SitePublishingResult<IReadOnlyList<SiteVersionSummaryDto>>> GetVersionsAsync(CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteVersionDetailDto>> GetVersionDetailAsync(Guid versionId, CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteVersionSummaryDto>> RestoreVersionAsync(Guid versionId, CancellationToken cancellationToken = default);
    Task<SiteSnapshotPayload?> GetAuthorizedDraftSnapshotAsync(Guid tenantId, CancellationToken cancellationToken = default);
}
