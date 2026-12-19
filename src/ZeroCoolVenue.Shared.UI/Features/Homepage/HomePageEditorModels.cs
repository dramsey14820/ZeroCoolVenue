using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Shared.UI.Features.Homepage;

public sealed record FontPairingPreset(string Label, string HeadingFont, string BodyFont);

public sealed record StyleOptionPreset(string Value, string Label, string Description);

public static class HomePageEditorPresets
{
    public const long MaxImageUploadBytes = 10 * 1024 * 1024;
    public const long MaxVideoUploadBytes = 50 * 1024 * 1024;

    public static readonly IReadOnlySet<string> AllowedImageContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg",
            "image/png",
            "image/webp"
        };

    public static readonly IReadOnlySet<string> AllowedVideoContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "video/mp4",
            "video/webm"
        };

    public static readonly IReadOnlyList<FontPairingPreset> FontPairings =
    [
        new(
            "Oasis Classic (Cormorant Garamond + Inter)",
            "\"Cormorant Garamond\", Georgia, serif",
            "\"Inter\", \"Segoe UI\", sans-serif"),
        new(
            "Editorial Serif (Playfair Display + Plus Jakarta Sans)",
            "\"Playfair Display\", Georgia, serif",
            "\"Plus Jakarta Sans\", \"Segoe UI\", sans-serif"),
        new(
            "Modern Warmth (Lora + DM Sans)",
            "\"Lora\", Georgia, serif",
            "\"DM Sans\", \"Segoe UI\", sans-serif"),
        new(
            "Classic Couture (Playfair Display + Inter)",
            "\"Playfair Display\", Georgia, serif",
            "\"Inter\", \"Segoe UI\", sans-serif"),
        new(
            "Contemporary Luxe (Cormorant Garamond + DM Sans)",
            "\"Cormorant Garamond\", Georgia, serif",
            "\"DM Sans\", \"Segoe UI\", sans-serif")
    ];

    public static readonly IReadOnlyList<StyleOptionPreset> ButtonShapeOptions =
    [
        new(ButtonShapes.Pill, "Pill (999px)", "Soft capsule silhouette (Oasis Classic)"),
        new(ButtonShapes.Rounded, "Rounded (12px)", "Modern architectural corners"),
        new(ButtonShapes.Square, "Square (2px)", "Crisp gallery-editorial edges")
    ];

    public static readonly IReadOnlyList<StyleOptionPreset> HeaderVariantOptions =
    [
        new(HeaderVariants.Floating, "Floating Glass (Default)", "Transparent over hero, frosted glass on scroll (Oasis Classic)"),
        new(HeaderVariants.Solid, "Solid Elevated Bar", "Crisp solid surface header with immediate brand contrast"),
        new(HeaderVariants.Centered, "Centered Editorial", "Centered brand lockup stacked above horizontal navigation")
    ];

    public static readonly IReadOnlyList<StyleOptionPreset> FooterVariantOptions =
    [
        new(FooterVariants.Classic, "Classic 3-Column (Default)", "Balanced brand lockup, navigation columns, and contact details"),
        new(FooterVariants.Compact, "Compact Band", "Streamlined low-profile footer with tighter vertical rhythm"),
        new(FooterVariants.Centered, "Centered Editorial", "Centered venue crest, stacked navigation, and contact summary")
    ];

    public static readonly IReadOnlyList<string> GalleryLayoutVariants =
    [
        "hero",
        "ceremony",
        "suite",
        "space",
        "details",
        "standard"
    ];

    public static string? ValidateImageUpload(string? fileName, string? contentType, long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Image file name is required.";
        }

        if (sizeBytes <= 0)
        {
            return "Selected image file is empty.";
        }

        if (sizeBytes > MaxImageUploadBytes)
        {
            return "Image file exceeds the 10 MB upload limit.";
        }

        if (string.IsNullOrWhiteSpace(contentType) || !AllowedImageContentTypes.Contains(contentType.Trim()))
        {
            return "Only JPEG, PNG, and WebP images are allowed.";
        }

        return null;
    }

    public static string? ValidateVideoUpload(string? fileName, string? contentType, long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Video file name is required.";
        }

        if (sizeBytes <= 0)
        {
            return "Selected video file is empty.";
        }

        if (sizeBytes > MaxVideoUploadBytes)
        {
            return "Video file exceeds the 50 MB upload limit.";
        }

        if (string.IsNullOrWhiteSpace(contentType) || !AllowedVideoContentTypes.Contains(contentType.Trim()))
        {
            return "Only MP4 and WebM videos are allowed.";
        }

        return null;
    }

    public static void ApplyOasisStylePreset(HomePageStyleEditorModel style)
    {
        ArgumentNullException.ThrowIfNull(style);

        style.PrimaryColor = "#093d2f";
        style.SecondaryColor = "#faf7f2";
        style.AccentColor = "#a98754";
        style.TextColor = "#000000";
        style.SurfaceWarmColor = "#f4ede3";
        style.ErrorColor = "#600a0a";
        style.HeadingFont = "\"Cormorant Garamond\", Georgia, serif";
        style.BodyFont = "\"Inter\", \"Segoe UI\", sans-serif";
        style.ButtonShape = ButtonShapes.Pill;
        style.EnableAnimations = true;
        style.HeroOverlayOpacity = 0.45;
        style.TourBannerOverlayOpacity = 0.42;
        style.FilmSectionBg = null;
        style.AboutSectionBg = null;
        style.ExperiencesSectionBg = null;
        style.GallerySectionBg = null;
        style.FooterBg = null;
        style.HeaderVariant = HeaderVariants.Floating;
        style.FooterVariant = FooterVariants.Classic;
    }
}

public sealed class HomePageStyleEditorModel
{
    public string VenueTitle { get; set; } = string.Empty;
    public string HeaderByline { get; set; } = "Luxury Wedding and Event Venue";
    public string Tagline { get; set; } = string.Empty;
    public string PrimaryColor { get; set; } = "#093d2f";
    public string SecondaryColor { get; set; } = "#faf7f2";
    public string AccentColor { get; set; } = "#a98754";
    public string TextColor { get; set; } = "#000000";
    public string SurfaceWarmColor { get; set; } = "#f4ede3";
    public string ErrorColor { get; set; } = "#600a0a";
    public string HeadingFont { get; set; } = "\"Cormorant Garamond\", Georgia, serif";
    public string BodyFont { get; set; } = "\"Inter\", \"Segoe UI\", sans-serif";
    public string ButtonShape { get; set; } = ButtonShapes.Pill;
    public bool EnableAnimations { get; set; } = true;
    public double HeroOverlayOpacity { get; set; } = 0.45;
    public double TourBannerOverlayOpacity { get; set; } = 0.42;
    public string? FilmSectionBg { get; set; }
    public string? AboutSectionBg { get; set; }
    public string? ExperiencesSectionBg { get; set; }
    public string? GallerySectionBg { get; set; }
    public string? FooterBg { get; set; }
    public string? LogoUrl { get; set; }
    public string? FaviconUrl { get; set; }
    public string HeaderVariant { get; set; } = HeaderVariants.Floating;
    public string FooterVariant { get; set; } = FooterVariants.Classic;

    public static HomePageStyleEditorModel FromDto(HomePageStyleDto s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new HomePageStyleEditorModel
        {
            VenueTitle = s.VenueTitle,
            HeaderByline = s.HeaderByline,
            Tagline = s.Tagline,
            PrimaryColor = s.PrimaryColor,
            SecondaryColor = s.SecondaryColor,
            AccentColor = s.AccentColor,
            TextColor = s.TextColor,
            SurfaceWarmColor = s.SurfaceWarmColor,
            ErrorColor = s.ErrorColor,
            HeadingFont = s.HeadingFont,
            BodyFont = s.BodyFont,
            ButtonShape = string.IsNullOrWhiteSpace(s.ButtonShape) ? ButtonShapes.Pill : s.ButtonShape,
            EnableAnimations = s.EnableAnimations,
            HeroOverlayOpacity = s.HeroOverlayOpacity,
            TourBannerOverlayOpacity = s.TourBannerOverlayOpacity,
            FilmSectionBg = s.FilmSectionBg,
            AboutSectionBg = s.AboutSectionBg,
            ExperiencesSectionBg = s.ExperiencesSectionBg,
            GallerySectionBg = s.GallerySectionBg,
            FooterBg = s.FooterBg,
            LogoUrl = s.LogoUrl,
            FaviconUrl = s.FaviconUrl,
            HeaderVariant = string.IsNullOrWhiteSpace(s.HeaderVariant) ? HeaderVariants.Floating : s.HeaderVariant,
            FooterVariant = string.IsNullOrWhiteSpace(s.FooterVariant) ? FooterVariants.Classic : s.FooterVariant
        };
    }

    public HomePageStyleDto ToDto() => new(
        VenueTitle: VenueTitle,
        HeaderByline: HeaderByline,
        Tagline: Tagline,
        PrimaryColor: PrimaryColor,
        SecondaryColor: SecondaryColor,
        AccentColor: AccentColor,
        TextColor: TextColor,
        SurfaceWarmColor: SurfaceWarmColor,
        ErrorColor: ErrorColor,
        HeadingFont: HeadingFont,
        BodyFont: BodyFont,
        ButtonShape: ButtonShape,
        EnableAnimations: EnableAnimations,
        HeroOverlayOpacity: HeroOverlayOpacity,
        TourBannerOverlayOpacity: TourBannerOverlayOpacity,
        FilmSectionBg: NormalizeOptional(FilmSectionBg),
        AboutSectionBg: NormalizeOptional(AboutSectionBg),
        ExperiencesSectionBg: NormalizeOptional(ExperiencesSectionBg),
        GallerySectionBg: NormalizeOptional(GallerySectionBg),
        FooterBg: NormalizeOptional(FooterBg),
        LogoUrl: NormalizeOptional(LogoUrl),
        FaviconUrl: NormalizeOptional(FaviconUrl),
        HeaderVariant: HeaderVariant,
        FooterVariant: FooterVariant);

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class HomeExperienceCardEditorModel
{
    public string Label { get; set; } = string.Empty;
    public string ImageUrl { get; set; } = string.Empty;
    public string AltText { get; set; } = string.Empty;
    public string ObjectPosition { get; set; } = "center center";
    public string? LinkUrl { get; set; }
}

public sealed class HomeGallerySlotEditorModel
{
    public string CategoryLabel { get; set; } = string.Empty;
    public string CaptionHeadline { get; set; } = string.Empty;
    public string ImageUrl { get; set; } = string.Empty;
    public string AltText { get; set; } = string.Empty;
    public string LayoutVariant { get; set; } = "standard";
}

public sealed class HomePageEditorModel
{
    public HomePageStyleEditorModel Style { get; set; } = new();

    // Hero
    public string HeroKicker { get; set; } = string.Empty;
    public string HeroHeadline { get; set; } = string.Empty;
    public string? HeroFormerlyLine { get; set; }
    public string HeroSubheadline { get; set; } = string.Empty;
    public string HeroEventTypesLine { get; set; } = string.Empty;
    public string HeroAddressDisplay { get; set; } = string.Empty;
    public string HeroPrimaryCtaLabel { get; set; } = string.Empty;
    public string HeroPrimaryCtaUrl { get; set; } = "/book-a-tour";
    public string HeroBackgroundImageUrl { get; set; } = string.Empty;
    public string HeroBackgroundImageAlt { get; set; } = string.Empty;

    // Venue Film
    public bool VenueFilmEnabled { get; set; }
    public string VenueFilmPosterImageUrl { get; set; } = string.Empty;
    public string? VenueFilmVideoUrlEn { get; set; }
    public string? VenueFilmVideoUrlEs { get; set; }
    public string VenueFilmEyebrow { get; set; } = string.Empty;
    public string VenueFilmHeadline { get; set; } = string.Empty;
    public string VenueFilmBody { get; set; } = string.Empty;
    public string VenueFilmCtaLabel { get; set; } = string.Empty;
    public string VenueFilmCtaUrl { get; set; } = "/about";

    // About Us
    public string AboutEyebrow { get; set; } = string.Empty;
    public string AboutHeadlinePrefix { get; set; } = string.Empty;
    public string? AboutFormerlyCallout { get; set; }
    public string AboutHeadlineSuffix { get; set; } = string.Empty;
    public string AboutBody { get; set; } = string.Empty;
    public string AboutCtaLabel { get; set; } = string.Empty;
    public string AboutCtaUrl { get; set; } = "/about";
    public string AboutImageUrl { get; set; } = string.Empty;
    public string AboutImageAlt { get; set; } = string.Empty;

    // Experiences
    public string ExperiencesEyebrow { get; set; } = string.Empty;
    public string ExperiencesHeadline { get; set; } = string.Empty;
    public string ExperiencesFooterText { get; set; } = string.Empty;
    public List<HomeExperienceCardEditorModel> ExperienceCards { get; set; } = [];

    // Gallery Preview
    public string GalleryEyebrow { get; set; } = string.Empty;
    public string GalleryHeadline { get; set; } = string.Empty;
    public string GalleryIntro { get; set; } = string.Empty;
    public string GalleryCtaLabel { get; set; } = string.Empty;
    public string GalleryCtaUrl { get; set; } = "/gallery";
    public List<HomeGallerySlotEditorModel> GallerySlots { get; set; } = [];

    // Tour Banner
    public string TourBannerEyebrow { get; set; } = string.Empty;
    public string TourBannerHeadline { get; set; } = string.Empty;
    public string TourBannerBody { get; set; } = string.Empty;
    public string TourBannerCtaLabel { get; set; } = string.Empty;
    public string TourBannerCtaUrl { get; set; } = "/book-a-tour";
    public string TourBannerBackgroundImageUrl { get; set; } = string.Empty;
    public string TourBannerBackgroundImageAlt { get; set; } = string.Empty;

    // Footer
    public string FooterTagline { get; set; } = string.Empty;
    public string FooterDescription { get; set; } = string.Empty;
    public string? FooterLegacyName { get; set; }
    public string? FooterAttributionText { get; set; }

    public static HomePageEditorModel FromResponse(HomePageResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var s = response.Style;
        var c = response.Content;

        return new HomePageEditorModel
        {
            Style = HomePageStyleEditorModel.FromDto(s),
            HeroKicker = c.Hero.Kicker,
            HeroHeadline = c.Hero.Headline,
            HeroFormerlyLine = c.Hero.FormerlyLine,
            HeroSubheadline = c.Hero.Subheadline,
            HeroEventTypesLine = c.Hero.EventTypesLine,
            HeroAddressDisplay = c.Hero.AddressDisplay,
            HeroPrimaryCtaLabel = c.Hero.PrimaryCtaLabel,
            HeroPrimaryCtaUrl = c.Hero.PrimaryCtaUrl,
            HeroBackgroundImageUrl = c.Hero.BackgroundImageUrl,
            HeroBackgroundImageAlt = c.Hero.BackgroundImageAlt,
            VenueFilmEnabled = c.VenueFilm.Enabled,
            VenueFilmPosterImageUrl = c.VenueFilm.PosterImageUrl,
            VenueFilmVideoUrlEn = c.VenueFilm.VideoUrlEn,
            VenueFilmVideoUrlEs = c.VenueFilm.VideoUrlEs,
            VenueFilmEyebrow = c.VenueFilm.Eyebrow,
            VenueFilmHeadline = c.VenueFilm.Headline,
            VenueFilmBody = c.VenueFilm.Body,
            VenueFilmCtaLabel = c.VenueFilm.CtaLabel,
            VenueFilmCtaUrl = c.VenueFilm.CtaUrl,
            AboutEyebrow = c.About.Eyebrow,
            AboutHeadlinePrefix = c.About.HeadlinePrefix,
            AboutFormerlyCallout = c.About.FormerlyCallout,
            AboutHeadlineSuffix = c.About.HeadlineSuffix,
            AboutBody = c.About.Body,
            AboutCtaLabel = c.About.CtaLabel,
            AboutCtaUrl = c.About.CtaUrl,
            AboutImageUrl = c.About.ImageUrl,
            AboutImageAlt = c.About.ImageAlt,
            ExperiencesEyebrow = c.Experiences.Eyebrow,
            ExperiencesHeadline = c.Experiences.Headline,
            ExperiencesFooterText = c.Experiences.FooterText,
            ExperienceCards = c.Experiences.Cards
                .Select(card => new HomeExperienceCardEditorModel
                {
                    Label = card.Label,
                    ImageUrl = card.ImageUrl,
                    AltText = card.AltText,
                    ObjectPosition = card.ObjectPosition,
                    LinkUrl = card.LinkUrl
                })
                .ToList(),
            GalleryEyebrow = c.GalleryPreview.Eyebrow,
            GalleryHeadline = c.GalleryPreview.Headline,
            GalleryIntro = c.GalleryPreview.Intro,
            GalleryCtaLabel = c.GalleryPreview.CtaLabel,
            GalleryCtaUrl = c.GalleryPreview.CtaUrl,
            GallerySlots = c.GalleryPreview.Slots
                .Select(slot => new HomeGallerySlotEditorModel
                {
                    CategoryLabel = slot.CategoryLabel,
                    CaptionHeadline = slot.CaptionHeadline,
                    ImageUrl = slot.ImageUrl,
                    AltText = slot.AltText,
                    LayoutVariant = slot.LayoutVariant
                })
                .ToList(),
            TourBannerEyebrow = c.TourBanner.Eyebrow,
            TourBannerHeadline = c.TourBanner.Headline,
            TourBannerBody = c.TourBanner.Body,
            TourBannerCtaLabel = c.TourBanner.CtaLabel,
            TourBannerCtaUrl = c.TourBanner.CtaUrl,
            TourBannerBackgroundImageUrl = c.TourBanner.BackgroundImageUrl,
            TourBannerBackgroundImageAlt = c.TourBanner.BackgroundImageAlt,
            FooterTagline = c.Footer.Tagline,
            FooterDescription = c.Footer.Description,
            FooterLegacyName = c.Footer.LegacyName,
            FooterAttributionText = c.Footer.AttributionText
        };
    }

    public UpdateHomePageRequest ToUpdateRequest() => new(
        Style: Style.ToDto(),
        Content: new HomePageContentDto(
            Hero: new HomeHeroConfigDto(
                HeroKicker,
                HeroHeadline,
                NormalizeOptional(HeroFormerlyLine),
                HeroSubheadline,
                HeroEventTypesLine,
                HeroAddressDisplay,
                HeroPrimaryCtaLabel,
                HeroPrimaryCtaUrl,
                HeroBackgroundImageUrl,
                HeroBackgroundImageAlt),
            VenueFilm: new HomeVenueFilmConfigDto(
                VenueFilmEnabled,
                VenueFilmPosterImageUrl,
                NormalizeOptional(VenueFilmVideoUrlEn),
                NormalizeOptional(VenueFilmVideoUrlEs),
                VenueFilmEyebrow,
                VenueFilmHeadline,
                VenueFilmBody,
                VenueFilmCtaLabel,
                VenueFilmCtaUrl),
            About: new HomeAboutConfigDto(
                AboutEyebrow,
                AboutHeadlinePrefix,
                NormalizeOptional(AboutFormerlyCallout),
                AboutHeadlineSuffix,
                AboutBody,
                AboutCtaLabel,
                AboutCtaUrl,
                AboutImageUrl,
                AboutImageAlt),
            Experiences: new HomeExperiencesConfigDto(
                ExperiencesEyebrow,
                ExperiencesHeadline,
                ExperiencesFooterText,
                ExperienceCards
                    .Select(c => new HomeExperienceCardDto(
                        c.Label,
                        c.ImageUrl,
                        c.AltText,
                        string.IsNullOrWhiteSpace(c.ObjectPosition) ? "center center" : c.ObjectPosition,
                        NormalizeOptional(c.LinkUrl)))
                    .ToList()),
            GalleryPreview: new HomeGalleryPreviewConfigDto(
                GalleryEyebrow,
                GalleryHeadline,
                GalleryIntro,
                GalleryCtaLabel,
                GalleryCtaUrl,
                GallerySlots
                    .Select(s => new HomeGallerySlotDto(
                        s.CategoryLabel,
                        s.CaptionHeadline,
                        s.ImageUrl,
                        s.AltText,
                        string.IsNullOrWhiteSpace(s.LayoutVariant) ? "standard" : s.LayoutVariant))
                    .ToList()),
            TourBanner: new HomeTourBannerConfigDto(
                TourBannerEyebrow,
                TourBannerHeadline,
                TourBannerBody,
                TourBannerCtaLabel,
                TourBannerCtaUrl,
                TourBannerBackgroundImageUrl,
                TourBannerBackgroundImageAlt),
            Footer: new HomeFooterConfigDto(
                FooterTagline,
                FooterDescription,
                NormalizeOptional(FooterLegacyName),
                NormalizeOptional(FooterAttributionText))));

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
