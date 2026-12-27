using System.Security.Claims;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

/// <summary>
/// Resolves authenticated admin venue context overrides (?venue={slug} or X-Venue-Slug header)
/// strictly on /admin, /api/admin, and /api/auth/venues paths. Public storefront, checkout,
/// webhook, portal, vendor, and superadmin paths never honor venue overrides.
/// Unauthorized or unknown venue slugs are explicitly denied (never silently redirected).
/// </summary>
public sealed class AdminVenueContextMiddleware
{
    private readonly RequestDelegate _next;

    public AdminVenueContextMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITenantContext tenantContext,
        ITenantResolver tenantResolver,
        IVenueMembershipService membershipService)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(membershipService);

        var path = context.Request.Path;
        var isAdminUi = IsAdminUiPath(path);
        var isAdminApi = IsAdminApiPath(path);

        if (!isAdminUi && !isAdminApi)
        {
            await _next(context);
            return;
        }

        var hasQueryOverride = context.Request.Query.ContainsKey(AdminVenueUrlHelper.VenueQueryParameter);
        var hasHeaderOverride = isAdminApi && context.Request.Headers.ContainsKey(AdminVenueUrlHelper.VenueHeaderName);

        if (!hasQueryOverride && !hasHeaderOverride)
        {
            await _next(context);
            return;
        }

        // Let authentication/authorization handle unauthenticated callers (401 on API, /login?ReturnUrl=... on UI).
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await _next(context);
            return;
        }

        var rawSlug = hasQueryOverride
            ? context.Request.Query[AdminVenueUrlHelper.VenueQueryParameter].FirstOrDefault()
            : context.Request.Headers[AdminVenueUrlHelper.VenueHeaderName].FirstOrDefault();

        if (!AdminVenueUrlHelper.IsValidVenueSlug(rawSlug))
        {
            await DenyUnauthorizedVenueAsync(context, tenantContext, isAdminApi);
            return;
        }

        var normalizedSlug = rawSlug!.Trim().ToLowerInvariant();
        var targetTenant = await tenantResolver.ResolveBySlugAsync(normalizedSlug, context.RequestAborted);
        if (targetTenant is null || !targetTenant.IsActive)
        {
            await DenyUnauthorizedVenueAsync(context, tenantContext, isAdminApi);
            return;
        }

        var isGlobalAdmin = context.User.IsInRole(AppRoles.Administrator)
            && !context.User.HasClaim(c => c.Type == AppClaimTypes.TenantId);

        var hasAccess = isGlobalAdmin;
        if (!hasAccess)
        {
            var userIdClaim = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (Guid.TryParse(userIdClaim, out var userId))
            {
                hasAccess = await membershipService.HasAccessAsync(
                    userId,
                    targetTenant.TenantId,
                    VenueMembershipRoles.ReadOnly,
                    context.RequestAborted);
            }
        }

        if (!hasAccess)
        {
            await DenyUnauthorizedVenueAsync(context, tenantContext, isAdminApi);
            return;
        }

        tenantContext.SetTenant(targetTenant);
        await _next(context);
    }

    private async Task DenyUnauthorizedVenueAsync(
        HttpContext context,
        ITenantContext tenantContext,
        bool isAdminApi)
    {
        // Clear resolved tenant so downstream authorization denies and no target venue metadata leaks.
        tenantContext.ClearTenant();

        if (isAdminApi)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await Results.Problem(
                title: "Venue access denied",
                detail: "You do not have permission to access the requested venue.",
                statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
            return;
        }

        // For Blazor UI pages, letting AuthorizationMiddleware challenge/forbid with an empty
        // ITenantContext triggers standard AccessDenied (/access-denied) with zero target venue leakage.
        await _next(context);
    }

    private static bool IsAdminUiPath(PathString path) =>
        path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase);

    private static bool IsAdminApiPath(PathString path) =>
        path.StartsWithSegments("/api/admin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/auth/venues", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/vendor-documents", StringComparison.OrdinalIgnoreCase);
}
