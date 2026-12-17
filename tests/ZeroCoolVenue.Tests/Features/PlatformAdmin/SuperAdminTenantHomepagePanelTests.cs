using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class SuperAdminTenantHomepagePanelTests : TestContext
{
    [Fact]
    public void SuperAdminTenantHomepagePanel_WhenEditedAndSaved_CallsUpdateTenantHomePageWithTargetTenantId()
    {
        // Arrange
        var targetTenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var initial = new HomePageResponse(
            TenantId: targetTenantId,
            TenantSlug: "grandview-manor",
            ContactPhone: "(405) 555-0199",
            ContactEmail: "events@grandviewmanor.com",
            AddressLine: "100 Grandview Blvd",
            CityStateZip: "Edmond, OK 73034",
            Style: new HomePageStyleDto(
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
                TourBannerOverlayOpacity: 0.42),
            Content: new HomePageContentDto(
                Hero: new HomeHeroConfigDto("Kicker", "Grandview Manor", null, "Tagline", "Weddings", "100 Grandview Blvd", "Book a Tour", "/book-a-tour", string.Empty, "Hero"),
                VenueFilm: new HomeVenueFilmConfigDto(false, string.Empty, null, null, "Film", "Film", "Body", "Explore", "/about"),
                About: new HomeAboutConfigDto("About", "Grandview", null, "reimagined", "Body", "Learn More", "/about", string.Empty, "About"),
                Experiences: new HomeExperiencesConfigDto("Experiences", "What you can do...", "and more!", []),
                GalleryPreview: new HomeGalleryPreviewConfigDto("Gallery", "Curated", "Intro", "Explore", "/gallery", []),
                TourBanner: new HomeTourBannerConfigDto("Tour", "Walk the venue", "Body", "Book a Tour", "/book-a-tour", string.Empty, "Tour"),
                Footer: new HomeFooterConfigDto("Tagline", "Description", null, "Powered by ZeroCoolVenue")));

        Guid? capturedTenantId = null;
        UpdateHomePageRequest? capturedRequest = null;

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetTenantHomePageAsync(targetTenantId, Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(initial));
        homePageService.UpdateTenantHomePageAsync(targetTenantId, Arg.Any<UpdateHomePageRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedTenantId = callInfo.ArgAt<Guid>(0);
                capturedRequest = callInfo.ArgAt<UpdateHomePageRequest>(1);
                return HomePageResult.Ok(initial with
                {
                    Style = capturedRequest.Style,
                    Content = capturedRequest.Content
                });
            });

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetTenantGalleryAsync(targetTenantId, Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        var cut = RenderComponent<SuperAdminTenantHomepagePanel>(parameters =>
            parameters.Add(p => p.TenantId, targetTenantId));

        // Act
        cut.Find("#style-venue-title").Change("Grandview Manor Estate");
        cut.Find("form.homepage-editor-form").Submit();

        // Assert
        cut.Find("[data-testid='superadmin-tenant-homepage-panel']").Should().NotBeNull();
        capturedTenantId.Should().Be(targetTenantId);
        capturedRequest.Should().NotBeNull();
        capturedRequest!.Style.VenueTitle.Should().Be("Grandview Manor Estate");
        cut.Find("[role='status']").TextContent.Should().Contain("Homepage and style settings saved");
    }

    [Fact]
    public void SuperAdminTenantHomepagePanel_WhenLoadFails_RendersStyledErrorBanner()
    {
        // Arrange
        var targetTenantId = Guid.NewGuid();
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetTenantHomePageAsync(targetTenantId, Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageResponse>(500, "Failed to load homepage config."));

        var galleryService = Substitute.For<IGalleryMediaService>();
        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        // Act
        var cut = RenderComponent<SuperAdminTenantHomepagePanel>(parameters =>
            parameters.Add(p => p.TenantId, targetTenantId));

        // Assert
        cut.Find("[data-testid='superadmin-tenant-homepage-panel']").Should().NotBeNull();
        cut.Find(".tenant-homepage-panel__error[role='alert']").TextContent.Should().Contain("Failed to load homepage config.");
    }
}
