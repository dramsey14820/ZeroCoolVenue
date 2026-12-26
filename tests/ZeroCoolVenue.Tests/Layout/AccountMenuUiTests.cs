using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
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
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Layout;

namespace ZeroCoolVenue.Tests.Layout;

public sealed class AccountMenuHelperTests
{
    [Fact]
    public void Create_ReturnsNull_ForAnonymousPrincipal()
    {
        AccountMenuHelper.Create(new ClaimsPrincipal(new ClaimsIdentity()), allowSuperAdminRoute: true)
            .Should().BeNull();
        AccountMenuHelper.Create(null, allowSuperAdminRoute: true).Should().BeNull();
    }

    [Theory]
    [InlineData(AppRoles.Administrator, true, "/superadmin", "Platform Administrator", "Platform Dashboard")]
    [InlineData(AppRoles.Administrator, false, "/admin", "Platform Administrator", "Venue Admin")]
    [InlineData(AppRoles.VenueAdmin, true, "/admin", "Venue Admin", "Venue Admin")]
    [InlineData(AppRoles.VenueCustomer, true, "/portal", "Customer", "My Portal")]
    public void Create_MapsRoleToDashboardAndLabels(
        string role,
        bool allowSuperAdmin,
        string href,
        string roleLabel,
        string dashboardLabel)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Email, "user@example.com"),
            new Claim(AppClaimTypes.FullName, "Test User"),
            new Claim(ClaimTypes.Role, role)
        ], "TestAuth"));

        var user = AccountMenuHelper.Create(principal, allowSuperAdmin);

        user.Should().NotBeNull();
        user!.DisplayName.Should().Be("Test User");
        user.Email.Should().Be("user@example.com");
        user.DashboardHref.Should().Be(href);
        user.RoleLabel.Should().Be(roleLabel);
        user.DashboardLabel.Should().Be(dashboardLabel);
    }

    [Theory]
    [InlineData("/admin", true)]
    [InlineData("/admin/pages", true)]
    [InlineData("/admin/pages/123?x=1", true)]
    [InlineData("/superadmin", true)]
    [InlineData("/superadmin/tenants/1", true)]
    [InlineData("/administrators", false)]
    [InlineData("/", false)]
    [InlineData("/portal", false)]
    [InlineData("/book-a-tour", false)]
    public void ShouldHidePrimaryCta_OnlyOnAdminAndSuperAdminRoutes(string path, bool expected)
    {
        AccountMenuHelper.ShouldHidePrimaryCta(path).Should().Be(expected);
    }

    [Fact]
    public void FilterUtilityLinks_RemovesSignInRegisterAndPortal_OnlyWhenSignedIn()
    {
        IReadOnlyList<SiteNavLinkDto> links =
        [
            new("Availability", "/availability", true, 0),
            new("Portal", "/portal", true, 1),
            new("Sign In", "/login", true, 2)
        ];
        var user = new AccountMenuUser("N", null, "Customer", "/portal", "My Portal");

        AccountMenuHelper.FilterUtilityLinks(links, null).Select(l => l.Label)
            .Should().Equal("Availability", "Portal", "Sign In");
        AccountMenuHelper.FilterUtilityLinks(links, user).Select(l => l.Label)
            .Should().Equal("Availability");
    }
}

public sealed class AccountMenuUiTests : TestContext
{
    private readonly ICmsService _cms = Substitute.For<ICmsService>();
    private readonly IAuthorizationService _authorization = Substitute.For<IAuthorizationService>();
    private readonly IHomePageService _home = Substitute.For<IHomePageService>();
    private readonly IStorefrontCatalogService _store = Substitute.For<IStorefrontCatalogService>();
    private readonly ITenantThemeService _theme = Substitute.For<ITenantThemeService>();

    private void RegisterServices(bool isPlatformRoot)
    {
        _cms.GetPublicNavigationAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(SiteNavigationDefaults.CreateDefault()));
        _authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());
        _home.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageResponse>(404, "none"));
        _store.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "none"));
        _theme.GetCurrentThemeAsync(Arg.Any<CancellationToken>()).Returns(new TenantThemeSnapshot(
            VenueName: isPlatformRoot ? "ZeroCoolVenue" : "Oasis Grand Hall",
            Tagline: "Tagline",
            PrimaryColor: "#093d2f",
            SecondaryColor: "#faf7f2",
            AccentColor: "#a98754",
            TextColor: "#000000",
            HeadingFont: "serif",
            BodyFont: "sans-serif",
            IsPlatformRoot: isPlatformRoot));

        Services.AddSingleton(_cms);
        Services.AddSingleton(_authorization);
        Services.AddSingleton(_home);
        Services.AddSingleton(_store);
        Services.AddSingleton(_theme);
    }

    private static ClaimsPrincipal Principal(string role, string name = "Pat Example", string email = "pat@example.com") =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Email, email),
            new Claim(AppClaimTypes.FullName, name),
            new Claim(ClaimTypes.Role, role)
        ], "TestAuth"));

    private IRenderedComponent<MainLayout> RenderLayout(ClaimsPrincipal? user, string url)
    {
        Services.GetRequiredService<FakeNavigationManager>().NavigateTo(url);
        return RenderComponent<MainLayout>(parameters =>
        {
            if (user is not null)
            {
                parameters.AddCascadingValue(Task.FromResult(new AuthenticationState(user)));
            }
        });
    }

    [Fact]
    public void SiteHeader_UtilityTrigger_UsesHamburgerIconWithThreeLinesAndNoUserSilhouette()
    {
        RegisterServices(isPlatformRoot: false);

        var cut = RenderLayout(null, "http://localhost/");

        var icon = cut.Find("details.site-utility summary.site-utility__trigger svg.site-utility__icon");
        icon.QuerySelectorAll("line").Should().HaveCount(3);
        icon.QuerySelectorAll("circle").Should().BeEmpty();
    }

    [Fact]
    public void MainLayout_Anonymous_KeepsSignInUtilityLinkAndBookATourCta()
    {
        RegisterServices(isPlatformRoot: false);

        var cut = RenderLayout(null, "http://localhost/");

        cut.FindAll("details.site-utility .site-utility__menu a").Select(a => a.TextContent.Trim())
            .Should().Equal("Availability", "Portal", "Sign In");
        cut.FindAll("[data-testid='account-panel']").Should().BeEmpty();
        cut.Find("header a.site-cta").TextContent.Trim().Should().Be("Book a Tour");
    }

    [Fact]
    public void MainLayout_SignedInCustomer_ShowsAccountPanelWithSignOutInsteadOfSignIn()
    {
        RegisterServices(isPlatformRoot: false);

        var cut = RenderLayout(Principal(AppRoles.VenueCustomer), "http://localhost/");

        var panel = cut.Find("details.site-utility [data-testid='account-panel']");
        panel.TextContent.Should().Contain("Pat Example");
        panel.TextContent.Should().Contain("pat@example.com");
        panel.QuerySelector("a.account-panel__link")!.GetAttribute("href").Should().Be("/portal");
        panel.QuerySelector("a.account-panel__link")!.TextContent.Trim().Should().Be("My Portal");

        var form = panel.QuerySelector("form[data-testid='sign-out-form']");
        form.Should().NotBeNull();
        form!.GetAttribute("method").Should().Be("post");
        form.GetAttribute("action").Should().Be("/logout");
        form.QuerySelector("button")!.TextContent.Trim().Should().Be("Sign Out");

        cut.FindAll("a[href='/login']").Should().BeEmpty();
        cut.FindAll("details.site-utility .site-utility__menu > a").Select(a => a.TextContent.Trim())
            .Should().Equal("Availability");
        cut.FindAll(".mobile-drawer [data-testid='account-panel']").Should().HaveCount(1);
    }

    [Theory]
    [InlineData("http://localhost/admin")]
    [InlineData("http://localhost/admin/pages")]
    public void MainLayout_SignedInVenueAdmin_HidesBookATourOnAdminRoutes(string url)
    {
        RegisterServices(isPlatformRoot: false);

        var cut = RenderLayout(Principal(AppRoles.VenueAdmin), url);

        cut.FindAll("a.site-cta").Should().BeEmpty();
        cut.FindAll(".mobile-drawer__cta").Should().BeEmpty();
        cut.Find("[data-testid='account-panel'] a.account-panel__link")
            .GetAttribute("href").Should().Be("/admin");
        cut.FindAll("a[href='/login']").Should().BeEmpty();
    }

    [Fact]
    public void MainLayout_SignedInVenueAdmin_KeepsBookATourOnPublicRoutes()
    {
        RegisterServices(isPlatformRoot: false);

        var cut = RenderLayout(Principal(AppRoles.VenueAdmin), "http://localhost/gallery");

        cut.Find("a.site-cta").TextContent.Trim().Should().Be("Book a Tour");
    }

    [Fact]
    public void PlatformHeader_Anonymous_ShowsSignInAndRequestADemo()
    {
        RegisterServices(isPlatformRoot: true);

        var cut = RenderLayout(null, "http://zerocoolvenue.localtest.me/");

        var header = cut.Find("[data-testid='platform-header']");
        header.QuerySelector("a[href='/login']").Should().NotBeNull();
        header.TextContent.Should().Contain("Request a Demo");
    }

    [Fact]
    public void PlatformHeader_SignedInAdministratorOnSuperAdmin_ShowsAccountAndHidesSignInAndDemo()
    {
        RegisterServices(isPlatformRoot: true);

        var cut = RenderLayout(
            Principal(AppRoles.Administrator, "Platform Owner", "owner@zerocoolvenue.local"),
            "http://zerocoolvenue.localtest.me/superadmin");

        var header = cut.Find("[data-testid='platform-header']");
        header.QuerySelector("a[href='/login']").Should().BeNull();
        header.QuerySelector("nav.platform-header__nav").Should().BeNull();
        header.TextContent.Should().NotContain("Request a Demo");
        header.TextContent.Should().NotContain("Sign In");
        header.TextContent.Should().Contain("Platform Owner");
        header.QuerySelector("a.account-panel__link")!.GetAttribute("href").Should().Be("/superadmin");
        header.QuerySelector("form[action='/logout'] button")!.TextContent.Trim().Should().Be("Sign Out");
    }
}
