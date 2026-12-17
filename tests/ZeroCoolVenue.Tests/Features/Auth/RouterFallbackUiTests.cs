using Bunit;
using FluentAssertions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Layout;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed class RouterFallbackUiTests : TestContext
{
    [Fact]
    public void SignInRequired_RendersEditorialHeroWithLuxuryLoginAndHomeLinks()
    {
        // Act
        var cut = RenderComponent<SignInRequired>();

        // Assert
        var section = cut.Find("section.auth-prompt[role='alert']");
        section.GetAttribute("aria-labelledby").Should().Be("signin-required-heading");

        var hero = cut.Find("[data-testid='signin-required-hero']");
        hero.Should().NotBeNull();

        cut.Find(".eyebrow").TextContent.Should().Contain("Authentication Required");
        cut.Find("h1#signin-required-heading").TextContent.Should().Contain("Sign In Required");

        var loginLink = cut.Find("a[href='/login']");
        loginLink.ClassList.Should().Contain("btn-luxury");
        loginLink.ClassList.Should().NotContain("btn-luxury--outline");

        var homeLink = cut.Find("a[href='/']");
        homeLink.ClassList.Should().Contain("btn-luxury");
        homeLink.ClassList.Should().Contain("btn-luxury--outline");
    }

    [Fact]
    public void PageNotFound_RendersEditorial404HeroWithLuxuryHomeAndLoginLinks()
    {
        // Act
        var cut = RenderComponent<PageNotFound>();

        // Assert
        var section = cut.Find("section.not-found");
        section.GetAttribute("aria-labelledby").Should().Be("not-found-heading");

        var hero = cut.Find("[data-testid='not-found-hero']");
        hero.Should().NotBeNull();

        cut.Find(".eyebrow").TextContent.Should().Contain("404");
        cut.Find("h1#not-found-heading").TextContent.Should().NotBeNullOrWhiteSpace();

        var homeLink = cut.Find("a[href='/']");
        homeLink.ClassList.Should().Contain("btn-luxury");
        homeLink.ClassList.Should().NotContain("btn-luxury--outline");

        var loginLink = cut.Find("a[href='/login']");
        loginLink.ClassList.Should().Contain("btn-luxury");
        loginLink.ClassList.Should().Contain("btn-luxury--outline");
    }
}
