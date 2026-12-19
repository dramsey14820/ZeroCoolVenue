namespace ZeroCoolVenue.Shared.UI.Features.Theming;

public static class ButtonShapes
{
    public const string Pill = "pill";
    public const string Rounded = "rounded";
    public const string Square = "square";
}

public sealed record TenantThemeSnapshot(
    string VenueName,
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont,
    string HeaderByline = "Luxury Wedding and Event Venue",
    string SurfaceWarmColor = "#f4ede3",
    string ErrorColor = "#600a0a",
    string ButtonShape = ButtonShapes.Pill,
    bool EnableAnimations = true,
    double HeroOverlayOpacity = 0.45,
    double TourBannerOverlayOpacity = 0.42,
    string? FilmSectionBg = null,
    string? AboutSectionBg = null,
    string? ExperiencesSectionBg = null,
    string? GallerySectionBg = null,
    string? FooterBg = null,
    string? LogoUrl = null,
    string? FaviconUrl = null,
    bool IsPlatformRoot = false);
