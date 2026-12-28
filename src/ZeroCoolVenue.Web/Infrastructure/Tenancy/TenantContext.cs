using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed class TenantContext : ITenantContext
{
    private ResolvedTenant? _current;

    public Guid? TenantId => _current?.TenantId;
    public string? Slug => _current?.Slug;
    public string? Name => _current?.Name;
    public string TimeZoneId => _current?.TimeZoneId ?? "America/Chicago";
    public TenantThemeSnapshot? Theme => _current?.Theme;
    public bool IsResolved => _current is not null;
    public bool IsPlatformRoot { get; private set; }
    public bool IsSitePublished => _current?.IsSitePublished ?? false;

    public void SetTenant(ResolvedTenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        _current = tenant;
        IsPlatformRoot = false;
    }

    public void SetPlatformRoot()
    {
        _current = null;
        IsPlatformRoot = true;
    }

    public void ClearTenant()
    {
        _current = null;
        IsPlatformRoot = false;
    }
}
