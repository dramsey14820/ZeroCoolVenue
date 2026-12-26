using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed class AuthPagesUiTests : TestContext
{
    [Fact]
    public void Login_RendersEditorialAuthCardWithAccessibleControlsAndLuxurySubmit()
    {
        // Arrange
        Services.AddSingleton(Substitute.For<IAuthService>());
        var themeService = Substitute.For<ITenantThemeService>();
        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                VenueName: "Oasis Grand Hall",
                Tagline: "Luxury Venue",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#f8f4ee",
                AccentColor: "#a98754",
                TextColor: "#1a1a1a",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif"));
        Services.AddSingleton(themeService);

        // Act
        var cut = RenderComponent<Login>();

        // Assert
        cut.Find(".auth-eyebrow").TextContent.Should().Contain("Client & Venue Portal");
        cut.Find("h1#login-heading").TextContent.Should().Contain("Sign In");
        cut.Find("input#login-email").GetAttribute("autocomplete").Should().Be("username");
        cut.Find("input#login-password").GetAttribute("autocomplete").Should().Be("current-password");
        cut.Find("button[type='submit']").ClassList.Should().Contain("btn-luxury");
        cut.Find("a[href='/register']").TextContent.Should().Contain("Create a customer account");
    }

    [Fact]
    public void Register_RendersEditorialAuthCardWithAccessibleControlsAndLuxurySubmit()
    {
        // Arrange
        Services.AddSingleton(Substitute.For<IAuthService>());
        var themeService = Substitute.For<ITenantThemeService>();
        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                VenueName: "Oasis Grand Hall",
                Tagline: "Luxury Venue",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#f8f4ee",
                AccentColor: "#a98754",
                TextColor: "#1a1a1a",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif"));
        Services.AddSingleton(themeService);

        // Act
        var cut = RenderComponent<Register>();

        // Assert
        cut.Find(".auth-eyebrow").TextContent.Should().Contain("Guest Registration");
        cut.Find("h1#register-heading").TextContent.Should().Contain("Create Account");
        cut.Find("input#register-fullname").GetAttribute("autocomplete").Should().Be("name");
        cut.Find("input#register-email").GetAttribute("autocomplete").Should().Be("email");
        cut.Find("input#register-password").GetAttribute("autocomplete").Should().Be("new-password");
        cut.Find("button[type='submit']").ClassList.Should().Contain("btn-luxury");
        cut.Find("a[href='/login']").TextContent.Should().Contain("Sign in");
    }

    [Fact]
    public void AccessDenied_RendersStyledCardWithRecoveryNavigation()
    {
        // Act
        var cut = RenderComponent<AccessDenied>();

        // Assert
        cut.Find(".access-denied__eyebrow").TextContent.Should().Contain("Restricted Area");
        cut.Find("h1#access-denied-heading").TextContent.Should().Contain("Access Denied");
        cut.Markup.Should().Contain("do not have permission");

        var homeLink = cut.Find("a[href='/']");
        homeLink.ClassList.Should().Contain("btn-luxury");

        var loginLink = cut.Find("a[href='/login']");
        loginLink.ClassList.Should().Contain("btn-luxury");
        loginLink.ClassList.Should().Contain("btn-luxury--outline");
    }
}
