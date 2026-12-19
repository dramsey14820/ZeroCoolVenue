using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Shared.UI.Features.Homepage;

public sealed record HomeHeroConfigDto(
    string Kicker,
    string Headline,
    string? FormerlyLine,
    string Subheadline,
    string EventTypesLine,
    string AddressDisplay,
    string PrimaryCtaLabel,
    string PrimaryCtaUrl,
    string BackgroundImageUrl,
    string BackgroundImageAlt);

public sealed record HomeVenueFilmConfigDto(
    bool Enabled,
    string PosterImageUrl,
    string? VideoUrlEn,
    string? VideoUrlEs,
    string Eyebrow,
    string Headline,
    string Body,
    string CtaLabel,
    string CtaUrl);

public sealed record HomeAboutConfigDto(
    string Eyebrow,
    string HeadlinePrefix,
    string? FormerlyCallout,
    string HeadlineSuffix,
    string Body,
    string CtaLabel,
    string CtaUrl,
    string ImageUrl,
    string ImageAlt);

public sealed record HomeExperienceCardDto(
    string Label,
    string ImageUrl,
    string AltText,
    string ObjectPosition = "center center",
    string? LinkUrl = null);

public sealed record HomeExperiencesConfigDto(
    string Eyebrow,
    string Headline,
    string FooterText,
    IReadOnlyList<HomeExperienceCardDto> Cards);

public sealed record HomeGallerySlotDto(
    string CategoryLabel,
    string CaptionHeadline,
    string ImageUrl,
    string AltText,
    string LayoutVariant);

public sealed record HomeGalleryPreviewConfigDto(
    string Eyebrow,
    string Headline,
    string Intro,
    string CtaLabel,
    string CtaUrl,
    IReadOnlyList<HomeGallerySlotDto> Slots);

public sealed record HomeTourBannerConfigDto(
    string Eyebrow,
    string Headline,
    string Body,
    string CtaLabel,
    string CtaUrl,
    string BackgroundImageUrl,
    string BackgroundImageAlt);

public sealed record HomeFooterConfigDto(
    string Tagline,
    string Description,
    string? LegacyName,
    string? AttributionText);

public sealed record HomePageContentDto(
    HomeHeroConfigDto Hero,
    HomeVenueFilmConfigDto VenueFilm,
    HomeAboutConfigDto About,
    HomeExperiencesConfigDto Experiences,
    HomeGalleryPreviewConfigDto GalleryPreview,
    HomeTourBannerConfigDto TourBanner,
    HomeFooterConfigDto Footer);

public sealed record HomePageStyleDto(
    string VenueTitle,
    string HeaderByline,
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string SurfaceWarmColor,
    string ErrorColor,
    string HeadingFont,
    string BodyFont,
    string ButtonShape,
    bool EnableAnimations,
    double HeroOverlayOpacity,
    double TourBannerOverlayOpacity,
    string? FilmSectionBg = null,
    string? AboutSectionBg = null,
    string? ExperiencesSectionBg = null,
    string? GallerySectionBg = null,
    string? FooterBg = null,
    string? LogoUrl = null,
    string? FaviconUrl = null,
    string HeaderVariant = HeaderVariants.Floating,
    string FooterVariant = FooterVariants.Classic);

public sealed record HomePageResponse(
    Guid TenantId,
    string TenantSlug,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    HomePageStyleDto Style,
    HomePageContentDto Content);

public sealed record UpdateHomePageRequest(
    HomePageStyleDto Style,
    HomePageContentDto Content);

public sealed record HomePageResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static HomePageResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static HomePageResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static HomePageResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static HomePageResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record HomePageResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IHomePageService
{
    Task<HomePageResult<HomePageResponse>> GetPublicHomePageAsync(CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageResponse>> GetAdminHomePageAsync(CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageResponse>> UpdateHomePageAsync(UpdateHomePageRequest request, CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageResponse>> GetTenantHomePageAsync(Guid tenantId, CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageResponse>> UpdateTenantHomePageAsync(Guid tenantId, UpdateHomePageRequest request, CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageStyleDto>> GetAdminStyleAsync(CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageStyleDto>> UpdateAdminStyleAsync(HomePageStyleDto style, CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageStyleDto>> GetTenantStyleAsync(Guid tenantId, CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageStyleDto>> UpdateTenantStyleAsync(Guid tenantId, HomePageStyleDto style, CancellationToken cancellationToken = default);
}
