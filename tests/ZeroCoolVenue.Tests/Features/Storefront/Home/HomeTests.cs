using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Storefront.Home;

public sealed class HomeTests : TestContext
{
    private static TenantThemeSnapshot CreateOasisTheme() => new(
        VenueName: "Oasis Grand Hall",
        Tagline: "Where Milestones Become Masterpieces.",
        PrimaryColor: "#093d2f",
        SecondaryColor: "#faf7f2",
        AccentColor: "#a98754",
        TextColor: "#000000",
        HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
        BodyFont: "\"Inter\", \"Segoe UI\", sans-serif");

    private static HomePageResponse CreateOasisHomePage(
        bool venueFilmEnabled = true,
        string? videoUrlEn = null,
        string? videoUrlEs = null,
        IReadOnlyList<HomeExperienceCardDto>? experienceCards = null,
        IReadOnlyList<HomeGallerySlotDto>? gallerySlots = null) => new(
            TenantId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
            TenantSlug: "oasis-grand-hall",
            ContactPhone: "(405) 506-0289",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            Style: new HomePageStyleDto(
                VenueTitle: "Oasis Grand Hall",
                HeaderByline: "Luxury Wedding and Event Venue",
                Tagline: "Where Milestones Become Masterpieces.",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                SurfaceWarmColor: "#f4ede3",
                ErrorColor: "#600a0a",
                HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
                BodyFont: "\"Inter\", \"Segoe UI\", sans-serif",
                ButtonShape: ButtonShapes.Pill,
                EnableAnimations: true,
                HeroOverlayOpacity: 0.45,
                TourBannerOverlayOpacity: 0.42),
            Content: new HomePageContentDto(
                Hero: new HomeHeroConfigDto(
                    Kicker: "Luxury Venue in Oklahoma City",
                    Headline: "Oasis Grand Hall",
                    FormerlyLine: "Formerly Northwest Event Center",
                    Subheadline: "Where Milestones Become Masterpieces.",
                    EventTypesLine: "Weddings | Grads | Quinceaneras | Private Events | Corporate Events",
                    AddressDisplay: "6009 Northwest Expy | Oklahoma City, OK 73132",
                    PrimaryCtaLabel: "Reserve Your Private Tour",
                    PrimaryCtaUrl: "/book-a-tour",
                    BackgroundImageUrl: "/uploads/tenants/oasis-grand-hall/homepage/home-hero-reception.png",
                    BackgroundImageAlt: "A candlelit reception setup inside Oasis Grand Hall"),
                VenueFilm: new HomeVenueFilmConfigDto(
                    Enabled: venueFilmEnabled,
                    PosterImageUrl: "/uploads/tenants/oasis-grand-hall/homepage/home-hero-reception.png",
                    VideoUrlEn: videoUrlEn,
                    VideoUrlEs: videoUrlEs,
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
                    Body: "For weddings, quinceaneras, private parties, and corporate gatherings, Oasis Grand Hall offers elevated surroundings.",
                    CtaLabel: "Learn More",
                    CtaUrl: "/about",
                    ImageUrl: "/uploads/tenants/oasis-grand-hall/homepage/home-about-rings.jpg",
                    ImageAlt: "Two hands holding wedding rings"),
                Experiences: new HomeExperiencesConfigDto(
                    Eyebrow: "Experiences",
                    Headline: "What you can do...",
                    FooterText: "and more!",
                    Cards: experienceCards ??
                    [
                        new HomeExperienceCardDto("Weddings", "/uploads/tenants/oasis-grand-hall/homepage/experience-weddings.jpg", "Weddings"),
                        new HomeExperienceCardDto("Quinceaneras", "/uploads/tenants/oasis-grand-hall/homepage/quinceanera-essentials.png", "Quinceaneras", "center 32%"),
                        new HomeExperienceCardDto("Nikkah", "/uploads/tenants/oasis-grand-hall/homepage/nikkah-inspo.jpeg", "Nikkah", "center 38%"),
                        new HomeExperienceCardDto("Graduations", "/uploads/tenants/oasis-grand-hall/homepage/both-rooms-daylight-reception.png", "Graduations"),
                        new HomeExperienceCardDto("Birthdays", "/uploads/tenants/oasis-grand-hall/homepage/gallery-black-blue-banquet.png", "Birthdays"),
                        new HomeExperienceCardDto("Baby Showers", "/uploads/tenants/oasis-grand-hall/homepage/bridal-suite.png", "Baby Showers"),
                        new HomeExperienceCardDto("Corporate Events", "/uploads/tenants/oasis-grand-hall/homepage/rock-garden-room-new.png", "Corporate Events")
                    ]),
                GalleryPreview: new HomeGalleryPreviewConfigDto(
                    Eyebrow: "Gallery",
                    Headline: "Curated Glimpses of the Atmosphere.",
                    Intro: "A first look at the spaces, details, and moments.",
                    CtaLabel: "Explore the Full Gallery",
                    CtaUrl: "/gallery",
                    Slots: gallerySlots ??
                    [
                        new HomeGallerySlotDto("Reception Atmosphere", "Unforgettable first impressions.", "/uploads/tenants/oasis-grand-hall/homepage/both-rooms-daylight-reception.png", "Reception", "hero"),
                        new HomeGallerySlotDto("Ceremonies", "Warm ceremony settings.", "/uploads/tenants/oasis-grand-hall/homepage/both-rooms-fireplace-ceremony.png", "Ceremony", "ceremony"),
                        new HomeGallerySlotDto("Bridal Suite", "Quiet, polished spaces.", "/uploads/tenants/oasis-grand-hall/homepage/bridal-suite.png", "Suite", "suite"),
                        new HomeGallerySlotDto("Venue Spaces", "Open, airy layouts.", "/uploads/tenants/oasis-grand-hall/homepage/home-hero-reception.png", "Spaces", "space"),
                        new HomeGallerySlotDto("Decor & Details", "Layers of detail.", "/uploads/tenants/oasis-grand-hall/homepage/rock-garden-room-new.png", "Details", "details"),
                        new HomeGallerySlotDto("Banquet Styling", "Bold color palettes.", "/uploads/tenants/oasis-grand-hall/homepage/gallery-black-blue-banquet.png", "Banquet", "standard")
                    ]),
                TourBanner: new HomeTourBannerConfigDto(
                    Eyebrow: "Tour",
                    Headline: "Walk the venue and picture your celebration here.",
                    Body: "See the room flow, the photo moments, and the setting.",
                    CtaLabel: "Book a Tour",
                    CtaUrl: "/book-a-tour",
                    BackgroundImageUrl: "/uploads/tenants/oasis-grand-hall/homepage/tour-banner.jpg",
                    BackgroundImageAlt: "Private tour tablescape"),
                Footer: new HomeFooterConfigDto(
                    Tagline: "Where Milestones Become Masterpieces.",
                    Description: "An elegant Oklahoma City venue.",
                    LegacyName: "Formerly Northwest Event Center",
                    AttributionText: "Powered by ZeroCoolVenue")));

    private void RegisterServices(HomePageResult<HomePageResponse> homeResult, TenantThemeSnapshot? theme = null)
    {
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(homeResult);

        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(theme ?? CreateOasisTheme());

        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not seeded"));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(catalogService);
    }

    [Fact]
    public void Home_WhenHomePageLoads_RendersAllSixLuxuryEditorialBands()
    {
        // Arrange
        RegisterServices(HomePageResult.Ok(CreateOasisHomePage()));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert - Band 1: Hero
        var hero = cut.Find("section.home-hero");
        cut.Find("section.home-hero h1").TextContent.Trim().Should().Be("Oasis Grand Hall");
        hero.TextContent.Should().Contain("Luxury Venue in Oklahoma City");
        hero.TextContent.Should().Contain("Formerly Northwest Event Center");
        hero.TextContent.Should().Contain("Where Milestones Become Masterpieces.");
        hero.TextContent.Should().Contain("Weddings | Grads | Quinceaneras | Private Events | Corporate Events");
        cut.Find("section.home-hero a[href^='https://www.google.com/maps/search/?api=1&query=']").TextContent.Should().Contain("6009 Northwest Expy");
        cut.Find("section.home-hero a[href='/book-a-tour']").TextContent.Trim().Should().Be("Reserve Your Private Tour");

        // Assert - Band 2: Venue Film
        var film = cut.Find("section.home-film");
        film.TextContent.Should().Contain("Celebrate at Oasis");
        film.TextContent.Should().Contain("Your Moment. Your Oasis.");

        // Assert - Band 3: About Us
        var about = cut.Find("section.home-about");
        about.TextContent.Should().Contain("About Us");
        cut.Find("section.home-about .about-formerly").TextContent.Trim().Should().Be("Formerly Northwest Event Center");
        cut.Find("section.home-about a[href='/about']").TextContent.Trim().Should().Contain("Learn More");

        // Assert - Band 4: Experiences Mosaic
        var experienceCards = cut.FindAll("section.home-experiences .experience-card").ToList();
        experienceCards.Should().HaveCount(7);
        experienceCards[0].ClassList.Should().Contain("experience-card--featured");
        cut.Find("section.home-experiences").TextContent.Should().Contain("and more!");

        // Assert - Band 5: Gallery Bento
        var galleryCards = cut.FindAll("section.home-gallery .gallery-card").ToList();
        galleryCards.Should().HaveCount(6);
        cut.Find("section.home-gallery a[href='/gallery']").TextContent.Trim().Should().Be("Explore the Full Gallery");

        // Assert - Band 6: Tour Banner
        var tourBanner = cut.Find("section.home-tour-banner");
        tourBanner.TextContent.Should().Contain("Walk the venue and picture your celebration here.");
        cut.Find("section.home-tour-banner a[href='/book-a-tour']").TextContent.Trim().Should().Be("Book a Tour");
    }

    [Fact]
    public void Home_WhenVenueFilmDisabled_OmitsVenueFilmSectionAndRendersRemainingBands()
    {
        // Arrange
        RegisterServices(HomePageResult.Ok(CreateOasisHomePage(venueFilmEnabled: false)));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        cut.FindAll("section.home-film").Should().BeEmpty();
        cut.Find("section.home-hero").Should().NotBeNull();
        cut.Find("section.home-about").Should().NotBeNull();
        cut.Find("section.home-experiences").Should().NotBeNull();
        cut.Find("section.home-gallery").Should().NotBeNull();
        cut.Find("section.home-tour-banner").Should().NotBeNull();
    }

    [Fact]
    public void Home_WhenVenueFilmHasVideoUrl_RendersVideoElementAndControls()
    {
        // Arrange
        RegisterServices(HomePageResult.Ok(CreateOasisHomePage(
            venueFilmEnabled: true,
            videoUrlEn: "/uploads/tenants/oasis-grand-hall/homepage/film-en.mp4",
            videoUrlEs: "/uploads/tenants/oasis-grand-hall/homepage/film-es.mp4")));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        var video = cut.Find("section.home-film video.film-video");
        video.HasAttribute("muted").Should().BeTrue();
        video.HasAttribute("playsinline").Should().BeTrue();
        video.GetAttribute("poster").Should().Contain("home-hero-reception.png");
        cut.Find("section.home-film source").GetAttribute("src").Should().Be("/uploads/tenants/oasis-grand-hall/homepage/film-en.mp4");
        cut.Find("section.home-film button[data-video-mute-toggle]").Should().NotBeNull();
        cut.Find("section.home-film button[data-video-play-toggle]").Should().NotBeNull();
        cut.FindAll("section.home-film button[data-video-lang]").Should().HaveCount(2);
    }

    [Fact]
    public void Home_WhenExperienceCardsAndGallerySlotsConfigured_AppliesFocalPointsLinksAndVariants()
    {
        // Arrange
        var cards = new List<HomeExperienceCardDto>
        {
            new("Weddings", "/uploads/weddings.jpg", "Weddings", "center 25%", "/weddings-events"),
            new("Quinceaneras", "/uploads/quince.png", "Quinceaneras", "center 32%")
        };
        var slots = new List<HomeGallerySlotDto>
        {
            new("Reception", "First impressions", "/uploads/hero.png", "Hero", "hero"),
            new("Decor", "Refined details", "/uploads/details.png", "Details", "details")
        };

        RegisterServices(HomePageResult.Ok(CreateOasisHomePage(
            experienceCards: cards,
            gallerySlots: slots)));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        var firstExperienceImg = cut.Find("section.home-experiences a.experience-card[href='/weddings-events'] img");
        firstExperienceImg.GetAttribute("style").Should().Contain("object-position: center 25%");

        var galleryCards = cut.FindAll("section.home-gallery .gallery-card").ToList();
        galleryCards[0].ClassList.Should().Contain("gallery-card--hero");
        galleryCards[0].QuerySelector("img")!.GetAttribute("loading").Should().Be("lazy");
        galleryCards[1].ClassList.Should().Contain("gallery-card--details");
    }

    [Fact]
    public void Home_WhenHomePageServiceFails_FallsBackToTenantThemeHero()
    {
        // Arrange
        RegisterServices(HomePageResult.Fail<HomePageResponse>(404, "Not configured"));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        cut.Find("h1").TextContent.Trim().Should().Be("Oasis Grand Hall");
        cut.Markup.Should().Contain("Where Milestones Become Masterpieces.");
        cut.Find("a[href='/book-a-tour']").TextContent.Trim().Should().Contain("Book a Tour");
    }

    [Fact]
    public void Home_WhenVenueFilmHasReferenceVideo_RendersVideoStackedAboveCelebrateAtOasisCopy()
    {
        // Arrange
        RegisterServices(HomePageResult.Ok(CreateOasisHomePage(
            venueFilmEnabled: true,
            videoUrlEn: "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4")));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        var inner = cut.Find("section.home-film .home-film__inner");
        inner.Children.Should().HaveCount(2);
        inner.Children[0].ClassList.Should().Contain("home-film__media");
        inner.Children[1].ClassList.Should().Contain("home-film__copy");

        var video = inner.Children[0].QuerySelector("video.film-video");
        video.Should().NotBeNull();
        video!.QuerySelector("source")!.GetAttribute("src")
            .Should().Be("/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4");
        inner.Children[0].QuerySelector("button.film-play[data-video-play-toggle]").Should().NotBeNull();
        inner.Children[0].QuerySelector("button.film-sound[data-video-mute-toggle]").Should().NotBeNull();
        inner.Children[1].TextContent.Should().Contain("Celebrate at Oasis");
        inner.Children[1].TextContent.Should().Contain("Your Moment. Your Oasis.");
    }

    [Fact]
    public void HomePageEditorPresets_ValidateVideoUpload_AcceptsValidMp4AndRejectsInvalidMimeOrOversized()
    {
        // Arrange & Act
        var validMp4 = HomePageEditorPresets.ValidateVideoUpload("oasis-grand-hall-en.mp4", "video/mp4", 12 * 1024 * 1024);
        var validWebm = HomePageEditorPresets.ValidateVideoUpload("commercial.webm", "video/webm", 1024);
        var invalidMime = HomePageEditorPresets.ValidateVideoUpload("clip.mov", "video/quicktime", 1024);
        var oversized = HomePageEditorPresets.ValidateVideoUpload("huge.mp4", "video/mp4", 51 * 1024 * 1024);
        var empty = HomePageEditorPresets.ValidateVideoUpload("empty.mp4", "video/mp4", 0);

        // Assert
        validMp4.Should().BeNull();
        validWebm.Should().BeNull();
        invalidMime.Should().NotBeNullOrWhiteSpace();
        oversized.Should().NotBeNullOrWhiteSpace();
        empty.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Home_WhenVenueFilmHasVideoUrl_RendersDirectSrcAutoplayMutedLoopPlaysinlineAndPreloadAuto()
    {
        // Arrange
        const string videoUrlEn = "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4";
        RegisterServices(HomePageResult.Ok(CreateOasisHomePage(
            venueFilmEnabled: true,
            videoUrlEn: videoUrlEn)));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        var video = cut.Find("section.home-film video.film-video");
        video.GetAttribute("src").Should().Be(videoUrlEn);
        video.HasAttribute("autoplay").Should().BeTrue();
        video.HasAttribute("muted").Should().BeTrue();
        video.HasAttribute("loop").Should().BeTrue();
        video.HasAttribute("playsinline").Should().BeTrue();
        video.GetAttribute("preload").Should().Be("auto");

        var source = video.QuerySelector("source");
        source.Should().NotBeNull();
        source!.GetAttribute("src").Should().Be(videoUrlEn);
        source.GetAttribute("type").Should().Be("video/mp4");
    }

    [Fact]
    public void Home_WhenVenueFilmHasVideoUrl_RendersSoundOffIconLabelAndJsTogglesSoundIcons()
    {
        // Arrange
        const string videoUrlEn = "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4";
        RegisterServices(HomePageResult.Ok(CreateOasisHomePage(
            venueFilmEnabled: true,
            videoUrlEn: videoUrlEn)));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        var muteBtn = cut.Find("section.home-film button.film-sound[data-video-mute-toggle]");
        var label = muteBtn.QuerySelector("span[data-video-mute-label]");
        label.Should().NotBeNull();
        label!.TextContent.Trim().Should().Be("\U0001F507 Sound off");

        var jsPath = Path.Combine(FindRepoRoot(), "src", "ZeroCoolVenue.Shared.UI", "wwwroot", "js", "home-effects.js");
        File.Exists(jsPath).Should().BeTrue();
        var js = File.ReadAllText(jsPath);
        js.Should().Contain("[data-video-mute-label]");
        js.Should().Contain("\U0001F507 Sound off");
        js.Should().Contain("\U0001F50A Sound on");
    }

    [Fact]
    public void Home_Band6TourBannerCta_UsesBtnLuxuryWithoutGoldModifier()
    {
        // Arrange
        RegisterServices(HomePageResult.Ok(CreateOasisHomePage()));

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        var bottomCta = cut.Find("section.home-tour-banner a[href='/book-a-tour']");
        bottomCta.ClassList.Should().Contain("btn-luxury");
        bottomCta.ClassList.Should().NotContain("btn-luxury--gold");
    }

    [Fact]
    public void HomeStyles_UseWhiteKickerColorAndUppercaseHeroEvents()
    {
        // Arrange
        var cssPath = Path.Combine(FindRepoRoot(), "src", "ZeroCoolVenue.Shared.UI", "Features", "Storefront", "Home", "HomeHero.razor.css");
        File.Exists(cssPath).Should().BeTrue();

        // Act
        var css = File.ReadAllText(cssPath);

        // Assert
        css.Should().Contain(".hero-kicker");
        css.Should().Contain("color: #ffffffe0;");
        css.Should().MatchRegex(@"\.hero-events\s*\{[^}]*text-transform:\s*uppercase;");
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "ZeroCoolVenue.sln"))
                || Directory.Exists(Path.Combine(current.FullName, "src", "ZeroCoolVenue.Shared.UI")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
