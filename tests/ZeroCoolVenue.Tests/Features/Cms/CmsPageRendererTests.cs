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
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Cms;

public sealed class CmsPageRendererTests : TestContext
{
    private static TenantThemeSnapshot CreateTenantTheme(bool isPlatformRoot = false) =>
        isPlatformRoot
            ? new TenantThemeSnapshot(
                VenueName: "ZeroCoolVenue",
                Tagline: "Multi-Tenant Event Venue Platform",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
                BodyFont: "\"Inter\", sans-serif",
                IsPlatformRoot: true)
            : new TenantThemeSnapshot(
                VenueName: "Oasis Grand Hall",
                Tagline: "Timeless Elegance",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
                BodyFont: "\"Inter\", sans-serif");

    private static StorefrontSnapshotResponse CreateSnapshot() =>
        new(
            Profile: new StorefrontVenueProfileResponse(
                VenueName: "Oasis Grand Hall",
                Slug: "oasis-grand-hall",
                Tagline: "Timeless Elegance",
                PrimaryHost: "oasisgrandhall.com",
                TimeZoneId: "America/Chicago",
                ContactPhone: "(405) 506-0289",
                ContactEmail: "events@oasisgrandhall.com",
                AddressLine: "6009 Northwest Expy",
                CityStateZip: "Oklahoma City, OK 73132",
                DepositAmountCents: 50000,
                DepositNonRefundable: true,
                BalanceDueDaysBeforeEvent: 30,
                TourHoursSummary: "Monday–Saturday, 11:00 AM–7:00 PM (America/Chicago)"),
            Spaces: [],
            Packages: [],
            FeaturedGallery: []);

    private (ICmsService Cms, IStorefrontCatalogService Catalog, ITenantThemeService Theme, IAuthorizationService Auth) RegisterDependencies(
        bool isPlatformRoot = false,
        bool authorizeVenueAdmin = false)
    {
        var cms = Substitute.For<ICmsService>();
        var catalog = Substitute.For<IStorefrontCatalogService>();
        var theme = Substitute.For<ITenantThemeService>();
        var auth = Substitute.For<IAuthorizationService>();

        theme.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateTenantTheme(isPlatformRoot));

        catalog.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(CreateSnapshot()));

        auth.AuthorizeAsync(
                Arg.Any<ClaimsPrincipal>(),
                Arg.Is<object?>(r => r == null),
                AppPolicies.RequireVenueAdmin)
            .Returns(authorizeVenueAdmin ? AuthorizationResult.Success() : AuthorizationResult.Failed());

        Services.AddSingleton(cms);
        Services.AddSingleton(catalog);
        Services.AddSingleton(theme);
        Services.AddSingleton(auth);

        return (cms, catalog, theme, auth);
    }

    private IRenderedFragment RenderDynamicPageWithAuthState(
        ClaimsPrincipal user,
        string slug)
    {
        var authState = Task.FromResult(new AuthenticationState(user));
        return Render(builder =>
        {
            builder.OpenComponent<CascadingValue<Task<AuthenticationState>>>(0);
            builder.AddAttribute(1, "Value", authState);
            builder.AddAttribute(2, "ChildContent", (RenderFragment)(childBuilder =>
            {
                childBuilder.OpenComponent<DynamicCmsPage>(0);
                childBuilder.AddAttribute(1, nameof(DynamicCmsPage.Slug), slug);
                childBuilder.CloseComponent();
            }));
            builder.CloseComponent();
        });
    }

    [Fact]
    public void DynamicCmsPage_RendersAll8TypedBlocksSafelyAndBlocksUnsafeUrlsAndScripts()
    {
        // Arrange
        var (cms, _, _, _) = RegisterDependencies();
        var page = new PublicCmsPageResponse(
            Id: Guid.NewGuid(),
            Slug: "corporate-retreats",
            Title: "Corporate Retreats",
            MetaDescription: "Executive meetings and private retreats.",
            IsBuiltIn: false,
            IsPreview: false,
            Blocks:
            [
                new CmsBlockDto(
                    Id: "hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Corporate",
                    Heading: "Executive Retreats in Style",
                    Subheading: "Host offsites with AV and hospitality.",
                    CtaLabel: "Book a Tour",
                    CtaHref: "/book-a-tour",
                    SecondaryCtaLabel: "Unsafe Link",
                    SecondaryCtaHref: "javascript:alert(1)"),
                new CmsBlockDto(
                    Id: "split",
                    Type: CmsBlockTypes.SplitTextMedia,
                    SortOrder: 1,
                    Eyebrow: "Spaces",
                    Heading: "Designed for Focus",
                    Body: "First paragraph.\n\nSecond paragraph.",
                    MediaUrl: "/uploads/tenants/oasis-grand-hall/homepage/fireside-room.png",
                    MediaAlt: "Fireside room setup"),
                new CmsBlockDto(
                    Id: "cards",
                    Type: CmsBlockTypes.FeatureCards,
                    SortOrder: 2,
                    Items:
                    [
                        new CmsBlockItemDto("High-Speed Wi-Fi", "Dedicated business bandwidth.", LinkLabel: "View Spaces", LinkHref: "/weddings-events"),
                        new CmsBlockItemDto("Bad Link Card", "Should not render javascript href.", LinkLabel: "Bad", LinkHref: "javascript:void(0)")
                    ]),
                new CmsBlockDto(
                    Id: "faq",
                    Type: CmsBlockTypes.FaqAccordion,
                    SortOrder: 3,
                    Variant: "accordion",
                    Items:
                    [
                        new CmsBlockItemDto("Do you allow outside catering?", "Yes, licensed caterers are welcome.")
                    ]),
                new CmsBlockDto(
                    Id: "video-yt",
                    Type: CmsBlockTypes.VideoShowcase,
                    SortOrder: 4,
                    Heading: "Venue Walkthrough",
                    VideoEmbedUrl: "https://youtu.be/dQw4w9WgXcQ?t=10"),
                new CmsBlockDto(
                    Id: "video-mp4",
                    Type: CmsBlockTypes.VideoShowcase,
                    SortOrder: 5,
                    Heading: "Direct Highlight Film",
                    MediaUrl: "/uploads/tenants/oasis-grand-hall/videos/tour.mp4",
                    PosterUrl: "/uploads/tenants/oasis-grand-hall/posters/tour.png",
                    MediaAlt: "Venue walkthrough film"),
                new CmsBlockDto(
                    Id: "video-evil",
                    Type: CmsBlockTypes.VideoShowcase,
                    SortOrder: 6,
                    Heading: "Untrusted Video",
                    VideoEmbedUrl: "https://evil.example.com/embed/123"),
                new CmsBlockDto(
                    Id: "gallery",
                    Type: CmsBlockTypes.GalleryStrip,
                    SortOrder: 7,
                    Heading: "Recent Events",
                    Items:
                    [
                        new CmsBlockItemDto("Boardroom Gala", "Evening dinner layout", MediaUrl: "/uploads/tenants/oasis-grand-hall/homepage/rock-garden-room-new.png", MediaAlt: "Gala tables")
                    ]),
                new CmsBlockDto(
                    Id: "cta",
                    Type: CmsBlockTypes.CtaBanner,
                    SortOrder: 8,
                    Eyebrow: "Next Steps",
                    Heading: "Reserve Your Corporate Date",
                    Body: "Speak with our events coordinator.",
                    CtaLabel: "Check Availability",
                    CtaHref: "/availability"),
                new CmsBlockDto(
                    Id: "rich",
                    Type: CmsBlockTypes.RichText,
                    SortOrder: 9,
                    Heading: "Event Guidelines",
                    Body: "Welcome to <script>alert(1)</script> Oasis.\n\n- Dedicated parking\n- Custom floorplans")
            ],
            PublishedAtUtc: DateTimeOffset.UtcNow);

        cms.GetPublicPageBySlugAsync("corporate-retreats", false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(page));

        // Act
        var cut = RenderComponent<DynamicCmsPage>(p => p.Add(c => c.Slug, "corporate-retreats"));

        // Assert
        cut.Find("h1#corporate-retreats-heading").TextContent.Should().Contain("Executive Retreats in Style");
        cut.Markup.Should().Contain("First paragraph.");
        cut.Markup.Should().Contain("Second paragraph.");
        cut.Markup.Should().Contain("High-Speed Wi-Fi");
        cut.FindAll("details").Should().ContainSingle();
        cut.Find("iframe").GetAttribute("src").Should().Be("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ");
        cut.FindAll("iframe").Should().ContainSingle();
        cut.Find("video").GetAttribute("poster").Should().Be("/uploads/tenants/oasis-grand-hall/posters/tour.png");
        cut.Find("video source").GetAttribute("src").Should().Be("/uploads/tenants/oasis-grand-hall/videos/tour.mp4");
        cut.Markup.Should().Contain("Boardroom Gala");
        cut.Markup.Should().Contain("Reserve Your Corporate Date");
        cut.FindAll("ul li").Select(li => li.TextContent).Should().Contain(["Dedicated parking", "Custom floorplans"]);

        // Safety checks
        cut.FindAll("a[href^='javascript:']").Should().BeEmpty();
        cut.FindAll("script").Should().BeEmpty();
        cut.Markup.Should().NotContain("evil.example.com");
    }

    [Fact]
    public void DynamicCmsPage_WhenMissingOrPlatformRoot_RendersPageNotFound()
    {
        // Arrange - missing slug on tenant
        var (cms, _, _, _) = RegisterDependencies(isPlatformRoot: false);
        cms.GetPublicPageBySlugAsync("missing-page", false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Fail<PublicCmsPageResponse>(404, "Page not found."));

        // Act
        var missingCut = RenderComponent<DynamicCmsPage>(p => p.Add(c => c.Slug, "missing-page"));

        // Assert
        missingCut.Find("[data-testid='not-found-hero']").Should().NotBeNull();
    }

    [Fact]
    public void DynamicCmsPage_WhenPlatformRoot_SkipsCmsServiceAndRendersPageNotFound()
    {
        // Arrange
        var (cms, _, _, _) = RegisterDependencies(isPlatformRoot: true);

        // Act
        var cut = RenderComponent<DynamicCmsPage>(p => p.Add(c => c.Slug, "about"));

        // Assert
        cut.Find("[data-testid='not-found-hero']").Should().NotBeNull();
        cms.DidNotReceiveWithAnyArgs().GetPublicPageBySlugAsync(default!, default, default);
    }

    [Fact]
    public void DynamicCmsPage_WhenPreviewRequestedByAuthorizedVenueAdmin_LoadsDraftAndShowsPreviewBanner()
    {
        // Arrange
        var (cms, _, _, _) = RegisterDependencies(authorizeVenueAdmin: true);
        var pageId = Guid.NewGuid();
        var draftPage = new PublicCmsPageResponse(
            Id: pageId,
            Slug: "corporate-retreats",
            Title: "Draft Corporate Retreats",
            MetaDescription: "Draft meta",
            IsBuiltIn: false,
            IsPreview: true,
            Blocks: [new CmsBlockDto("hero", CmsBlockTypes.PageHero, 0, Heading: "Unpublished Draft Heading")],
            PublishedAtUtc: null);

        cms.GetPublicPageBySlugAsync("corporate-retreats", true, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(draftPage));

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/corporate-retreats?preview=true");

        var adminUser = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin@oasisgrandhall.com")], "TestAuth"));

        // Act
        var cut = RenderDynamicPageWithAuthState(adminUser, "corporate-retreats");

        // Assert
        cms.Received(1).GetPublicPageBySlugAsync("corporate-retreats", true, Arg.Any<CancellationToken>());
        cut.Markup.Should().Contain("Unpublished Draft Heading");
        var banner = cut.Find("[data-testid='cms-page-preview-banner']");
        banner.QuerySelector($"a[href='/admin/pages/{pageId}']").Should().NotBeNull();
        banner.QuerySelector("a[href='/corporate-retreats']").Should().NotBeNull();
    }

    [Fact]
    public void DynamicCmsPage_WhenPreviewRequestedByAnonymousOrUnauthorizedUser_EnforcesFailClosedPublicRead()
    {
        // Arrange
        var (cms, _, _, _) = RegisterDependencies(authorizeVenueAdmin: false);
        var publicPage = new PublicCmsPageResponse(
            Id: Guid.NewGuid(),
            Slug: "corporate-retreats",
            Title: "Published Corporate Retreats",
            MetaDescription: "Published meta",
            IsBuiltIn: false,
            IsPreview: false,
            Blocks: [new CmsBlockDto("hero", CmsBlockTypes.PageHero, 0, Heading: "Live Published Heading")],
            PublishedAtUtc: DateTimeOffset.UtcNow);

        cms.GetPublicPageBySlugAsync("corporate-retreats", false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(publicPage));

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/corporate-retreats?preview=true");

        var anonUser = new ClaimsPrincipal(new ClaimsIdentity());

        // Act
        var cut = RenderDynamicPageWithAuthState(anonUser, "corporate-retreats");

        // Assert
        cms.Received(1).GetPublicPageBySlugAsync("corporate-retreats", false, Arg.Any<CancellationToken>());
        cms.DidNotReceive().GetPublicPageBySlugAsync("corporate-retreats", true, Arg.Any<CancellationToken>());
        cut.Markup.Should().Contain("Live Published Heading");
        cut.FindAll("[data-testid='cms-page-preview-banner']").Should().BeEmpty();
    }

    [Theory]
    [InlineData("about")]
    [InlineData("faq")]
    [InlineData("weddings")]
    [InlineData("private-events")]
    [InlineData("thank-you")]
    public void BuiltInPages_LoadPublishedBlocksFromCmsService(string slug)
    {
        // Arrange
        var (cms, _, _, _) = RegisterDependencies();
        var customHeading = $"CMS Custom Heading For {slug}";
        var page = new PublicCmsPageResponse(
            Id: Guid.NewGuid(),
            Slug: slug,
            Title: $"Custom {slug}",
            MetaDescription: "Custom meta description.",
            IsBuiltIn: true,
            IsPreview: false,
            Blocks:
            [
                new CmsBlockDto("hero", CmsBlockTypes.PageHero, 0, Eyebrow: "CMS", Heading: customHeading, Subheading: "Loaded dynamically from ICmsService.")
            ],
            PublishedAtUtc: DateTimeOffset.UtcNow);

        cms.GetPublicPageBySlugAsync(slug, false, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(page));

        // Act
        IRenderedFragment cut = slug switch
        {
            "about" => RenderComponent<About>(),
            "faq" => RenderComponent<Faq>(),
            "weddings" => RenderComponent<Weddings>(),
            "private-events" => RenderComponent<PrivateEvents>(),
            "thank-you" => RenderComponent<ThankYou>(),
            _ => throw new ArgumentOutOfRangeException(nameof(slug))
        };

        // Assert
        cms.Received(1).GetPublicPageBySlugAsync(slug, false, Arg.Any<CancellationToken>());
        cut.Markup.Should().Contain(customHeading);
    }
}
