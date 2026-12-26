using System.Security.Claims;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Layout;

namespace ZeroCoolVenue.Tests.Features.Localization;

public sealed class LanguageRoutingUnitTests
{
    private static readonly SupportedLanguageDto English = LanguageContext.DefaultEnglishLanguage;

    private static readonly SupportedLanguageDto Spanish = new(
        Id: Guid.Parse("11111111-1111-1111-1111-111111111101"),
        CultureCode: "es-US",
        ParentCultureCode: null,
        EnglishName: "Spanish (US)",
        NativeName: "Español",
        UrlPrefix: "es",
        IsDefault: false,
        IsActive: true,
        SortOrder: 1);

    private static readonly SupportedLanguageDto Bengali = new(
        Id: Guid.Parse("11111111-1111-1111-1111-111111111102"),
        CultureCode: "bn",
        ParentCultureCode: null,
        EnglishName: "Bengali",
        NativeName: "বাংলা",
        UrlPrefix: "bn",
        IsDefault: false,
        IsActive: true,
        SortOrder: 2);

    private static readonly SupportedLanguageDto HonduranSpanish = new(
        Id: Guid.Parse("11111111-1111-1111-1111-111111111103"),
        CultureCode: "es-HN",
        ParentCultureCode: "es-US",
        EnglishName: "Spanish (Honduras)",
        NativeName: "Español (Honduras)",
        UrlPrefix: "es-hn",
        IsDefault: false,
        IsActive: true,
        SortOrder: 3);

    [Fact]
    public void ParsePath_ExtractsEnabledPrefixAndLogicalPath()
    {
        IReadOnlyList<SupportedLanguageDto> enabled = [English, Spanish, HonduranSpanish];

        var rootEs = LocalizationPathHelper.ParsePath("/es", enabled);
        rootEs.HasPrefix.Should().BeTrue();
        rootEs.Language.CultureCode.Should().Be("es-US");
        rootEs.LogicalPath.Should().Be("/");

        var aboutEs = LocalizationPathHelper.ParsePath("/es/about", enabled);
        aboutEs.HasPrefix.Should().BeTrue();
        aboutEs.Language.CultureCode.Should().Be("es-US");
        aboutEs.LogicalPath.Should().Be("/about");

        var aboutHn = LocalizationPathHelper.ParsePath("/es-hn/about", enabled);
        aboutHn.HasPrefix.Should().BeTrue();
        aboutHn.Language.CultureCode.Should().Be("es-HN");
        aboutHn.LogicalPath.Should().Be("/about");

        var unprefixed = LocalizationPathHelper.ParsePath("/about", enabled);
        unprefixed.HasPrefix.Should().BeFalse();
        unprefixed.Language.CultureCode.Should().Be("en-US");
        unprefixed.LogicalPath.Should().Be("/about");

        var disabledPrefix = LocalizationPathHelper.ParsePath("/bn/about", enabled);
        disabledPrefix.HasPrefix.Should().BeFalse();
        disabledPrefix.Language.CultureCode.Should().Be("en-US");
        disabledPrefix.LogicalPath.Should().Be("/bn/about");
    }

    [Fact]
    public void BuildLocalizedPath_PrefixesPublicRoutesAndSkipsAdminAndExternalUrls()
    {
        LocalizationPathHelper.BuildLocalizedPath("/", "es").Should().Be("/es");
        LocalizationPathHelper.BuildLocalizedPath("/about", "es").Should().Be("/es/about");
        LocalizationPathHelper.BuildLocalizedPath("/gallery?category=Weddings", "es").Should().Be("/es/gallery?category=Weddings");
        LocalizationPathHelper.BuildLocalizedPath("/about", "").Should().Be("/about");

        // Non-localized app paths and external links remain untouched
        LocalizationPathHelper.BuildLocalizedPath("/admin/pages", "es").Should().Be("/admin/pages");
        LocalizationPathHelper.BuildLocalizedPath("/superadmin", "es").Should().Be("/superadmin");
        LocalizationPathHelper.BuildLocalizedPath("/login", "es").Should().Be("/login");
        LocalizationPathHelper.BuildLocalizedPath("/portal", "es").Should().Be("/portal");
        LocalizationPathHelper.BuildLocalizedPath("https://example.com/test", "es").Should().Be("https://example.com/test");
        LocalizationPathHelper.BuildLocalizedPath("mailto:events@oasisgrandhall.com", "es").Should().Be("mailto:events@oasisgrandhall.com");
        LocalizationPathHelper.BuildLocalizedPath("#contact", "es").Should().Be("#contact");

        // Reject unsafe schemes and protocol-relative open redirects
        LocalizationPathHelper.BuildLocalizedPath("javascript:alert(1)", "es").Should().Be("/es");
        LocalizationPathHelper.BuildLocalizedPath("//evil.com/phish", "es").Should().Be("/es");
    }

    [Fact]
    public void BuildSwitchUrl_PreservesCurrentPathAndQueryStringAcrossLanguages()
    {
        IReadOnlyList<SupportedLanguageDto> enabled = [English, Spanish, Bengali];

        LocalizationPathHelper.BuildSwitchUrl("/es/gallery?category=Weddings", enabled, English)
            .Should().Be("/gallery?category=Weddings");

        LocalizationPathHelper.BuildSwitchUrl("/es/gallery?category=Weddings", enabled, Bengali)
            .Should().Be("/bn/gallery?category=Weddings");

        LocalizationPathHelper.BuildSwitchUrl("/es/gallery?category=Weddings", enabled, Spanish)
            .Should().Be("/es/gallery?category=Weddings");

        LocalizationPathHelper.BuildSwitchUrl("/", enabled, Spanish)
            .Should().Be("/es");

        LocalizationPathHelper.BuildSwitchUrl("/es", enabled, English)
            .Should().Be("/");
    }

    [Fact]
    public void BuildAlternateLinks_EmitsHreflangForEnabledLanguagesAndXDefaultOnlyWhenMultiLanguage()
    {
        var single = LocalizationPathHelper.BuildAlternateLinks("oasisgrandhall.com", "/about", [English]);
        single.Should().BeEmpty();

        var multi = LocalizationPathHelper.BuildAlternateLinks("oasisgrandhall.com", "/about", [English, Spanish, Bengali]);
        multi.Should().ContainEquivalentOf(new AlternateLanguageLink("en-US", "https://oasisgrandhall.com/about"));
        multi.Should().ContainEquivalentOf(new AlternateLanguageLink("es-US", "https://oasisgrandhall.com/es/about"));
        multi.Should().ContainEquivalentOf(new AlternateLanguageLink("bn", "https://oasisgrandhall.com/bn/about"));
        multi.Should().ContainEquivalentOf(new AlternateLanguageLink("x-default", "https://oasisgrandhall.com/about"));
    }
}

public sealed class LanguageRoutingUiTests : TestContext
{
    private static readonly SupportedLanguageDto English = LanguageContext.DefaultEnglishLanguage;

    private static readonly SupportedLanguageDto Spanish = new(
        Id: Guid.Parse("22222222-2222-2222-2222-222222222201"),
        CultureCode: "es-US",
        ParentCultureCode: null,
        EnglishName: "Spanish (US)",
        NativeName: "Español",
        UrlPrefix: "es",
        IsDefault: false,
        IsActive: true,
        SortOrder: 1);

    private static readonly SupportedLanguageDto Bengali = new(
        Id: Guid.Parse("22222222-2222-2222-2222-222222222202"),
        CultureCode: "bn",
        ParentCultureCode: null,
        EnglishName: "Bengali",
        NativeName: "বাংলা",
        UrlPrefix: "bn",
        IsDefault: false,
        IsActive: true,
        SortOrder: 2);

    [Fact]
    public void LanguageSwitcher_WhenOnlyEnglishEnabled_RendersNothing()
    {
        var languageContext = new LanguageContext();
        languageContext.SetLanguage(English, [English]);
        Services.AddSingleton<ILanguageContext>(languageContext);

        var cut = RenderComponent<LanguageSwitcher>();

        cut.Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public void LanguageSwitcher_WhenMultipleLanguagesEnabled_RendersDropdownWithNativeNamesAndPreservedQuery()
    {
        var languageContext = new LanguageContext();
        languageContext.SetLanguage(Spanish, [English, Spanish, Bengali]);
        Services.AddSingleton<ILanguageContext>(languageContext);

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/es/gallery?category=Weddings");

        var cut = RenderComponent<LanguageSwitcher>();

        cut.Find("[data-testid='language-switcher']").Should().NotBeNull();

        var links = cut.FindAll("a[role='menuitem']").ToList();
        links.Should().HaveCount(3);

        links[0].TextContent.Should().Contain("English");
        links[0].GetAttribute("href").Should().Be("/gallery?category=Weddings");
        links[0].GetAttribute("hreflang").Should().Be("en-US");
        links[0].GetAttribute("data-enhance-nav").Should().Be("false");

        links[1].TextContent.Should().Contain("Español");
        links[1].GetAttribute("href").Should().Be("/es/gallery?category=Weddings");
        links[1].GetAttribute("aria-current").Should().Be("true");

        links[2].TextContent.Should().Contain("বাংলা");
        links[2].GetAttribute("href").Should().Be("/bn/gallery?category=Weddings");
    }

    [Fact]
    public void MainLayout_WhenSpanishActiveOnEsHome_AppliesIsHomeAndPrefixesInternalLinks()
    {
        var languageContext = new LanguageContext();
        languageContext.SetLanguage(Spanish, [English, Spanish]);
        Services.AddSingleton<ILanguageContext>(languageContext);

        var themeService = Substitute.For<ITenantThemeService>();
        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                VenueName: "Oasis Grand Hall",
                Tagline: "Where Milestones Become Masterpieces.",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
                BodyFont: "\"Inter\", \"Segoe UI\", sans-serif"));

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageResponse>(404, "not set"));

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetPublicNavigationAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(SiteNavigationDefaults.CreateDefault()));

        var authService = Substitute.For<IAuthorizationService>();
        authService.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());

        Services.AddSingleton(themeService);
        Services.AddSingleton(homePageService);
        Services.AddSingleton(cmsService);
        Services.AddSingleton(authService);

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/es");

        var cut = RenderComponent<MainLayout>();

        cut.Find(".venue-shell").ClassList.Should().Contain("is-home");
        cut.Find("[data-testid='language-switcher']").Should().NotBeNull();
        cut.Find("[data-testid='mobile-language-switcher']").Should().NotBeNull();
        cut.Find("a.site-brand").GetAttribute("href").Should().Be("/es");
        cut.Find("nav.site-nav a[href='/es/about']").Should().NotBeNull();
        cut.Find("a.site-cta").GetAttribute("href").Should().Be("/es/book-a-tour");
    }

    [Fact]
    public void StorefrontSeoHead_WhenMultipleLanguagesEnabled_EmitsLocalizedCanonicalAndHreflangAlternates()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        var languageContext = new LanguageContext();
        languageContext.SetLanguage(Spanish, [English, Spanish, Bengali]);
        Services.AddSingleton<ILanguageContext>(languageContext);

        var profile = new StorefrontVenueProfileResponse(
            VenueName: "Oasis Grand Hall",
            Slug: "oasis-grand-hall",
            Tagline: "Timeless Elegance",
            PrimaryHost: "oasisgrandhall.com",
            TimeZoneId: "America/Chicago",
            ContactPhone: "(405) 555-0100",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            DepositAmountCents: 50000,
            DepositNonRefundable: true,
            BalanceDueDaysBeforeEvent: 30,
            TourHoursSummary: "Mon-Sat");

        var headOutlet = RenderComponent<HeadOutlet>();
        RenderComponent<StorefrontSeoHead>(parameters => parameters
            .Add(p => p.Title, "Sobre Nosotros | Oasis Grand Hall")
            .Add(p => p.Description, "Descripción del salón.")
            .Add(p => p.CanonicalPath, "/about")
            .Add(p => p.VenueProfile, profile)
            .Add(p => p.IncludeEventVenueJsonLd, false));

        headOutlet.Markup.Should().Contain("rel=\"canonical\" href=\"https://oasisgrandhall.com/es/about\"");
        headOutlet.Markup.Should().Contain("rel=\"alternate\" hreflang=\"en-US\" href=\"https://oasisgrandhall.com/about\"");
        headOutlet.Markup.Should().Contain("rel=\"alternate\" hreflang=\"es-US\" href=\"https://oasisgrandhall.com/es/about\"");
        headOutlet.Markup.Should().Contain("rel=\"alternate\" hreflang=\"bn\" href=\"https://oasisgrandhall.com/bn/about\"");
        headOutlet.Markup.Should().Contain("rel=\"alternate\" hreflang=\"x-default\" href=\"https://oasisgrandhall.com/about\"");
    }

    [Fact]
    public void LocalizedPageGuard_WhenPrefixIsNotEnabled_RendersPageNotFound()
    {
        var languageContext = new LanguageContext();
        languageContext.SetLanguage(English, [English, Spanish]);
        Services.AddSingleton<ILanguageContext>(languageContext);

        var cut = RenderComponent<LocalizedPageGuard>(parameters => parameters
            .Add(p => p.LangPrefix, "bn")
            .AddChildContent("<p data-testid='secret-body'>Should not render</p>"));

        cut.FindAll("[data-testid='secret-body']").Should().BeEmpty();
        cut.Find("[data-testid='not-found-hero']").Should().NotBeNull();
    }
}
