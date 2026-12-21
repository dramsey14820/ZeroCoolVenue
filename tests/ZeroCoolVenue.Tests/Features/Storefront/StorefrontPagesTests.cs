using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Storefront;

public sealed class StorefrontPagesTests : TestContext
{
    private static StorefrontSnapshotResponse CreateOasisSnapshot(string? venueNameOverride = null) =>
        new(
            Profile: new StorefrontVenueProfileResponse(
                VenueName: venueNameOverride ?? "Oasis Grand Hall",
                Slug: "oasis-grand-hall",
                Tagline: "Timeless Elegance for Unforgettable Celebrations",
                PrimaryHost: "oasisgrandhall.com",
                TimeZoneId: "America/Chicago",
                ContactPhone: "(405) 555-0100",
                ContactEmail: "events@oasisgrandhall.com",
                AddressLine: "6009 Northwest Expy",
                CityStateZip: "Oklahoma City, OK 73132",
                DepositAmountCents: 50000,
                DepositNonRefundable: true,
                BalanceDueDaysBeforeEvent: 30,
                TourHoursSummary: "Monday–Saturday, 11:00 AM–7:00 PM (America/Chicago)"),
            Spaces:
            [
                new VenueSpaceResponse(
                    Id: Guid.NewGuid(),
                    Slug: "grand-ballroom",
                    Name: "Grand Ballroom",
                    CapacityMin: 100,
                    CapacityMax: 400,
                    Description: "Expansive chandelier ballroom.",
                    Amenities: ["Crystal Chandeliers", "Built-in Stage"],
                    SortOrder: 1,
                    IsActive: true),
                new VenueSpaceResponse(
                    Id: Guid.NewGuid(),
                    Slug: "garden-courtyard",
                    Name: "Garden Courtyard",
                    CapacityMin: 40,
                    CapacityMax: 180,
                    Description: "Open-air ceremony garden.",
                    Amenities: ["String Lighting", "Stone Arch"],
                    SortOrder: 2,
                    IsActive: true)
            ],
            Packages:
            [
                new EventPackageResponse(
                    Id: Guid.NewGuid(),
                    Slug: "intimate-celebration",
                    Name: "Intimate Celebration",
                    GuestTierLabel: "Up to 100 Guests",
                    IncludedSpaces: ["Garden Courtyard"],
                    Features: ["6-hour venue access", "Tables & chairs"],
                    PriceDisplay: "$3,500",
                    PriceCents: 350000,
                    SortOrder: 1,
                    IsActive: true),
                new EventPackageResponse(
                    Id: Guid.NewGuid(),
                    Slug: "signature-grand",
                    Name: "Signature Grand Package",
                    GuestTierLabel: "Up to 250 Guests",
                    IncludedSpaces: ["Grand Ballroom", "Garden Courtyard"],
                    Features: ["10-hour venue access", "Bridal suite"],
                    PriceDisplay: "$6,500",
                    PriceCents: 650000,
                    SortOrder: 2,
                    IsActive: true)
            ],
            FeaturedGallery: []);

    [Fact]
    public void WeddingsEvents_WhenSnapshotReturned_RendersSpacesPackagesAndDepositNotice()
    {
        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(CreateOasisSnapshot()));
        Services.AddSingleton(catalogService);

        var cut = RenderComponent<WeddingsEvents>();

        cut.Markup.Should().Contain("Grand Ballroom");
        cut.Markup.Should().Contain("100");
        cut.Markup.Should().Contain("400");
        cut.Markup.Should().Contain("Garden Courtyard");
        cut.Markup.Should().Contain("Intimate Celebration");
        cut.Markup.Should().Contain("Up to 100 Guests");
        cut.Markup.Should().Contain("$3,500");
        cut.Markup.Should().Contain("Signature Grand Package");
        cut.Markup.Should().Contain("$500");
        cut.Markup.Should().Contain("non-refundable");
    }

    [Fact]
    public void About_WhenSnapshotReturned_RendersVenueAddressContactAndTourHours()
    {
        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(CreateOasisSnapshot()));
        Services.AddSingleton(catalogService);

        RegisterCmsServices(
            "about",
            new PublicCmsPageResponse(
                Id: Guid.NewGuid(),
                Slug: "about",
                Title: "About",
                MetaDescription: null,
                IsBuiltIn: true,
                IsPreview: false,
                Blocks:
                [
                    new CmsBlockDto("about-hero", CmsBlockTypes.PageHero, 0, Eyebrow: "About", Heading: "The same trusted venue, reintroduced with a refined point of view.", Variant: "about")
                ],
                PublishedAtUtc: DateTimeOffset.UtcNow));

        var cut = RenderComponent<About>();

        cut.Markup.Should().Contain("6009 Northwest Expy");
        cut.Markup.Should().Contain("Oklahoma City, OK 73132");
        cut.Markup.Should().Contain("(405) 555-0100");
        cut.Markup.Should().Contain("events@oasisgrandhall.com");
        cut.Markup.Should().Contain("Monday–Saturday");
    }

    [Fact]
    public void StorefrontSeoHead_EmitsXssSafeEventVenueJsonLd()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var maliciousProfile = CreateOasisSnapshot(venueNameOverride: "Oasis </script><script>alert(1)</script>").Profile;

        var cut = Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<StorefrontSeoHead>(1);
            builder.AddAttribute(2, nameof(StorefrontSeoHead.Title), "About Oasis");
            builder.AddAttribute(3, nameof(StorefrontSeoHead.Description), "Luxury event venue.");
            builder.AddAttribute(4, nameof(StorefrontSeoHead.CanonicalPath), "/about");
            builder.AddAttribute(5, nameof(StorefrontSeoHead.VenueProfile), maliciousProfile);
            builder.AddAttribute(6, nameof(StorefrontSeoHead.IncludeEventVenueJsonLd), true);
            builder.CloseComponent();
        });

        var jsonLdScript = cut.Find("script[type='application/ld+json']");
        jsonLdScript.TextContent.Should().Contain("EventVenue");
        jsonLdScript.TextContent.Should().Contain("6009 Northwest Expy");
        jsonLdScript.TextContent.Should().NotContain("</script>");
    }

    [Fact]
    public void PublicGallery_WhenCategoryProvided_CallsServiceWithCategoryAndRendersMediaCards()
    {
        var galleryService = Substitute.For<IGalleryMediaService>();
        var catalogService = Substitute.For<IStorefrontCatalogService>();

        IReadOnlyList<GalleryMediaItemResponse> weddingItems =
        [
            new GalleryMediaItemResponse(
                Id: Guid.NewGuid(),
                Title: "Ballroom First Dance",
                Category: "Weddings",
                MediaType: "Image",
                StorageProvider: MediaStorageProviders.LocalDisk,
                StorageKey: "tenants/oasis-grand-hall/gallery/dance.jpg",
                PublicUrl: "/uploads/tenants/oasis-grand-hall/gallery/dance.jpg",
                ThumbnailUrl: null,
                AltText: "Couple dancing under crystal chandeliers",
                SortOrder: 1,
                IsPublished: true,
                CreatedAtUtc: new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero))
        ];

        galleryService.GetPublishedGalleryAsync("Weddings", Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok(weddingItems));
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(CreateOasisSnapshot()));

        Services.AddSingleton(galleryService);
        Services.AddSingleton(catalogService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        var uri = navManager.GetUriWithQueryParameter("category", "Weddings");
        navManager.NavigateTo(uri);

        var cut = RenderComponent<PublicGallery>();

        galleryService.Received(1).GetPublishedGalleryAsync("Weddings", Arg.Any<CancellationToken>());
        cut.Markup.Should().Contain("Ballroom First Dance");
        cut.Markup.Should().Contain("Couple dancing under crystal chandeliers");
        cut.Markup.Should().Contain("/gallery?category=Weddings");
    }

    [Fact]
    public void WeddingsEvents_WhenOasisSnapshotReturned_RendersAllSixEditorialBandsAndCalendar()
    {
        // Arrange
        var snapshot = CreateOasisSnapshot() with
        {
            Spaces =
            [
                new VenueSpaceResponse(Guid.NewGuid(), "bridal-suite", "Bridal Suite", 2, 12,
                    "Calm getting-ready space.", ["Six stations for hair and makeup"], 1, true,
                    SpaceCategories.Suite, "Available beginning at 9 am", "Included with select events", null,
                    ["/uploads/tenants/oasis-grand-hall/homepage/bridal-suite.png"]),
                new VenueSpaceResponse(Guid.NewGuid(), "grooms-room", "Groom's Room", 2, 12,
                    "Private lounge space.", ["Television in room"], 2, true,
                    SpaceCategories.Suite, "Available beginning at 9 am", "Included with select events", null,
                    ["/uploads/tenants/oasis-grand-hall/homepage/grooms-room.png"]),
                new VenueSpaceResponse(Guid.NewGuid(), "rock-garden-room", "Rock Garden Room", 100, 350,
                    "Largest room offering.", ["Tables and chairs", "Dance floor"], 3, true,
                    SpaceCategories.EventSpace, "Available 9 am to 11 pm", null, "Best for weddings and receptions",
                    ["/uploads/tenants/oasis-grand-hall/homepage/rock-garden-room-new.png"]),
                new VenueSpaceResponse(Guid.NewGuid(), "both-rooms", "Both Rooms", 200, 550,
                    "Reserve both rooms together.", ["Combined room access"], 4, true,
                    SpaceCategories.EventSpace, "Available 9 am to 11 pm", null, "Best for full-venue weddings",
                    [
                        "/uploads/tenants/oasis-grand-hall/homepage/both-rooms-daylight-reception.png",
                        "/uploads/tenants/oasis-grand-hall/homepage/both-rooms-fireplace-ceremony.png"
                    ])
            ],
            Packages =
            [
                new EventPackageResponse(Guid.NewGuid(), "platinum", "Platinum", "Up to 500 people",
                    ["Ballroom"], ["Ballroom", "Fireside Room"], "Call for pricing", null, 1, true, "Full experience."),
                new EventPackageResponse(Guid.NewGuid(), "gold", "Gold", "Up to 350 people",
                    ["Ballroom"], ["Ballroom", "Kitchen"], "Call for pricing", null, 2, true, "Generous package."),
                new EventPackageResponse(Guid.NewGuid(), "silver", "Silver", "Up to 150 people",
                    ["Fireside room"], ["Fireside room"], "Call for pricing", null, 3, true, "Mid-sized celebrations."),
                new EventPackageResponse(Guid.NewGuid(), "bronze", "Bronze", "50-75 people",
                    ["Intimacy room"], ["Intimacy room"], "Call for pricing", null, 4, true, "Small get-togethers.")
            ]
        };

        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(snapshot));
        Services.AddSingleton(catalogService);

        // Act
        var cut = RenderComponent<WeddingsEvents>();

        // Assert
        cut.Find("section.pricing-hero").TextContent.Should().Contain("Find Your Date.");
        cut.Find("#pricing-availability-checker").Should().NotBeNull();
        cut.Find("#pricing-calendar-grid").Should().NotBeNull();
        cut.Find("#pricing-check-availability").TextContent.Should().Contain("Check Availability");
        cut.Find("#pricing-availability-response").Should().NotBeNull();

        cut.FindAll("section.getting-ready-section .suite-card").Should().HaveCount(2);
        cut.FindAll("section.event-spaces-section .venue-card").Should().HaveCount(2);
        cut.FindAll("section.event-spaces-section .venue-card__gallery img").Should().HaveCount(2);
        cut.FindAll(".comparison-grid .comparison-card").Should().HaveCount(4);
        cut.Markup.Should().Contain("Please call us for pricing.");
        cut.FindAll(".terms-grid .terms-card").Should().HaveCount(2);
        cut.Find(".cta-panel a[href='/book-a-tour']").Should().NotBeNull();
    }

    [Fact]
    public void WeddingsEvents_WhenTenantHasNoSuitesAndExplicitPrices_OmitsGettingReadyAndShowsPriceBadges()
    {
        // Arrange
        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(CreateOasisSnapshot()));
        Services.AddSingleton(catalogService);

        // Act
        var cut = RenderComponent<WeddingsEvents>();

        // Assert
        cut.FindAll("section.getting-ready-section").Should().BeEmpty();
        cut.FindAll(".comparison-card .price-badge").Should().HaveCount(2);
        cut.FindAll(".venue-card__placeholder").Should().HaveCount(2);
    }

    [Fact]
    public void WeddingsAvailabilityScript_WiresLiveAvailabilityEndpointsAndBlazorEnhancedLoad()
    {
        // Arrange
        var repoRoot = FindRepoRoot();
        var jsPath = Path.Combine(repoRoot, "src", "ZeroCoolVenue.Shared.UI", "wwwroot", "js", "weddings-availability.js");
        var appRazorPath = Path.Combine(repoRoot, "src", "ZeroCoolVenue.Web", "Components", "App.razor");

        // Act & Assert
        File.Exists(jsPath).Should().BeTrue();
        var js = File.ReadAllText(jsPath);
        js.Should().Contain("/api/availability/month");
        js.Should().Contain("/api/availability?date=");
        js.Should().Contain("enhancedload");
        js.Should().Contain("prefers-reduced-motion");

        var appRazor = File.ReadAllText(appRazorPath);
        appRazor.Should().Contain("weddings-availability.js");
    }

    [Fact]
    public void ThankYou_WhenSnapshotReturned_RendersTenantContactAndSeoHead()
    {
        // Arrange
        JSInterop.Mode = JSRuntimeMode.Loose;
        var baseSnapshot = CreateOasisSnapshot();
        var tenantSnapshot = baseSnapshot with
        {
            Profile = baseSnapshot.Profile with
            {
                VenueName = "Silver Oak Manor",
                PrimaryHost = "silveroakmanor.example",
                ContactEmail = "concierge@silveroakmanor.example",
                ContactPhone = "(214) 555-0199",
                CityStateZip = "Dallas, TX 75201"
            }
        };

        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(tenantSnapshot));
        Services.AddSingleton(catalogService);
        RegisterThankYouCmsServices();

        // Act
        var cut = Render(builder =>
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<ThankYou>(1);
            builder.CloseComponent();
        });

        // Assert
        cut.Find("h1#thank-you-heading").TextContent.Should().Contain("Your request has been received.");
        cut.FindAll("section.thank-you-next article.thank-you-next__card").Should().HaveCount(3);
        cut.Markup.Should().Contain("concierge@silveroakmanor.example");
        cut.Markup.Should().Contain("(214) 555-0199");
        cut.Markup.Should().NotContain("events@oasisgrandhall.com");
        cut.Markup.Should().NotContain("(405) 506-0289");
        cut.Find("link[rel='canonical']").GetAttribute("href").Should().Be("https://silveroakmanor.example/thank-you");
        cut.Find("meta[name='description']").GetAttribute("content").Should().Contain("Dallas, TX 75201");
        cut.Find("script[type='application/ld+json']").TextContent.Should().Contain("Silver Oak Manor");
    }

    [Fact]
    public void ThankYou_WhenSnapshotFails_RendersErrorAlertWithoutLeakingDefaultContact()
    {
        // Arrange
        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(503, "Catalog unavailable."));
        Services.AddSingleton(catalogService);
        RegisterThankYouCmsServices();

        // Act
        var cut = RenderComponent<ThankYou>();

        // Assert
        cut.Find("p.status-error[role='alert']").TextContent.Should().Contain("Catalog unavailable.");
        cut.Markup.Should().Contain("Reach out to our venue team directly for assistance.");
        cut.Markup.Should().NotContain("events@oasisgrandhall.com");
        cut.Markup.Should().NotContain("(405) 506-0289");
    }

    private void RegisterThankYouCmsServices() =>
        RegisterCmsServices(
            "thank-you",
            new PublicCmsPageResponse(
                Id: Guid.NewGuid(),
                Slug: "thank-you",
                Title: "Thank You",
                MetaDescription: null,
                IsBuiltIn: true,
                IsPreview: false,
                Blocks:
                [
                    new CmsBlockDto(
                        Id: "thank-you-hero",
                        Type: CmsBlockTypes.PageHero,
                        SortOrder: 0,
                        Eyebrow: "Thank You",
                        Heading: "Your request has been received.",
                        Subheading: "This confirmation template supports inquiries, tour requests, and retainer payments."),
                    new CmsBlockDto(
                        Id: "thank-you-next",
                        Type: CmsBlockTypes.FeatureCards,
                        SortOrder: 1,
                        Items:
                        [
                            new CmsBlockItemDto("What happens next", "You will receive follow-up communication after the submission is logged."),
                            new CmsBlockItemDto("Reference", "Need help sooner? Reach out to our venue team directly for assistance."),
                            new CmsBlockItemDto("Keep exploring", "Browse the gallery or review pricing details while our team prepares your follow-up.", LinkLabel: "Browse the gallery", LinkHref: "/gallery")
                        ])
                ],
                PublishedAtUtc: DateTimeOffset.UtcNow));

    private void RegisterCmsServices(string slug, PublicCmsPageResponse page)
    {
        var cmsService = Substitute.For<ICmsService>();
        cmsService.GetPublicPageBySlugAsync(slug, Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(page));

        var themeService = Substitute.For<ITenantThemeService>();
        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                VenueName: "Oasis Grand Hall",
                Tagline: "Timeless Elegance",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
                BodyFont: "\"Inter\", sans-serif"));

        var authService = Substitute.For<IAuthorizationService>();
        Services.AddSingleton(cmsService);
        Services.AddSingleton(themeService);
        Services.AddSingleton(authService);
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "src", "ZeroCoolVenue.Shared.UI")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
