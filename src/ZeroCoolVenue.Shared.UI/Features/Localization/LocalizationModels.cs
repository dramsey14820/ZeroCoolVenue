using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Shared.UI.Features.Localization;

public static class LocalizationDefaults
{
    public const string DefaultCultureCode = "en-US";
}

public static class LocalizableEntityTypes
{
    public const string CmsPage = "CmsPage";
    public const string HomePage = "HomePage";
    public const string SiteNavigation = "SiteNavigation";
    public const string VenueSpace = "VenueSpace";
    public const string EventPackage = "EventPackage";
    public const string VenueVendor = "VenueVendor";
    public const string VendorOffering = "VendorOffering";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        CmsPage,
        HomePage,
        SiteNavigation,
        VenueSpace,
        EventPackage,
        VenueVendor,
        VendorOffering
    };
}

public static class TranslationCompletenessStatuses
{
    public const string NotStarted = "NotStarted";
    public const string Partial = "Partial";
    public const string Complete = "Complete";
}

public sealed record SupportedLanguageDto(
    Guid Id,
    string CultureCode,
    string? ParentCultureCode,
    string EnglishName,
    string NativeName,
    string UrlPrefix,
    bool IsDefault,
    bool IsActive,
    int SortOrder);

public sealed record TranslationFlagConfigDto(
    string EntityType,
    Guid EntityId,
    string CultureCode,
    string WorkflowMode,
    string? Note = null,
    DateTimeOffset? UpdatedAtUtc = null);

public sealed record TenantLocalizationConfigDto(
    IReadOnlyList<string> EnabledCultureCodes,
    IReadOnlyList<TranslationFlagConfigDto>? TranslationFlags = null);

public sealed record UpdateTenantLanguagesRequest(
    IReadOnlyList<string> EnabledCultureCodes);

public sealed record ContentTranslationResponse(
    Guid Id,
    string EntityType,
    Guid EntityId,
    string CultureCode,
    string DraftPayloadJson,
    string? PublishedPayloadJson,
    bool IsStale,
    DateTimeOffset? SourceUpdatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record ContentTranslationStatusDto(
    string CultureCode,
    string EnglishName,
    string NativeName,
    string Completeness,
    bool HasDraft,
    bool HasPublished,
    bool IsStale,
    DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record SaveContentTranslationRequest(
    string EntityType,
    Guid EntityId,
    string CultureCode,
    string DraftPayloadJson,
    bool PublishImmediately = false);

public sealed record CmsBlockItemTranslationDto(
    int Index,
    string? Heading = null,
    string? Body = null,
    string? MediaAlt = null,
    string? LinkLabel = null,
    string? Badge = null);

public sealed record CmsBlockTranslationDto(
    string BlockId,
    string? Eyebrow = null,
    string? Heading = null,
    string? Subheading = null,
    string? Body = null,
    string? MediaAlt = null,
    string? CtaLabel = null,
    string? SecondaryCtaLabel = null,
    IReadOnlyList<CmsBlockItemTranslationDto>? Items = null);

public sealed record CmsPageTranslationPayload(
    string? Title = null,
    string? MetaDescription = null,
    IReadOnlyList<CmsBlockTranslationDto>? Blocks = null);

public sealed record HomeHeroTranslationDto(
    string? Kicker = null,
    string? Headline = null,
    string? FormerlyLine = null,
    string? Subheadline = null,
    string? EventTypesLine = null,
    string? AddressDisplay = null,
    string? PrimaryCtaLabel = null,
    string? BackgroundImageAlt = null);

public sealed record HomeVenueFilmTranslationDto(
    string? VideoUrl = null,
    string? Eyebrow = null,
    string? Headline = null,
    string? Body = null,
    string? CtaLabel = null);

public sealed record HomeAboutTranslationDto(
    string? Eyebrow = null,
    string? HeadlinePrefix = null,
    string? FormerlyCallout = null,
    string? HeadlineSuffix = null,
    string? Body = null,
    string? CtaLabel = null,
    string? ImageAlt = null);

public sealed record HomeExperienceCardTranslationDto(
    int Index,
    string? Label = null,
    string? AltText = null);

public sealed record HomeExperiencesTranslationDto(
    string? Eyebrow = null,
    string? Headline = null,
    string? FooterText = null,
    IReadOnlyList<HomeExperienceCardTranslationDto>? Cards = null);

public sealed record HomeGallerySlotTranslationDto(
    int Index,
    string? CategoryLabel = null,
    string? CaptionHeadline = null,
    string? AltText = null);

public sealed record HomeGalleryPreviewTranslationDto(
    string? Eyebrow = null,
    string? Headline = null,
    string? Intro = null,
    string? CtaLabel = null,
    IReadOnlyList<HomeGallerySlotTranslationDto>? Slots = null);

public sealed record HomeTourBannerTranslationDto(
    string? Eyebrow = null,
    string? Headline = null,
    string? Body = null,
    string? CtaLabel = null,
    string? BackgroundImageAlt = null);

public sealed record HomeFooterTranslationDto(
    string? Tagline = null,
    string? Description = null,
    string? LegacyName = null,
    string? AttributionText = null);

public sealed record HomePageTranslationPayload(
    HomeHeroTranslationDto? Hero = null,
    HomeVenueFilmTranslationDto? VenueFilm = null,
    HomeAboutTranslationDto? About = null,
    HomeExperiencesTranslationDto? Experiences = null,
    HomeGalleryPreviewTranslationDto? GalleryPreview = null,
    HomeTourBannerTranslationDto? TourBanner = null,
    HomeFooterTranslationDto? Footer = null);

public sealed record SiteNavLinkTranslationDto(
    int Index,
    string? Label = null);

public sealed record SiteFooterColumnTranslationDto(
    int Index,
    string? Heading = null,
    IReadOnlyList<SiteNavLinkTranslationDto>? Links = null);

public sealed record SiteNavigationTranslationPayload(
    IReadOnlyList<SiteNavLinkTranslationDto>? HeaderLinks = null,
    string? PrimaryCtaLabel = null,
    IReadOnlyList<SiteNavLinkTranslationDto>? UtilityLinks = null,
    IReadOnlyList<SiteFooterColumnTranslationDto>? FooterColumns = null);

public sealed record VenueSpaceTranslationPayload(
    string? Name = null,
    string? Description = null,
    IReadOnlyList<string?>? Amenities = null,
    string? AvailabilityLabel = null,
    string? BadgeLabel = null,
    string? BestFor = null);

public sealed record EventPackageTranslationPayload(
    string? Name = null,
    string? GuestTierLabel = null,
    IReadOnlyList<string?>? IncludedSpaces = null,
    IReadOnlyList<string?>? Features = null,
    string? PriceDisplay = null,
    string? Summary = null);

public sealed record VenueVendorTranslationPayload(
    string? DisplayName = null,
    string? Description = null);

public sealed record VendorOfferingTranslationPayload(
    string? Name = null,
    string? Description = null);

public sealed record LocalizationResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static LocalizationResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static LocalizationResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static LocalizationResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static LocalizationResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record LocalizationResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ILocalizationService
{
    Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> GetSupportedLanguagesAsync(
        bool includeInactive = false,
        CancellationToken cancellationToken = default);

    Task<LocalizationResult<IReadOnlyList<string>>> GetFallbackChainAsync(
        string cultureCode,
        CancellationToken cancellationToken = default);

    Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> GetTenantEnabledLanguagesAsync(
        Guid? tenantId = null,
        CancellationToken cancellationToken = default);

    Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> UpdateTenantEnabledLanguagesAsync(
        UpdateTenantLanguagesRequest request,
        Guid? tenantId = null,
        CancellationToken cancellationToken = default);

    Task<LocalizationResult<ContentTranslationResponse?>> GetContentTranslationAsync(
        string entityType,
        Guid entityId,
        string cultureCode,
        CancellationToken cancellationToken = default);

    Task<LocalizationResult<IReadOnlyList<ContentTranslationStatusDto>>> GetContentTranslationStatusesAsync(
        string entityType,
        Guid entityId,
        CancellationToken cancellationToken = default);

    Task<LocalizationResult<ContentTranslationResponse>> SaveDraftTranslationAsync(
        SaveContentTranslationRequest request,
        CancellationToken cancellationToken = default);

    Task<LocalizationResult<ContentTranslationResponse>> PublishTranslationAsync(
        string entityType,
        Guid entityId,
        string cultureCode,
        CancellationToken cancellationToken = default);

    Task<LocalizationResult> MarkSourceUpdatedAsync(
        string entityType,
        Guid entityId,
        CancellationToken cancellationToken = default);

    Task<PublicCmsPageResponse> ResolveCmsPageAsync(
        PublicCmsPageResponse englishPage,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default);

    Task<HomePageContentDto> ResolveHomePageAsync(
        HomePageContentDto englishContent,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default);

    Task<SiteNavigationConfigDto> ResolveSiteNavigationAsync(
        SiteNavigationConfigDto englishNavigation,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default);

    Task<VenueSpaceResponse> ResolveVenueSpaceAsync(
        VenueSpaceResponse englishSpace,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default);

    Task<EventPackageResponse> ResolveEventPackageAsync(
        EventPackageResponse englishPackage,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default);

    Task<VenueVendorSummaryDto> ResolveVenueVendorAsync(
        VenueVendorSummaryDto englishVendor,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default);

    Task<VendorOfferingDto> ResolveVendorOfferingAsync(
        VendorOfferingDto englishOffering,
        string cultureCode,
        bool includeDraft = false,
        CancellationToken cancellationToken = default);
}
