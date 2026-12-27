using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Identity;

public sealed class VenueRoleRequirement : IAuthorizationRequirement
{
    public VenueRoleRequirement(string minimumRole)
    {
        if (!VenueMembershipRoles.IsValid(minimumRole))
        {
            throw new ArgumentException($"Invalid venue membership role '{minimumRole}'.", nameof(minimumRole));
        }

        MinimumRole = minimumRole.Trim();
    }

    public string MinimumRole { get; }
}

public sealed class VenueRoleAuthorizationHandler : AuthorizationHandler<VenueRoleRequirement>
{
    private readonly ITenantContext _tenantContext;
    private readonly IVenueMembershipService _membershipService;

    public VenueRoleAuthorizationHandler(
        ITenantContext tenantContext,
        IVenueMembershipService membershipService)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(membershipService);
        _tenantContext = tenantContext;
        _membershipService = membershipService;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        VenueRoleRequirement requirement)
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

        var userIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return;
        }

        var hasAccess = await _membershipService.HasAccessAsync(
            userId,
            _tenantContext.TenantId.Value,
            requirement.MinimumRole);

        if (hasAccess)
        {
            context.Succeed(requirement);
        }
    }
}
