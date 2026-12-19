using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class SuperAdminTenantCmsPanelTests : TestContext
{
    private static readonly DateTimeOffset SampleUtc = new(2026, 6, 15, 14, 0, 0, TimeSpan.Zero);

    private static CmsPageSummaryResponse CreateBuiltInSummary(Guid? id = null) =>
        new(
            Id: id ?? Guid.NewGuid(),
            Slug: "about",
            Title: "About Grandview",
            MetaDescription: "About our historic estate.",
            IsBuiltIn: true,
            IsEnabled: true,
            IncludeInSitemap: true,
            Status: CmsPageStatuses.Published,
            HasUnpublishedChanges: false,
            SortOrder: 10,
            UpdatedAtUtc: SampleUtc,
            PublishedAtUtc: SampleUtc);

    private static CmsPageSummaryResponse CreateCustomSummary(Guid? id = null, string slug = "corporate-events", string title = "Corporate Events") =>
        new(
            Id: id ?? Guid.NewGuid(),
            Slug: slug,
            Title: title,
            MetaDescription: "Executive retreats.",
            IsBuiltIn: false,
            IsEnabled: true,
            IncludeInSitemap: true,
            Status: CmsPageStatuses.Draft,
            HasUnpublishedChanges: true,
            SortOrder: 20,
            UpdatedAtUtc: SampleUtc,
            PublishedAtUtc: null);

    private static CmsPageDetailResponse CreateDetail(
        Guid id,
        string slug = "corporate-events",
        string title = "Corporate Events",
        string status = CmsPageStatuses.Draft,
        IReadOnlyList<CmsBlockDto>? blocks = null) =>
        new(
            Id: id,
            Slug: slug,
            Title: title,
            MetaDescription: "Executive retreats.",
            IsBuiltIn: false,
            IsEnabled: true,
            IncludeInSitemap: true,
            Status: status,
            HasUnpublishedChanges: status != CmsPageStatuses.Published,
            SortOrder: 20,
            DraftBlocks: blocks ??
            [
                new CmsBlockDto(
                    Id: "split-1",
                    Type: CmsBlockTypes.SplitTextMedia,
                    SortOrder: 0,
                    Eyebrow: "Business Gatherings",
                    Heading: title,
                    Subheading: "Host elevated retreats.")
            ],
            PublishedBlocks: status == CmsPageStatuses.Published ? (blocks ?? []) : null,
            CreatedAtUtc: SampleUtc,
            UpdatedAtUtc: SampleUtc,
            PublishedAtUtc: status == CmsPageStatuses.Published ? SampleUtc : null);

    private static HomePageStyleDto CreateGrandviewStyle() =>
        new(
            VenueTitle: "Grandview Manor",
            HeaderByline: "Historic Event Venue",
            Tagline: "Historic Charm",
            PrimaryColor: "#2E4A3B",
            SecondaryColor: "#F4F6F4",
            AccentColor: "#D4AF37",
            TextColor: "#1F2421",
            SurfaceWarmColor: "#F4EDE3",
            ErrorColor: "#600A0A",
            HeadingFont: "\"Playfair Display\", Georgia, serif",
            BodyFont: "\"Inter\", \"Segoe UI\", sans-serif",
            ButtonShape: ButtonShapes.Pill,
            EnableAnimations: true,
            HeroOverlayOpacity: 0.45,
            TourBannerOverlayOpacity: 0.42,
            HeaderVariant: HeaderVariants.Floating,
            FooterVariant: FooterVariants.Classic);

    private static GalleryMediaItemResponse CreateTenantImage(string title, string url) =>
        new(
            Id: Guid.NewGuid(),
            Title: title,
            Category: "CMS",
            MediaType: MediaTypes.Image,
            StorageProvider: MediaStorageProviders.LocalDisk,
            StorageKey: "tenants/grandview-manor/cms/hero.png",
            PublicUrl: url,
            ThumbnailUrl: url,
            AltText: title,
            SortOrder: 0,
            IsPublished: true,
            CreatedAtUtc: SampleUtc,
            UsageScope: MediaUsageScopes.CmsAsset);

    [Fact]
    public void SuperAdminTenantCmsPanel_PagesTab_CreatesEditsBlocksWithTenantMediaPublishesUnpublishesAndDeletes()
    {
        // Arrange
        var tenantId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var aboutId = Guid.NewGuid();
        var corpId = Guid.NewGuid();
        var createdId = Guid.NewGuid();
        var heroImage = CreateTenantImage("Grandview Estate Lawn", "/uploads/tenants/grandview-manor/cms/lawn.png");
        SaveCmsPageDraftRequest? capturedDraft = null;

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetTenantPagesAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([CreateBuiltInSummary(aboutId), CreateCustomSummary(corpId)]));
        cmsService.CreateTenantPageAsync(tenantId, Arg.Any<CreateCmsPageRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var req = callInfo.ArgAt<CreateCmsPageRequest>(1);
                return CmsResult.Ok(CreateDetail(createdId, req.Slug, req.Title, blocks: req.Blocks), 201);
            });
        cmsService.GetTenantPageByIdAsync(tenantId, corpId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateDetail(corpId)));
        cmsService.SaveTenantPageDraftAsync(tenantId, corpId, Arg.Any<SaveCmsPageDraftRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedDraft = callInfo.ArgAt<SaveCmsPageDraftRequest>(2);
                return CmsResult.Ok(CreateDetail(corpId, capturedDraft.Slug, capturedDraft.Title, blocks: capturedDraft.Blocks));
            });
        cmsService.PublishTenantPageAsync(tenantId, corpId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateDetail(corpId, status: CmsPageStatuses.Published)));
        cmsService.UnpublishTenantPageAsync(tenantId, corpId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateDetail(corpId, status: CmsPageStatuses.Draft)));
        cmsService.DeleteTenantPageAsync(tenantId, corpId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(204));

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetTenantStyleAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateGrandviewStyle()));

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.QueryTenantMediaAsync(tenantId, Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([heroImage]));

        Services.AddSingleton(cmsService);
        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        // Act: initial render on Pages tab
        var cut = RenderComponent<SuperAdminTenantCmsPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview-manor"));

        // Assert initial list
        cut.Find("[data-testid='superadmin-tenant-cms-panel']").Should().NotBeNull();
        cut.FindAll("[data-testid='superadmin-cms-page-row']").Should().HaveCount(2);
        cut.FindAll("[data-testid='superadmin-delete-page-btn-about']").Should().BeEmpty();

        // Act: create custom page
        cut.Find("[data-testid='superadmin-new-page-title']").Change("Charity Galas");
        cut.Find("[data-testid='superadmin-new-page-slug']").Change("charity-galas");
        cut.Find("[data-testid='superadmin-create-page-form']").Submit();

        cmsService.Received(1).CreateTenantPageAsync(
            tenantId,
            Arg.Is<CreateCmsPageRequest>(r => r.Slug == "charity-galas" && r.Title == "Charity Galas"),
            Arg.Any<CancellationToken>());
        cut.FindAll("[data-testid='superadmin-cms-page-row']").Should().HaveCount(3);

        // Act: open inline block editor, pick media using tenant-scoped modal, save draft, publish, unpublish
        cut.Find("[data-testid='superadmin-edit-page-btn-corporate-events']").Click();
        cut.Find("[data-testid='superadmin-page-block-editor']").Should().NotBeNull();

        cut.Find("[data-testid='pick-block-media-0']").Click();
        cut.Find("[data-testid='media-picker-modal']").Should().NotBeNull();
        galleryService.Received(1).QueryTenantMediaAsync(tenantId, Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>());
        galleryService.DidNotReceive().QueryAdminMediaAsync(Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>());
        cut.Find("[data-testid='media-picker-select-btn']").Click();

        cut.Find("[data-testid='superadmin-save-page-draft-btn']").Click();
        capturedDraft.Should().NotBeNull();
        capturedDraft!.Blocks.Should().NotBeNull();
        capturedDraft.Blocks![0].MediaUrl.Should().Be(heroImage.PublicUrl);

        cut.Find("[data-testid='superadmin-publish-page-btn']").Click();
        cmsService.Received(1).PublishTenantPageAsync(tenantId, corpId, Arg.Any<CancellationToken>());

        cut.Find("[data-testid='superadmin-unpublish-page-btn']").Click();
        cmsService.Received(1).UnpublishTenantPageAsync(tenantId, corpId, Arg.Any<CancellationToken>());

        // Act: return to page list and delete custom page
        cut.Find("[data-testid='superadmin-back-to-pages-btn']").Click();
        cut.Find("[data-testid='superadmin-delete-page-btn-corporate-events']").Click();
        cmsService.Received(1).DeleteTenantPageAsync(tenantId, corpId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void SuperAdminTenantCmsPanel_NavigationTab_SavesDraftAndPublishesForTargetTenant()
    {
        // Arrange
        var tenantId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var defaultNav = SiteNavigationDefaults.CreateDefault();
        var navResponse = new SiteNavigationResponse(defaultNav, defaultNav, false, SampleUtc, SampleUtc);
        UpdateSiteNavigationRequest? capturedNav = null;

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetTenantPagesAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));
        cmsService.GetTenantNavigationAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(navResponse));
        cmsService.SaveTenantNavigationDraftAsync(tenantId, Arg.Any<UpdateSiteNavigationRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedNav = callInfo.ArgAt<UpdateSiteNavigationRequest>(1);
                var updatedDraft = new SiteNavigationConfigDto(
                    capturedNav.HeaderLinks,
                    capturedNav.PrimaryCta,
                    capturedNav.UtilityLinks,
                    capturedNav.FooterColumns);
                return CmsResult.Ok(new SiteNavigationResponse(updatedDraft, defaultNav, true, SampleUtc, SampleUtc));
            });
        cmsService.PublishTenantNavigationAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(new SiteNavigationResponse(defaultNav, defaultNav, false, SampleUtc, SampleUtc)));

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetTenantStyleAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateGrandviewStyle()));

        Services.AddSingleton(cmsService);
        Services.AddSingleton(homePageService);
        Services.AddSingleton(Substitute.For<IGalleryMediaService>());

        var cut = RenderComponent<SuperAdminTenantCmsPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview-manor"));

        // Act: switch to Navigation tab, add header link, save draft, publish
        cut.Find("[data-testid='superadmin-cms-tab-navigation']").Click();
        cut.Find("[data-testid='superadmin-nav-add-header-btn']").Click();
        cut.Find("form.superadmin-nav-form").Submit();
        cut.Find("[data-testid='superadmin-nav-publish-btn']").Click();

        // Assert
        capturedNav.Should().NotBeNull();
        capturedNav!.HeaderLinks.Should().HaveCount(defaultNav.HeaderLinks.Count + 1);
        cmsService.Received(1).SaveTenantNavigationDraftAsync(tenantId, Arg.Any<UpdateSiteNavigationRequest>(), Arg.Any<CancellationToken>());
        cmsService.Received(1).PublishTenantNavigationAsync(tenantId, Arg.Any<CancellationToken>());
        cut.Find("[role='status']").TextContent.Should().Contain("published");
    }

    [Fact]
    public void SuperAdminTenantCmsPanel_DesignTab_UsesTenantScopedMediaAndSavesTenantStyle()
    {
        // Arrange
        var tenantId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var logoAsset = CreateTenantImage("Grandview Crest", "/uploads/tenants/grandview-manor/cms/crest.png");
        HomePageStyleDto? capturedStyle = null;

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetTenantPagesAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetTenantStyleAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateGrandviewStyle()));
        homePageService.UpdateTenantStyleAsync(tenantId, Arg.Any<HomePageStyleDto>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedStyle = callInfo.ArgAt<HomePageStyleDto>(1);
                return HomePageResult.Ok(capturedStyle);
            });

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.QueryTenantMediaAsync(tenantId, Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([logoAsset]));

        Services.AddSingleton(cmsService);
        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        var cut = RenderComponent<SuperAdminTenantCmsPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview-manor"));

        // Act: switch to Design & Style tab, pick logo via tenant-scoped MediaPickerModal, change header variant, save
        cut.Find("[data-testid='superadmin-cms-tab-design']").Click();
        cut.Find("[data-testid='design-pick-logo-btn']").Click();
        galleryService.Received(1).QueryTenantMediaAsync(tenantId, Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>());
        cut.Find("[data-testid='media-picker-select-btn']").Click();

        cut.Find("[data-testid='design-header-variant']").Change(HeaderVariants.Centered);
        cut.Find("[data-testid='design-footer-variant']").Change(FooterVariants.Centered);
        cut.Find("form.design-studio-form").Submit();

        // Assert
        capturedStyle.Should().NotBeNull();
        capturedStyle!.HeaderVariant.Should().Be(HeaderVariants.Centered);
        capturedStyle.FooterVariant.Should().Be(FooterVariants.Centered);
        capturedStyle.LogoUrl.Should().Be(logoAsset.PublicUrl);
        homePageService.Received(1).UpdateTenantStyleAsync(tenantId, Arg.Any<HomePageStyleDto>(), Arg.Any<CancellationToken>());
    }
}
