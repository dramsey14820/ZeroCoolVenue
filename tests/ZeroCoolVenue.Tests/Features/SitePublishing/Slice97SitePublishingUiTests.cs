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
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Shared.UI.Layout;

namespace ZeroCoolVenue.Tests.Features.SitePublishing;

public sealed class Slice97SitePublishingUiTests : TestContext
{
    private static readonly Guid TenantId = Guid.NewGuid();

    private static HomePageStyleDto CreateSampleStyle(string primaryColor = "#093d2f") =>
        new(
            VenueTitle: "Oasis Grand Hall",
            HeaderByline: "Luxury Wedding and Event Venue",
            Tagline: "Where Milestones Become Masterpieces.",
            PrimaryColor: primaryColor,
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
            TourBannerOverlayOpacity: 0.42);

    private static SiteSnapshotPayload CreateSamplePayload(string primaryColor = "#093d2f") =>
        new(
            VenueName: "Oasis Grand Hall",
            TimeZoneId: "America/Chicago",
            ContactPhone: "405-555-0100",
            ContactEmail: "hello@oasisgrandhall.com",
            AddressLine: "6009 NW Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            Style: CreateSampleStyle(primaryColor),
            IncludeInOwnerPublicDirectory: false,
            BookingRules: new VenueBookingRulesDto([1, 2, 3, 4, 5, 6], 11, 19, 60, 48),
            PaymentRules: new VenuePaymentRulesDto(50000, true, 30),
            HomePageContent: new HomePageContentDto(
                new HomeHeroConfigDto("Kicker", "Original Headline", null, "Sub", "Events", "Address", "Book", "/book-a-tour", "/img.jpg", "Alt"),
                new HomeVenueFilmConfigDto(false, "/poster.jpg", null, null, "Film", "Film Head", "Film Body", "Watch", "/gallery"),
                new HomeAboutConfigDto("About", "Prefix", null, "Suffix", "Body", "Learn", "/about", "/about.jpg", "About"),
                new HomeExperiencesConfigDto("Exp", "Exp Head", "Footer", []),
                new HomeGalleryPreviewConfigDto("Gallery", "Gallery Head", "Intro", "View", "/gallery", []),
                new HomeTourBannerConfigDto("Tour", "Tour Head", "Tour Body", "Book", "/book-a-tour", "/tour.jpg", "Tour"),
                new HomeFooterConfigDto("Tagline", "Desc", null, null)),
            Navigation: SiteNavigationDefaults.CreateDefault(),
            MediaStates:
            [
                new SiteMediaStateDto(Guid.NewGuid(), "Grand Ballroom", "Ballroom", "Ballroom alt", 1, true, "Gallery")
            ]);

    [Fact]
    public void SitePublishingToolbar_ShowsDraftStatus_PreviewLink_AndPublishesOrDiscardsDraft()
    {
        var pubService = Substitute.For<ISitePublishingService>();
        var draftStatus = new SitePublishingStatusDto(
            TenantId, "oasis-grand-hall", true, true, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(-1), 3, 3);
        var liveStatus = new SitePublishingStatusDto(
            TenantId, "oasis-grand-hall", true, false, null, DateTimeOffset.UtcNow, 4, 4);

        pubService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok(draftStatus), SitePublishingResult.Ok(liveStatus));
        pubService.PublishDraftAsync(Arg.Any<PublishSiteDraftRequest>(), Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok(new SiteVersionSummaryDto(
                Guid.NewGuid(), 4, "Autumn Palette", null, "Owner", DateTimeOffset.UtcNow, "#1b4d3e", "Serif", "Sans", 1)));
        pubService.DiscardDraftAsync(Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok(liveStatus));

        Services.AddSingleton(pubService);

        var cut = RenderComponent<SitePublishingToolbar>();

        cut.Find("[data-testid='site-pub-status-badge']").TextContent.Should().Contain("Draft Changes Pending");
        cut.Find("[data-testid='site-pub-version-count']").TextContent.Should().Contain("3 / 10");
        cut.Find("[data-testid='site-pub-preview-link']").GetAttribute("href").Should().Be("/?preview=true");
        cut.Find("[data-testid='site-pub-versions-link']").GetAttribute("href").Should().Be("/admin/versions");

        // Publish with version note
        cut.Find("[data-testid='site-pub-note-input']").Change("Autumn Palette");
        cut.Find("[data-testid='site-pub-publish-btn']").Click();

        pubService.Received(1).PublishDraftAsync(
            Arg.Is<PublishSiteDraftRequest>(r => r.Label == "Autumn Palette"),
            Arg.Any<CancellationToken>());
        cut.Find("[data-testid='site-pub-status-badge']").TextContent.Should().Contain("Live & Published");

        // Discard draft on a fresh draft render
        using var discardCtx = new TestContext();
        var discardService = Substitute.For<ISitePublishingService>();
        discardService.GetStatusAsync(Arg.Any<CancellationToken>()).Returns(SitePublishingResult.Ok(draftStatus));
        discardService.DiscardDraftAsync(Arg.Any<CancellationToken>()).Returns(SitePublishingResult.Ok(liveStatus));
        discardCtx.Services.AddSingleton(discardService);

        var discardCut = discardCtx.RenderComponent<SitePublishingToolbar>();
        discardCut.Find("[data-testid='site-pub-discard-btn']").Click();

        discardService.Received(1).DiscardDraftAsync(Arg.Any<CancellationToken>());
        discardCut.Find("[data-testid='site-pub-status-badge']").TextContent.Should().Contain("Live & Published");
    }

    [Fact]
    public void VenueAdminVersions_ListsVersions_ExpandsDetails_AndRestoresNonDestructively()
    {
        var v1Id = Guid.NewGuid();
        var v2Id = Guid.NewGuid();
        var pubService = Substitute.For<ISitePublishingService>();

        pubService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok(new SitePublishingStatusDto(
                TenantId, "oasis-grand-hall", true, false, null, DateTimeOffset.UtcNow, 2, 2)));
        pubService.GetVersionsAsync(Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok<IReadOnlyList<SiteVersionSummaryDto>>(
            [
                new SiteVersionSummaryDto(v2Id, 2, "Spring Refresh", null, "Owner", DateTimeOffset.UtcNow, "#1b4d3e", "Playfair", "Inter", 2),
                new SiteVersionSummaryDto(v1Id, 1, "Initial published version", null, "System", DateTimeOffset.UtcNow.AddHours(-1), "#093d2f", "Cormorant", "Inter", 1)
            ]));
        pubService.GetVersionDetailAsync(v1Id, Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok(new SiteVersionDetailDto(
                v1Id, 1, "Initial published version", null, "System", DateTimeOffset.UtcNow.AddHours(-1), CreateSamplePayload())));
        pubService.RestoreVersionAsync(v1Id, Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok(new SiteVersionSummaryDto(
                Guid.NewGuid(), 3, "Restored from version #1", null, "Owner", DateTimeOffset.UtcNow, "#093d2f", "Cormorant", "Inter", 1)));

        Services.AddSingleton(pubService);

        var cut = RenderComponent<VenueAdminVersions>();

        cut.Find("[data-testid='version-card-2']").TextContent.Should().Contain("Spring Refresh");
        cut.Find("[data-testid='version-card-1']").TextContent.Should().Contain("Initial published version");

        // Expand details on v1
        cut.Find("[data-testid='inspect-version-1']").Click();
        pubService.Received(1).GetVersionDetailAsync(v1Id, Arg.Any<CancellationToken>());
        cut.Find("[data-testid='version-detail-1']").TextContent.Should().Contain("America/Chicago");

        // Restore v1 with confirmation
        cut.Find("[data-testid='restore-version-1']").Click();
        cut.Find("[data-testid='confirm-restore-1']").TextContent.Should().Contain("NOT be deleted");
        cut.Find("[data-testid='confirm-restore-btn-1']").Click();

        pubService.Received(1).RestoreVersionAsync(v1Id, Arg.Any<CancellationToken>());
        cut.Find("[data-testid='versions-status-banner']").TextContent.Should().Contain("Non-destructive restore complete");
    }

    [Fact]
    public void VenueAdminDesignStudio_WhenSaveAsDraftEnabled_CallsSaveDraftAsyncInsteadOfLiveUpdate()
    {
        var homeService = Substitute.For<IHomePageService>();
        var pubService = Substitute.For<ISitePublishingService>();
        var sampleStyle = CreateSampleStyle();

        homeService.GetAdminStyleAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(sampleStyle));
        pubService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok(new SitePublishingStatusDto(
                TenantId, "oasis-grand-hall", true, false, null, DateTimeOffset.UtcNow, 0, null)));
        pubService.SaveDraftAsync(Arg.Any<SaveSiteDraftRequest>(), Arg.Any<CancellationToken>())
            .Returns(SitePublishingResult.Ok(new SiteDraftResponse(
                TenantId, true, DateTimeOffset.UtcNow, CreateSamplePayload("#1b4d3e"))));

        Services.AddSingleton(homeService);
        Services.AddSingleton(pubService);
        Services.AddSingleton(Substitute.For<IGalleryMediaService>());

        var cut = RenderComponent<VenueAdminDesignStudio>();

        cut.Find("[data-testid='design-save-as-draft-toggle']").Change(true);
        cut.Find("button[type='submit']").Click();

        pubService.Received(1).SaveDraftAsync(
            Arg.Is<SaveSiteDraftRequest>(r => r.HomePageStyle != null),
            Arg.Any<CancellationToken>());
        homeService.DidNotReceive().UpdateAdminStyleAsync(Arg.Any<HomePageStyleDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void MainLayout_RendersSiteDraftPreviewBanner_WhenSitePreviewContextIsActiveWithDraft()
    {
        var themeService = Substitute.For<ITenantThemeService>();
        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                "Oasis Grand Hall", "Tagline", "#1b4d3e", "#faf7f2", "#a98754", "#000000",
                "\"Cormorant Garamond\", serif", "\"Inter\", sans-serif"));

        var homeService = Substitute.For<IHomePageService>();
        homeService.GetPublicHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageResponse>(404, "None"));

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetPublicNavigationAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(SiteNavigationDefaults.CreateDefault()));

        var authService = Substitute.For<IAuthorizationService>();
        authService.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());

        var previewContext = Substitute.For<ISitePreviewContext>();
        previewContext.IsPreviewActive.Returns(true);
        previewContext.HasDraft.Returns(true);

        Services.AddSingleton(themeService);
        Services.AddSingleton(homeService);
        Services.AddSingleton(cmsService);
        Services.AddSingleton(authService);
        Services.AddSingleton(previewContext);

        var cut = RenderComponent<MainLayout>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(b => b.AddContent(0, "Body Content"))));

        var banner = cut.Find("[data-testid='site-preview-banner']");
        banner.TextContent.Should().Contain("Previewing unpublished site draft");
        banner.QuerySelector("a[href='/admin/versions']").Should().NotBeNull();
        banner.QuerySelector("a[href='/?preview=false']").Should().NotBeNull();
    }
}
