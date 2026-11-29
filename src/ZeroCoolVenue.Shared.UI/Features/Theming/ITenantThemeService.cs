namespace ZeroCoolVenue.Shared.UI.Features.Theming;

public interface ITenantThemeService
{
    Task<TenantThemeSnapshot> GetCurrentThemeAsync(CancellationToken cancellationToken = default);
}
