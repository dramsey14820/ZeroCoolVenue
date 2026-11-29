using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Storefront;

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
}
