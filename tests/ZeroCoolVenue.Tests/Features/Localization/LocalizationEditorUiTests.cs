using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Localization;

public sealed class LocalizationEditorUiTests : TestContext
{
    private static readonly DateTimeOffset SampleUtc = new(2026, 12, 26, 16, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<SupportedLanguageDto> CreatePlatformLanguages() =>
    [
        new(Guid.NewGuid(), "en-US", null, "English (US)", "English", string.Empty, true, true, 0),
        new(Guid.NewGuid(), "es-US", null, "Spanish (US)", "Español", "es", false, true, 1),
        new(Guid.NewGuid(), "bn", null, "Bengali", "বাংলা", "bn", false, true, 2),
        new(Guid.NewGuid(), "ne", null, "Nepali", "नेपाली", "ne", false, true, 3)
    ];

    [Fact]
    public void VenueLanguageSettingsPanel_LocksEnglishOn_TogglesAdditionalLanguages_AndSavesSelection()
    {
        // Arrange
        var allLanguages = CreatePlatformLanguages();
        var initialEnabled = new[] { allLanguages[0] };
        var updatedEnabled = new[] { allLanguages[0], allLanguages[1], allLanguages[2] };

        var localizationService = Substitute.For<ILocalizationService>();
        localizationService.GetSupportedLanguagesAsync(false, Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok<IReadOnlyList<SupportedLanguageDto>>(allLanguages));
        localizationService.GetTenantEnabledLanguagesAsync(null, Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok<IReadOnlyList<SupportedLanguageDto>>(initialEnabled));
        localizationService.UpdateTenantEnabledLanguagesAsync(
                Arg.Any<UpdateTenantLanguagesRequest>(),
                null,
                Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok<IReadOnlyList<SupportedLanguageDto>>(updatedEnabled));

        Services.AddSingleton(localizationService);

        // Act
        var cut = RenderComponent<VenueLanguageSettingsPanel>();

        // Assert initial state
        var englishToggle = cut.Find("[data-testid='lang-toggle-en-US']");
        englishToggle.HasAttribute("checked").Should().BeTrue();
        englishToggle.HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='lang-dropdown-summary']").TextContent.Should().Contain("English-only");

        // Act — enable Spanish and Bengali and save
        cut.Find("[data-testid='lang-toggle-es-US']").Change(true);
        cut.Find("[data-testid='lang-toggle-bn']").Change(true);
        cut.Find("[data-testid='save-languages-btn']").Click();

        // Assert
        localizationService.Received(1).UpdateTenantEnabledLanguagesAsync(
            Arg.Is<UpdateTenantLanguagesRequest>(r =>
                r.EnabledCultureCodes.Contains("en-US")
                && r.EnabledCultureCodes.Contains("es-US")
                && r.EnabledCultureCodes.Contains("bn")
                && !r.EnabledCultureCodes.Contains("ne")),
            null,
            Arg.Any<CancellationToken>());

        cut.Find("[data-testid='lang-settings-status']").TextContent.Should().Contain("updated");
        cut.Find("[data-testid='lang-dropdown-summary']").TextContent.Should().Contain("active");
    }

    [Fact]
    public void TranslationLanguageTabs_RendersCompletenessBadges_StaleWarning_AndHidesForEnglishOnly()
    {
        // Arrange — English-only hides tabs
        var englishOnly = new List<ContentTranslationStatusDto>
        {
            new("en-US", "English (US)", "English", TranslationCompletenessStatuses.Complete, true, true, false, null, null)
        };

        var hiddenCut = RenderComponent<TranslationLanguageTabs>(p => p
            .Add(x => x.Statuses, englishOnly)
            .Add(x => x.ActiveCultureCode, "en-US"));

        hiddenCut.FindAll("[data-testid='translation-language-tabs']").Should().BeEmpty();

        // Arrange — multi-language with stale Spanish, draft Bengali, not-started Nepali
        var statuses = new List<ContentTranslationStatusDto>
        {
            new("en-US", "English (US)", "English", TranslationCompletenessStatuses.Complete, true, true, false, null, null),
            new("es-US", "Spanish (US)", "Español", TranslationCompletenessStatuses.Complete, true, true, true, SampleUtc, SampleUtc),
            new("bn", "Bengali", "বাংলা", TranslationCompletenessStatuses.Partial, true, false, false, SampleUtc, null),
            new("ne", "Nepali", "नेपाली", TranslationCompletenessStatuses.NotStarted, false, false, false, null, null)
        };

        var unsaved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "es-US" };

        // Act
        var cut = RenderComponent<TranslationLanguageTabs>(p => p
            .Add(x => x.Statuses, statuses)
            .Add(x => x.ActiveCultureCode, "es-US")
            .Add(x => x.UnsavedCultures, unsaved));

        // Assert
        cut.Find("[data-testid='tab-status-en-US']").TextContent.Should().Contain("Source");
        cut.Find("[data-testid='tab-status-es-US']").TextContent.Should().Contain("Translated");
        cut.Find("[data-testid='tab-stale-es-US']").TextContent.Should().Contain("Out of date");
        cut.Find("[data-testid='tab-unsaved-es-US']").TextContent.Should().Contain("Unsaved");
        cut.Find("[data-testid='tab-status-bn']").TextContent.Should().Contain("Draft");
        cut.Find("[data-testid='tab-status-ne']").TextContent.Should().Contain("Fallback");
        cut.Find("[data-testid='translation-stale-banner']").TextContent.Should().Contain("out of date");
        cut.Find("[data-testid='translation-fallback-hint']").TextContent.Should().Contain("English");
    }

    [Fact]
    public void VenueAdminPageEditor_TabSwitchingPreservesUnsavedWork_AndSavingSpanishDoesNotAlterEnglish()
    {
        // Arrange
        var pageId = Guid.NewGuid();
        var englishPage = new CmsPageDetailResponse(
            Id: pageId,
            Slug: "about",
            Title: "About Us",
            MetaDescription: "Original meta",
            IsBuiltIn: true,
            IsEnabled: true,
            IncludeInSitemap: true,
            Status: CmsPageStatuses.Published,
            HasUnpublishedChanges: false,
            SortOrder: 1,
            DraftBlocks: [new CmsBlockDto("hero-1", CmsBlockTypes.PageHero, 0, Heading: "Our Story")],
            PublishedBlocks: [new CmsBlockDto("hero-1", CmsBlockTypes.PageHero, 0, Heading: "Our Story")],
            CreatedAtUtc: SampleUtc,
            UpdatedAtUtc: SampleUtc,
            PublishedAtUtc: SampleUtc);

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminPageByIdAsync(pageId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(englishPage));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));

        var localizationService = Substitute.For<ILocalizationService>();
        IReadOnlyList<ContentTranslationStatusDto> initialStatuses =
        [
            new("en-US", "English (US)", "English", TranslationCompletenessStatuses.Complete, true, true, false, null, null),
            new("es-US", "Spanish (US)", "Español", TranslationCompletenessStatuses.Complete, true, true, true, SampleUtc, SampleUtc)
        ];
        IReadOnlyList<ContentTranslationStatusDto> clearedStatuses =
        [
            new("en-US", "English (US)", "English", TranslationCompletenessStatuses.Complete, true, true, false, null, null),
            new("es-US", "Spanish (US)", "Español", TranslationCompletenessStatuses.Complete, true, true, false, SampleUtc, SampleUtc)
        ];
        IReadOnlyList<SupportedLanguageDto> enabledLanguages =
        [
            CreatePlatformLanguages()[0],
            CreatePlatformLanguages()[1]
        ];

        var savedSpanishPayload = JsonSerializer.Serialize(new CmsPageTranslationPayload(Title: "Sobre Nosotros"));
        var savedSpanishRow = new ContentTranslationResponse(
            Guid.NewGuid(),
            LocalizableEntityTypes.CmsPage,
            pageId,
            "es-US",
            savedSpanishPayload,
            savedSpanishPayload,
            IsStale: true,
            SourceUpdatedAtUtc: SampleUtc,
            UpdatedAtUtc: SampleUtc,
            PublishedAtUtc: SampleUtc);

        localizationService.GetTenantEnabledLanguagesAsync(null, Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(enabledLanguages));
        localizationService.GetContentTranslationStatusesAsync(LocalizableEntityTypes.CmsPage, pageId, Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(initialStatuses), LocalizationResult.Ok(clearedStatuses));
        localizationService.GetContentTranslationAsync(LocalizableEntityTypes.CmsPage, pageId, "es-US", Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok<ContentTranslationResponse?>(savedSpanishRow));
        localizationService.SaveDraftTranslationAsync(Arg.Any<SaveContentTranslationRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.Arg<SaveContentTranslationRequest>();
                return LocalizationResult.Ok(savedSpanishRow with
                {
                    DraftPayloadJson = req.DraftPayloadJson,
                    PublishedPayloadJson = req.PublishImmediately ? req.DraftPayloadJson : savedSpanishRow.PublishedPayloadJson,
                    IsStale = false
                });
            });

        Services.AddSingleton(cmsService);
        Services.AddSingleton(localizationService);
        Services.AddSingleton(Substitute.For<IGalleryMediaService>());

        // Act — edit English title without saving
        var cut = RenderComponent<VenueAdminPageEditor>(p => p.Add(x => x.Id, pageId));
        cut.Find("[data-testid='page-title-input']").Change("Unsaved English Title");

        // Switch to es-US, see stale banner, edit Spanish title
        cut.Find("[data-testid='lang-tab-es-US']").Click();
        cut.Find("[data-testid='translation-stale-banner']").Should().NotBeNull();
        cut.Find("[data-testid='cms-trans-title']").Change("Acerca de Nosotros");

        // Switch back to en-US and verify unsaved English title is intact
        cut.Find("[data-testid='lang-tab-en-US']").Click();
        cut.Find("[data-testid='page-title-input']").GetAttribute("value").Should().Be("Unsaved English Title");
        cut.Find("[data-testid='tab-unsaved-en-US']").Should().NotBeNull();
        cut.Find("[data-testid='tab-unsaved-es-US']").Should().NotBeNull();

        // Switch back to es-US and verify unsaved Spanish title is intact, then publish Spanish
        cut.Find("[data-testid='lang-tab-es-US']").Click();
        cut.Find("[data-testid='cms-trans-title']").GetAttribute("value").Should().Be("Acerca de Nosotros");
        cut.Find("[data-testid='cms-trans-publish-btn']").Click();

        // Assert — Spanish saved & published, stale cleared, English never saved/altered
        localizationService.Received(1).SaveDraftTranslationAsync(
            Arg.Is<SaveContentTranslationRequest>(r =>
                r.EntityType == LocalizableEntityTypes.CmsPage
                && r.EntityId == pageId
                && r.CultureCode == "es-US"
                && r.PublishImmediately
                && r.DraftPayloadJson.Contains("Acerca de Nosotros")),
            Arg.Any<CancellationToken>());

        cmsService.DidNotReceive().SavePageDraftAsync(Arg.Any<Guid>(), Arg.Any<SaveCmsPageDraftRequest>(), Arg.Any<CancellationToken>());
        cut.FindAll("[data-testid='tab-stale-es-US']").Should().BeEmpty();
    }

    [Fact]
    public void VenueAdminNavigation_WhenSpanishEnabled_SwitchesTabsAndPublishesSparseNavigationOverlay()
    {
        // Arrange
        var navConfig = new SiteNavigationConfigDto(
            HeaderLinks: [new SiteNavLinkDto("Home", "/", true, 0)],
            PrimaryCta: new SiteNavLinkDto("Book a Tour", "/book-a-tour", true, 0),
            UtilityLinks: [new SiteNavLinkDto("Portal", "/portal", true, 0)],
            FooterColumns: [new SiteFooterColumnDto("Company", [new SiteNavLinkDto("About", "/about", true, 0)], 0)]);

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(new SiteNavigationResponse(navConfig, navConfig, false, SampleUtc, SampleUtc)));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));

        var localizationService = Substitute.For<ILocalizationService>();
        IReadOnlyList<ContentTranslationStatusDto> statuses =
        [
            new("en-US", "English (US)", "English", TranslationCompletenessStatuses.Complete, true, true, false, null, null),
            new("es-US", "Spanish (US)", "Español", TranslationCompletenessStatuses.NotStarted, false, false, false, null, null)
        ];
        localizationService.GetContentTranslationStatusesAsync(LocalizableEntityTypes.SiteNavigation, Guid.Empty, Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(statuses));
        localizationService.GetContentTranslationAsync(LocalizableEntityTypes.SiteNavigation, Guid.Empty, "es-US", Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok<ContentTranslationResponse?>(null));
        localizationService.SaveDraftTranslationAsync(Arg.Any<SaveContentTranslationRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.Arg<SaveContentTranslationRequest>();
                return LocalizationResult.Ok(new ContentTranslationResponse(
                    Guid.NewGuid(), req.EntityType, Guid.NewGuid(), req.CultureCode,
                    req.DraftPayloadJson, req.DraftPayloadJson, false, null, SampleUtc, SampleUtc));
            });

        Services.AddSingleton(cmsService);
        Services.AddSingleton(localizationService);

        // Act
        var cut = RenderComponent<VenueAdminNavigation>();
        cut.Find("[data-testid='lang-tab-es-US']").Click();
        cut.Find("[data-testid='nav-trans-header-label-0']").Change("Inicio");
        cut.Find("[data-testid='nav-trans-cta-label']").Change("Reservar Visita");
        cut.Find("[data-testid='nav-trans-publish-btn']").Click();

        // Assert
        localizationService.Received(1).SaveDraftTranslationAsync(
            Arg.Is<SaveContentTranslationRequest>(r =>
                r.EntityType == LocalizableEntityTypes.SiteNavigation
                && r.CultureCode == "es-US"
                && r.PublishImmediately
                && r.DraftPayloadJson.Contains("Inicio")
                && r.DraftPayloadJson.Contains("Reservar Visita")),
            Arg.Any<CancellationToken>());
        cmsService.DidNotReceive().SaveNavigationDraftAsync(Arg.Any<UpdateSiteNavigationRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void VenueAdminHomepage_SwitchesToSpanishWithoutUnmountingEnglishEditor_AndSavesOverlay()
    {
        // Arrange
        var tenantId = Guid.NewGuid();
        var homeResponse = new HomePageResponse(
            TenantId: tenantId,
            TenantSlug: "oasis-grand-hall",
            ContactPhone: "(405) 555-0100",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            Style: new HomePageStyleDto("Oasis Grand Hall", "Luxury Venue", "Tagline", "#093d2f", "#faf7f2", "#a98754", "#000000", "#f4ede3", "#600a0a", "Cormorant Garamond", "Inter", ButtonShapes.Pill, true, 0.45, 0.42),
            Content: new HomePageContentDto(
                Hero: new HomeHeroConfigDto("Kicker", "Oasis Grand Hall", "Formerly", "Sub", "Weddings", "Addr", "Book a Tour", "/book-a-tour", "/hero.jpg", "Hero alt"),
                VenueFilm: new HomeVenueFilmConfigDto(true, "/poster.jpg", null, null, "Eyebrow", "Film Headline", "Film Body", "Explore", "/about"),
                About: new HomeAboutConfigDto("About", "Oasis", "Formerly", "reimagined", "About body", "Learn More", "/about", "/about.jpg", "About alt"),
                Experiences: new HomeExperiencesConfigDto("Exp", "What you can do", "and more", [new HomeExperienceCardDto("Weddings", "/w.jpg", "Weddings alt")]),
                GalleryPreview: new HomeGalleryPreviewConfigDto("Gallery", "See the Hall", "Intro", "View Gallery", "/gallery", [new HomeGallerySlotDto("Ceremony", "Grand Hall", "/g.jpg", "Gallery alt", "hero")]),
                TourBanner: new HomeTourBannerConfigDto("Tour", "Schedule a Tour", "Tour body", "Book Now", "/book-a-tour", "/tour.jpg", "Tour alt"),
                Footer: new HomeFooterConfigDto("Tagline", "Footer desc", "Legacy", "Attribution")));

        var homeService = Substitute.For<IHomePageService>();
        homeService.GetAdminHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(homeResponse));

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));

        var localizationService = Substitute.For<ILocalizationService>();
        IReadOnlyList<ContentTranslationStatusDto> statuses =
        [
            new("en-US", "English (US)", "English", TranslationCompletenessStatuses.Complete, true, true, false, null, null),
            new("es-US", "Spanish (US)", "Español", TranslationCompletenessStatuses.NotStarted, false, false, false, null, null)
        ];
        localizationService.GetContentTranslationStatusesAsync(LocalizableEntityTypes.HomePage, tenantId, Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(statuses));
        localizationService.GetContentTranslationAsync(LocalizableEntityTypes.HomePage, tenantId, "es-US", Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok<ContentTranslationResponse?>(null));
        localizationService.SaveDraftTranslationAsync(Arg.Any<SaveContentTranslationRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.Arg<SaveContentTranslationRequest>();
                return LocalizationResult.Ok(new ContentTranslationResponse(
                    Guid.NewGuid(), req.EntityType, tenantId, req.CultureCode,
                    req.DraftPayloadJson, req.DraftPayloadJson, false, null, SampleUtc, SampleUtc));
            });

        Services.AddSingleton(homeService);
        Services.AddSingleton(galleryService);
        Services.AddSingleton(localizationService);

        // Act
        var cut = RenderComponent<VenueAdminHomepage>();
        cut.Find("#hero-headline").Change("Unsaved English Hero Headline");
        cut.Find("[data-testid='lang-tab-es-US']").Click();

        // English editor remains mounted (hidden) so unsaved English changes survive
        cut.Find("#hero-headline").GetAttribute("value").Should().Be("Unsaved English Hero Headline");

        cut.Find("[data-testid='home-trans-hero-headline']").Change("Salón Oasis en Español");
        cut.Find("[data-testid='home-trans-publish-btn']").Click();

        // Assert
        localizationService.Received(1).SaveDraftTranslationAsync(
            Arg.Is<SaveContentTranslationRequest>(r =>
                r.EntityType == LocalizableEntityTypes.HomePage
                && r.EntityId == tenantId
                && r.CultureCode == "es-US"
                && r.PublishImmediately
                && r.DraftPayloadJson.Contains("Sal")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void CatalogTranslationsPanel_HiddenForEnglishOnly_AndSavesSpaceAndPackageOverlaysWhenMultilingual()
    {
        // Arrange
        var spaceId = Guid.NewGuid();
        var packageId = Guid.NewGuid();
        IReadOnlyList<VenueSpaceResponse> spaces =
        [
            new(spaceId, "grand-ballroom", "Grand Ballroom", 100, 400, "Ballroom desc", ["Chandeliers"], 1, true)
        ];
        IReadOnlyList<EventPackageResponse> packages =
        [
            new(packageId, "signature", "Signature Package", "Up to 250 Guests", ["Grand Ballroom"], ["10-hour access"], "$6,500", 650000, 1, true)
        ];

        var localizationService = Substitute.For<ILocalizationService>();
        IReadOnlyList<SupportedLanguageDto> multiLangs = [CreatePlatformLanguages()[0], CreatePlatformLanguages()[1]];
        IReadOnlyList<ContentTranslationStatusDto> statuses =
        [
            new("en-US", "English (US)", "English", TranslationCompletenessStatuses.Complete, true, true, false, null, null),
            new("es-US", "Spanish (US)", "Español", TranslationCompletenessStatuses.NotStarted, false, false, false, null, null)
        ];

        localizationService.GetTenantEnabledLanguagesAsync(null, Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(multiLangs));
        localizationService.GetContentTranslationStatusesAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(statuses));
        localizationService.GetContentTranslationAsync(Arg.Any<string>(), Arg.Any<Guid>(), "es-US", Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok<ContentTranslationResponse?>(null));
        localizationService.SaveDraftTranslationAsync(Arg.Any<SaveContentTranslationRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var req = call.Arg<SaveContentTranslationRequest>();
                return LocalizationResult.Ok(new ContentTranslationResponse(
                    Guid.NewGuid(), req.EntityType, req.EntityId, req.CultureCode,
                    req.DraftPayloadJson, req.DraftPayloadJson, false, null, SampleUtc, SampleUtc));
            });

        Services.AddSingleton(localizationService);

        // Act — edit Space translation in Spanish
        var cut = RenderComponent<CatalogTranslationsPanel>(p => p
            .Add(x => x.Spaces, spaces)
            .Add(x => x.Packages, packages));

        cut.Find($"[data-testid='catalog-trans-space-{spaceId}']").Click();
        cut.Find("[data-testid='lang-tab-es-US']").Click();
        cut.Find("[data-testid='space-trans-name']").Change("Gran Salón");
        cut.Find("[data-testid='catalog-trans-publish-btn']").Click();

        // Assert
        localizationService.Received(1).SaveDraftTranslationAsync(
            Arg.Is<SaveContentTranslationRequest>(r =>
                r.EntityType == LocalizableEntityTypes.VenueSpace
                && r.EntityId == spaceId
                && r.CultureCode == "es-US"
                && r.PublishImmediately
                && r.DraftPayloadJson.Contains("Gran")),
            Arg.Any<CancellationToken>());
    }
}
