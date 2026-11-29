using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Storefront.Home;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Storefront.Home;

public sealed class HomeTests : TestContext
{
    [Fact]
    public void Home_WhenThemeServiceReturnsVenue_RendersVenueHeroAndCta()
    {
        // Arrange
        var tenantThemeService = Substitute.For<ITenantThemeService>();
        tenantThemeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                VenueName: "Oasis Grand Hall",
                Tagline: "Timeless Elegance for Unforgettable Celebrations",
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F8F5F0",
                AccentColor: "#C5A059",
                TextColor: "#222222",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif"));

        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not seeded"));

        Services.AddSingleton(tenantThemeService);
        Services.AddSingleton(catalogService);

        // Act
        var cut = RenderComponent<ZeroCoolVenue.Shared.UI.Features.Storefront.Home.Home>();

        // Assert
        cut.Find("h1").TextContent.Trim().Should().Be("Oasis Grand Hall");
        cut.Markup.Should().Contain("Timeless Elegance for Unforgettable Celebrations");
        var ctaLink = cut.Find("a[href='/book-a-tour']");
        ctaLink.TextContent.Trim().Should().Contain("Book a Tour");
    }
}
