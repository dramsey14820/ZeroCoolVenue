using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Tests.Features.Cms;

public sealed class VenueAdminPagesTests : TestContext
{
    private static readonly DateTimeOffset SampleUtc = new(2026, 12, 19, 14, 0, 0, TimeSpan.Zero);

    private static CmsPageSummaryResponse CreateBuiltInSummary(Guid? id = null) =>
        new(
            Id: id ?? Guid.NewGuid(),
            Slug: "about",
            Title: "About",
            MetaDescription: "About Oasis Grand Hall",
            IsBuiltIn: true,
            IsEnabled: true,
            IncludeInSitemap: true,
            Status: CmsPageStatuses.Published,
            HasUnpublishedChanges: false,
            SortOrder: 1,
            UpdatedAtUtc: SampleUtc,
            PublishedAtUtc: SampleUtc);

    private static CmsPageSummaryResponse CreateCustomSummary(
        Guid? id = null,
        string slug = "corporate-events",
        string title = "Corporate Events",
        bool isEnabled = true,
        bool includeInSitemap = true,
        string status = CmsPageStatuses.Draft,
        bool hasUnpublishedChanges = true) =>
        new(
            Id: id ?? Guid.NewGuid(),
            Slug: slug,
            Title: title,
            MetaDescription: "Host corporate gatherings at Oasis Grand Hall",
            IsBuiltIn: false,
            IsEnabled: isEnabled,
            IncludeInSitemap: includeInSitemap,
            Status: status,
            HasUnpublishedChanges: hasUnpublishedChanges,
            SortOrder: 10,
            UpdatedAtUtc: SampleUtc,
            PublishedAtUtc: status == CmsPageStatuses.Published ? SampleUtc : null);

    private static CmsPageDetailResponse CreateSampleDetail(
        Guid id,
        string slug = "corporate-events",
        string title = "Corporate Events",
        bool isBuiltIn = false,
        string status = CmsPageStatuses.Draft,
        bool hasUnpublishedChanges = true,
        IReadOnlyList<CmsBlockDto>? blocks = null) =>
        new(
            Id: id,
            Slug: slug,
            Title: title,
            MetaDescription: "Corporate venue rentals and board meetings",
            IsBuiltIn: isBuiltIn,
            IsEnabled: true,
            IncludeInSitemap: true,
            Status: status,
            HasUnpublishedChanges: hasUnpublishedChanges,
            SortOrder: 10,
            DraftBlocks: blocks ??
            [
                new CmsBlockDto(
                    Id: "hero-1",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Corporate Gatherings",
                    Heading: "Corporate Events at Oasis",
                    Subheading: "Host conferences, galas, and executive retreats.",
                    CtaLabel: "Book a Tour",
                    CtaHref: "/book-a-tour"),
                new CmsBlockDto(
                    Id: "cards-1",
                    Type: CmsBlockTypes.FeatureCards,
                    SortOrder: 1,
                    Heading: "Highlights",
                    Items:
                    [
                        new CmsBlockItemDto("AV Ready", "Built-in sound and presentation support.")
                    ])
            ],
            PublishedBlocks: status == CmsPageStatuses.Published ? blocks : null,
            CreatedAtUtc: SampleUtc,
            UpdatedAtUtc: SampleUtc,
            PublishedAtUtc: status == CmsPageStatuses.Published ? SampleUtc : null);

    private static GalleryMediaItemResponse CreateImageMedia(string scope = MediaUsageScopes.CmsAsset) =>
        new(
            Id: Guid.NewGuid(),
            Title: "Grand Ballroom Stage",
            Category: "CMS",
            MediaType: MediaTypes.Image,
            StorageProvider: MediaStorageProviders.LocalDisk,
            StorageKey: "tenants/oasis/cms/ballroom.jpg",
            PublicUrl: "/uploads/tenants/oasis/cms/ballroom.jpg",
            ThumbnailUrl: null,
            AltText: "Grand Ballroom lit for evening reception",
            SortOrder: 0,
            IsPublished: true,
            CreatedAtUtc: SampleUtc,
            UsageScope: scope);

    private static GalleryMediaItemResponse CreateVideoMedia(
        string scope = MediaUsageScopes.CmsAsset,
        string provider = VideoProviders.YouTube,
        string? embedUrl = "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ") =>
        new(
            Id: Guid.NewGuid(),
            Title: "Venue Walkthrough Film",
            Category: "Video",
            MediaType: MediaTypes.Video,
            StorageProvider: embedUrl is not null ? MediaStorageProviders.ExternalEmbed : MediaStorageProviders.LocalDisk,
            StorageKey: "tenants/oasis/videos/walkthrough.mp4",
            PublicUrl: embedUrl is not null ? "https://www.youtube.com/watch?v=dQw4w9WgXcQ" : "/uploads/tenants/oasis/videos/walkthrough.mp4",
            ThumbnailUrl: "/uploads/tenants/oasis/posters/walkthrough.jpg",
            AltText: "Oasis venue walkthrough video",
            SortOrder: 1,
            IsPublished: true,
            CreatedAtUtc: SampleUtc,
            UsageScope: scope,
            VideoProvider: provider,
            EmbedUrl: embedUrl);

    [Fact]
    public void VenueAdminPages_WhenLoaded_DisplaysPageListBadgesNavAndCreatesCustomPage()
    {
        // Arrange
        var aboutId = Guid.NewGuid();
        var corpId = Guid.NewGuid();
        var createdId = Guid.NewGuid();
        CreateCmsPageRequest? capturedCreate = null;

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>(
            [
                CreateBuiltInSummary(aboutId),
                CreateCustomSummary(corpId)
            ]));
        cmsService.CreatePageAsync(Arg.Any<CreateCmsPageRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedCreate = callInfo.Arg<CreateCmsPageRequest>();
                return CmsResult.Ok(
                    CreateSampleDetail(createdId, capturedCreate.Slug, capturedCreate.Title),
                    statusCode: 201);
            });

        Services.AddSingleton(cmsService);

        // Act
        var cut = RenderComponent<VenueAdminPages>();

        // Assert initial render
        cut.Find("[data-testid='venue-admin-pages-hero']").Should().NotBeNull();
        var nav = cut.Find("[data-testid='venue-admin-nav']");
        nav.QuerySelectorAll("a").Should().HaveCount(13);
        nav.QuerySelector("a[href='/admin/pages']").Should().NotBeNull();

        cut.FindAll("[data-testid='cms-page-row']").Should().HaveCount(2);
        cut.Find("[data-testid='preview-page-link-about']").GetAttribute("href").Should().Be("/about?preview=true");
        cut.Find("[data-testid='edit-page-link-about']").GetAttribute("href").Should().Be($"/admin/pages/{aboutId}");
        cut.FindAll("[data-testid='delete-page-btn-about']").Should().BeEmpty();
        cut.Find("[data-testid='delete-page-btn-corporate-events']").Should().NotBeNull();

        // Act: create custom page
        cut.Find("[data-testid='new-page-title']").Change("Rehearsal Dinners");
        cut.Find("[data-testid='new-page-slug']").Change("rehearsal-dinners");
        cut.Find("[data-testid='new-page-meta']").Change("Intimate pre-wedding gatherings.");
        cut.Find("[data-testid='create-page-form']").Submit();

        // Assert create
        capturedCreate.Should().NotBeNull();
        capturedCreate!.Slug.Should().Be("rehearsal-dinners");
        capturedCreate.Title.Should().Be("Rehearsal Dinners");
        capturedCreate.Blocks.Should().NotBeNullOrEmpty();
        cut.Find("[role='status']").TextContent.Should().Contain("Rehearsal Dinners");
        cut.FindAll("[data-testid='cms-page-row']").Should().HaveCount(3);
    }

    [Fact]
    public void VenueAdminPages_WhenTogglingEnabledSitemapAndDeletingCustomPage_InvokesCmsService()
    {
        // Arrange
        var corpId = Guid.NewGuid();
        var capturedDrafts = new List<SaveCmsPageDraftRequest>();

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>(
            [
                CreateBuiltInSummary(),
                CreateCustomSummary(corpId, isEnabled: true, includeInSitemap: true)
            ]));
        cmsService.SavePageDraftAsync(corpId, Arg.Any<SaveCmsPageDraftRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var req = callInfo.Arg<SaveCmsPageDraftRequest>();
                capturedDrafts.Add(req);
                return CmsResult.Ok(new CmsPageDetailResponse(
                    Id: corpId,
                    Slug: req.Slug,
                    Title: req.Title,
                    MetaDescription: req.MetaDescription,
                    IsBuiltIn: false,
                    IsEnabled: req.IsEnabled,
                    IncludeInSitemap: req.IncludeInSitemap,
                    Status: CmsPageStatuses.Draft,
                    HasUnpublishedChanges: true,
                    SortOrder: req.SortOrder,
                    DraftBlocks: [],
                    PublishedBlocks: null,
                    CreatedAtUtc: SampleUtc,
                    UpdatedAtUtc: SampleUtc,
                    PublishedAtUtc: null));
            });
        cmsService.DeletePageAsync(corpId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(204));

        Services.AddSingleton(cmsService);
        var cut = RenderComponent<VenueAdminPages>();

        // Act
        cut.Find("[data-testid='toggle-enabled-btn-corporate-events']").Click();
        cut.Find("[data-testid='toggle-sitemap-btn-corporate-events']").Click();
        cut.Find("[data-testid='delete-page-btn-corporate-events']").Click();

        // Assert
        capturedDrafts.Should().HaveCount(2);
        capturedDrafts[0].IsEnabled.Should().BeFalse();
        capturedDrafts[0].Blocks.Should().BeNull();
        capturedDrafts[1].IncludeInSitemap.Should().BeFalse();
        capturedDrafts[1].Blocks.Should().BeNull();

        cmsService.Received(1).DeletePageAsync(corpId, Arg.Any<CancellationToken>());
        cut.FindAll("[data-testid='cms-page-row']").Should().HaveCount(1);
        cut.Find("[role='status']").TextContent.Should().Contain("deleted");
    }

    [Fact]
    public void VenueAdminPageEditor_WhenEditingAllBlockTypesReorderingAndSavingDraft_SubmitsOrderedBlocks()
    {
        // Arrange
        var pageId = Guid.NewGuid();
        SaveCmsPageDraftRequest? capturedDraft = null;

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminPageByIdAsync(pageId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSampleDetail(pageId)));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([CreateCustomSummary(pageId)]));
        cmsService.SavePageDraftAsync(pageId, Arg.Any<SaveCmsPageDraftRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedDraft = callInfo.Arg<SaveCmsPageDraftRequest>();
                return CmsResult.Ok(CreateSampleDetail(
                    pageId,
                    slug: capturedDraft.Slug,
                    title: capturedDraft.Title,
                    blocks: capturedDraft.Blocks));
            });

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.QueryAdminMediaAsync(Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));

        Services.AddSingleton(cmsService);
        Services.AddSingleton(galleryService);

        // Act
        var cut = RenderComponent<VenueAdminPageEditor>(parameters => parameters.Add(p => p.Id, pageId));

        // Assert all CmsBlockTypes exist in selector and preview link is wired
        var blockTypeValues = cut.Find("[data-testid='new-block-type-select']")
            .QuerySelectorAll("option")
            .Select(o => o.GetAttribute("value"))
            .ToList();
        blockTypeValues.Should().Contain(CmsBlockTypes.All);
        blockTypeValues.Should().HaveCount(CmsBlockTypes.All.Count);

        var previewLink = cut.Find("[data-testid='preview-page-link']");
        previewLink.GetAttribute("href").Should().Be("/corporate-events?preview=true");

        // Act: edit title, add FaqAccordion block, add an item to FeatureCards, reorder blocks, and save draft
        cut.Find("[data-testid='page-title-input']").Change("Executive Retreats");
        cut.Find("[data-testid='add-block-item-1']").Click();
        cut.Find("[data-testid='new-block-type-select']").Change(CmsBlockTypes.FaqAccordion);
        cut.Find("[data-testid='add-block-btn']").Click();
        cut.Find("[data-testid='move-block-up-2']").Click();
        cut.Find("form.page-editor-form").Submit();

        // Assert
        capturedDraft.Should().NotBeNull();
        capturedDraft!.Title.Should().Be("Executive Retreats");
        capturedDraft.Blocks.Should().HaveCount(3);
        capturedDraft.Blocks![0].Type.Should().Be(CmsBlockTypes.PageHero);
        capturedDraft.Blocks[0].SortOrder.Should().Be(0);
        capturedDraft.Blocks[1].Type.Should().Be(CmsBlockTypes.FaqAccordion);
        capturedDraft.Blocks[1].SortOrder.Should().Be(1);
        capturedDraft.Blocks[2].Type.Should().Be(CmsBlockTypes.FeatureCards);
        capturedDraft.Blocks[2].SortOrder.Should().Be(2);
        capturedDraft.Blocks[2].Items.Should().HaveCount(2);

        cut.Find("[role='status']").TextContent.Should().Contain("Draft saved");
    }

    [Fact]
    public void VenueAdminPageEditor_WhenPublishingAndUnpublishing_PersistsPendingEditsAndUpdatesStatus()
    {
        // Arrange
        var pageId = Guid.NewGuid();
        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminPageByIdAsync(pageId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSampleDetail(pageId, status: CmsPageStatuses.Draft)));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));
        cmsService.SavePageDraftAsync(pageId, Arg.Any<SaveCmsPageDraftRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                var req = callInfo.Arg<SaveCmsPageDraftRequest>();
                return CmsResult.Ok(CreateSampleDetail(pageId, req.Slug, req.Title, status: CmsPageStatuses.Draft, blocks: req.Blocks));
            });
        cmsService.PublishPageAsync(pageId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSampleDetail(pageId, title: "Updated Title", status: CmsPageStatuses.Published, hasUnpublishedChanges: false)));
        cmsService.UnpublishPageAsync(pageId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSampleDetail(pageId, title: "Updated Title", status: CmsPageStatuses.Draft, hasUnpublishedChanges: true)));

        Services.AddSingleton(cmsService);
        Services.AddSingleton(Substitute.For<IGalleryMediaService>());

        var cut = RenderComponent<VenueAdminPageEditor>(parameters => parameters.Add(p => p.Id, pageId));

        // Act: dirty local form then click Publish
        cut.Find("[data-testid='page-title-input']").Change("Updated Title");
        cut.Find("[data-testid='publish-page-btn']").Click();

        // Assert publish saved draft first and switched status
        Received.InOrder(() =>
        {
            cmsService.SavePageDraftAsync(pageId, Arg.Any<SaveCmsPageDraftRequest>(), Arg.Any<CancellationToken>());
            cmsService.PublishPageAsync(pageId, Arg.Any<CancellationToken>());
        });
        cut.Find("[data-testid='page-editor-status']").TextContent.Should().Contain("Published");
        cut.Find("[data-testid='unpublish-page-btn']").Should().NotBeNull();

        // Act: Unpublish
        cut.Find("[data-testid='unpublish-page-btn']").Click();

        // Assert
        cmsService.Received(1).UnpublishPageAsync(pageId, Arg.Any<CancellationToken>());
        cut.Find("[data-testid='page-editor-status']").TextContent.Should().Contain("Draft");
    }

    [Fact]
    public void VenueAdminPageEditor_WhenSaveDraftFailsDuringPublish_ShowsAlertAndSkipsPublish()
    {
        // Arrange
        var pageId = Guid.NewGuid();
        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminPageByIdAsync(pageId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSampleDetail(pageId)));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));
        cmsService.SavePageDraftAsync(pageId, Arg.Any<SaveCmsPageDraftRequest>(), Arg.Any<CancellationToken>())
            .Returns(CmsResult.Fail<CmsPageDetailResponse>(400, "Slug 'admin' is reserved by the platform."));

        Services.AddSingleton(cmsService);
        Services.AddSingleton(Substitute.For<IGalleryMediaService>());

        var cut = RenderComponent<VenueAdminPageEditor>(parameters => parameters.Add(p => p.Id, pageId));

        // Act
        cut.Find("[data-testid='page-slug-input']").Change("admin");
        cut.Find("[data-testid='publish-page-btn']").Click();

        // Assert
        cut.Find("[role='alert']").TextContent.Should().Contain("reserved");
        cmsService.DidNotReceive().PublishPageAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void MediaPickerModal_WhenFilteringLibraryAndSelectingItem_QueriesServiceAndEmitsSelection()
    {
        // Arrange
        var capturedFilters = new List<MediaLibraryFilter?>();
        var videoItem = CreateVideoMedia(scope: MediaUsageScopes.CmsAsset);
        GalleryMediaItemResponse? selected = null;

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.QueryAdminMediaAsync(Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedFilters.Add(callInfo.Arg<MediaLibraryFilter?>());
                return GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([CreateImageMedia(), videoItem]);
            });

        Services.AddSingleton(galleryService);

        var cut = RenderComponent<MediaPickerModal>(parameters => parameters
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnSelected, item => selected = item));

        // Act: filter by UsageScope = CmsAsset and MediaType = Video
        cut.Find("[data-testid='media-picker-scope-filter']").Change(MediaUsageScopes.CmsAsset);
        cut.Find("[data-testid='media-picker-type-filter']").Change(MediaTypes.Video);

        // Select second item (videoItem)
        cut.FindAll("[data-testid='media-picker-select-btn']").Skip(1).First().Click();

        // Assert
        capturedFilters.Should().Contain(f =>
            f != null
            && f.UsageScope == MediaUsageScopes.CmsAsset
            && f.MediaType == MediaTypes.Video);
        selected.Should().NotBeNull();
        selected!.Id.Should().Be(videoItem.Id);
    }

    [Fact]
    public void MediaPickerModal_WhenUploadingVideoWithPosterAndCreatingEmbed_InvokesMediaServiceAndEmitsItem()
    {
        // Arrange
        UploadGalleryMediaRequest? capturedUpload = null;
        UploadMediaPosterRequest? capturedPoster = null;
        CreateVideoEmbedRequest? capturedEmbed = null;
        var selectedItems = new List<GalleryMediaItemResponse>();

        var uploadedVideo = CreateVideoMedia(scope: MediaUsageScopes.CmsAsset, provider: VideoProviders.Uploaded, embedUrl: null);
        var createdEmbed = CreateVideoMedia(scope: MediaUsageScopes.CmsAsset, provider: VideoProviders.YouTube);

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.QueryAdminMediaAsync(Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));
        galleryService.UploadMediaWithPosterAsync(
                Arg.Any<UploadGalleryMediaRequest>(),
                Arg.Any<Stream>(),
                Arg.Any<UploadMediaPosterRequest?>(),
                Arg.Any<Stream?>(),
                Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedUpload = callInfo.Arg<UploadGalleryMediaRequest>();
                capturedPoster = callInfo.Arg<UploadMediaPosterRequest?>();
                return GalleryResult.Ok(uploadedVideo, 201);
            });
        galleryService.CreateVideoEmbedAsync(Arg.Any<CreateVideoEmbedRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedEmbed = callInfo.Arg<CreateVideoEmbedRequest>();
                return GalleryResult.Ok(createdEmbed, 201);
            });

        Services.AddSingleton(galleryService);

        var cut = RenderComponent<MediaPickerModal>(parameters => parameters
            .Add(p => p.IsOpen, true)
            .Add(p => p.OnSelected, item => selectedItems.Add(item)));

        // Act 1: Upload MP4 video + optional JPEG poster
        cut.Find("[data-testid='media-picker-tab-upload']").Click();
        cut.Find("[data-testid='media-upload-title']").Change("Ballroom Tour Video");
        cut.Find("[data-testid='media-upload-alt']").Change("Walkthrough of main ballroom");
        var fileInputs = cut.FindComponents<InputFile>();
        fileInputs[0].UploadFiles(InputFileContent.CreateFromBinary([0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70], "tour.mp4", contentType: "video/mp4"));
        fileInputs[1].UploadFiles(InputFileContent.CreateFromBinary([0xFF, 0xD8, 0xFF, 0xE0], "poster.jpg", contentType: "image/jpeg"));
        cut.Find("[data-testid='media-upload-form']").Submit();

        // Assert 1
        capturedUpload.Should().NotBeNull();
        capturedUpload!.UsageScope.Should().Be(MediaUsageScopes.CmsAsset);
        capturedUpload.ContentType.Should().Be("video/mp4");
        capturedPoster.Should().NotBeNull();
        capturedPoster!.FileName.Should().Be("poster.jpg");
        selectedItems.Should().Contain(uploadedVideo);

        // Act 2: Create YouTube embed
        cut.Find("[data-testid='media-picker-tab-embed']").Click();
        cut.Find("[data-testid='media-embed-title']").Change("Ceremony Highlight");
        cut.Find("[data-testid='media-embed-url']").Change("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        cut.Find("[data-testid='media-embed-form']").Submit();

        // Assert 2
        capturedEmbed.Should().NotBeNull();
        capturedEmbed!.VideoUrl.Should().Be("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        capturedEmbed.UsageScope.Should().Be(MediaUsageScopes.CmsAsset);
        selectedItems.Should().Contain(createdEmbed);
    }

    [Fact]
    public void VenueAdminPageEditor_WhenPickingVideoFromMediaModalAndEditingBuiltInSlug_PopulatesVideoFieldsAndLocksBuiltInSlug()
    {
        // Arrange
        var pageId = Guid.NewGuid();
        SaveCmsPageDraftRequest? capturedDraft = null;
        var embedVideo = CreateVideoMedia(scope: MediaUsageScopes.CmsAsset, provider: VideoProviders.YouTube);

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminPageByIdAsync(pageId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSampleDetail(
                pageId,
                slug: "about",
                title: "About Oasis",
                isBuiltIn: true,
                status: CmsPageStatuses.Published,
                hasUnpublishedChanges: false,
                blocks:
                [
                    new CmsBlockDto(
                        Id: "video-1",
                        Type: CmsBlockTypes.VideoShowcase,
                        SortOrder: 0,
                        Heading: "Venue Film")
                ])));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));
        cmsService.SavePageDraftAsync(pageId, Arg.Any<SaveCmsPageDraftRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedDraft = callInfo.Arg<SaveCmsPageDraftRequest>();
                return CmsResult.Ok(CreateSampleDetail(
                    pageId,
                    slug: capturedDraft.Slug,
                    title: capturedDraft.Title,
                    isBuiltIn: true,
                    status: CmsPageStatuses.Published,
                    hasUnpublishedChanges: true,
                    blocks: capturedDraft.Blocks));
            });

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.QueryAdminMediaAsync(Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([embedVideo]));

        Services.AddSingleton(cmsService);
        Services.AddSingleton(galleryService);

        var cut = RenderComponent<VenueAdminPageEditor>(parameters => parameters.Add(p => p.Id, pageId));

        // Assert built-in slug is locked
        cut.Find("[data-testid='page-slug-input']").HasAttribute("disabled").Should().BeTrue();

        // Act: open media picker from VideoShowcase block, select embed, and save draft
        cut.Find("[data-testid='pick-block-video-0']").Click();
        cut.Find("[data-testid='media-picker-modal']").Should().NotBeNull();
        cut.Find("[data-testid='media-picker-select-btn']").Click();
        cut.FindAll("[data-testid='media-picker-modal']").Should().BeEmpty();
        cut.Find("form.page-editor-form").Submit();

        // Assert
        capturedDraft.Should().NotBeNull();
        capturedDraft!.Blocks.Should().HaveCount(1);
        capturedDraft.Blocks![0].VideoEmbedUrl.Should().Be(embedVideo.EmbedUrl);
        capturedDraft.Blocks[0].PosterUrl.Should().Be(embedVideo.ThumbnailUrl);
    }
}
