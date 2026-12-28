using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Theming;

public sealed class TenantContextThemeService : ITenantThemeService
{
    private static readonly TenantThemeSnapshot PlatformTheme = new(
        VenueName: "ZeroCoolVenue",
        Tagline: "White-label websites and operations for premier event venues.",
        PrimaryColor: "#14213d",
        SecondaryColor: "#f8f7f4",
        AccentColor: "#b89558",
        TextColor: "#15181c",
        HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
        BodyFont: "\"Inter\", \"Segoe UI\", sans-serif",
        HeaderByline: "Multi-Tenant Event Venue Platform",
        SurfaceWarmColor: "#efede8",
        ErrorColor: "#7a1c1c",
        ButtonShape: ButtonShapes.Pill,
        EnableAnimations: true,
        HeroOverlayOpacity: 0.45,
        TourBannerOverlayOpacity: 0.42,
        IsPlatformRoot: true);

    private static readonly TenantThemeSnapshot FallbackTheme = new(
        VenueName: "Oasis Grand Hall",
        Tagline: "Where Milestones Become Masterpieces.",
        PrimaryColor: "#093d2f",
        SecondaryColor: "#faf7f2",
        AccentColor: "#a98754",
        TextColor: "#000000",
        HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
        BodyFont: "\"Inter\", \"Segoe UI\", sans-serif",
        HeaderByline: "Luxury Wedding and Event Venue",
        SurfaceWarmColor: "#f4ede3",
        ErrorColor: "#600a0a",
        ButtonShape: ButtonShapes.Pill,
        EnableAnimations: true,
        HeroOverlayOpacity: 0.45,
        TourBannerOverlayOpacity: 0.42,
        FilmSectionBg: null,
        AboutSectionBg: null,
        ExperiencesSectionBg: null,
        GallerySectionBg: null,
        FooterBg: null
    );

    private readonly ITenantContext _tenantContext;
    private readonly ISitePreviewContext? _sitePreviewContext;

    public TenantContextThemeService(
        ITenantContext tenantContext,
        ISitePreviewContext? sitePreviewContext = null)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        _tenantContext = tenantContext;
        _sitePreviewContext = sitePreviewContext;
    }

    public Task<TenantThemeSnapshot> GetCurrentThemeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_tenantContext.IsPlatformRoot)
        {
            return Task.FromResult(PlatformTheme);
        }

        if (_sitePreviewContext is { IsPreviewActive: true, DraftTheme: not null })
        {
            return Task.FromResult(_sitePreviewContext.DraftTheme);
        }

        return Task.FromResult(_tenantContext.Theme ?? FallbackTheme);
    }
}
