using System.Text.RegularExpressions;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Tests.Features.VenueAdmin;

public sealed class Slice94VenueAdminFormControlsTests : TestContext
{
    private static readonly Regex ServerFontFamilyRegex = new("^[A-Za-z0-9 ,'\"\\-]+$", RegexOptions.CultureInvariant);
    private static readonly DateTimeOffset SampleUtc = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    private static VenueSettingsResponse CreateSettings(
        string timeZoneId = "America/Chicago",
        string primaryColor = "#1B365D",
        string accentColor = "#C5A059",
        string headingFont = "'Cormorant Garamond', serif",
        string bodyFont = "\"Inter\", \"Segoe UI\", sans-serif") =>
        new(
            TenantId: Guid.NewGuid(),
            Name: "Oasis Grand Hall",
            Slug: "oasis-grand-hall",
            TimeZoneId: timeZoneId,
            MaxAdminSeats: 5,
            ContactPhone: "(405) 555-0100",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            Branding: new VenueBrandingDto(
                Tagline: "Timeless Elegance",
                PrimaryColor: primaryColor,
                SecondaryColor: "#F8F5F0",
                AccentColor: accentColor,
                TextColor: "#222222",
                HeadingFont: headingFont,
                BodyFont: bodyFont),
            BookingRules: new VenueBookingRulesDto([1, 2, 3, 4, 5, 6], 11, 19, 60, 48),
            PaymentRules: new VenuePaymentRulesDto(50000, true, 30));

    private static HomePageResponse CreateSampleHomePage() =>
        new(
            TenantId: Guid.NewGuid(),
            TenantSlug: "oasis-grand-hall",
            ContactPhone: "(405) 555-0100",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            Style: new HomePageStyleDto(
                VenueTitle: "Oasis Grand Hall",
                HeaderByline: "Luxury Wedding and Event Venue",
                Tagline: "Timeless Elegance",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                SurfaceWarmColor: "#f4ede3",
                ErrorColor: "#600a0a",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "\"Inter\", \"Segoe UI\", sans-serif",
                ButtonShape: ButtonShapes.Pill,
                EnableAnimations: true,
                HeroOverlayOpacity: 0.45,
                TourBannerOverlayOpacity: 0.42),
            Content: new HomePageContentDto(
                Hero: new HomeHeroConfigDto("Kicker", "Headline", null, "Sub", "Weddings", "OKC", "Book", "/book-a-tour", "/img/hero.jpg", "Hero"),
                VenueFilm: new HomeVenueFilmConfigDto(false, "/img/poster.jpg", null, null, "Film", "Tour", "Desc", "Book", "/book-a-tour"),
                About: new HomeAboutConfigDto("About", "Heading", null, "Suffix", "Story", "Learn", "/about", "/img/about.jpg", "About"),
                Experiences: new HomeExperiencesConfigDto("Exp", "Heading", "Lead", []),
                GalleryPreview: new HomeGalleryPreviewConfigDto("Gallery", "Heading", "Lead", "View", "/gallery", []),
                TourBanner: new HomeTourBannerConfigDto("Tour", "Heading", "Desc", "Book", "/book-a-tour", "/img/tour.jpg", "Tour"),
                Footer: new HomeFooterConfigDto("Tagline", "Blurb", null, null)));

    [Fact]
    public void VenueAdminDashboard_ColorFields_RenderPairedPickersWithEnteredColorAndFallback()
    {
        // Arrange
        var service = Substitute.For<IVenueAdminService>();
        service.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(CreateSettings(primaryColor: "#1B365D", accentColor: "not-a-color")));
        service.GetTeamAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(new VenueTeamResponse(Guid.NewGuid(), 5, 1, [])));
        Services.AddSingleton(service);

        // Act
        var cut = RenderComponent<VenueAdminDashboard>();

        // Assert
        var primarySwatch = cut.Find("input[type='color'][data-color-pair='color-primary']");
        primarySwatch.GetAttribute("value").Should().Be("#1b365d");

        var secondarySwatch = cut.Find("input[type='color'][data-color-pair='color-secondary']");
        secondarySwatch.GetAttribute("value").Should().Be("#f8f5f0");

        var accentSwatch = cut.Find("input[type='color'][data-color-pair='color-accent']");
        accentSwatch.GetAttribute("value").Should().Be("#c5a059");

        var textSwatch = cut.Find("input[type='color'][data-color-pair='color-text']");
        textSwatch.GetAttribute("value").Should().Be("#222222");
    }

    [Fact]
    public void HomepageAndDesignStudio_SectionBackgroundOverrides_RenderPairedColorPickers()
    {
        // Arrange
        var sample = CreateSampleHomePage();
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminHomePageAsync(Arg.Any<CancellationToken>()).Returns(HomePageResult.Ok(sample));
        homePageService.GetAdminStyleAsync(Arg.Any<CancellationToken>()).Returns(HomePageResult.Ok(sample.Style));
        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        // Act
        var homeCut = RenderComponent<VenueAdminHomepage>();
        var designCut = RenderComponent<VenueAdminDesignStudio>();

        // Assert
        foreach (var id in new[] { "style-film-bg", "style-about-bg", "style-experiences-bg", "style-gallery-bg", "style-footer-bg" })
        {
            homeCut.Find($"input[type='color'][data-color-pair='{id}']").Should().NotBeNull();
        }

        foreach (var id in new[] { "design-film-bg", "design-about-bg", "design-experiences-bg", "design-gallery-bg", "design-footer-bg" })
        {
            designCut.Find($"input[type='color'][data-color-pair='{id}']").Should().NotBeNull();
        }
    }

    [Fact]
    public void TimeZoneDropdown_PreservesUnknownStoredZone_AndSubmitsPickedZone()
    {
        // Arrange
        var service = Substitute.For<IVenueAdminService>();
        var updatedSettings = CreateSettings(timeZoneId: "America/Denver");
        service.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(CreateSettings(timeZoneId: "Pacific/Fiji")), VenueAdminResult.Ok(updatedSettings));
        service.GetTeamAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(new VenueTeamResponse(Guid.NewGuid(), 5, 1, [])));
        service.UpdateSettingsAsync(Arg.Any<UpdateVenueSettingsRequest>(), Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(updatedSettings));
        Services.AddSingleton(service);

        // Act
        var cut = RenderComponent<VenueAdminDashboard>();

        // Assert unknown stored value preserved
        var tzSelect = cut.Find("select#venue-tz");
        tzSelect.QuerySelector("option[value='America/New_York']").Should().NotBeNull();
        var currentOpt = tzSelect.QuerySelector("option[value='Pacific/Fiji']");
        currentOpt.Should().NotBeNull();
        currentOpt!.TextContent.Should().Contain("Current: Pacific/Fiji");

        // Act: pick America/Denver and submit
        tzSelect.Change("America/Denver");
        cut.Find("form.admin-form").Submit();

        // Assert
        service.Received(1).UpdateSettingsAsync(
            Arg.Is<UpdateVenueSettingsRequest>(r => r.TimeZoneId == "America/Denver"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void TimeZoneSelect_IsRenderedOnSuperAdminAndAddLocationForms()
    {
        // Arrange
        var platformAdmin = Substitute.For<IPlatformAdminService>();
        platformAdmin.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(new PlatformOverviewResponse(0, 0, 0, 0, 0, []));
        var tenantId = Guid.NewGuid();
        platformAdmin.GetTenantByIdAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(new TenantDetailResponse(
                tenantId, "Oasis", "oasis", true, "America/Chicago", 5, 1, "", "", "", "", SampleUtc, [])));

        var multiVenue = Substitute.For<IPlatformMultiVenueService>();
        multiVenue.GetOwnerAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<PlatformOwnerSummaryDto>>([]));
        multiVenue.GetTenantMembershipsAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<VenueMembershipDto>>([]));

        var selfServe = Substitute.For<ISelfServeLocationService>();
        selfServe.IsSelfServeEnabled.Returns(true);
        selfServe.GetAddLocationQuoteAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(new SelfServeLocationQuoteResponse(
                SelfServeEnabled: true,
                CurrentOwnedVenueCount: 1,
                ProjectedVenueCount: 2,
                Quote: new SaasPricingQuoteDto(
                    SaasBillingModes.PerVenue,
                    "standard-venue",
                    "Standard Venue Plan",
                    2,
                    9900,
                    0,
                    9900,
                    "usd"),
                DisabledReason: null)));

        Services.AddSingleton(platformAdmin);
        Services.AddSingleton(multiVenue);
        Services.AddSingleton(selfServe);
        var domainVerification = Substitute.For<IDomainVerificationService>();
        domainVerification.GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>([]));
        Services.AddSingleton(domainVerification);
        var saasBilling = Substitute.For<ISaasBillingService>();
        saasBilling.GetVenueSubscriptionAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Fail<VenueSubscriptionDto>(404, "No subscription"));
        Services.AddSingleton(saasBilling);
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetTenantHomePageAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateSampleHomePage()));
        Services.AddSingleton(homePageService);
        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetTenantGalleryAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));
        Services.AddSingleton(galleryService);
        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetTenantPagesAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));
        cmsService.GetTenantNavigationAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Fail<SiteNavigationResponse>(404, "None"));
        Services.AddSingleton(cmsService);

        // Act & Assert
        var saCut = RenderComponent<SuperAdminDashboard>();
        saCut.Find("select#tenant-tz").QuerySelector("option[value='America/Chicago']").Should().NotBeNull();
        saCut.Find("select#mv-venue-tz").QuerySelector("option[value='America/Chicago']").Should().NotBeNull();

        var detailCut = RenderComponent<SuperAdminTenantDetail>(p => p.Add(c => c.TenantId, tenantId));
        detailCut.Find("select#edit-tz").QuerySelector("option[value='America/Chicago']").Should().NotBeNull();

        var locCut = RenderComponent<VenueAdminAddLocation>();
        locCut.Find("select#loc-tz").QuerySelector("option[value='America/Chicago']").Should().NotBeNull();
    }

    [Fact]
    public void FontCatalog_MatchesServerRegex_ContainsAllPairings_AndDrivesAllThreeFontDropdownPages()
    {
        // Catalog invariants
        foreach (var font in FontCatalog.All)
        {
            ServerFontFamilyRegex.IsMatch(font.CssValue).Should().BeTrue($"font '{font.CssValue}' must pass server regex");
        }

        foreach (var pairing in HomePageEditorPresets.FontPairings)
        {
            FontCatalog.IsInCatalog(pairing.HeadingFont).Should().BeTrue();
            FontCatalog.IsInCatalog(pairing.BodyFont).Should().BeTrue();
        }

        FontCatalog.ResolveSelectedValue("'Cormorant Garamond', serif").Should().Be(FontCatalog.CormorantGaramond);

        // VenueAdminDashboard font dropdowns
        var venueService = Substitute.For<IVenueAdminService>();
        venueService.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(CreateSettings()));
        venueService.GetTeamAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(new VenueTeamResponse(Guid.NewGuid(), 5, 1, [])));

        var sample = CreateSampleHomePage();
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminHomePageAsync(Arg.Any<CancellationToken>()).Returns(HomePageResult.Ok(sample));
        homePageService.GetAdminStyleAsync(Arg.Any<CancellationToken>()).Returns(HomePageResult.Ok(sample.Style));
        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));

        Services.AddSingleton(venueService);
        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        var dashCut = RenderComponent<VenueAdminDashboard>();
        dashCut.Find("select#font-heading").GetAttribute("value").Should().Be(FontCatalog.CormorantGaramond);
        dashCut.Find("select#font-body").GetAttribute("value").Should().Be(FontCatalog.Inter);

        var homeCut = RenderComponent<VenueAdminHomepage>();
        homeCut.Find("select#style-heading-font").GetAttribute("value").Should().Be(FontCatalog.CormorantGaramond);
        homeCut.Find("select#style-body-font").GetAttribute("value").Should().Be(FontCatalog.Inter);
        homeCut.Find("select#style-font-pairing").Change("1");
        homeCut.Find("select#style-heading-font").GetAttribute("value").Should().Be(FontCatalog.PlayfairDisplay);
        homeCut.Find("select#style-body-font").GetAttribute("value").Should().Be(FontCatalog.PlusJakartaSans);

        var designCut = RenderComponent<VenueAdminDesignStudio>();
        designCut.Find("select#design-heading-font").GetAttribute("value").Should().Be(FontCatalog.CormorantGaramond);
        designCut.Find("select#design-body-font").GetAttribute("value").Should().Be(FontCatalog.Inter);
        designCut.Find("[data-testid='design-font-pairing']").Change("2");
        designCut.Find("select#design-heading-font").GetAttribute("value").Should().Be(FontCatalog.Lora);
        designCut.Find("select#design-body-font").GetAttribute("value").Should().Be(FontCatalog.DmSans);
    }

    [Fact]
    public void MediaLibraryDropdown_FiltersVideos_ShowsThumbnailsAndHoverZoom_AndInvokesSelection()
    {
        // Arrange
        IReadOnlyList<GalleryMediaItemResponse> media =
        [
            new(Guid.NewGuid(), "Logo Mark", "Branding", MediaTypes.Image, "Local", "k1", "/uploads/logo-full.png", "/uploads/logo-thumb.png", "Logo alt", 0, true, SampleUtc),
            new(Guid.NewGuid(), "Favicon Crest", "Branding", MediaTypes.Image, "Local", "k2", "/uploads/favicon-full.png", null, "Favicon alt", 1, true, SampleUtc),
            new(Guid.NewGuid(), "Venue Film", "Video", MediaTypes.Video, "Local", "k3", "/uploads/film.mp4", "/uploads/film-poster.jpg", "Film", 2, true, SampleUtc)
        ];

        string? selectedUrl = null;
        var cut = RenderComponent<MediaLibraryDropdown>(p => p
            .Add(c => c.FieldId, "style-logo")
            .Add(c => c.MediaLibrary, media)
            .Add(c => c.SelectedUrlChanged, url => selectedUrl = url));

        // Act: open dropdown
        cut.Find("#style-logo-picker").Click();

        // Assert: only 2 images listed (video excluded), thumbnails resolved with fallback
        var options = cut.FindAll("[data-testid='media-library-option']").ToList();
        options.Should().HaveCount(2);
        options[0].QuerySelector("img")!.GetAttribute("src").Should().Be("/uploads/logo-thumb.png");
        options[1].QuerySelector("img")!.GetAttribute("src").Should().Be("/uploads/favicon-full.png");

        // Act: hover second option -> zoom preview appears
        options[1].TriggerEvent("onmouseenter", new MouseEventArgs());
        var zoom = cut.Find("[data-testid='media-zoom-preview'] img");
        zoom.GetAttribute("src").Should().Be("/uploads/favicon-full.png");

        // Act: mouse leave -> zoom preview hides
        options[1].TriggerEvent("onmouseleave", new MouseEventArgs());
        cut.FindAll("[data-testid='media-zoom-preview']").Should().BeEmpty();

        // Act: focus first option -> zoom preview appears; Escape closes dropdown
        cut.FindAll("[data-testid='media-library-option']").ToList()[0].Focus();
        cut.Find("[data-testid='media-zoom-preview'] img").GetAttribute("src").Should().Be("/uploads/logo-full.png");
        cut.Find("[data-testid='style-logo-media-dropdown']").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.FindAll("[data-testid='media-library-option']").Should().BeEmpty();

        // Act: re-open and select second option -> SelectedUrlChanged fires and popup closes
        cut.Find("#style-logo-picker").Click();
        cut.FindAll("[data-testid='media-library-option']").ToList()[1].Click();
        selectedUrl.Should().Be("/uploads/favicon-full.png");
        cut.FindAll("[data-testid='media-library-option']").Should().BeEmpty();
    }
}
