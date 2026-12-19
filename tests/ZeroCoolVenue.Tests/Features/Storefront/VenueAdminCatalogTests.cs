using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Storefront;

namespace ZeroCoolVenue.Tests.Features.Storefront;

public sealed class VenueAdminCatalogTests : TestContext
{
    [Fact]
    public void VenueAdminCatalog_WhenSpacesAndPackagesReturned_RendersEditorialHeroNavAndLuxuryActions()
    {
        // Arrange
        var catalogService = Substitute.For<IStorefrontCatalogService>();

        IReadOnlyList<VenueSpaceResponse> spaces =
        [
            new VenueSpaceResponse(
                Id: Guid.NewGuid(),
                Slug: "grand-ballroom",
                Name: "Grand Ballroom",
                CapacityMin: 100,
                CapacityMax: 400,
                Description: "Expansive chandelier ballroom.",
                Amenities: ["Crystal Chandeliers"],
                SortOrder: 1,
                IsActive: true)
        ];

        IReadOnlyList<EventPackageResponse> packages =
        [
            new EventPackageResponse(
                Id: Guid.NewGuid(),
                Slug: "signature-grand",
                Name: "Signature Grand Package",
                GuestTierLabel: "Up to 250 Guests",
                IncludedSpaces: ["Grand Ballroom"],
                Features: ["10-hour venue access"],
                PriceDisplay: "$6,500",
                PriceCents: 650000,
                SortOrder: 1,
                IsActive: true)
        ];

        catalogService.GetAdminSpacesAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(spaces));
        catalogService.GetAdminPackagesAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(packages));

        Services.AddSingleton(catalogService);

        // Act
        var cut = RenderComponent<VenueAdminCatalog>();

        // Assert
        cut.Markup.Should().Contain("Grand Ballroom");
        cut.Markup.Should().Contain("Signature Grand Package");
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(12);
        cut.Find("a[href='/weddings-events'].btn-luxury.btn-luxury--outline").TextContent.Should().Contain("View Public Storefront");
        cut.FindAll("button.btn-luxury[type='submit']").Should().Contain(b => b.TextContent.Contains("Add Space"));
        cut.FindAll("button.btn-luxury[type='submit']").Should().Contain(b => b.TextContent.Contains("Add Package"));
    }
}
