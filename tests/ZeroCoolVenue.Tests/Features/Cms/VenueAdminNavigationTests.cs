using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;

namespace ZeroCoolVenue.Tests.Features.Cms;

public sealed class VenueAdminNavigationTests : TestContext
{
    private static SiteNavigationConfigDto CreateOasisNavigation() =>
        new(
            HeaderLinks:
            [
                new SiteNavLinkDto("Home", "/", true, 0),
                new SiteNavLinkDto("Weddings & Events", "/weddings-events", true, 1),
                new SiteNavLinkDto("Gallery", "/gallery", true, 2),
                new SiteNavLinkDto("Payment", "/payment", true, 3),
                new SiteNavLinkDto("About", "/about", true, 4)
            ],
            PrimaryCta: new SiteNavLinkDto("Book a Tour", "/book-a-tour", true, 0),
            UtilityLinks:
            [
                new SiteNavLinkDto("Availability", "/availability", true, 0),
                new SiteNavLinkDto("Portal", "/portal", true, 1),
                new SiteNavLinkDto("Sign In", "/login", true, 2)
            ],
            FooterColumns:
            [
                new SiteFooterColumnDto(
                    Heading: "Company",
                    Links:
                    [
                        new SiteNavLinkDto("Home", "/", true, 0),
                        new SiteNavLinkDto("Gallery", "/gallery", true, 1),
                        new SiteNavLinkDto("Pricing", "/weddings-events", true, 2),
                        new SiteNavLinkDto("Book a Tour", "/book-a-tour", true, 3),
                        new SiteNavLinkDto("About", "/about", true, 4)
                    ],
                    SortOrder: 0)
            ]);

    private static SiteNavigationResponse CreateNavigationResponse(
        SiteNavigationConfigDto? draft = null,
        SiteNavigationConfigDto? published = null,
        bool hasUnpublishedChanges = false)
    {
        var baseNav = draft ?? CreateOasisNavigation();
        var pubNav = published ?? baseNav;
        return new SiteNavigationResponse(
            Draft: baseNav,
            Published: pubNav,
            HasUnpublishedChanges: hasUnpublishedChanges,
            UpdatedAtUtc: new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero),
            PublishedAtUtc: new DateTimeOffset(2026, 12, 19, 11, 30, 0, TimeSpan.Zero));
    }

    private static IReadOnlyList<CmsPageSummaryResponse> CreateSamplePages() =>
    [
        new CmsPageSummaryResponse(
            Guid.NewGuid(),
            "about",
            "About",
            "About Oasis",
            true,
            true,
            true,
            CmsPageStatuses.Published,
            false,
            1,
            new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero)),
        new CmsPageSummaryResponse(
            Guid.NewGuid(),
            "corporate-events",
            "Corporate Events",
            "Host corporate gatherings",
            false,
            true,
            true,
            CmsPageStatuses.Draft,
            true,
            2,
            new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero),
            null)
    ];

    [Fact]
    public void VenueAdminNavigation_WhenLoaded_DisplaysHeroNavPreviewLinkAndEditableSections()
    {
        // Arrange
        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateNavigationResponse(hasUnpublishedChanges: false)));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSamplePages()));

        Services.AddSingleton(cmsService);

        // Act
        var cut = RenderComponent<VenueAdminNavigation>();

        // Assert
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-navigation-hero']").Should().NotBeNull();
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(11);

        var previewLink = cut.Find("[data-testid='preview-nav-link']");
        previewLink.GetAttribute("href").Should().Be("/?preview=true");
        previewLink.GetAttribute("target").Should().Be("_blank");
        previewLink.GetAttribute("rel").Should().Contain("noopener");

        cut.Find("[data-testid='nav-publish-status']").TextContent.Should().Contain("Published");
        cut.FindAll("[data-testid='header-link-row']").Should().HaveCount(5);
        cut.Find("#primary-cta-label").GetAttribute("value").Should().Be("Book a Tour");
        cut.Find("#primary-cta-href").GetAttribute("value").Should().Be("/book-a-tour");
        cut.FindAll("[data-testid='utility-link-row']").Should().HaveCount(3);
        cut.FindAll("[data-testid='footer-column-card']").Should().HaveCount(1);
        cut.FindAll("[data-testid='footer-link-row']").Should().HaveCount(5);
        cut.Find("datalist#cms-nav-route-options").InnerHtml.Should().Contain("/corporate-events");
    }

    [Fact]
    public void VenueAdminNavigation_WhenAddingReorderingAndSavingDraft_SubmitsOrderedRequestAndUpdatesStatus()
    {
        // Arrange
        var initial = CreateNavigationResponse(hasUnpublishedChanges: false);
        UpdateSiteNavigationRequest? capturedRequest = null;

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(initial));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSamplePages()));
        cmsService.SaveNavigationDraftAsync(Arg.Any<UpdateSiteNavigationRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedRequest = callInfo.Arg<UpdateSiteNavigationRequest>();
                var updatedDraft = new SiteNavigationConfigDto(
                    capturedRequest.HeaderLinks,
                    capturedRequest.PrimaryCta,
                    capturedRequest.UtilityLinks,
                    capturedRequest.FooterColumns);
                return CmsResult.Ok(CreateNavigationResponse(
                    draft: updatedDraft,
                    published: initial.Published,
                    hasUnpublishedChanges: true));
            });

        Services.AddSingleton(cmsService);
        var cut = RenderComponent<VenueAdminNavigation>();

        // Act
        cut.Find("[data-testid='add-header-link-btn']").Click();
        cut.FindAll("[data-testid='header-link-row']").Should().HaveCount(6);
        cut.Find("#header-label-5").Change("Corporate Events");
        cut.Find("#header-href-5").Change("/corporate-events");
        cut.Find("[data-testid='move-header-up-5']").Click();
        cut.Find("form.nav-editor-form").Submit();

        // Assert
        capturedRequest.Should().NotBeNull();
        capturedRequest!.HeaderLinks.Should().HaveCount(6);
        capturedRequest.HeaderLinks[4].Label.Should().Be("Corporate Events");
        capturedRequest.HeaderLinks[4].Href.Should().Be("/corporate-events");
        capturedRequest.HeaderLinks.Select(l => l.SortOrder).Should().Equal(0, 1, 2, 3, 4, 5);
        cut.Find("[role='status']").TextContent.Should().Contain("draft saved");
        cut.Find("[data-testid='nav-publish-status']").TextContent.Should().Contain("Unpublished");
    }

    [Fact]
    public async Task VenueAdminNavigation_WhenHeaderCapReachedAndPublished_DisablesAddAtCapAndPublishes()
    {
        // Arrange
        var initial = CreateNavigationResponse(hasUnpublishedChanges: true);
        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(initial));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSamplePages()));
        cmsService.PublishNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateNavigationResponse(hasUnpublishedChanges: false)));

        Services.AddSingleton(cmsService);
        var cut = RenderComponent<VenueAdminNavigation>();

        // Act — publish existing unpublished draft directly without modifying form first
        cut.Find("[data-testid='publish-nav-btn']").Click();

        // Assert — publishes without redundant SaveNavigationDraftAsync
        await cmsService.DidNotReceive().SaveNavigationDraftAsync(Arg.Any<UpdateSiteNavigationRequest>(), Arg.Any<CancellationToken>());
        await cmsService.Received(1).PublishNavigationAsync(Arg.Any<CancellationToken>());
        cut.Find("[data-testid='nav-publish-status']").TextContent.Should().Contain("Published");
        cut.Find("[role='status']").TextContent.Should().Contain("published");

        // Act — add 2 links to reach cap of 7
        cut.Find("[data-testid='add-header-link-btn']").Click();
        cut.Find("[data-testid='add-header-link-btn']").Click();

        // Assert — cap enforced on button
        cut.FindAll("[data-testid='header-link-row']").Should().HaveCount(7);
        cut.Find("[data-testid='add-header-link-btn']").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public async Task VenueAdminNavigation_WhenPublishingWithUnsavedEdits_SavesDraftFirstThenPublishes()
    {
        // Arrange
        var initial = CreateNavigationResponse(hasUnpublishedChanges: false);
        UpdateSiteNavigationRequest? capturedSave = null;

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(initial));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSamplePages()));
        cmsService.SaveNavigationDraftAsync(Arg.Any<UpdateSiteNavigationRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedSave = callInfo.Arg<UpdateSiteNavigationRequest>();
                var draft = new SiteNavigationConfigDto(
                    capturedSave.HeaderLinks,
                    capturedSave.PrimaryCta,
                    capturedSave.UtilityLinks,
                    capturedSave.FooterColumns);
                return CmsResult.Ok(CreateNavigationResponse(draft: draft, published: initial.Published, hasUnpublishedChanges: true));
            });
        cmsService.PublishNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var published = new SiteNavigationConfigDto(
                    capturedSave!.HeaderLinks,
                    capturedSave.PrimaryCta,
                    capturedSave.UtilityLinks,
                    capturedSave.FooterColumns);
                return CmsResult.Ok(CreateNavigationResponse(draft: published, published: published, hasUnpublishedChanges: false));
            });

        Services.AddSingleton(cmsService);
        var cut = RenderComponent<VenueAdminNavigation>();

        // Act
        cut.Find("#primary-cta-label").Change("Schedule a Tour");
        cut.Find("[data-testid='publish-nav-btn']").Click();

        // Assert
        capturedSave.Should().NotBeNull();
        capturedSave!.PrimaryCta.Label.Should().Be("Schedule a Tour");
        await cmsService.Received(1).SaveNavigationDraftAsync(Arg.Any<UpdateSiteNavigationRequest>(), Arg.Any<CancellationToken>());
        await cmsService.Received(1).PublishNavigationAsync(Arg.Any<CancellationToken>());
        cut.Find("[data-testid='nav-publish-status']").TextContent.Should().Contain("Published");
    }

    [Fact]
    public void VenueAdminNavigation_WhenEditingFooterColumnsUtilityLinksAndResetting_UpdatesAndRestoresDefaults()
    {
        // Arrange
        var customNav = new SiteNavigationConfigDto(
            HeaderLinks: [new SiteNavLinkDto("Start", "/", true, 0)],
            PrimaryCta: new SiteNavLinkDto("Inquire", "/book-a-tour", true, 0),
            UtilityLinks: [new SiteNavLinkDto("Portal", "/portal", true, 0)],
            FooterColumns: [new SiteFooterColumnDto("Explore", [new SiteNavLinkDto("Home", "/", true, 0)], 0)]);

        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateNavigationResponse(draft: customNav, published: customNav)));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));

        Services.AddSingleton(cmsService);
        var cut = RenderComponent<VenueAdminNavigation>();

        // Act — add utility link and footer column
        cut.Find("[data-testid='add-utility-link-btn']").Click();
        cut.Find("[data-testid='add-footer-column-btn']").Click();

        cut.FindAll("[data-testid='utility-link-row']").Should().HaveCount(2);
        cut.FindAll("[data-testid='footer-column-card']").Should().HaveCount(2);

        // Act — reset to defaults
        cut.Find("[data-testid='reset-defaults-btn']").Click();

        // Assert
        cut.FindAll("[data-testid='header-link-row']").Should().HaveCount(5);
        cut.Find("#primary-cta-label").GetAttribute("value").Should().Be("Book a Tour");
        cut.FindAll("[data-testid='utility-link-row']").Should().HaveCount(3);
        cut.FindAll("[data-testid='footer-column-card']").Should().HaveCount(1);
    }

    [Fact]
    public void VenueAdminNavigation_WhenLoadFails_DisplaysAlertBanner()
    {
        // Arrange
        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Fail<SiteNavigationResponse>(500, "Unable to load navigation."));

        Services.AddSingleton(cmsService);

        // Act
        var cut = RenderComponent<VenueAdminNavigation>();

        // Assert
        cut.Find("[role='alert']").TextContent.Should().Contain("Unable to load navigation.");
    }

    [Fact]
    public async Task VenueAdminNavigation_WhenSaveDraftFailsDuringPublish_DisplaysAlertAndDoesNotPublish()
    {
        // Arrange
        var initial = CreateNavigationResponse(hasUnpublishedChanges: false);
        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetAdminNavigationAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(initial));
        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(CreateSamplePages()));
        cmsService.SaveNavigationDraftAsync(Arg.Any<UpdateSiteNavigationRequest>(), Arg.Any<CancellationToken>())
            .Returns(CmsResult.Fail<SiteNavigationResponse>(400, "HeaderLinks cannot contain more than 7 items."));

        Services.AddSingleton(cmsService);
        var cut = RenderComponent<VenueAdminNavigation>();

        // Act
        cut.Find("#primary-cta-label").Change("Bad Save");
        cut.Find("[data-testid='publish-nav-btn']").Click();

        // Assert
        cut.Find("[role='alert']").TextContent.Should().Contain("HeaderLinks cannot contain more than 7 items.");
        await cmsService.DidNotReceive().PublishNavigationAsync(Arg.Any<CancellationToken>());
    }
}
