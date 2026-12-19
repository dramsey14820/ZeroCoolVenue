using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Tests.Features.Gallery;

public sealed class VenueAdminGalleryTests : TestContext
{
    [Fact]
    public void VenueAdminGallery_WhenProviderAndItemsReturned_RendersProviderBadgeAndStatusBadges()
    {
        // Arrange
        var galleryService = Substitute.For<IGalleryMediaService>();

        var config = new StorageProviderConfigResponse(
            Provider: MediaStorageProviders.CloudflareR2,
            BucketOrContainerName: "oasis-media",
            EndpointOrAccountId: "cf-acct-1",
            Region: "auto",
            PublicBaseUrl: "https://media.oasisgrandhall.com",
            HasCredentials: true);

        IReadOnlyList<GalleryMediaItemResponse> items =
        [
            new GalleryMediaItemResponse(
                Id: Guid.NewGuid(),
                Title: "Grand Ballroom Reception",
                Category: "Weddings",
                MediaType: "Image",
                StorageProvider: MediaStorageProviders.CloudflareR2,
                StorageKey: "tenants/oasis-grand-hall/gallery/ballroom.jpg",
                PublicUrl: "https://media.oasisgrandhall.com/tenants/oasis-grand-hall/gallery/ballroom.jpg",
                ThumbnailUrl: null,
                AltText: "Grand Ballroom setup",
                SortOrder: 1,
                IsPublished: true,
                CreatedAtUtc: new DateTimeOffset(2026, 2, 1, 12, 0, 0, TimeSpan.Zero)),
            new GalleryMediaItemResponse(
                Id: Guid.NewGuid(),
                Title: "Courtyard Twilight Preview",
                Category: "Ceremony",
                MediaType: "Image",
                StorageProvider: MediaStorageProviders.CloudflareR2,
                StorageKey: "tenants/oasis-grand-hall/gallery/courtyard.png",
                PublicUrl: "https://media.oasisgrandhall.com/tenants/oasis-grand-hall/gallery/courtyard.png",
                ThumbnailUrl: null,
                AltText: "Outdoor courtyard",
                SortOrder: 2,
                IsPublished: false,
                CreatedAtUtc: new DateTimeOffset(2026, 2, 2, 12, 0, 0, TimeSpan.Zero))
        ];

        galleryService.GetStorageConfigAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok(config));
        galleryService.GetAdminGalleryAsync(Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok(items));

        Services.AddSingleton(galleryService);

        // Act
        var cut = RenderComponent<VenueAdminGallery>();

        // Assert
        cut.Markup.Should().Contain("CloudflareR2");
        cut.Markup.Should().Contain("Grand Ballroom Reception");
        cut.Markup.Should().Contain("Weddings");
        cut.Markup.Should().Contain("Courtyard Twilight Preview");
        cut.Markup.Should().Contain("Ceremony");
        cut.Markup.Should().Contain("Published");
        cut.Markup.Should().Contain("Draft");
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(11);
        cut.Find("button.btn-luxury[type='submit']").TextContent.Should().Contain("Save Storage Settings");
    }
}
