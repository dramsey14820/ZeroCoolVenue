namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public interface ITenantResolver
{
    Task<ResolvedTenant?> ResolveByHostAsync(string host, CancellationToken cancellationToken = default);
    Task<ResolvedTenant?> ResolveBySlugAsync(string slug, CancellationToken cancellationToken = default);
    void EvictHost(string host);
    void EvictSlug(string slug);
}
