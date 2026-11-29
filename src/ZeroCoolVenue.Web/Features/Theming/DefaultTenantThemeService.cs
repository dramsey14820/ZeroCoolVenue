using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Web.Features.Theming;

public sealed class DefaultTenantThemeService : ITenantThemeService
{
    private static readonly TenantThemeSnapshot OasisReferenceTheme = new(
        VenueName: "Oasis Grand Hall",
        Tagline: "Timeless Elegance for Unforgettable Celebrations",
        PrimaryColor: "#1B365D",
        SecondaryColor: "#F8F5F0",
        AccentColor: "#C5A059",
        TextColor: "#222222",
        HeadingFont: "'Cormorant Garamond', serif",
        BodyFont: "'Plus Jakarta Sans', sans-serif");

    public Task<TenantThemeSnapshot> GetCurrentThemeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(OasisReferenceTheme);
    }
}
