using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Theming;

public sealed class VenueAdminDesignStudioTests : TestContext
{
    private static readonly DateTimeOffset SampleUtc = new(2026, 6, 15, 14, 0, 0, TimeSpan.Zero);

    private static HomePageStyleDto CreateOasisStyle(
        string? primaryColor = "#093d2f",
        string? buttonShape = ButtonShapes.Pill,
        bool enableAnimations = true,
        string? footerBg = null,
        string headerVariant = HeaderVariants.Floating,
        string footerVariant = FooterVariants.Classic,
        string? logoUrl = null,
        string? faviconUrl = null) =>
        new(
            VenueTitle: "Oasis Grand Hall",
            HeaderByline: "Luxury Wedding and Event Venue",
            Tagline: "Where Milestones Become Masterpieces.",
            PrimaryColor: primaryColor ?? "#093d2f",
            SecondaryColor: "#faf7f2",
            AccentColor: "#a98754",
            TextColor: "#000000",
            SurfaceWarmColor: "#f4ede3",
            ErrorColor: "#600a0a",
            HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
            BodyFont: "\"Inter\", \"Segoe UI\", sans-serif",
            ButtonShape: buttonShape ?? ButtonShapes.Pill,
            EnableAnimations: enableAnimations,
            HeroOverlayOpacity: 0.45,
            TourBannerOverlayOpacity: 0.42,
            FilmSectionBg: null,
            AboutSectionBg: null,
            ExperiencesSectionBg: null,
            GallerySectionBg: null,
            FooterBg: footerBg,
            LogoUrl: logoUrl,
            FaviconUrl: faviconUrl,
            HeaderVariant: headerVariant,
            FooterVariant: footerVariant);

    private static GalleryMediaItemResponse CreateImageAsset(string title, string url) =>
        new(
            Id: Guid.NewGuid(),
            Title: title,
            Category: "Branding",
            MediaType: MediaTypes.Image,
            StorageProvider: MediaStorageProviders.LocalDisk,
            StorageKey: $"tenants/oasis-grand-hall/cms/{title.ToLowerInvariant().Replace(' ', '-')}.png",
            PublicUrl: url,
            ThumbnailUrl: url,
            AltText: title,
            SortOrder: 0,
            IsPublished: true,
            CreatedAtUtc: SampleUtc,
            UsageScope: MediaUsageScopes.CmsAsset);

    [Fact]
    public void VenueAdminDesignStudio_WhenLoaded_RendersTwelveNavLinksStyleControlsAndLivePreview()
    {
        // Arrange
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminStyleAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisStyle()));

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.QueryAdminMediaAsync(Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        // Act
        var cut = RenderComponent<VenueAdminDesignStudio>();

        // Assert
        cut.Find("[data-testid='venue-admin-design-hero']").Should().NotBeNull();
        var nav = cut.Find("[data-testid='venue-admin-nav']");
        nav.QuerySelectorAll("a").Should().HaveCount(12);
        nav.QuerySelector("a[href='/admin/design']").Should().NotBeNull();

        var preview = cut.Find("[data-testid='design-live-preview']");
        var previewStyle = preview.GetAttribute("style");
        previewStyle.Should().Contain("--brand-primary: #093d2f;");
        previewStyle.Should().Contain("--btn-radius: 999px;");
        preview.TextContent.Should().Contain("Oasis Grand Hall");
        cut.Find("[data-testid='design-preview-motion-badge']").TextContent.Should().Contain("Enabled");
    }

    [Fact]
    public void VenueAdminDesignStudio_WhenPickingLogoFaviconUpdatingVariantsFontsAndSaving_InvokesUpdateAdminStyleAsync()
    {
        // Arrange
        var logoItem = CreateImageAsset("Oasis Crest Logo", "/uploads/tenants/oasis-grand-hall/cms/oasis-logo.png");
        var faviconItem = CreateImageAsset("Oasis Favicon", "/uploads/tenants/oasis-grand-hall/cms/oasis-favicon.png");
        HomePageStyleDto? capturedStyle = null;

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminStyleAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisStyle()));
        homePageService.UpdateAdminStyleAsync(Arg.Any<HomePageStyleDto>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedStyle = callInfo.Arg<HomePageStyleDto>();
                return HomePageResult.Ok(capturedStyle);
            });

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.QueryAdminMediaAsync(Arg.Any<MediaLibraryFilter?>(), Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([logoItem, faviconItem]));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);

        var cut = RenderComponent<VenueAdminDesignStudio>();

        // Act: pick Logo via MediaPickerModal
        cut.Find("[data-testid='design-pick-logo-btn']").Click();
        cut.Find("[data-testid='media-picker-modal']").Should().NotBeNull();
        cut.FindAll("[data-testid='media-picker-select-btn']").ToList()[0].Click();
        cut.FindAll("[data-testid='media-picker-modal']").Should().BeEmpty();

        // Act: pick Favicon via MediaPickerModal
        cut.Find("[data-testid='design-pick-favicon-btn']").Click();
        cut.Find("[data-testid='media-picker-modal']").Should().NotBeNull();
        cut.FindAll("[data-testid='media-picker-select-btn']").ToList()[1].Click();
        cut.FindAll("[data-testid='media-picker-modal']").Should().BeEmpty();

        // Act: apply curated Google Font pairing, colors, variants, button shape, motion toggle
        cut.Find("[data-testid='design-font-pairing']").Change("1");
        cut.Find("[data-testid='design-primary-color']").Change("#1b365d");
        cut.Find("[data-testid='design-footer-bg']").Change("#112233");
        cut.Find("[data-testid='design-button-shape']").Change(ButtonShapes.Rounded);
        cut.Find("[data-testid='design-header-variant']").Change(HeaderVariants.Solid);
        cut.Find("[data-testid='design-footer-variant']").Change(FooterVariants.Compact);
        cut.Find("[data-testid='design-enable-animations']").Change(false);

        // Assert live preview updated before save
        var preview = cut.Find("[data-testid='design-live-preview']");
        var previewStyle = preview.GetAttribute("style");
        previewStyle.Should().Contain("--brand-primary: #1b365d;");
        previewStyle.Should().Contain("--btn-radius: 12px;");
        previewStyle.Should().Contain("--section-footer-bg: #112233;");
        cut.Find("[data-testid='design-preview-header']").ClassList.Should().Contain("design-preview-header--solid");
        cut.Find("[data-testid='design-preview-footer']").ClassList.Should().Contain("design-preview-footer--compact");
        cut.Find("[data-testid='design-preview-motion-badge']").TextContent.Should().Contain("Reduced");

        // Act: submit save
        cut.Find("form.design-studio-form").Submit();

        // Assert save payload
        capturedStyle.Should().NotBeNull();
        capturedStyle!.PrimaryColor.Should().Be("#1b365d");
        capturedStyle.FooterBg.Should().Be("#112233");
        capturedStyle.ButtonShape.Should().Be(ButtonShapes.Rounded);
        capturedStyle.HeaderVariant.Should().Be(HeaderVariants.Solid);
        capturedStyle.FooterVariant.Should().Be(FooterVariants.Compact);
        capturedStyle.EnableAnimations.Should().BeFalse();
        capturedStyle.HeadingFont.Should().Contain("Playfair Display");
        capturedStyle.BodyFont.Should().Contain("Plus Jakarta Sans");
        capturedStyle.LogoUrl.Should().Be(logoItem.PublicUrl);
        capturedStyle.FaviconUrl.Should().Be(faviconItem.PublicUrl);
        cut.Find("[role='status']").TextContent.Should().Contain("Design and style settings saved");
    }

    [Fact]
    public void VenueAdminDesignStudio_WhenResetToDefaultsClicked_RestoresOasisTokensAndVariants()
    {
        // Arrange
        var customized = CreateOasisStyle(
            primaryColor: "#2b1d42",
            buttonShape: ButtonShapes.Square,
            enableAnimations: false,
            footerBg: "#121212",
            headerVariant: HeaderVariants.Centered,
            footerVariant: FooterVariants.Centered);

        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminStyleAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(customized));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(Substitute.For<IGalleryMediaService>());

        var cut = RenderComponent<VenueAdminDesignStudio>();

        // Act
        cut.Find("[data-testid='design-reset-defaults-btn']").Click();

        // Assert
        cut.Find("[data-testid='design-primary-color']").GetAttribute("value").Should().Be("#093d2f");
        cut.Find("[data-testid='design-button-shape']").GetAttribute("value").Should().Be(ButtonShapes.Pill);
        cut.Find("[data-testid='design-header-variant']").GetAttribute("value").Should().Be(HeaderVariants.Floating);
        cut.Find("[data-testid='design-footer-variant']").GetAttribute("value").Should().Be(FooterVariants.Classic);
        cut.Find("[data-testid='design-preview-motion-badge']").TextContent.Should().Contain("Enabled");
        cut.Find("[role='status']").TextContent.Should().Contain("Restored default Oasis design tokens");
    }

    [Fact]
    public void VenueAdminDesignStudio_WhenSaveFails_DisplaysErrorAlert()
    {
        // Arrange
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminStyleAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisStyle()));
        homePageService.UpdateAdminStyleAsync(Arg.Any<HomePageStyleDto>(), Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageStyleDto>(400, "All theme colors must be valid 6-digit hex values."));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(Substitute.For<IGalleryMediaService>());

        var cut = RenderComponent<VenueAdminDesignStudio>();

        // Act
        cut.Find("form.design-studio-form").Submit();

        // Assert
        cut.Find("[role='alert']").TextContent.Should().Contain("6-digit hex values");
    }

    [Fact]
    public void VenueAdminDesignStudio_WhenUnsafeFontOrOpacityTyped_SanitizesLivePreviewStyle()
    {
        // Arrange
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminStyleAsync(Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Ok(CreateOasisStyle()));

        Services.AddSingleton(homePageService);
        Services.AddSingleton(Substitute.For<IGalleryMediaService>());

        var cut = RenderComponent<VenueAdminDesignStudio>();

        // Act: attempt CSS injection via heading font input
        cut.Find("[data-testid='design-heading-font']").Change("Inter; background: url(https://evil.example/x)");

        // Assert: preview falls back to safe default font stack without injecting extra CSS declarations
        var previewStyle = cut.Find("[data-testid='design-live-preview']").GetAttribute("style");
        previewStyle.Should().NotContain("evil.example");
        previewStyle.Should().Contain("--font-heading: \"Cormorant Garamond\", Georgia, serif;");
    }
}
