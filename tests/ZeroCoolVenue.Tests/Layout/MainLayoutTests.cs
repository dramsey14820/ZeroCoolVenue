using System.Security.Claims;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Layout;

namespace ZeroCoolVenue.Tests.Layout;

public sealed class MainLayoutTests : TestContext
{
    private readonly ICmsService _cmsService = Substitute.For<ICmsService>();
    private readonly IAuthorizationService _authorizationService = Substitute.For<IAuthorizationService>();

    public MainLayoutTests()
    {
        _cmsService.GetPublicNavigationAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(SiteNavigationDefaults.CreateDefault()));
        _authorizationService.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());

        Services.AddSingleton(_cmsService);
        Services.AddSingleton(_authorizationService);
    }
    private static TenantThemeSnapshot CreateOasisTheme(
        bool enableAnimations = true,
        string buttonShape = ButtonShapes.Pill,
        string? footerBg = null) => new(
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
            ButtonShape: buttonShape,
            EnableAnimations: enableAnimations,
            HeroOverlayOpacity: 0.45,
            TourBannerOverlayOpacity: 0.42,
            FooterBg: footerBg);

    private static HomePageResponse CreateOasisHomePageResponse() => new(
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
            Hero: new HomeHeroConfigDto("Luxury Venue", "Oasis Grand Hall", "Formerly Northwest Event Center", "Where Milestones Become Masterpieces.", "Weddings | Grads", "6009 Northwest Expy", "Reserve Your Private Tour", "/book-a-tour", "/uploads/hero.png", "Hero"),
            VenueFilm: new HomeVenueFilmConfigDto(true, "/uploads/hero.png", null, null, "Celebrate", "Your Moment.", "Body", "Explore", "/about"),
            About: new HomeAboutConfigDto("About Us", "Oasis Grand Hall", "Formerly Northwest Event Center", "reimagined.", "Body", "Learn More", "/about", "/uploads/about.jpg", "About"),
            Experiences: new HomeExperiencesConfigDto("Experiences", "What you can do...", "and more!", []),
            GalleryPreview: new HomeGalleryPreviewConfigDto("Gallery", "Curated Glimpses", "Intro", "Explore", "/gallery", []),
            TourBanner: new HomeTourBannerConfigDto("Tour", "Walk the venue", "Body", "Book a Tour", "/book-a-tour", "/uploads/tour.jpg", "Tour"),
            Footer: new HomeFooterConfigDto(
                Tagline: "Where Milestones Become Masterpieces.",
                Description: "An elegant Oklahoma City venue for weddings, quinceaneras, private events, and corporate gatherings.",
                LegacyName: "Formerly Northwest Event Center",
                AttributionText: "Powered by ZeroCoolVenue")));

    [Fact]
    public void MainLayout_WhenRenderedOnHome_AppliesTokensBrandLockupPrimaryNavUtilityMenuAndDrawer()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var shell = cut.Find(".venue-shell");
        shell.ClassList.Should().Contain("is-home");
        shell.ClassList.Should().NotContain("no-animations");

        var shellStyle = shell.GetAttribute("style");
        shellStyle.Should().NotBeNull();
        shellStyle.Should().Contain("--brand-primary: #093d2f;");
        shellStyle.Should().Contain("--brand-accent: #a98754;");
        shellStyle.Should().Contain("--btn-radius: 999px;");

        var header = cut.Find("header");
        header.TextContent.Should().Contain("Oasis Grand Hall");
        header.TextContent.Should().Contain("Luxury Wedding and Event Venue");

        var primaryLinks = cut.FindAll("nav.site-nav a").ToList();
        primaryLinks.Select(a => a.TextContent.Trim()).Should().Equal(
            "Home",
            "Weddings & Events",
            "Gallery",
            "Payment",
            "About");
        primaryLinks[0].GetAttribute("aria-current").Should().Be("page");

        var cta = cut.Find("header a.site-cta[href='/book-a-tour']");
        cta.TextContent.Trim().Should().Be("Book a Tour");

        var utilityLinks = cut.FindAll("details.site-utility a");
        utilityLinks.Select(a => a.TextContent.Trim()).Should().Equal("Availability", "Portal", "Sign In");

        var menuToggle = cut.Find("button.site-menu-toggle");
        menuToggle.GetAttribute("aria-controls").Should().Be("site-mobile-drawer");
        cut.Find("#site-mobile-drawer").Should().NotBeNull();
    }

    [Fact]
    public void MainLayout_WhenOnNonHomeRouteWithAnimationsDisabled_UpdatesShellClassesAndActiveLink()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme(enableAnimations: false));

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("http://localhost/about");

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var shell = cut.Find(".venue-shell");
        shell.ClassList.Should().NotContain("is-home");
        shell.ClassList.Should().Contain("no-animations");

        var aboutLink = cut.Find("nav.site-nav a[href='/about']");
        aboutLink.GetAttribute("aria-current").Should().Be("page");

        var homeLink = cut.Find("nav.site-nav a[href='/']");
        homeLink.GetAttribute("aria-current").Should().BeNull();
    }

    [Fact]
    public void MainLayout_WhenHomePageLoads_RendersEmeraldThreeColumnFooterWithContactLinks()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var footer = cut.Find("footer");
        footer.TextContent.Should().Contain("Where Milestones Become Masterpieces.");
        footer.TextContent.Should().Contain("An elegant Oklahoma City venue");
        footer.TextContent.Should().Contain("Formerly Northwest Event Center");
        footer.TextContent.Should().Contain("Powered by ZeroCoolVenue");

        var mapsLink = cut.Find("footer a[href^='https://www.google.com/maps/search/?api=1&query=']");
        mapsLink.GetAttribute("target").Should().Be("_blank");
        mapsLink.GetAttribute("rel").Should().Contain("noopener");
        mapsLink.TextContent.Should().Contain("6009 Northwest Expy");

        var telLink = cut.Find("footer a[href='tel:4055060289']");
        telLink.TextContent.Should().Contain("(405) 506-0289");

        var mailLink = cut.Find("footer a[href='mailto:events@oasisgrandhall.com']");
        mailLink.TextContent.Should().Contain("events@oasisgrandhall.com");
    }

    [Fact]
    public void MainLayout_WhenHomePageServiceFails_FallsBackGracefullyToTenantTheme()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageResponse>(404, "Not found"));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var footer = cut.Find("footer");
        footer.TextContent.Should().Contain("Oasis Grand Hall");
        footer.TextContent.Should().Contain("Where Milestones Become Masterpieces.");
    }

    [Fact]
    public void MainLayoutStyles_KeepActiveTextInheritedOnHomeAndAccentOnOtherTabsWithHoverScale()
    {
        // Arrange
        var cssPath = Path.Combine(FindRepoRoot(), "src", "ZeroCoolVenue.Shared.UI", "Layout", "SiteHeader.razor.css");
        File.Exists(cssPath).Should().BeTrue();

        // Act
        var css = File.ReadAllText(cssPath);

        // Assert
        css.Should().Contain(".site-nav a:hover");
        css.Should().Contain("transform: scale(");
        css.Should().Contain(".venue-shell.is-home .site-nav a.is-active");
        css.Should().Contain("color: inherit;");
        css.Should().Contain(".venue-shell:not(.is-home) .site-nav a.is-active");
        css.Should().Contain("color: var(--brand-accent);");
    }

    [Fact]
    public void SiteChromeScript_AnchorsNavIndicatorOnlyToActiveLinkWithoutHoverSliding()
    {
        // Arrange
        var jsPath = Path.Combine(FindRepoRoot(), "src", "ZeroCoolVenue.Shared.UI", "wwwroot", "js", "site-chrome.js");
        File.Exists(jsPath).Should().BeTrue();

        // Act
        var js = File.ReadAllText(jsPath);

        // Assert
        js.Should().Contain("positionNavIndicator(nav, indicator, getActiveLink());");
        js.Should().NotContain("pointerenter");
        js.Should().NotContain("pointerleave");
    }

    [Fact]
    public void MainLayout_HeaderUtilityTrigger_RendersUserIconSvgAndPreservesUtilityMenu()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var trigger = cut.Find("details.site-utility summary.site-utility__trigger");
        trigger.QuerySelector("svg.site-utility__icon").Should().NotBeNull();
        trigger.QuerySelector("span.sr-only")!.TextContent.Trim().Should().Be("Account");

        var utilityLinks = cut.FindAll("details.site-utility .site-utility__menu a");
        utilityLinks.Select(a => a.TextContent.Trim()).Should().Equal("Availability", "Portal", "Sign In");
    }

    [Fact]
    public void MainLayoutStyles_HeaderBookATourCta_DoesNotOverrideUnscrolledBackgroundWithGoldGradient()
    {
        // Arrange
        var cssPath = Path.Combine(FindRepoRoot(), "src", "ZeroCoolVenue.Shared.UI", "Layout", "SiteHeader.razor.css");
        File.Exists(cssPath).Should().BeTrue();

        // Act
        var css = File.ReadAllText(cssPath);

        // Assert
        css.Should().NotContain(".site-header:not(.is-scrolled) .site-cta");
    }

    [Fact]
    public void MainLayout_Footer_MatchesOasisCompanyAndContactUsStructure()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        cut.Find("footer a.site-footer__brand-link strong").TextContent.Trim().Should().Be("Oasis Grand Hall");
        cut.Find("footer a.site-footer__brand-link small").TextContent.Trim().Should().Be("Where Milestones Become Masterpieces.");

        var headings = cut.FindAll("footer h3.site-footer__heading").Select(h => h.TextContent.Trim()).ToList();
        headings.Should().Equal("Company", "Contact Us");

        var companyLinks = cut.FindAll("footer ul.site-footer__links a").ToList();
        companyLinks.Select(a => a.TextContent.Trim()).Should().Equal("Home", "Gallery", "Pricing", "Book a Tour", "About");
        companyLinks.First(a => a.TextContent.Trim() == "Pricing").GetAttribute("href").Should().Be("/weddings-events");

        var mapsLink = cut.Find("footer a.site-footer__contact-link[href^='https://www.google.com/maps/search/?api=1&query=']");
        mapsLink.InnerHtml.Should().Contain("<br");
    }

    [Fact]
    public void MainLayout_WhenOnThankYouRoute_AppliesIsThankYouShellClass()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("http://localhost/thank-you");

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var shell = cut.Find(".venue-shell");
        shell.ClassList.Should().Contain("is-thank-you");
        shell.ClassList.Should().NotContain("is-home");
    }

    [Fact]
    public void MainLayout_WhenOnPayRetainerRoute_AppliesIsPaymentShellClassAndActiveNav()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("http://localhost/pay-retainer");

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var shell = cut.Find(".venue-shell");
        shell.ClassList.Should().Contain("is-payment");
        shell.ClassList.Should().NotContain("is-home");

        var paymentLink = cut.Find("nav.site-nav a[href='/payment']");
        paymentLink.GetAttribute("aria-current").Should().Be("page");
        paymentLink.ClassList.Should().Contain("is-active");
    }

    [Fact]
    public void MainLayout_WhenOnPricingRoute_AppliesIsWeddingsEventsShellClassAndActiveNav()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("http://localhost/pricing");

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var shell = cut.Find(".venue-shell");
        shell.ClassList.Should().Contain("is-weddings-events");
        shell.ClassList.Should().NotContain("is-home");

        var pricingLink = cut.Find("nav.site-nav a[href='/weddings-events']");
        pricingLink.GetAttribute("aria-current").Should().Be("page");
        pricingLink.ClassList.Should().Contain("is-active");
    }

    [Fact]
    public void MainLayout_WhenDrawerIsClosed_SetsInertAndAriaHiddenOnMobileDrawer()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var drawer = cut.Find("#site-mobile-drawer");
        drawer.GetAttribute("aria-hidden").Should().Be("true");
        drawer.HasAttribute("inert").Should().BeTrue();
    }

    [Fact]
    public void MainLayout_FooterMapsLink_UsesTitleWithoutMismatchedAriaLabel()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var mapsLink = cut.Find("footer a.site-footer__contact-link[href^='https://www.google.com/maps/search/?api=1&query=']");
        mapsLink.GetAttribute("aria-label").Should().BeNull();
        mapsLink.GetAttribute("title").Should().Contain("Open Oasis Grand Hall address in maps");
    }

    [Fact]
    public void MainLayout_WhenCustomTenantNavigationReturned_WiresHeaderMobileDrawerAndFooterColumns()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        var customNav = new SiteNavigationConfigDto(
            HeaderLinks:
            [
                new SiteNavLinkDto("Corporate", "/corporate-events", IsVisible: true, SortOrder: 2),
                new SiteNavLinkDto("Hidden Link", "/hidden", IsVisible: false, SortOrder: 1),
                new SiteNavLinkDto("Home", "/", IsVisible: true, SortOrder: 0),
                new SiteNavLinkDto("Virtual Tour", "https://tours.example.com/oasis", IsVisible: true, SortOrder: 3, OpenInNewTab: true)
            ],
            PrimaryCta: new SiteNavLinkDto("Schedule Visit", "/book-a-tour", IsVisible: true, SortOrder: 0),
            UtilityLinks:
            [
                new SiteNavLinkDto("Check Dates", "/availability", IsVisible: true, SortOrder: 0),
                new SiteNavLinkDto("Hidden Util", "/secret", IsVisible: false, SortOrder: 1),
                new SiteNavLinkDto("Client Login", "/login", IsVisible: true, SortOrder: 2)
            ],
            FooterColumns:
            [
                new SiteFooterColumnDto(
                    Heading: "Resources",
                    Links:
                    [
                        new SiteNavLinkDto("FAQ", "/faq", IsVisible: true, SortOrder: 1),
                        new SiteNavLinkDto("Guide", "https://docs.example.com/guide", IsVisible: true, SortOrder: 0, OpenInNewTab: true)
                    ],
                    SortOrder: 1),
                new SiteFooterColumnDto(
                    Heading: "Discover",
                    Links:
                    [
                        new SiteNavLinkDto("Weddings", "/weddings", IsVisible: true, SortOrder: 0),
                        new SiteNavLinkDto("Hidden Item", "/none", IsVisible: false, SortOrder: 1)
                    ],
                    SortOrder: 0)
            ]);

        _cmsService.GetPublicNavigationAsync(false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(customNav));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert — desktop header links sorted & filtered, with noopener noreferrer on new-tab
        var headerLinks = cut.FindAll("nav.site-nav a").ToList();
        headerLinks.Select(a => a.TextContent.Trim()).Should().Equal("Home", "Corporate", "Virtual Tour");
        headerLinks[2].GetAttribute("target").Should().Be("_blank");
        headerLinks[2].GetAttribute("rel").Should().Be("noopener noreferrer");

        // Assert — mobile drawer mirrors desktop header, utility, and CTA
        var drawerLinks = cut.FindAll("nav.mobile-drawer__nav a").ToList();
        drawerLinks.Select(a => a.TextContent.Trim()).Should().Equal("Home", "Corporate", "Virtual Tour");
        cut.Find("a.site-cta").TextContent.Trim().Should().Be("Schedule Visit");
        cut.Find("a.mobile-drawer__cta").TextContent.Trim().Should().Be("Schedule Visit");

        var utilityLinks = cut.FindAll("details.site-utility .site-utility__menu a");
        utilityLinks.Select(a => a.TextContent.Trim()).Should().Equal("Check Dates", "Client Login");

        // Assert — footer columns rendered in SortOrder before Contact Us
        var headings = cut.FindAll("footer h3.site-footer__heading").Select(h => h.TextContent.Trim()).ToList();
        headings.Should().Equal("Discover", "Resources", "Contact Us");

        var footerLinks = cut.FindAll("footer ul.site-footer__links a").ToList();
        footerLinks.Select(a => a.TextContent.Trim()).Should().Equal("Weddings", "Guide", "FAQ");
        footerLinks[1].GetAttribute("target").Should().Be("_blank");
        footerLinks[1].GetAttribute("rel").Should().Be("noopener noreferrer");
    }

    [Fact]
    public async Task MainLayout_WhenPreviewRequestedWithoutVenueAdminAuthorization_LoadsPublishedAndHidesPreviewBanner()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("http://localhost/?preview=true");

        var customerPrincipal = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Role, AppRoles.VenueCustomer)], "TestAuth"));

        // Act
        var cut = RenderComponent<MainLayout>(parameters =>
            parameters.AddCascadingValue(Task.FromResult(new AuthenticationState(customerPrincipal))));

        // Assert
        await _cmsService.Received(1).GetPublicNavigationAsync(false, Arg.Any<CancellationToken>());
        await _cmsService.DidNotReceive().GetPublicNavigationAsync(true, Arg.Any<CancellationToken>());
        cut.FindAll("[data-testid='nav-preview-banner']").Should().BeEmpty();
    }

    [Fact]
    public async Task MainLayout_WhenPreviewRequestedByAuthorizedVenueAdmin_LoadsDraftNavigationAndRendersPreviewBanner()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        var draftNav = SiteNavigationDefaults.CreateDefault() with
        {
            HeaderLinks =
            [
                new SiteNavLinkDto("Home", "/", true, 0),
                new SiteNavLinkDto("Draft Gala", "/gala", true, 1)
            ]
        };

        _authorizationService.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Is<object?>(r => r == null), AppPolicies.RequireVenueAdmin)
            .Returns(AuthorizationResult.Success());
        _cmsService.GetPublicNavigationAsync(true, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(draftNav));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("http://localhost/?preview=true");

        var adminPrincipal = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Role, AppRoles.VenueAdmin)], "TestAuth"));

        // Act
        var cut = RenderComponent<MainLayout>(parameters =>
            parameters.AddCascadingValue(Task.FromResult(new AuthenticationState(adminPrincipal))));

        // Assert
        await _cmsService.Received(1).GetPublicNavigationAsync(true, Arg.Any<CancellationToken>());
        cut.Find("[data-testid='nav-preview-banner']").TextContent.Should().Contain("Previewing unpublished navigation draft");
        cut.FindAll("nav.site-nav a").Select(a => a.TextContent.Trim()).Should().Equal("Home", "Draft Gala");
    }

    [Fact]
    public void MainLayout_WhenNavigationContainsUnsafeUrlsOrFails_FiltersUnsafeLinksAndFallsBackToDefaults()
    {
        // Arrange — Part 1: unsafe URLs in navigation payload
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        var unsafeNav = new SiteNavigationConfigDto(
            HeaderLinks:
            [
                new SiteNavLinkDto("Home", "/", true, 0),
                new SiteNavLinkDto("XSS", "javascript:alert(1)", true, 1),
                new SiteNavLinkDto("ProtoRel", "//evil.example/phish", true, 2)
            ],
            PrimaryCta: new SiteNavLinkDto("Evil CTA", "javascript:void(0)", true, 0),
            UtilityLinks: [new SiteNavLinkDto("Data", "data:text/html,hi", true, 0)],
            FooterColumns:
            [
                new SiteFooterColumnDto(
                    "Company",
                    [new SiteNavLinkDto("Safe About", "/about", true, 0), new SiteNavLinkDto("Bad", "javascript:alert(2)", true, 1)],
                    0)
            ]);

        _cmsService.GetPublicNavigationAsync(false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(unsafeNav));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        cut.FindAll("a[href^='javascript:']").Should().BeEmpty();
        cut.FindAll("a[href^='data:']").Should().BeEmpty();
        cut.FindAll("a[href^='//']").Should().BeEmpty();
        cut.FindAll("nav.site-nav a").Select(a => a.TextContent.Trim()).Should().Equal("Home");
        cut.FindAll("a.site-cta").Should().BeEmpty();
        cut.FindAll("details.site-utility").Should().BeEmpty();
        cut.FindAll("footer ul.site-footer__links a").Select(a => a.TextContent.Trim()).Should().Equal("Safe About");

        // Arrange — Part 2: CMS service failure falls back to Oasis default navigation
        _cmsService.GetPublicNavigationAsync(false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Fail<SiteNavigationConfigDto>(500, "Unavailable"));

        var fallbackCut = RenderComponent<MainLayout>();
        fallbackCut.FindAll("nav.site-nav a").Select(a => a.TextContent.Trim()).Should().Equal(
            "Home",
            "Weddings & Events",
            "Gallery",
            "Payment",
            "About");
        fallbackCut.Find("a.site-cta").TextContent.Trim().Should().Be("Book a Tour");
        fallbackCut.FindAll("footer ul.site-footer__links a").Select(a => a.TextContent.Trim()).Should().Equal(
            "Home",
            "Gallery",
            "Pricing",
            "Book a Tour",
            "About");
    }

    [Fact]
    public void MainLayout_WhenHeaderAndFooterVariantsConfigured_AppliesExpectedChromeClassesWithoutAffectingDefaults()
    {
        // Arrange — Part 1: default Oasis floating header + classic footer
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme());

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisHomePageResponse()));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(homePageService);

        var defaultCut = RenderComponent<MainLayout>();
        var defaultHeader = defaultCut.Find("header");
        var defaultFooter = defaultCut.Find("footer");
        defaultHeader.ClassList.Should().Contain("site-header");
        defaultHeader.ClassList.Should().NotContain("site-header--solid");
        defaultHeader.ClassList.Should().NotContain("site-header--centered");
        defaultFooter.ClassList.Should().Contain("site-footer");
        defaultFooter.ClassList.Should().NotContain("site-footer--compact");
        defaultFooter.ClassList.Should().NotContain("site-footer--centered");

        // Arrange — Part 2: solid header + centered footer
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme() with
            {
                HeaderVariant = HeaderVariants.Solid,
                FooterVariant = FooterVariants.Centered
            });

        var solidCut = RenderComponent<MainLayout>();
        solidCut.Find("header").ClassList.Should().Contain("site-header--solid");
        solidCut.Find("footer").ClassList.Should().Contain("site-footer--centered");

        // Arrange — Part 3: centered header + compact footer
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateOasisTheme() with
            {
                HeaderVariant = HeaderVariants.Centered,
                FooterVariant = FooterVariants.Compact
            });

        var centeredCut = RenderComponent<MainLayout>();
        centeredCut.Find("header").ClassList.Should().Contain("site-header--centered");
        centeredCut.Find("footer").ClassList.Should().Contain("site-footer--compact");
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
