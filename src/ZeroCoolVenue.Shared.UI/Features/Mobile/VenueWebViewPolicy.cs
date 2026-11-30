namespace ZeroCoolVenue.Shared.UI.Features.Mobile;

public enum WebViewNavigationDecision
{
    AllowInWebView,
    OpenExternally,
    Block
}

public static class VenueWebViewPolicy
{
    public const string DefaultProductionUrl = "https://oasisgrandhall.com";
    public const string DefaultAndroidEmulatorUrl = "http://10.0.2.2:5000";
    private const string PlatformDomainSuffix = ".zerocoolvenue.com";

    public static Uri ResolveBaseUri(string? configuredUrl)
    {
        if (!string.IsNullOrWhiteSpace(configuredUrl)
            && Uri.TryCreate(configuredUrl.Trim(), UriKind.Absolute, out var parsed)
            && IsAllowedBaseUri(parsed))
        {
            return parsed;
        }

        return new Uri(DefaultProductionUrl, UriKind.Absolute);
    }

    public static WebViewNavigationDecision EvaluateNavigation(Uri? targetUri, Uri baseVenueUri)
    {
        ArgumentNullException.ThrowIfNull(baseVenueUri);

        if (targetUri is null || !targetUri.IsAbsoluteUri)
        {
            return WebViewNavigationDecision.Block;
        }

        var scheme = targetUri.Scheme;

        if (string.Equals(scheme, "tel", StringComparison.OrdinalIgnoreCase)
            || string.Equals(scheme, "mailto", StringComparison.OrdinalIgnoreCase))
        {
            return WebViewNavigationDecision.OpenExternally;
        }

        var isHttps = string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isHttp = string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

        if (!isHttps && !isHttp)
        {
            return WebViewNavigationDecision.Block;
        }

        if (IsSameOrigin(targetUri, baseVenueUri))
        {
            return WebViewNavigationDecision.AllowInWebView;
        }

        if (isHttps && targetUri.Host.EndsWith(PlatformDomainSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return WebViewNavigationDecision.AllowInWebView;
        }

        if (isHttps)
        {
            return WebViewNavigationDecision.OpenExternally;
        }

        return WebViewNavigationDecision.Block;
    }

    private static bool IsAllowedBaseUri(Uri uri)
    {
        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(uri.Host, "10.0.2.2", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static bool IsSameOrigin(Uri target, Uri baseUri) =>
        string.Equals(target.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(target.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase)
        && target.Port == baseUri.Port;
}
