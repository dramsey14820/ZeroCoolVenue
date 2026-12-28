using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Homepage;

public sealed class VenueAdminHomepageTests : TestContext
{
    private static HomePageResponse CreateSampleHomePage(
        string primaryColor = "#093d2f",
        string buttonShape = ButtonShapes.Pill) => new(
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
                PrimaryColor: primaryColor,
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                SurfaceWarmColor: "#f4ede3",
                ErrorColor: "#600a0a",
                HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
                BodyFont: "\"Inter\", \"Segoe UI\", sans-serif",
                ButtonShape: buttonShape,
                EnableAnimations: true,
                HeroOverlayOpacity: 0.45,
                TourBannerOverlayOpacity: 0.42),
            Content: new HomePageContentDto(
                Hero: new HomeHeroConfigDto(
                    "Luxury Venue in Oklahoma City",
                    "Oasis Grand Hall",
                    "Formerly Northwest Event Center",
                    "Where Milestones Become Masterpieces.",
                    "Weddings | Grads",
                    "6009 Northwest Expy | Oklahoma City, OK 73132",
                    "Reserve Your Private Tour",
                    "/book-a-tour",
                    "/uploads/tenants/oasis-grand-hall/homepage/home-hero-reception.png",
                    "Candlelit reception"),
                VenueFilm: new HomeVenueFilmConfigDto(
                    true,
                    "/uploads/tenants/oasis-grand-hall/homepage/home-hero-reception.png",
                    null,
                    null,
                    "Celebrate at Oasis",
                    "Your Moment. Your Oasis.",
                    "A setting made for celebrations.",
                    "Explore the Venue",
                    "/about"),
                About: new HomeAboutConfigDto(
                    "About Us",
                    "Oasis Grand Hall",
                    "Formerly Northwest Event Center",
                    "reimagined with a refined point of view.",
                    "Elevated surroundings.",
                    "Learn More",
                    "/about",
                    "/uploads/tenants/oasis-grand-hall/homepage/home-about-rings.jpg",
                    "Wedding rings"),
                Experiences: new HomeExperiencesConfigDto(
                    "Experiences",
                    "What you can do...",
                    "and more!",
                    [
                        new HomeExperienceCardDto("Weddings", "/uploads/weddings.jpg", "Weddings"),
                        new HomeExperienceCardDto("Quinceaneras", "/uploads/quince.png", "Quinceaneras", "center 32%")
                    ]),
                GalleryPreview: new HomeGalleryPreviewConfigDto(
                    "Gallery",
                    "Curated Glimpses",
                    "First look.",
                    "Explore the Full Gallery",
                    "/gallery",
                    [
                        new HomeGallerySlotDto("Reception", "Unforgettable impressions", "/uploads/reception.png", "Reception", "hero")
                    ]),
                TourBanner: new HomeTourBannerConfigDto(
                    "Tour",
                    "Walk the venue",
                    "See the room flow.",
                    "Book a Tour",
                    "/book-a-tour",
                    "/uploads/tour-banner.jpg",
                    "Tour banner"),
                Footer: new HomeFooterConfigDto(
                    "Where Milestones Become Masterpieces.",
                    "An elegant Oklahoma City venue.",
                    "Formerly Northwest Event Center",
                    "Powered by ZeroCoolVenue")));

    private static IReadOnlyList<GalleryMediaItemResponse> CreateSampleMedia() =>
    [
        new GalleryMediaItemResponse(
            Id: Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Title: "New Hero Reception",
            Category: "Homepage",
            MediaType: "Image",
            StorageProvider: MediaStorageProviders.LocalDisk,
            StorageKey: "tenants/oasis-grand-hall/homepage/new-hero.png",
            PublicUrl: "/uploads/tenants/oasis-grand-hall/homepage/new-hero.png",
            ThumbnailUrl: null,
            AltText: "Candlelit ballroom hero",
            SortOrder: 1,
            IsPublished: true,
            CreatedAtUtc: DateTimeOffset.UtcNow)
    ];

    [Fact]
    public void VenueAdminHomepage_WhenEditedAndSaved_SubmitsUpdatedRequestAndShowsSuccessBanner()
    {
        // Arrange
        var initial = CreateSampleHomePage();
        UpdateHomePageRequest? capturedRequest = null;

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(initial));
        homePageService.UpdateHomePageAsync(Arg.Any<UpdateHomePageRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedRequest = callInfo.Arg<UpdateHomePageRequest>();
                return HomePageResult.Ok(initial with
                {
                    Style = capturedRequest.Style,
                    Content = capturedRequest.Content
                });
            });

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok(CreateSampleMedia()));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        var cut = RenderComponent<VenueAdminHomepage>();

        // Act
        cut.Find("#style-venue-title").Change("Grand Oasis Estate");
        cut.Find("#style-button-shape").Change(ButtonShapes.Rounded);
        cut.Find("#hero-headline").Change("Welcome to Grand Oasis");
        cut.Find("form.homepage-editor-form").Submit();

        // Assert
        capturedRequest.Should().NotBeNull();
        capturedRequest!.Style.VenueTitle.Should().Be("Grand Oasis Estate");
        capturedRequest.Style.ButtonShape.Should().Be(ButtonShapes.Rounded);
        capturedRequest.Content.Hero.Headline.Should().Be("Welcome to Grand Oasis");

        cut.Find("[role='status']").TextContent.Should().Contain("Homepage and style settings saved");
    }

    [Fact]
    public void VenueAdminHomepage_WhenCardsModifiedAndOasisPresetApplied_UpdatesCardsAndResetsStyle()
    {
        // Arrange
        var initial = CreateSampleHomePage(primaryColor: "#112233", buttonShape: ButtonShapes.Square);

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(initial));

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok(CreateSampleMedia()));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        var cut = RenderComponent<VenueAdminHomepage>();

        // Act
        cut.Find("button[data-action='add-experience']").Click();
        cut.FindAll(".experience-editor-card").Should().HaveCount(3);

        cut.Find("button[data-action='move-experience-up-2']").Click();
        cut.Find("button[data-action='reset-oasis-preset']").Click();

        // Assert
        cut.Find("#style-primary-color").GetAttribute("value").Should().Be("#093d2f");
        cut.Find("#style-accent-color").GetAttribute("value").Should().Be("#a98754");
        cut.Find("#style-button-shape").GetAttribute("value").Should().Be(ButtonShapes.Pill);
    }

    [Fact]
    public void VenueAdminHomepage_WhenMediaPickedFromLibrary_UpdatesHeroImageUrlAndPreview()
    {
        // Arrange
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateSampleHomePage()));

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok(CreateSampleMedia()));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        var cut = RenderComponent<VenueAdminHomepage>();

        // Act
        cut.Find("#hero-bg-image-picker").Click();
        cut.Find("[data-testid='hero-bg-image-media-dropdown'] [data-testid='media-library-option'][data-media-url='/uploads/tenants/oasis-grand-hall/homepage/new-hero.png']").Click();

        // Assert
        cut.Find("#hero-bg-image-url").GetAttribute("value").Should().Be("/uploads/tenants/oasis-grand-hall/homepage/new-hero.png");
        cut.Find(".image-field__preview[data-field-id='hero-bg-image'] img")
            .GetAttribute("src")
            .Should()
            .Be("/uploads/tenants/oasis-grand-hall/homepage/new-hero.png");
    }

    [Theory]
    [InlineData("script.svg", "image/svg+xml", 1024, "Only JPEG, PNG, and WebP")]
    [InlineData("huge.jpg", "image/jpeg", 12 * 1024 * 1024, "10 MB")]
    [InlineData("empty.png", "image/png", 0, "empty")]
    public void ValidateImageUpload_WhenInvalidFile_ReturnsDescriptiveError(
        string fileName,
        string contentType,
        long sizeBytes,
        string expectedFragment)
    {
        var error = HomePageEditorPresets.ValidateImageUpload(fileName, contentType, sizeBytes);

        error.Should().NotBeNullOrWhiteSpace();
        error.Should().Contain(expectedFragment);
    }

    [Fact]
    public void VenueAdminHomepage_WhenSaveFailsWith400_DisplaysAlertBanner()
    {
        // Arrange
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateSampleHomePage()));
        homePageService.UpdateHomePageAsync(Arg.Any<UpdateHomePageRequest>(), Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageResponse>(400, "Invalid hex color."));

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok(CreateSampleMedia()));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        var cut = RenderComponent<VenueAdminHomepage>();

        // Act
        cut.Find("form.homepage-editor-form").Submit();

        // Assert
        cut.Find("[role='alert']").TextContent.Should().Contain("Invalid hex color.");
    }

    [Fact]
    public void VenueAdminHomepage_RendersEditorialHeroSharedNavAndLuxuryStudioActions()
    {
        // Arrange
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminHomePageAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateSampleHomePage()));

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok(CreateSampleMedia()));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        // Act
        var cut = RenderComponent<VenueAdminHomepage>();

        // Assert
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-homepage-hero']").Should().NotBeNull();
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(13);
        cut.Find("a.btn-luxury.btn-luxury--outline[href='/admin']").TextContent.Should().Contain("Back to Admin");
        cut.Find("button.btn-luxury.btn-luxury--outline[data-action='reset-oasis-preset']").TextContent.Should().Contain("Reset to Oasis Preset");
        cut.FindAll("button.btn-luxury[type='submit']").Should().HaveCount(2);
    }
}
