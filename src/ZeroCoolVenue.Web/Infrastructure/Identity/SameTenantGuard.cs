using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Identity;

public sealed class SameTenantRequirement : IAuthorizationRequirement;

public sealed class SameTenantAuthorizationHandler : AuthorizationHandler<SameTenantRequirement>
{
    private readonly ITenantContext _tenantContext;
    private readonly IVenueMembershipService? _membershipService;

    public SameTenantAuthorizationHandler(
        ITenantContext tenantContext,
        IVenueMembershipService? membershipService = null)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        _tenantContext = tenantContext;
        _membershipService = membershipService;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        SameTenantRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        if (context.User.IsInRole(AppRoles.Administrator)
            && !context.User.HasClaim(c => c.Type == AppClaimTypes.TenantId))
        {
            context.Succeed(requirement);
            return;
        }

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return;
        }

        var targetTenantId = _tenantContext.TenantId.Value;

        if (_membershipService is not null)
        {
            var userIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (Guid.TryParse(userIdClaim, out var userId)
                && await _membershipService.HasAccessAsync(userId, targetTenantId, VenueMembershipRoles.ReadOnly))
            {
                context.Succeed(requirement);
                return;
            }

            // VenueAdmin / staff accounts are strictly governed by UserVenueMemberships once
            // IVenueMembershipService is wired — never fall back to a stale tenant_id claim.
            if (!context.User.IsInRole(AppRoles.VenueCustomer))
            {
                return;
            }
        }

        var tenantClaimValue = context.User.FindFirst(AppClaimTypes.TenantId)?.Value;
        if (Guid.TryParse(tenantClaimValue, out var claimTenantId)
            && claimTenantId == targetTenantId)
        {
            context.Succeed(requirement);
        }
    }
}
