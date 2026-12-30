namespace ZeroCoolVenue.Shared.UI.Features.Cms;

public static class CmsPageStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";
}

public static class CmsBlockTypes
{
    public const string PageHero = "PageHero";
    public const string SplitTextMedia = "SplitTextMedia";
    public const string FeatureCards = "FeatureCards";
    public const string FaqAccordion = "FaqAccordion";
    public const string VideoShowcase = "VideoShowcase";
    public const string GalleryStrip = "GalleryStrip";
    public const string CtaBanner = "CtaBanner";
    public const string RichText = "RichText";
    public const string Reviews = "Reviews";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        PageHero,
        SplitTextMedia,
        FeatureCards,
        FaqAccordion,
        VideoShowcase,
        GalleryStrip,
        CtaBanner,
        RichText,
        Reviews
    };
}

public sealed record CmsBlockItemDto(
    string Heading,
    string Body,
    string? MediaUrl = null,
    string? MediaAlt = null,
    string? LinkLabel = null,
    string? LinkHref = null,
    string? Badge = null);

public sealed record CmsBlockDto(
    string Id,
    string Type,
    int SortOrder,
    string? Eyebrow = null,
    string? Heading = null,
    string? Subheading = null,
    string? Body = null,
    string? MediaUrl = null,
    string? MediaAlt = null,
    string? VideoEmbedUrl = null,
    string? PosterUrl = null,
    string? CtaLabel = null,
    string? CtaHref = null,
    string? SecondaryCtaLabel = null,
    string? SecondaryCtaHref = null,
    string? Variant = null,
    IReadOnlyList<CmsBlockItemDto>? Items = null);

public sealed record SiteNavLinkDto(
    string Label,
    string Href,
    bool IsVisible = true,
    int SortOrder = 0,
    bool OpenInNewTab = false);

public sealed record SiteFooterColumnDto(
    string Heading,
    IReadOnlyList<SiteNavLinkDto> Links,
    int SortOrder = 0);

public sealed record SiteNavigationConfigDto(
    IReadOnlyList<SiteNavLinkDto> HeaderLinks,
    SiteNavLinkDto PrimaryCta,
    IReadOnlyList<SiteNavLinkDto> UtilityLinks,
    IReadOnlyList<SiteFooterColumnDto> FooterColumns);

public sealed record SiteNavigationResponse(
    SiteNavigationConfigDto Draft,
    SiteNavigationConfigDto Published,
    bool HasUnpublishedChanges,
    DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record UpdateSiteNavigationRequest(
    IReadOnlyList<SiteNavLinkDto> HeaderLinks,
    SiteNavLinkDto PrimaryCta,
    IReadOnlyList<SiteNavLinkDto> UtilityLinks,
    IReadOnlyList<SiteFooterColumnDto> FooterColumns);

public sealed record CmsPageSummaryResponse(
    Guid Id,
    string Slug,
    string Title,
    string? MetaDescription,
    bool IsBuiltIn,
    bool IsEnabled,
    bool IncludeInSitemap,
    string Status,
    bool HasUnpublishedChanges,
    int SortOrder,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record CmsPageDetailResponse(
    Guid Id,
    string Slug,
    string Title,
    string? MetaDescription,
    bool IsBuiltIn,
    bool IsEnabled,
    bool IncludeInSitemap,
    string Status,
    bool HasUnpublishedChanges,
    int SortOrder,
    IReadOnlyList<CmsBlockDto> DraftBlocks,
    IReadOnlyList<CmsBlockDto>? PublishedBlocks,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record PublicCmsPageResponse(
    Guid Id,
    string Slug,
    string Title,
    string? MetaDescription,
    bool IsBuiltIn,
    bool IsPreview,
    IReadOnlyList<CmsBlockDto> Blocks,
    DateTimeOffset? PublishedAtUtc);

public sealed record CreateCmsPageRequest(
    string Slug,
    string Title,
    string? MetaDescription = null,
    bool IsEnabled = true,
    bool IncludeInSitemap = true,
    int SortOrder = 0,
    IReadOnlyList<CmsBlockDto>? Blocks = null);

public sealed record SaveCmsPageDraftRequest(
    string Slug,
    string Title,
    string? MetaDescription = null,
    bool IsEnabled = true,
    bool IncludeInSitemap = true,
    int SortOrder = 0,
    IReadOnlyList<CmsBlockDto>? Blocks = null);

public sealed record CmsResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static CmsResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static CmsResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static CmsResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static CmsResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record CmsResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ICmsService
{
    Task<CmsResult<PublicCmsPageResponse>> GetPublicPageBySlugAsync(
        string slug,
        bool includeDraftPreview = false,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationConfigDto>> GetPublicNavigationAsync(
        bool includeDraftPreview = false,
        CancellationToken cancellationToken = default);

    Task<CmsResult<IReadOnlyList<CmsPageSummaryResponse>>> GetAdminPagesAsync(
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> GetAdminPageByIdAsync(
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> CreatePageAsync(
        CreateCmsPageRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> SavePageDraftAsync(
        Guid pageId,
        SaveCmsPageDraftRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> PublishPageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> UnpublishPageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult> DeletePageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> GetAdminNavigationAsync(
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> SaveNavigationDraftAsync(
        UpdateSiteNavigationRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> PublishNavigationAsync(
        CancellationToken cancellationToken = default);

    Task<CmsResult<IReadOnlyList<CmsPageSummaryResponse>>> GetTenantPagesAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> GetTenantPageByIdAsync(
        Guid tenantId,
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> CreateTenantPageAsync(
        Guid tenantId,
        CreateCmsPageRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> SaveTenantPageDraftAsync(
        Guid tenantId,
        Guid pageId,
        SaveCmsPageDraftRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> PublishTenantPageAsync(
        Guid tenantId,
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> UnpublishTenantPageAsync(
        Guid tenantId,
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult> DeleteTenantPageAsync(
        Guid tenantId,
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> GetTenantNavigationAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> SaveTenantNavigationDraftAsync(
        Guid tenantId,
        UpdateSiteNavigationRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> PublishTenantNavigationAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);
}
