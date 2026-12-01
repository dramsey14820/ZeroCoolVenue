using FluentAssertions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Theming;

public sealed class ThemeCssBuilderTests
{
    [Fact]
    public void BuildShellStyle_WhenThemeHasOverrides_EmitsAllDesignTokensAndSectionOverrides()
    {
        // Arrange
        var theme = new TenantThemeSnapshot(
            VenueName: "Oasis Grand Hall",
            Tagline: "Where Milestones Become Masterpieces.",
            PrimaryColor: "#093d2f",
            SecondaryColor: "#faf7f2",
            AccentColor: "#a98754",
            TextColor: "#000000",
            HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
            BodyFont: "\"Inter\", \"Segoe UI\", sans-serif",
            HeaderByline: "Luxury Wedding and Event Venue",
            SurfaceWarmColor: "#f4ede3",
            ErrorColor: "#600a0a",
            ButtonShape: ButtonShapes.Rounded,
            EnableAnimations: true,
            HeroOverlayOpacity: 0.45,
            TourBannerOverlayOpacity: 0.42,
            FilmSectionBg: "#f9f6f1",
            AboutSectionBg: "#ffffff",
            ExperiencesSectionBg: "#a98754",
            GallerySectionBg: "#faf7f2",
            FooterBg: "#102820");

        // Act
        var style = ThemeCssBuilder.BuildShellStyle(theme);

        // Assert
        style.Should().Contain("--brand-primary: #093d2f;");
        style.Should().Contain("--brand-secondary: #faf7f2;");
        style.Should().Contain("--brand-accent: #a98754;");
        style.Should().Contain("--brand-text: #000000;");
        style.Should().Contain("--surface-warm: #f4ede3;");
        style.Should().Contain("--brand-error: #600a0a;");
        style.Should().Contain("--font-heading: \"Cormorant Garamond\", Georgia, serif;");
        style.Should().Contain("--font-body: \"Inter\", \"Segoe UI\", sans-serif;");
        style.Should().Contain("--btn-radius: 12px;");
        style.Should().Contain("--hero-overlay-opacity: 0.45;");
        style.Should().Contain("--tour-banner-overlay-opacity: 0.42;");
        style.Should().Contain("--section-film-bg: #f9f6f1;");
        style.Should().Contain("--section-about-bg: #ffffff;");
        style.Should().Contain("--section-experiences-bg: #a98754;");
        style.Should().Contain("--section-gallery-bg: #faf7f2;");
        style.Should().Contain("--section-footer-bg: #102820;");
    }

    [Fact]
    public void BuildShellStyle_WhenThemeIsNull_ReturnsEmptyString()
    {
        ThemeCssBuilder.BuildShellStyle(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData(ButtonShapes.Pill, "999px")]
    [InlineData(ButtonShapes.Rounded, "12px")]
    [InlineData(ButtonShapes.Square, "2px")]
    [InlineData("PILL", "999px")]
    [InlineData("unknown", "999px")]
    [InlineData(null, "999px")]
    public void ResolveButtonRadius_MapsShapesDeterministically(string? shape, string expectedRadius)
    {
        ThemeCssBuilder.ResolveButtonRadius(shape).Should().Be(expectedRadius);
    }

    [Fact]
    public void BuildGoogleMapsUrl_WhenAddressProvided_ReturnsEncodedSearchUrl()
    {
        var url = ThemeCssBuilder.BuildGoogleMapsUrl("6009 Northwest Expy", "Oklahoma City, OK 73132");

        url.Should().Be("https://www.google.com/maps/search/?api=1&query=6009%20Northwest%20Expy%2C%20Oklahoma%20City%2C%20OK%2073132");
    }

    [Fact]
    public void BuildGoogleMapsUrl_WhenAddressBlank_ReturnsEmptyString()
    {
        ThemeCssBuilder.BuildGoogleMapsUrl(" ", null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("(405) 506-0289", "tel:4055060289")]
    [InlineData("+1 (405) 506-0289", "tel:+14055060289")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void BuildTelHref_FormatsDialableHref(string? phone, string expected)
    {
        ThemeCssBuilder.BuildTelHref(phone).Should().Be(expected);
    }
}
