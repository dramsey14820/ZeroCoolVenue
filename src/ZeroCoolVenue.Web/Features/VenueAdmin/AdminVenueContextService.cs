using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.VenueAdmin;

public sealed class AdminVenueContextService : IAdminVenueContextService
{
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public AdminVenueContextService(
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IDbContextFactory<AppDbContext> dbContextFactory,
        IHttpContextAccessor httpContextAccessor)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(httpContextAccessor);

        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _dbContextFactory = dbContextFactory;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task<AdminVenueContextState> GetAdminVenueContextAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return new AdminVenueContextState(null, [], false);
        }

        IReadOnlyList<UserVenueSummaryDto> accessibleVenues = _currentUserService.IsAdministrator
            ? []
            : await _membershipService.GetUserVenuesAsync(
                _currentUserService.UserId.Value,
                includeInactiveTenants: false,
                cancellationToken);

        UserVenueSummaryDto? currentVenue = null;
        if (_tenantContext.IsResolved && _tenantContext.TenantId.HasValue)
        {
            var activeTenantId = _tenantContext.TenantId.Value;
            currentVenue = accessibleVenues.FirstOrDefault(v => v.TenantId == activeTenantId);

            if (currentVenue is null && _currentUserService.IsAdministrator)
            {
                await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
                var tenant = await dbContext.Tenants
                    .AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == activeTenantId, cancellationToken);

                if (tenant is not null)
                {
                    currentVenue = new UserVenueSummaryDto(
                        TenantId: tenant.Id,
                        Slug: tenant.Slug,
                        Name: tenant.Name,
                        CityStateZip: tenant.CityStateZip,
                        Role: AppRoles.Administrator,
                        IsPrimaryOwner: false,
                        TenantIsActive: tenant.IsActive);
                }
            }
        }

        var isExplicitVenueSelected = _httpContextAccessor.HttpContext?.Request.Query
            .ContainsKey(AdminVenueUrlHelper.VenueQueryParameter) == true;

        return new AdminVenueContextState(currentVenue, accessibleVenues, isExplicitVenueSelected);
    }
}
