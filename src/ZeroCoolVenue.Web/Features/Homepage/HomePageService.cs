using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Homepage;

public sealed partial class HomePageService : IHomePageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> AllowedButtonShapes = new(StringComparer.OrdinalIgnoreCase)
    {
        ButtonShapes.Pill,
        ButtonShapes.Rounded,
        ButtonShapes.Square
    };

    private static readonly HashSet<string> AllowedGalleryVariants = new(StringComparer.OrdinalIgnoreCase)
    {
        "hero",
        "ceremony",
        "suite",
        "space",
        "details",
        "standard"
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantResolver _tenantResolver;
    private readonly ILocalizationService? _localizationService;
    private readonly ILanguageContext? _languageContext;
    private readonly TimeProvider _timeProvider;
    private readonly ISitePreviewContext? _sitePreviewContext;

    public HomePageService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ITenantResolver tenantResolver,
        ILocalizationService? localizationService = null,
        ILanguageContext? languageContext = null,
        TimeProvider? timeProvider = null,
        ISitePreviewContext? sitePreviewContext = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(tenantResolver);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _tenantResolver = tenantResolver;
        _localizationService = localizationService;
        _languageContext = languageContext;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sitePreviewContext = sitePreviewContext;
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    [GeneratedRegex("^[A-Za-z0-9 ,'\"\\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FontFamilyRegex();

    [GeneratedRegex("^[A-Za-z0-9 %.\\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectPositionRegex();

    public Task<HomePageResult<HomePageResponse>> GetPublicHomePageAsync(
        CancellationToken cancellationToken = default) =>
        GetCurrentTenantHomePageAsync(applyLocalization: true, cancellationToken);

    public Task<HomePageResult<HomePageResponse>> GetAdminHomePageAsync(
        CancellationToken cancellationToken = default) =>
        GetCurrentTenantHomePageAsync(applyLocalization: false, cancellationToken);

    public Task<HomePageResult<HomePageResponse>> UpdateHomePageAsync(
        UpdateHomePageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(HomePageResult.Fail<HomePageResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return UpdateTenantHomePageAsync(_tenantContext.TenantId.Value, request, cancellationToken);
    }

    public async Task<HomePageResult<HomePageResponse>> GetTenantHomePageAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return HomePageResult.Fail<HomePageResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        return HomePageResult.Ok(MapToResponse(tenant));
    }

    public async Task<HomePageResult<HomePageResponse>> UpdateTenantHomePageAsync(
        Guid tenantId,
        UpdateHomePageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return HomePageResult.Fail<HomePageResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return HomePageResult.Fail<HomePageResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var normalizedStyle = NormalizeStyle(request.Style);
        var normalizedContent = NormalizeContent(request.Content);

        ApplyStyleToTenant(tenant, normalizedStyle);
        tenant.HomePageConfigJson = JsonSerializer.Serialize(normalizedContent);

        await dbContext.SaveChangesAsync(cancellationToken);
        await MarkHomeTranslationsStaleAsync(dbContext, tenantId, cancellationToken);

        EvictTenantCaches(tenant);

        return HomePageResult.Ok(MapToResponse(tenant));
    }

    private async Task MarkHomeTranslationsStaleAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (_localizationService is not null && _tenantContext.IsResolved && _tenantContext.TenantId == tenantId)
        {
            await _localizationService.MarkSourceUpdatedAsync(
                LocalizableEntityTypes.HomePage,
                tenantId,
                cancellationToken);
            return;
        }

        var translations = await dbContext.ContentTranslations
            .IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId
                && t.EntityType == LocalizableEntityTypes.HomePage
                && t.EntityId == tenantId)
            .ToListAsync(cancellationToken);

        if (translations.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        foreach (var translation in translations)
        {
            translation.IsStale = true;
            translation.SourceUpdatedAtUtc = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<HomePageResult<HomePageStyleDto>> GetAdminStyleAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return HomePageResult.Fail<HomePageStyleDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        return await GetTenantStyleAsync(_tenantContext.TenantId.Value, cancellationToken);
    }

    public Task<HomePageResult<HomePageStyleDto>> UpdateAdminStyleAsync(
        HomePageStyleDto style,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(style);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.FromResult(HomePageResult.Fail<HomePageStyleDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved."));
        }

        return UpdateTenantStyleAsync(_tenantContext.TenantId.Value, style, cancellationToken);
    }

    public async Task<HomePageResult<HomePageStyleDto>> GetTenantStyleAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return HomePageResult.Fail<HomePageStyleDto>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        return HomePageResult.Ok(MapStyle(tenant, DeserializeTheme(tenant.ThemeJson)));
    }

    public async Task<HomePageResult<HomePageStyleDto>> UpdateTenantStyleAsync(
        Guid tenantId,
        HomePageStyleDto style,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(style);

        var validationError = ValidateStyle(style);
        if (validationError is not null)
        {
            return HomePageResult.Fail<HomePageStyleDto>(StatusCodes.Status400BadRequest, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return HomePageResult.Fail<HomePageStyleDto>(StatusCodes.Status404NotFound, "Tenant not found.");
        }

        var normalizedStyle = NormalizeStyle(style);
        ApplyStyleToTenant(tenant, normalizedStyle);

        await dbContext.SaveChangesAsync(cancellationToken);
        EvictTenantCaches(tenant);

        return HomePageResult.Ok(MapStyle(tenant, DeserializeTheme(tenant.ThemeJson)));
    }

    private void EvictTenantCaches(Tenant tenant)
    {
        _tenantResolver.EvictSlug(tenant.Slug);
        foreach (var domain in tenant.Domains)
        {
            _tenantResolver.EvictHost(domain.HostName);
        }
    }

    private static void ApplyStyleToTenant(Tenant tenant, HomePageStyleDto normalizedStyle)
    {
        tenant.Name = normalizedStyle.VenueTitle;
        tenant.ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
            Tagline: normalizedStyle.Tagline,
            PrimaryColor: normalizedStyle.PrimaryColor,
            SecondaryColor: normalizedStyle.SecondaryColor,
            AccentColor: normalizedStyle.AccentColor,
            TextColor: normalizedStyle.TextColor,
            HeadingFont: normalizedStyle.HeadingFont,
            BodyFont: normalizedStyle.BodyFont,
            LogoUrl: normalizedStyle.LogoUrl,
            FaviconUrl: normalizedStyle.FaviconUrl,
            HeaderByline: normalizedStyle.HeaderByline,
            SurfaceWarmColor: normalizedStyle.SurfaceWarmColor,
            ErrorColor: normalizedStyle.ErrorColor,
            ButtonShape: normalizedStyle.ButtonShape,
            EnableAnimations: normalizedStyle.EnableAnimations,
            HeroOverlayOpacity: normalizedStyle.HeroOverlayOpacity,
            TourBannerOverlayOpacity: normalizedStyle.TourBannerOverlayOpacity,
            FilmSectionBg: normalizedStyle.FilmSectionBg,
            AboutSectionBg: normalizedStyle.AboutSectionBg,
            ExperiencesSectionBg: normalizedStyle.ExperiencesSectionBg,
            GallerySectionBg: normalizedStyle.GallerySectionBg,
            FooterBg: normalizedStyle.FooterBg,
            HeaderVariant: normalizedStyle.HeaderVariant,
            FooterVariant: normalizedStyle.FooterVariant));
    }

    private async Task<HomePageResult<HomePageResponse>> GetCurrentTenantHomePageAsync(
        bool applyLocalization,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return HomePageResult.Fail<HomePageResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        HomePageResponse response;
        if (applyLocalization && _sitePreviewContext is { IsPreviewActive: true, DraftHomePage: not null })
        {
            response = _sitePreviewContext.DraftHomePage;
        }
        else
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var tenant = await dbContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

            if (tenant is null)
            {
                return HomePageResult.Fail<HomePageResponse>(StatusCodes.Status404NotFound, "Tenant not found.");
            }

            response = MapToResponse(tenant);
        }

        if (applyLocalization
            && _localizationService is not null
            && _languageContext is not null
            && !_languageContext.IsDefaultLanguage)
        {
            var localizedContent = await _localizationService.ResolveHomePageAsync(
                response.Content,
                _languageContext.CurrentCultureCode,
                includeDraft: _sitePreviewContext?.IsPreviewActive == true,
                cancellationToken);
            response = response with { Content = localizedContent };
        }

        return HomePageResult.Ok(response);
    }

    private static HomePageResponse MapToResponse(Tenant tenant)
    {
        var theme = DeserializeTheme(tenant.ThemeJson);
        var content = DeserializeContent(tenant, theme);
        var style = MapStyle(tenant, theme);

        return new HomePageResponse(
            TenantId: tenant.Id,
            TenantSlug: tenant.Slug,
            ContactPhone: tenant.ContactPhone,
            ContactEmail: tenant.ContactEmail,
            AddressLine: tenant.AddressLine,
            CityStateZip: tenant.CityStateZip,
            Style: style,
            Content: content);
    }

    private static HomePageStyleDto MapStyle(Tenant tenant, TenantThemeConfig theme) =>
        new(
            VenueTitle: tenant.Name,
            HeaderByline: string.IsNullOrWhiteSpace(theme.HeaderByline) ? "Luxury Wedding and Event Venue" : theme.HeaderByline,
            Tagline: theme.Tagline,
            PrimaryColor: theme.PrimaryColor,
            SecondaryColor: theme.SecondaryColor,
            AccentColor: theme.AccentColor,
            TextColor: theme.TextColor,
            SurfaceWarmColor: string.IsNullOrWhiteSpace(theme.SurfaceWarmColor) ? "#f4ede3" : theme.SurfaceWarmColor,
            ErrorColor: string.IsNullOrWhiteSpace(theme.ErrorColor) ? "#600a0a" : theme.ErrorColor,
            HeadingFont: theme.HeadingFont,
            BodyFont: theme.BodyFont,
            ButtonShape: string.IsNullOrWhiteSpace(theme.ButtonShape) ? ButtonShapes.Pill : theme.ButtonShape,
            EnableAnimations: theme.EnableAnimations,
            HeroOverlayOpacity: theme.HeroOverlayOpacity,
            TourBannerOverlayOpacity: theme.TourBannerOverlayOpacity,
            FilmSectionBg: theme.FilmSectionBg,
            AboutSectionBg: theme.AboutSectionBg,
            ExperiencesSectionBg: theme.ExperiencesSectionBg,
            GallerySectionBg: theme.GallerySectionBg,
            FooterBg: theme.FooterBg,
            LogoUrl: theme.LogoUrl,
            FaviconUrl: theme.FaviconUrl,
            HeaderVariant: string.IsNullOrWhiteSpace(theme.HeaderVariant) ? HeaderVariants.Floating : theme.HeaderVariant,
            FooterVariant: string.IsNullOrWhiteSpace(theme.FooterVariant) ? FooterVariants.Classic : theme.FooterVariant);

    private static TenantThemeConfig DeserializeTheme(string themeJson)
    {
        if (string.IsNullOrWhiteSpace(themeJson) || themeJson.Trim() == "{}")
        {
            return HomePageDefaults.CreateOasisThemeConfig();
        }

        return JsonSerializer.Deserialize<TenantThemeConfig>(themeJson, JsonOptions)
            ?? HomePageDefaults.CreateOasisThemeConfig();
    }

    private static HomePageContentDto DeserializeContent(Tenant tenant, TenantThemeConfig theme)
    {
        if (!string.IsNullOrWhiteSpace(tenant.HomePageConfigJson) && tenant.HomePageConfigJson.Trim() != "{}")
        {
            var parsed = JsonSerializer.Deserialize<HomePageContentDto>(tenant.HomePageConfigJson, JsonOptions);
            if (parsed?.Hero is not null
                && parsed.VenueFilm is not null
                && parsed.About is not null
                && parsed.Experiences is not null
                && parsed.GalleryPreview is not null
                && parsed.TourBanner is not null
                && parsed.Footer is not null)
            {
                return parsed;
            }
        }

        return HomePageDefaults.CreateFallbackContentForTenant(tenant, theme);
    }

    private static string? ValidateRequest(UpdateHomePageRequest request)
    {
        if (request.Style is null || request.Content is null)
        {
            return "Style and content payloads are required.";
        }

        var styleError = ValidateStyle(request.Style);
        if (styleError is not null)
        {
            return styleError;
        }

        var content = request.Content;
        if (content.Hero is null || content.VenueFilm is null || content.About is null
            || content.Experiences is null || content.GalleryPreview is null
            || content.TourBanner is null || content.Footer is null)
        {
            return "All homepage sections are required.";
        }

        if (!IsSafeOptionalUrl(content.Hero.BackgroundImageUrl)
            || !IsSafeOptionalUrl(content.Hero.PrimaryCtaUrl)
            || !IsSafeOptionalUrl(content.VenueFilm.PosterImageUrl)
            || !IsSafeOptionalUrl(content.VenueFilm.VideoUrlEn)
            || !IsSafeOptionalUrl(content.VenueFilm.VideoUrlEs)
            || !IsSafeOptionalUrl(content.VenueFilm.CtaUrl)
            || !IsSafeOptionalUrl(content.About.ImageUrl)
            || !IsSafeOptionalUrl(content.About.CtaUrl)
            || !IsSafeOptionalUrl(content.GalleryPreview.CtaUrl)
            || !IsSafeOptionalUrl(content.TourBanner.BackgroundImageUrl)
            || !IsSafeOptionalUrl(content.TourBanner.CtaUrl))
        {
            return "All image, video, and CTA URLs must be safe relative paths or HTTPS URLs.";
        }

        if (content.Experiences.Cards is null || content.Experiences.Cards.Count > 24)
        {
            return "Experiences cards must contain 24 or fewer items.";
        }

        foreach (var card in content.Experiences.Cards)
        {
            if (string.IsNullOrWhiteSpace(card.Label)
                || !IsSafeOptionalUrl(card.ImageUrl)
                || !IsSafeOptionalUrl(card.LinkUrl)
                || (!string.IsNullOrWhiteSpace(card.ObjectPosition)
                    && (card.ObjectPosition.Trim().Length > 40 || !ObjectPositionRegex().IsMatch(card.ObjectPosition.Trim()))))
            {
                return "Each experience card must have a label, safe URLs, and a valid object-position value.";
            }
        }

        if (content.GalleryPreview.Slots is null || content.GalleryPreview.Slots.Count > 12)
        {
            return "GalleryPreview slots must contain 12 or fewer items.";
        }

        foreach (var slot in content.GalleryPreview.Slots)
        {
            if (string.IsNullOrWhiteSpace(slot.CategoryLabel)
                || string.IsNullOrWhiteSpace(slot.CaptionHeadline)
                || !IsSafeOptionalUrl(slot.ImageUrl)
                || string.IsNullOrWhiteSpace(slot.LayoutVariant)
                || !AllowedGalleryVariants.Contains(slot.LayoutVariant.Trim()))
            {
                return "Each gallery preview slot must have valid labels, safe image URL, and supported layout variant.";
            }
        }

        return null;
    }

    private static string? ValidateStyle(HomePageStyleDto style)
    {
        if (string.IsNullOrWhiteSpace(style.VenueTitle) || style.VenueTitle.Trim().Length > 200)
        {
            return "VenueTitle is required and must be 200 characters or fewer.";
        }

        if (string.IsNullOrWhiteSpace(style.HeaderByline) || style.HeaderByline.Trim().Length > 140)
        {
            return "HeaderByline is required and must be 140 characters or fewer.";
        }

        if (style.Tagline is not null && style.Tagline.Trim().Length > 250)
        {
            return "Tagline must be 250 characters or fewer.";
        }

        if (!IsValidHexColor(style.PrimaryColor)
            || !IsValidHexColor(style.SecondaryColor)
            || !IsValidHexColor(style.AccentColor)
            || !IsValidHexColor(style.TextColor)
            || !IsValidHexColor(style.SurfaceWarmColor)
            || !IsValidHexColor(style.ErrorColor))
        {
            return "All theme colors must be valid 6-digit hex values (e.g. #093d2f).";
        }

        if (!IsValidOptionalHexColor(style.FilmSectionBg)
            || !IsValidOptionalHexColor(style.AboutSectionBg)
            || !IsValidOptionalHexColor(style.ExperiencesSectionBg)
            || !IsValidOptionalHexColor(style.GallerySectionBg)
            || !IsValidOptionalHexColor(style.FooterBg))
        {
            return "Section background overrides must be valid 6-digit hex values when specified.";
        }

        if (string.IsNullOrWhiteSpace(style.HeadingFont)
            || style.HeadingFont.Trim().Length > 200
            || !FontFamilyRegex().IsMatch(style.HeadingFont.Trim())
            || string.IsNullOrWhiteSpace(style.BodyFont)
            || style.BodyFont.Trim().Length > 200
            || !FontFamilyRegex().IsMatch(style.BodyFont.Trim()))
        {
            return "HeadingFont and BodyFont must contain valid font family names (200 characters or fewer).";
        }

        if (string.IsNullOrWhiteSpace(style.ButtonShape) || !AllowedButtonShapes.Contains(style.ButtonShape.Trim()))
        {
            return "ButtonShape must be 'pill', 'rounded', or 'square'.";
        }

        if (string.IsNullOrWhiteSpace(style.HeaderVariant) || !HeaderVariants.All.Contains(style.HeaderVariant.Trim()))
        {
            return "HeaderVariant must be 'floating', 'solid', or 'centered'.";
        }

        if (string.IsNullOrWhiteSpace(style.FooterVariant) || !FooterVariants.All.Contains(style.FooterVariant.Trim()))
        {
            return "FooterVariant must be 'classic', 'compact', or 'centered'.";
        }

        if (!double.IsFinite(style.HeroOverlayOpacity) || style.HeroOverlayOpacity < 0.0 || style.HeroOverlayOpacity > 0.95
            || !double.IsFinite(style.TourBannerOverlayOpacity) || style.TourBannerOverlayOpacity < 0.0 || style.TourBannerOverlayOpacity > 0.95)
        {
            return "Overlay opacity values must be between 0.0 and 0.95.";
        }

        if ((style.LogoUrl is not null && style.LogoUrl.Trim().Length > 1000)
            || (style.FaviconUrl is not null && style.FaviconUrl.Trim().Length > 1000)
            || !IsSafeOptionalUrl(style.LogoUrl)
            || !IsSafeOptionalUrl(style.FaviconUrl))
        {
            return "LogoUrl and FaviconUrl must be relative paths or HTTPS URLs (1000 characters or fewer).";
        }

        return null;
    }

    private static HomePageStyleDto NormalizeStyle(HomePageStyleDto style) => style with
    {
        VenueTitle = style.VenueTitle.Trim(),
        HeaderByline = style.HeaderByline.Trim(),
        Tagline = style.Tagline?.Trim() ?? string.Empty,
        PrimaryColor = style.PrimaryColor.Trim(),
        SecondaryColor = style.SecondaryColor.Trim(),
        AccentColor = style.AccentColor.Trim(),
        TextColor = style.TextColor.Trim(),
        SurfaceWarmColor = style.SurfaceWarmColor.Trim(),
        ErrorColor = style.ErrorColor.Trim(),
        HeadingFont = style.HeadingFont.Trim(),
        BodyFont = style.BodyFont.Trim(),
        ButtonShape = style.ButtonShape.Trim().ToLowerInvariant(),
        HeaderVariant = string.IsNullOrWhiteSpace(style.HeaderVariant)
            ? HeaderVariants.Floating
            : style.HeaderVariant.Trim().ToLowerInvariant(),
        FooterVariant = string.IsNullOrWhiteSpace(style.FooterVariant)
            ? FooterVariants.Classic
            : style.FooterVariant.Trim().ToLowerInvariant(),
        FilmSectionBg = NormalizeOptionalString(style.FilmSectionBg),
        AboutSectionBg = NormalizeOptionalString(style.AboutSectionBg),
        ExperiencesSectionBg = NormalizeOptionalString(style.ExperiencesSectionBg),
        GallerySectionBg = NormalizeOptionalString(style.GallerySectionBg),
        FooterBg = NormalizeOptionalString(style.FooterBg),
        LogoUrl = NormalizeOptionalString(style.LogoUrl),
        FaviconUrl = NormalizeOptionalString(style.FaviconUrl)
    };

    private static HomePageContentDto NormalizeContent(HomePageContentDto content) => content with
    {
        Experiences = content.Experiences with
        {
            Cards = content.Experiences.Cards
                .Select(c => c with
                {
                    Label = c.Label.Trim(),
                    ImageUrl = c.ImageUrl.Trim(),
                    AltText = c.AltText?.Trim() ?? string.Empty,
                    ObjectPosition = string.IsNullOrWhiteSpace(c.ObjectPosition) ? "center center" : c.ObjectPosition.Trim(),
                    LinkUrl = NormalizeOptionalString(c.LinkUrl)
                })
                .ToList()
        },
        GalleryPreview = content.GalleryPreview with
        {
            Slots = content.GalleryPreview.Slots
                .Select(s => s with
                {
                    CategoryLabel = s.CategoryLabel.Trim(),
                    CaptionHeadline = s.CaptionHeadline.Trim(),
                    ImageUrl = s.ImageUrl.Trim(),
                    AltText = s.AltText?.Trim() ?? string.Empty,
                    LayoutVariant = s.LayoutVariant.Trim().ToLowerInvariant()
                })
                .ToList()
        }
    };

    private static string? NormalizeOptionalString(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsValidHexColor(string? value) =>
        !string.IsNullOrWhiteSpace(value) && HexColorRegex().IsMatch(value.Trim());

    private static bool IsValidOptionalHexColor(string? value) =>
        string.IsNullOrWhiteSpace(value) || HexColorRegex().IsMatch(value.Trim());

    private static bool IsSafeOptionalUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch))
            {
                return false;
            }
        }

        if (trimmed.StartsWith('/'))
        {
            return !trimmed.StartsWith("//", StringComparison.Ordinal)
                && !trimmed.Contains('\\', StringComparison.Ordinal);
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(uri.Host)
                && string.IsNullOrEmpty(uri.UserInfo);
        }

        return false;
    }
}
