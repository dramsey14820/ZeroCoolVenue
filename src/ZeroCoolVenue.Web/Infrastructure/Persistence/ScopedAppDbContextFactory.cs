using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public sealed class ScopedAppDbContextFactory : IDbContextFactory<AppDbContext>
{
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ITenantContext _tenantContext;

    public ScopedAppDbContextFactory(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tenantContext);

        _options = options;
        _tenantContext = tenantContext;
    }

    public AppDbContext CreateDbContext() => new(_options, _tenantContext);
}
