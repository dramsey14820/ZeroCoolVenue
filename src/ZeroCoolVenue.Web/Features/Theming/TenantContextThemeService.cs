using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Theming;

public sealed class TenantContextThemeService : ITenantThemeService
{
    private static readonly TenantThemeSnapshot FallbackTheme = new(
        VenueName: "Oasis Grand Hall",
        Tagline: "Timeless Elegance for Unforgettable Celebrations",
        PrimaryColor: "#1B365D",
        SecondaryColor: "#F8F5F0",
        AccentColor: "#C5A059",
        TextColor: "#222222",
        HeadingFont: "'Cormorant Garamond', serif",
        BodyFont: "'Plus Jakarta Sans', sans-serif");

    private readonly ITenantContext _tenantContext;

    public TenantContextThemeService(ITenantContext tenantContext)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        _tenantContext = tenantContext;
    }

    public Task<TenantThemeSnapshot> GetCurrentThemeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_tenantContext.Theme ?? FallbackTheme);
    }
}
