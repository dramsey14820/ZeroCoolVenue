using ZeroCoolVenue.Shared.UI.Features.Mobile;

namespace ZeroCoolVenue.Android;

public partial class MainPage : ContentPage
{
    private readonly Uri _baseVenueUri;

    public MainPage()
    {
        InitializeComponent();

        var configuredUrl = Preferences.Default.Get(
            "ZeroCoolVenue.BaseUrl",
            VenueWebViewPolicy.DefaultProductionUrl);

        _baseVenueUri = VenueWebViewPolicy.ResolveBaseUri(configuredUrl);
        VenueWebView.Source = _baseVenueUri.AbsoluteUri;
    }

    protected override bool OnBackButtonPressed()
    {
        if (VenueWebView.CanGoBack)
        {
            VenueWebView.GoBack();
            return true;
        }

        return base.OnBackButtonPressed();
    }

    private void OnWebViewNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (!Uri.TryCreate(e.Url, UriKind.Absolute, out var targetUri))
        {
            e.Cancel = true;
            return;
        }

        var decision = VenueWebViewPolicy.EvaluateNavigation(targetUri, _baseVenueUri);
        switch (decision)
        {
            case WebViewNavigationDecision.AllowInWebView:
                OfflineBanner.IsVisible = false;
                break;

            case WebViewNavigationDecision.OpenExternally:
                e.Cancel = true;
                _ = OpenExternallySafeAsync(targetUri);
                break;

            default:
                e.Cancel = true;
                break;
        }
    }

    private void OnWebViewNavigated(object? sender, WebNavigatedEventArgs e)
    {
        OfflineBanner.IsVisible = e.Result != WebNavigationResult.Success;
    }

    private void OnRetryClicked(object? sender, EventArgs e)
    {
        OfflineBanner.IsVisible = false;
        VenueWebView.Reload();
    }

    private static async Task OpenExternallySafeAsync(Uri targetUri)
    {
        try
        {
            await Launcher.Default.OpenAsync(targetUri);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to launch external URI '{targetUri}': {ex.Message}");
        }
    }
}
