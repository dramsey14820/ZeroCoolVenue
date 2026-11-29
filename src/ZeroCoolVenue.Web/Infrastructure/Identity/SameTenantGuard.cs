using Microsoft.AspNetCore.Authorization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Identity;

public sealed class SameTenantRequirement : IAuthorizationRequirement;

public sealed class SameTenantAuthorizationHandler : AuthorizationHandler<SameTenantRequirement>
{
    private readonly ITenantContext _tenantContext;

    public SameTenantAuthorizationHandler(ITenantContext tenantContext)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        _tenantContext = tenantContext;
    }

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        SameTenantRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        if (context.User.IsInRole(AppRoles.Administrator)
            && !context.User.HasClaim(c => c.Type == AppClaimTypes.TenantId))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return Task.CompletedTask;
        }

        var tenantClaimValue = context.User.FindFirst(AppClaimTypes.TenantId)?.Value;
        if (Guid.TryParse(tenantClaimValue, out var claimTenantId)
            && claimTenantId == _tenantContext.TenantId.Value)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
