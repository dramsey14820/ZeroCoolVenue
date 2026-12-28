using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Identity;

public sealed class VendorAccessRequirement : IAuthorizationRequirement;

public sealed class VendorAccountRequirement : IAuthorizationRequirement;

public sealed class VendorAccessAuthorizationHandler : AuthorizationHandler<VendorAccessRequirement>
{
    private readonly ITenantContext _tenantContext;
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;

    public VendorAccessAuthorizationHandler(
        ITenantContext tenantContext,
        IDbContextFactory<AppDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        _tenantContext = tenantContext;
        _dbContextFactory = dbContextFactory;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        VendorAccessRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        if (!context.User.IsInRole(AppRoles.Vendor))
        {
            return;
        }

        if (context.User.HasClaim(c => c.Type == AppClaimTypes.TenantId))
        {
            return;
        }

        var userIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return;
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync();

        if (_tenantContext.IsPlatformRoot)
        {
            var hasAccount = await dbContext.VendorAccounts
                .AsNoTracking()
                .AnyAsync(a => a.UserId == userId);

            if (hasAccount)
            {
                context.Succeed(requirement);
            }

            return;
        }

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return;
        }

        var hasAccess = await dbContext.VenueVendors
            .AsNoTracking()
            .AnyAsync(v =>
                v.VendorAccount != null
                && v.VendorAccount.UserId == userId
                && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed);

        if (hasAccess)
        {
            context.Succeed(requirement);
        }
    }
}

public sealed class VendorAccountAuthorizationHandler : AuthorizationHandler<VendorAccountRequirement>
{
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;

    public VendorAccountAuthorizationHandler(IDbContextFactory<AppDbContext> dbContextFactory)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        _dbContextFactory = dbContextFactory;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        VendorAccountRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        if (!context.User.IsInRole(AppRoles.Vendor))
        {
            return;
        }

        if (context.User.HasClaim(c => c.Type == AppClaimTypes.TenantId))
        {
            return;
        }

        var userIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return;
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
        var hasAccount = await dbContext.VendorAccounts
            .AsNoTracking()
            .AnyAsync(a => a.UserId == userId);

        if (hasAccount)
        {
            context.Succeed(requirement);
        }
    }
}
