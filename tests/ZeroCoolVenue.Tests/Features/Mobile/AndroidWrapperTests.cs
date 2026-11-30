using System.Xml.Linq;
using FluentAssertions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Mobile;

namespace ZeroCoolVenue.Tests.Features.Mobile;

public sealed class AndroidWrapperTests
{
    [Fact]
    public void EvaluateNavigation_AllowsSameOriginAndOpensExternalHttpsTelAndMailtoExternally()
    {
        // Arrange
        var baseUri = VenueWebViewPolicy.ResolveBaseUri("https://oasisgrandhall.com");

        // Act & Assert
        VenueWebViewPolicy.EvaluateNavigation(new Uri("https://oasisgrandhall.com/book-a-tour"), baseUri)
            .Should().Be(WebViewNavigationDecision.AllowInWebView);

        VenueWebViewPolicy.EvaluateNavigation(new Uri("https://oasis.zerocoolvenue.com/portal"), baseUri)
            .Should().Be(WebViewNavigationDecision.AllowInWebView);

        VenueWebViewPolicy.EvaluateNavigation(new Uri("https://checkout.stripe.com/c/pay/cs_123"), baseUri)
            .Should().Be(WebViewNavigationDecision.OpenExternally);

        VenueWebViewPolicy.EvaluateNavigation(new Uri("tel:+14055550100"), baseUri)
            .Should().Be(WebViewNavigationDecision.OpenExternally);

        VenueWebViewPolicy.EvaluateNavigation(new Uri("mailto:events@oasisgrandhall.com"), baseUri)
            .Should().Be(WebViewNavigationDecision.OpenExternally);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("data:text/html,<h1>Hi</h1>")]
    [InlineData("http://evil.example.com/phish")]
    public void EvaluateNavigation_BlocksDangerousSchemesAndUntrustedCleartextHttp(string targetUrl)
    {
        // Arrange
        var baseUri = VenueWebViewPolicy.ResolveBaseUri("https://oasisgrandhall.com");

        // Act
        var decision = VenueWebViewPolicy.EvaluateNavigation(new Uri(targetUrl), baseUri);

        // Assert
        decision.Should().Be(WebViewNavigationDecision.Block);
    }

    [Fact]
    public void ResolveBaseUri_AcceptsAndroidEmulatorLocalhostAndFallsBackOnInvalidUrl()
    {
        // Arrange & Act
        var emulatorUri = VenueWebViewPolicy.ResolveBaseUri("http://10.0.2.2:5000");
        var fallbackUri = VenueWebViewPolicy.ResolveBaseUri("http://untrusted-cleartext.example.com");

        // Assert
        emulatorUri.AbsoluteUri.Should().Be("http://10.0.2.2:5000/");
        VenueWebViewPolicy.EvaluateNavigation(new Uri("http://10.0.2.2:5000/portal"), emulatorUri)
            .Should().Be(WebViewNavigationDecision.AllowInWebView);

        fallbackUri.AbsoluteUri.Should().Be("https://oasisgrandhall.com/");
    }

    [Fact]
    public void AndroidProjectGuardrails_TargetAndroidOnlyWithMinimalWebViewShellAndSecureManifest()
    {
        // Arrange
        var repoRoot = FindRepoRoot();
        var csprojPath = Path.Combine(repoRoot, "src", "ZeroCoolVenue.Android", "ZeroCoolVenue.Android.csproj");
        var manifestPath = Path.Combine(repoRoot, "src", "ZeroCoolVenue.Android", "Platforms", "Android", "AndroidManifest.xml");
        var mainPagePath = Path.Combine(repoRoot, "src", "ZeroCoolVenue.Android", "MainPage.xaml");

        // Act
        var csprojDoc = XDocument.Load(csprojPath);
        var manifestDoc = XDocument.Load(manifestPath);
        var mainPageXaml = File.ReadAllText(mainPagePath);

        // Assert
        var targetFrameworks = csprojDoc.Descendants("TargetFrameworks").Single().Value.Trim();
        targetFrameworks.Should().Be("net10.0-android");
        targetFrameworks.Should().NotContain("windows");
        csprojDoc.Descendants("UseMaui").Single().Value.Should().Be("true");

        var permissions = manifestDoc.Descendants("uses-permission")
            .Select(e => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "name")?.Value)
            .ToList();
        permissions.Should().Contain("android.permission.INTERNET");

        var appElement = manifestDoc.Descendants("application").Single();
        appElement.Attributes().FirstOrDefault(a => a.Name.LocalName == "usesCleartextTraffic")?.Value
            .Should().Be("false");

        mainPageXaml.Should().Contain("<WebView");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ZeroCoolVenue.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ZeroCoolVenue.slnx above test output directory.");
    }
}
