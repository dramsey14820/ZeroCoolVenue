using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Layout;

namespace ZeroCoolVenue.Tests.Layout;

public sealed class MainLayoutTests : TestContext
{
    [Fact]
    public void MainLayout_WhenRendered_AppliesTenantBrandCssCustomPropertiesAndShell()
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

        Services.AddSingleton(tenantThemeService);

        // Act
        var cut = RenderComponent<MainLayout>();

        // Assert
        var shellStyle = cut.Find(".venue-shell").GetAttribute("style");
        shellStyle.Should().NotBeNull();
        shellStyle.Should().Contain("--brand-primary: #1B365D");
        shellStyle.Should().Contain("--brand-accent: #C5A059");
        cut.Find("header").Should().NotBeNull();
        cut.Find("footer").Should().NotBeNull();
    }
}
