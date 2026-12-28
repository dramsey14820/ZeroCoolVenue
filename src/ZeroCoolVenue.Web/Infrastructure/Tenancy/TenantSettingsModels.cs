using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed record TenantThemeConfig(
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont,
    string? LogoUrl = null,
    string? FaviconUrl = null,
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
    string HeaderVariant = HeaderVariants.Floating,
    string FooterVariant = FooterVariants.Classic,
    bool IncludeInOwnerPublicDirectory = false);

public sealed record TenantBookingRules(
    IReadOnlyList<int> AllowedDaysOfWeek,
    int StartHourLocal,
    int EndHourLocal,
    int SlotDurationMinutes,
    int MinLeadHours);

public sealed record TenantPaymentRules(
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent);

public sealed record ResolvedTenant(
    Guid TenantId,
    string Slug,
    string Name,
    string TimeZoneId,
    bool IsActive,
    TenantThemeSnapshot Theme,
    string? CanonicalCustomHost = null,
    bool IsSitePublished = true);

public sealed class TenancyOptions
{
    public const string SectionName = "Tenancy";

    public string FallbackSlug { get; set; } = "oasis-grand-hall";
    public string PlatformBaseDomain { get; set; } = "zerocoolvenue.com";
    public string[] PlatformHosts { get; set; } =
    [
        "zerocoolvenue.com",
        "www.zerocoolvenue.com",
        "zerocoolvenue.localtest.me",
        "www.zerocoolvenue.localtest.me"
    ];
    public bool EnableCanonicalCustomDomainRedirect { get; set; } = true;
    public bool TrustForwardedHeaders { get; set; } = true;
    public string CustomDomainCnameTarget { get; set; } = "zerocoolvenue.com";
    public string DnsOverHttpsEndpoint { get; set; } = "https://cloudflare-dns.com/dns-query";
}
