using FluentAssertions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Web.Features.Localization;

namespace ZeroCoolVenue.Tests.Features.Localization;

public sealed class LocalizationFallbackAndMergerTests
{
    private static readonly IReadOnlyList<SupportedLanguageDto> DefaultCatalog =
    [
        new(Guid.NewGuid(), "en-US", null, "English (US)", "English", "", true, true, 0),
        new(Guid.NewGuid(), "es-US", null, "Spanish (US)", "Español", "es", false, true, 1),
        new(Guid.NewGuid(), "bn", null, "Bengali", "বাংলা", "bn", false, true, 2),
        new(Guid.NewGuid(), "ne", null, "Nepali", "नेपाली", "ne", false, true, 3),
        new(Guid.NewGuid(), "es-HN", "es-US", "Spanish (Honduras)", "Español (Honduras)", "es-hn", false, true, 4)
    ];

    [Fact]
    public void BuildChain_ForRegionalVariantWithParent_WalksParentThenEnglish()
    {
        // Act
        var chain = LocalizationFallbackResolver.BuildChain("es-HN", DefaultCatalog);

        // Assert
        chain.Should().Equal("es-HN", "es-US", "en-US");
    }

    [Fact]
    public void BuildChain_ForRegionalCodeWithoutExplicitParent_FallsBackToMatchingPrimarySubtagThenEnglish()
    {
        // Arrange
        var catalog = new List<SupportedLanguageDto>(DefaultCatalog)
        {
            new(Guid.NewGuid(), "es-GT", null, "Spanish (Guatemala)", "Español (Guatemala)", "es-gt", false, true, 5)
        };

        // Act
        var chain = LocalizationFallbackResolver.BuildChain("es-GT", catalog);

        // Assert
        chain.Should().Equal("es-GT", "es-US", "en-US");
    }

    [Fact]
    public void BuildChain_WithCyclicParentsOrInactiveLanguage_TerminatesSafelyAtEnglish()
    {
        // Arrange
        var cyclicCatalog = new List<SupportedLanguageDto>
        {
            new(Guid.NewGuid(), "en-US", null, "English (US)", "English", "", true, true, 0),
            new(Guid.NewGuid(), "es-A", "es-B", "A", "A", "es-a", false, true, 1),
            new(Guid.NewGuid(), "es-B", "es-A", "B", "B", "es-b", false, true, 2),
            new(Guid.NewGuid(), "fr-FR", null, "French", "Français", "fr", false, false, 3)
        };

        // Act
        var cyclicChain = LocalizationFallbackResolver.BuildChain("es-A", cyclicCatalog);
        var inactiveChain = LocalizationFallbackResolver.BuildChain("fr-FR", cyclicCatalog);

        // Assert
        cyclicChain.Should().Equal("es-A", "es-B", "en-US");
        inactiveChain.Should().Equal("en-US");
    }

    [Fact]
    public void MergeCmsPage_RegionalChain_OverlaysTranslatedFieldsAndFallsBackWithoutBlanks()
    {
        // Arrange
        var englishPage = new PublicCmsPageResponse(
            Id: Guid.NewGuid(),
            Slug: "about",
            Title: "About Us",
            MetaDescription: "English meta",
            IsBuiltIn: true,
            IsPreview: false,
            Blocks:
            [
                new CmsBlockDto(
                    Id: "b1",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Welcome",
                    Heading: "Our Story",
                    Body: "English story body",
                    MediaUrl: "/img/hero.jpg",
                    MediaAlt: "Hero photo",
                    CtaLabel: "Book a Tour",
                    CtaHref: "/book-a-tour",
                    Items: [new CmsBlockItemDto("Item 1", "Item 1 body", "/img/i1.jpg", "Item 1 alt", "Learn More", "/learn", "New")]),
                new CmsBlockDto(
                    Id: "b2",
                    Type: CmsBlockTypes.RichText,
                    SortOrder: 1,
                    Heading: "Our Team",
                    Body: "English team body")
            ],
            PublishedAtUtc: DateTimeOffset.UtcNow);

        var esUsOverlay = new CmsPageTranslationPayload(
            Title: "Sobre Nosotros",
            MetaDescription: "Meta en español",
            Blocks:
            [
                new CmsBlockTranslationDto(
                    BlockId: "b1",
                    Heading: "Nuestra Historia",
                    CtaLabel: "Reservar un Recorrido",
                    Items: [new CmsBlockItemTranslationDto(0, Heading: "Elemento 1")]),
                new CmsBlockTranslationDto(
                    BlockId: "b2",
                    Heading: "Nuestro Equipo")
            ]);

        var esHnOverlay = new CmsPageTranslationPayload(
            Title: null,
            MetaDescription: "   ",
            Blocks:
            [
                new CmsBlockTranslationDto(BlockId: "b1", Heading: "Nuestra Historia Catracha"),
                new CmsBlockTranslationDto(BlockId: "b2", Heading: "")
            ]);

        // Act (least-specific to most-specific)
        var resolved = LocalizationContentMerger.MergeCmsPage(englishPage, [esUsOverlay, esHnOverlay]);

        // Assert
        resolved.Title.Should().Be("Sobre Nosotros");
        resolved.MetaDescription.Should().Be("Meta en español");
        resolved.Blocks.Should().HaveCount(2);
        resolved.Blocks[0].Heading.Should().Be("Nuestra Historia Catracha");
        resolved.Blocks[0].Body.Should().Be("English story body");
        resolved.Blocks[0].MediaUrl.Should().Be("/img/hero.jpg");
        resolved.Blocks[0].CtaLabel.Should().Be("Reservar un Recorrido");
        resolved.Blocks[0].CtaHref.Should().Be("/book-a-tour");
        resolved.Blocks[0].Items![0].Heading.Should().Be("Elemento 1");
        resolved.Blocks[0].Items![0].Body.Should().Be("Item 1 body");
        resolved.Blocks[0].Items![0].MediaUrl.Should().Be("/img/i1.jpg");
        resolved.Blocks[1].Heading.Should().Be("Nuestro Equipo");
        resolved.Blocks[1].Body.Should().Be("English team body");
    }

    [Fact]
    public void MergeHomePage_SiteNavigation_VenueSpace_AndEventPackage_PreserveUntranslatedFieldsMediaAndPricing()
    {
        // Arrange
        var englishHome = new HomePageContentDto(
            Hero: new HomeHeroConfigDto("Kicker", "Grand Hall", null, "Sub", "Weddings", "123 Main", "Book Tour", "/book-a-tour", "/hero.jpg", "Hall"),
            VenueFilm: new HomeVenueFilmConfigDto(true, "/poster.jpg", "/en.mp4", "/es.mp4", "Film", "Watch Film", "Film body", "Play", "/film"),
            About: new HomeAboutConfigDto("About", "Welcome to", null, "Oasis", "About body", "Read More", "/about", "/about.jpg", "About alt"),
            Experiences: new HomeExperiencesConfigDto("Exp", "Experiences", "Footer", [new HomeExperienceCardDto("Weddings", "/w.jpg", "Wedding alt", "center", "/weddings")]),
            GalleryPreview: new HomeGalleryPreviewConfigDto("Gallery", "Our Gallery", "Intro", "View All", "/gallery", [new HomeGallerySlotDto("Ceremony", "Grand Entrance", "/g.jpg", "Alt", "hero")]),
            TourBanner: new HomeTourBannerConfigDto("Visit", "Schedule Tour", "Tour body", "Book Now", "/book-a-tour", "/tour.jpg", "Tour alt"),
            Footer: new HomeFooterConfigDto("Tagline", "Footer desc", "Legacy", "Attribution"));

        var homeOverlay = new HomePageTranslationPayload(
            Hero: new HomeHeroTranslationDto(Headline: "Salón Principal", PrimaryCtaLabel: "   "),
            Experiences: new HomeExperiencesTranslationDto(Headline: "Experiencias", Cards: [new HomeExperienceCardTranslationDto(0, Label: "Bodas")]));

        var englishNav = new SiteNavigationConfigDto(
            HeaderLinks: [new SiteNavLinkDto("Home", "/", true, 0), new SiteNavLinkDto("About", "/about", true, 1)],
            PrimaryCta: new SiteNavLinkDto("Book a Tour", "/book-a-tour", true, 0),
            UtilityLinks: [new SiteNavLinkDto("Portal", "/portal", true, 0)],
            FooterColumns: [new SiteFooterColumnDto("Company", [new SiteNavLinkDto("Home", "/", true, 0)], 0)]);

        var navOverlay = new SiteNavigationTranslationPayload(
            HeaderLinks: [new SiteNavLinkTranslationDto(0, "Inicio")],
            PrimaryCtaLabel: "Reservar Recorrido",
            FooterColumns: [new SiteFooterColumnTranslationDto(0, "Empresa", [new SiteNavLinkTranslationDto(0, "Inicio")])]);

        var englishSpace = new VenueSpaceResponse(
            Guid.NewGuid(), "grand-ballroom", "Grand Ballroom", 100, 500, "English desc",
            ["Chandeliers", "Stage"], 0, true, SpaceCategories.EventSpace, "All Day", "Popular", "Weddings", ["/space.jpg"]);

        var spaceOverlay = new VenueSpaceTranslationPayload(
            Name: "Gran Salón",
            Amenities: ["Candelabros", "  "],
            BadgeLabel: "Popular ES");

        var englishPkg = new EventPackageResponse(
            Guid.NewGuid(), "gold", "Gold Package", "Up to 250 Guests",
            ["Grand Ballroom", "Suite"], ["Tables", "Chairs"], "$5,000", 500000, 0, true, "English summary");

        var pkgOverlay = new EventPackageTranslationPayload(
            Name: "Paquete Oro",
            Features: ["Mesas", null],
            Summary: "Resumen en español");

        // Act
        var resolvedHome = LocalizationContentMerger.MergeHomePage(englishHome, [homeOverlay]);
        var resolvedNav = LocalizationContentMerger.MergeSiteNavigation(englishNav, [navOverlay]);
        var resolvedSpace = LocalizationContentMerger.MergeVenueSpace(englishSpace, [spaceOverlay]);
        var resolvedPkg = LocalizationContentMerger.MergeEventPackage(englishPkg, [pkgOverlay]);

        // Assert
        resolvedHome.Hero.Headline.Should().Be("Salón Principal");
        resolvedHome.Hero.PrimaryCtaLabel.Should().Be("Book Tour");
        resolvedHome.Hero.BackgroundImageUrl.Should().Be("/hero.jpg");
        resolvedHome.Experiences.Cards[0].Label.Should().Be("Bodas");
        resolvedHome.Experiences.Cards[0].ImageUrl.Should().Be("/w.jpg");

        resolvedNav.HeaderLinks[0].Label.Should().Be("Inicio");
        resolvedNav.HeaderLinks[0].Href.Should().Be("/");
        resolvedNav.HeaderLinks[1].Label.Should().Be("About");
        resolvedNav.PrimaryCta.Label.Should().Be("Reservar Recorrido");
        resolvedNav.FooterColumns[0].Heading.Should().Be("Empresa");

        resolvedSpace.Name.Should().Be("Gran Salón");
        resolvedSpace.Description.Should().Be("English desc");
        resolvedSpace.Amenities.Should().Equal("Candelabros", "Stage");
        resolvedSpace.ImageUrls.Should().Equal("/space.jpg");

        resolvedPkg.Name.Should().Be("Paquete Oro");
        resolvedPkg.GuestTierLabel.Should().Be("Up to 250 Guests");
        resolvedPkg.Features.Should().Equal("Mesas", "Chairs");
        resolvedPkg.PriceCents.Should().Be(500000);
        resolvedPkg.Summary.Should().Be("Resumen en español");
    }
}
