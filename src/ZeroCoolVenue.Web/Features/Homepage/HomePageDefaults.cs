using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Homepage;

public sealed record SeedHomepageMediaDescriptor(
    string FileName,
    string Title,
    string AltText,
    int SortOrder);

public static class HomePageDefaults
{
    public const string OasisMediaBaseUrl = "/uploads/tenants/oasis-grand-hall/homepage";
    public const string OasisDefaultFilmFileName = "oasis-grand-hall-en.mp4";
    public const string OasisDefaultFilmUrl = $"{OasisMediaBaseUrl}/{OasisDefaultFilmFileName}";

    public static readonly IReadOnlyList<SeedHomepageMediaDescriptor> OasisSeedMedia =
    [
        new("home-hero-reception.png", "Candlelit Reception Hero", "A candlelit reception setup inside Oasis Grand Hall", 1),
        new("home-about-rings.jpg", "Wedding Rings Detail", "Two hands holding wedding rings above a soft neutral background", 2),
        new("experience-weddings.jpg", "Wedding Reception Inspiration", "Wedding reception inspiration", 3),
        new("quinceanera-essentials.png", "Quinceanera Celebration", "Quinceanera celebration inspiration", 4),
        new("nikkah-inspo.jpeg", "Nikkah Signing Celebration", "Nikkah signing celebration inspiration", 5),
        new("both-rooms-daylight-reception.png", "Daylight Reception Atmosphere", "Daylight reception styling inside Oasis Grand Hall", 6),
        new("both-rooms-fireplace-ceremony.png", "Fireplace Ceremony Setting", "Ceremony seating arranged beside the fireplace at Oasis Grand Hall", 7),
        new("bridal-suite.png", "Bridal Suite", "Bridal suite at Oasis Grand Hall with mirrors and getting-ready space", 8),
        new("rock-garden-room-new.png", "Decor & Head Table Details", "Decorated event room at Oasis Grand Hall with draping and head table", 9),
        new("gallery-black-blue-banquet.png", "Banquet Styling", "Banquet setup at Oasis Grand Hall with royal blue accents and illuminated marquee letters", 10),
        new("tour-banner.jpg", "Private Tour Banner", "Romantic floral tablescape prepared for a venue tour", 11),
        new("grooms-room.png", "Groom's Room", "Rustic groom's room lounge with bar seating, sofa, and warm lighting", 12),
        new("fireside-room.png", "Fireside Room", "Fireside Room with rustic stone walls, wood flooring, white drapery, and a tall central fireplace", 13),
        new("intimate-gathering-space-room.jpg", "Intimate Gathering Space", "Intimate gathering space with open floor area, soft neutral walls, and a bar setup along the back wall", 14)
    ];

    public static TenantThemeConfig CreateOasisThemeConfig() => new(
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
        TourBannerOverlayOpacity: 0.42);

    public static HomePageContentDto CreateOasisContent() => new(
        Hero: new HomeHeroConfigDto(
            Kicker: "Luxury Venue in Oklahoma City",
            Headline: "Oasis Grand Hall",
            FormerlyLine: "Formerly Northwest Event Center",
            Subheadline: "Where Milestones Become Masterpieces.",
            EventTypesLine: "Weddings | Grads | Quinceaneras | Private Events | Corporate Events",
            AddressDisplay: "6009 Northwest Expy | Oklahoma City, OK 73132",
            PrimaryCtaLabel: "Reserve Your Private Tour",
            PrimaryCtaUrl: "/book-a-tour",
            BackgroundImageUrl: $"{OasisMediaBaseUrl}/home-hero-reception.png",
            BackgroundImageAlt: "A candlelit reception setup inside Oasis Grand Hall"),
        VenueFilm: new HomeVenueFilmConfigDto(
            Enabled: true,
            PosterImageUrl: $"{OasisMediaBaseUrl}/home-hero-reception.png",
            VideoUrlEn: OasisDefaultFilmUrl,
            VideoUrlEs: null,
            Eyebrow: "Celebrate at Oasis",
            Headline: "Your Moment. Your Oasis.",
            Body: "A setting made for celebrations worth remembering.",
            CtaLabel: "Explore the Venue",
            CtaUrl: "/about"),
        About: new HomeAboutConfigDto(
            Eyebrow: "About Us",
            HeadlinePrefix: "Oasis Grand Hall",
            FormerlyCallout: "Formerly Northwest Event Center",
            HeadlineSuffix: "reimagined with a refined point of view.",
            Body: "For weddings, quinceaneras, private parties, and corporate gatherings, Oasis Grand Hall offers elevated surroundings and gracious hospitality in a setting that feels seamless, personal, and memorable.",
            CtaLabel: "Learn More",
            CtaUrl: "/about",
            ImageUrl: $"{OasisMediaBaseUrl}/home-about-rings.jpg",
            ImageAlt: "Two hands holding wedding rings above a soft neutral background"),
        Experiences: new HomeExperiencesConfigDto(
            Eyebrow: "Experiences",
            Headline: "What you can do...",
            FooterText: "and more!",
            Cards:
            [
                new HomeExperienceCardDto("Weddings", $"{OasisMediaBaseUrl}/experience-weddings.jpg", "Wedding reception inspiration"),
                new HomeExperienceCardDto("Quinceaneras", $"{OasisMediaBaseUrl}/quinceanera-essentials.png", "Quinceanera celebration inspiration", "center 32%"),
                new HomeExperienceCardDto("Nikkah", $"{OasisMediaBaseUrl}/nikkah-inspo.jpeg", "Nikkah signing celebration inspiration", "center 38%"),
                new HomeExperienceCardDto("Graduations", $"{OasisMediaBaseUrl}/both-rooms-daylight-reception.png", "Graduation celebration setup inside Oasis Grand Hall"),
                new HomeExperienceCardDto("Birthdays", $"{OasisMediaBaseUrl}/gallery-black-blue-banquet.png", "Milestone birthday banquet styling inside Oasis Grand Hall"),
                new HomeExperienceCardDto("Baby Showers", $"{OasisMediaBaseUrl}/bridal-suite.png", "Intimate shower lounge and suite styling inside Oasis Grand Hall"),
                new HomeExperienceCardDto("Corporate Events", $"{OasisMediaBaseUrl}/rock-garden-room-new.png", "Corporate event room setup inside Oasis Grand Hall")
            ]),
        GalleryPreview: new HomeGalleryPreviewConfigDto(
            Eyebrow: "Gallery",
            Headline: "Curated Glimpses of the Atmosphere.",
            Intro: "A first look at the spaces, details, and moments that make Oasis Grand Hall feel unforgettable.",
            CtaLabel: "Explore the Full Gallery",
            CtaUrl: "/gallery",
            Slots:
            [
                new HomeGallerySlotDto("Reception Atmosphere", "A room designed for unforgettable first impressions.", $"{OasisMediaBaseUrl}/both-rooms-daylight-reception.png", "Daylight reception styling inside Oasis Grand Hall", "hero"),
                new HomeGallerySlotDto("Ceremonies", "Warm ceremony settings with graceful room flow.", $"{OasisMediaBaseUrl}/both-rooms-fireplace-ceremony.png", "Ceremony seating arranged beside the fireplace at Oasis Grand Hall", "ceremony"),
                new HomeGallerySlotDto("Bridal Suite", "Quiet, polished spaces for every getting-ready moment.", $"{OasisMediaBaseUrl}/bridal-suite.png", "Bridal suite at Oasis Grand Hall with mirrors and getting-ready space", "suite"),
                new HomeGallerySlotDto("Venue Spaces", "Open, airy layouts that photograph beautifully.", $"{OasisMediaBaseUrl}/home-hero-reception.png", "A candlelit reception setup inside Oasis Grand Hall", "space"),
                new HomeGallerySlotDto("Decor & Details", "Layers of detail that elevate the atmosphere.", $"{OasisMediaBaseUrl}/rock-garden-room-new.png", "Decorated event room at Oasis Grand Hall with draping and head table", "details"),
                new HomeGallerySlotDto("Banquet Styling", "Bold color palettes and statement staging for milestone celebrations.", $"{OasisMediaBaseUrl}/gallery-black-blue-banquet.png", "Banquet setup at Oasis Grand Hall with royal blue accents and illuminated marquee letters", "standard")
            ]),
        TourBanner: new HomeTourBannerConfigDto(
            Eyebrow: "Tour",
            Headline: "Walk the venue and picture your celebration here.",
            Body: "See the room flow, the photo moments, and the setting that makes Oasis Grand Hall feel elevated in person.",
            CtaLabel: "Book a Tour",
            CtaUrl: "/book-a-tour",
            BackgroundImageUrl: $"{OasisMediaBaseUrl}/tour-banner.jpg",
            BackgroundImageAlt: "Romantic floral tablescape prepared for a private tour"),
        Footer: new HomeFooterConfigDto(
            Tagline: "Where Milestones Become Masterpieces.",
            Description: "An elegant Oklahoma City venue for weddings, quinceaneras, private events, corporate gatherings, and unforgettable celebrations.",
            LegacyName: "Formerly Northwest Event Center",
            AttributionText: "Powered by ZeroCoolVenue"));

    public static HomePageContentDto CreateFallbackContentForTenant(Tenant tenant, TenantThemeConfig theme)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(theme);

        var addressDisplay = string.IsNullOrWhiteSpace(tenant.AddressLine)
            ? tenant.CityStateZip
            : string.IsNullOrWhiteSpace(tenant.CityStateZip)
                ? tenant.AddressLine
                : $"{tenant.AddressLine} | {tenant.CityStateZip}";

        return new HomePageContentDto(
            Hero: new HomeHeroConfigDto(
                Kicker: theme.HeaderByline,
                Headline: tenant.Name,
                FormerlyLine: null,
                Subheadline: theme.Tagline,
                EventTypesLine: "Weddings | Private Events | Corporate Gatherings",
                AddressDisplay: addressDisplay,
                PrimaryCtaLabel: "Reserve Your Private Tour",
                PrimaryCtaUrl: "/book-a-tour",
                BackgroundImageUrl: string.Empty,
                BackgroundImageAlt: $"{tenant.Name} hero image"),
            VenueFilm: new HomeVenueFilmConfigDto(
                Enabled: false,
                PosterImageUrl: string.Empty,
                VideoUrlEn: null,
                VideoUrlEs: null,
                Eyebrow: "Venue Film",
                Headline: $"Experience {tenant.Name}",
                Body: "A setting crafted for unforgettable celebrations.",
                CtaLabel: "Explore the Venue",
                CtaUrl: "/about"),
            About: new HomeAboutConfigDto(
                Eyebrow: "About Us",
                HeadlinePrefix: tenant.Name,
                FormerlyCallout: null,
                HeadlineSuffix: "crafted for memorable celebrations.",
                Body: $"{tenant.Name} blends timeless architecture with gracious hospitality for weddings, galas, and private gatherings.",
                CtaLabel: "Learn More",
                CtaUrl: "/about",
                ImageUrl: string.Empty,
                ImageAlt: $"Inside {tenant.Name}"),
            Experiences: new HomeExperiencesConfigDto(
                Eyebrow: "Experiences",
                Headline: "What you can do...",
                FooterText: "and more!",
                Cards: []),
            GalleryPreview: new HomeGalleryPreviewConfigDto(
                Eyebrow: "Gallery",
                Headline: "Curated Glimpses of the Atmosphere.",
                Intro: $"Explore spaces and celebrations hosted at {tenant.Name}.",
                CtaLabel: "Explore the Full Gallery",
                CtaUrl: "/gallery",
                Slots: []),
            TourBanner: new HomeTourBannerConfigDto(
                Eyebrow: "Tour",
                Headline: "Walk the venue and picture your celebration here.",
                Body: $"Schedule a private tour to experience {tenant.Name} in person.",
                CtaLabel: "Book a Tour",
                CtaUrl: "/book-a-tour",
                BackgroundImageUrl: string.Empty,
                BackgroundImageAlt: $"{tenant.Name} private tour"),
            Footer: new HomeFooterConfigDto(
                Tagline: theme.Tagline,
                Description: $"An event venue for weddings, private celebrations, and corporate gatherings at {tenant.Name}.",
                LegacyName: null,
                AttributionText: "Powered by ZeroCoolVenue"));
    }
}
