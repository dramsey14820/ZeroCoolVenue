using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Platform;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Layout;
using ZeroCoolVenue.Web.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;
using HomePage = ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home;

namespace ZeroCoolVenue.Tests.Features.Platform;

public sealed class PlatformLandingTests : TestContext
{
    private readonly IHomePageService _home = Substitute.For<IHomePageService>();
    private readonly IStorefrontCatalogService _store = Substitute.For<IStorefrontCatalogService>();
    private readonly ITenantThemeService _theme = Substitute.For<ITenantThemeService>();
    private readonly ICmsService _cms = Substitute.For<ICmsService>();
    private readonly IAuthorizationService _authorization = Substitute.For<IAuthorizationService>();

    private static TenantThemeSnapshot CreateTheme(string venueName, bool isPlatformRoot) => new(
        VenueName: venueName,
        Tagline: "T",
        PrimaryColor: "#14213d",
        SecondaryColor: "#f8f7f4",
        AccentColor: "#b89558",
        TextColor: "#15181c",
        HeadingFont: "serif",
        BodyFont: "sans-serif",
        IsPlatformRoot: isPlatformRoot);

    private void RegisterServices(TenantThemeSnapshot theme)
    {
        _theme.GetCurrentThemeAsync(Arg.Any<CancellationToken>()).Returns(theme);
        _home.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageResponse>(404, "none"));
        _store.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "none"));
        _cms.GetPublicNavigationAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(SiteNavigationDefaults.CreateDefault()));

        Services.AddSingleton(_theme);
        Services.AddSingleton(_home);
        Services.AddSingleton(_store);
        Services.AddSingleton(_cms);
        Services.AddSingleton(_authorization);
    }

    [Fact]
    public async Task MainLayout_OnPlatformRoot_RendersPlatformShellAndSkipsHomePageService()
    {
        // Arrange
        RegisterServices(CreateTheme("ZeroCoolVenue", isPlatformRoot: true));

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        cut.Find(".platform-shell").Should().NotBeNull();
        var header = cut.Find("[data-testid='platform-header']");
        header.TextContent.Should().Contain("ZeroCoolVenue");
        header.QuerySelector("a[href='/login']").Should().NotBeNull();
        cut.Find("[data-testid='platform-footer']").Should().NotBeNull();
        cut.FindAll("a[href='/book-a-tour']").Should().BeEmpty();
        cut.FindAll(".venue-shell").Should().BeEmpty();
        cut.FindAll("#site-mobile-drawer").Should().BeEmpty();
        await _home.DidNotReceive().GetPublicHomePageAsync(Arg.Any<CancellationToken>());
        await _cms.DidNotReceive().GetPublicNavigationAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void MainLayout_OnTenantHost_KeepsVenueShell()
    {
        // Arrange
        RegisterServices(CreateTheme("Oasis Grand Hall", isPlatformRoot: false));

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        cut.Find(".venue-shell").ClassList.Should().Contain("is-home");
        cut.Find("#site-mobile-drawer").Should().NotBeNull();
        cut.FindAll(".platform-shell").Should().BeEmpty();
    }

    [Fact]
    public async Task Home_OnPlatformRoot_RendersPlatformLandingWithoutTenantServiceCalls()
    {
        // Arrange
        RegisterServices(CreateTheme("ZeroCoolVenue", isPlatformRoot: true));

        // Act
        var cut = RenderComponent<HomePage>();

        // Assert
        cut.Find("[data-testid='platform-hero']").Should().NotBeNull();
        cut.FindAll(".luxury-home").Should().BeEmpty();
        await _home.DidNotReceive().GetPublicHomePageAsync(Arg.Any<CancellationToken>());
        await _cms.DidNotReceive().GetPublicNavigationAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await _store.DidNotReceive().GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void PlatformLanding_RendersHeroWithDemoAndSignInActions()
    {
        // Act
        var cut = RenderComponent<PlatformLanding>();

        // Assert
        var hero = cut.Find("section[data-testid='platform-hero']");
        hero.GetAttribute("aria-labelledby").Should().Be("platform-hero-heading");
        hero.QuerySelector(".eyebrow")!.TextContent.Should().Contain("White-Label Venue Platform");
        cut.Find("h1#platform-hero-heading").TextContent.Should().Contain("beautifully branded");

        var demo = hero.QuerySelector("a.btn-luxury[href^='mailto:hello@zerocoolvenue.com']");
        demo.Should().NotBeNull();
        demo!.ClassList.Should().NotContain("btn-luxury--outline");
        demo.TextContent.Should().Contain("Request a Demo");

        var signIn = hero.QuerySelector("a.btn-luxury.btn-luxury--outline");
        signIn.Should().NotBeNull();
        signIn!.GetAttribute("href").Should().Be("/login");
    }

    [Fact]
    public void PlatformLanding_RendersSixFeatureCards()
    {
        // Act
        var cut = RenderComponent<PlatformLanding>();

        // Assert
        var features = cut.Find("section#features");
        features.QuerySelector("h2").Should().NotBeNull();

        var cards = features.QuerySelectorAll("[data-testid='platform-feature']");
        cards.Length.Should().Be(6);
        cards.Should().OnlyContain(card => card.QuerySelector("h3") != null);
        cards.Select(card => card.QuerySelector("h3")!.TextContent.Trim()).Should().Equal(
            "Branded Storefront",
            "Tour Booking",
            "Inquiry & Reservation Pipeline",
            "Online Payments",
            "Calendar Sync",
            "Custom Domains");
    }

    [Fact]
    public void PlatformLanding_RendersThreeHowItWorksSteps()
    {
        // Act
        var cut = RenderComponent<PlatformLanding>();

        // Assert
        var section = cut.Find("section#how-it-works");
        section.QuerySelector("h2").Should().NotBeNull();
        section.QuerySelectorAll("ol.platform-steps > li").Length.Should().Be(3);
    }

    [Fact]
    public void PlatformLanding_RendersContactCtaWithMailtoLink()
    {
        // Act
        var cut = RenderComponent<PlatformLanding>();

        // Assert
        var contact = cut.Find("section#contact[data-testid='platform-cta']");
        contact.QuerySelector("h2")!.TextContent.Should().NotBeNullOrWhiteSpace();

        var email = contact.QuerySelector("a.btn-luxury.btn-luxury--gold");
        email.Should().NotBeNull();
        email!.GetAttribute("href").Should().StartWith("mailto:hello@zerocoolvenue.com");
        email.TextContent.Should().Contain("hello@zerocoolvenue.com");
    }

    [Fact]
    public async Task ThemeService_FlagsOnlyPlatformTheme()
    {
        // Arrange
        var platformContext = new TenantContext();
        platformContext.SetPlatformRoot();
        var unresolvedContext = new TenantContext();

        // Act
        var platformTheme = await new TenantContextThemeService(platformContext).GetCurrentThemeAsync();
        var fallbackTheme = await new TenantContextThemeService(unresolvedContext).GetCurrentThemeAsync();

        // Assert
        platformTheme.IsPlatformRoot.Should().BeTrue();
        platformTheme.VenueName.Should().Be("ZeroCoolVenue");
        fallbackTheme.IsPlatformRoot.Should().BeFalse();
    }
}
