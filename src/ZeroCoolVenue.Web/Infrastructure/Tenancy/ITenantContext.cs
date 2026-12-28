using ZeroCoolVenue.Shared.UI.Features.Theming;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public interface ITenantContext
{
    Guid? TenantId { get; }
    string? Slug { get; }
    string? Name { get; }
    string TimeZoneId { get; }
    TenantThemeSnapshot? Theme { get; }
    bool IsResolved { get; }
    bool IsPlatformRoot { get; }
    bool IsSitePublished { get; }
    void SetTenant(ResolvedTenant tenant);
    void SetPlatformRoot();
    void ClearTenant();
}
