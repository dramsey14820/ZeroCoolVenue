using Microsoft.AspNetCore.Authorization;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.SitePublishing;

public sealed class SitePreviewMiddleware
{
    private readonly RequestDelegate _next;

    public SitePreviewMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITenantContext tenantContext,
        IAuthorizationService authorizationService,
        ISitePublishingService sitePublishingService,
        ISitePreviewContext sitePreviewContext)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(authorizationService);
        ArgumentNullException.ThrowIfNull(sitePublishingService);
        ArgumentNullException.ThrowIfNull(sitePreviewContext);

        if (!tenantContext.IsResolved
            || tenantContext.IsPlatformRoot
            || !tenantContext.TenantId.HasValue
            || !IsPreviewRequested(context.Request))
        {
            await _next(context);
            return;
        }

        if (context.User.Identity?.IsAuthenticated != true)
        {
            await _next(context);
            return;
        }

        var authResult = await authorizationService.AuthorizeAsync(
            context.User,
            resource: null,
            policyName: AppPolicies.RequireVenueReadOnly);

        if (!authResult.Succeeded)
        {
            await _next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store, private";

        var tenantId = tenantContext.TenantId.Value;
        var draftSnapshot = await sitePublishingService.GetAuthorizedDraftSnapshotAsync(
            tenantId,
            context.RequestAborted);

        if (draftSnapshot is not null)
        {
            var draftTheme = SitePublishingService.BuildDraftThemeSnapshot(draftSnapshot);
            var draftHomePage = SitePublishingService.BuildDraftHomePageResponse(
                tenantId,
                tenantContext.Slug ?? string.Empty,
                draftSnapshot);

            sitePreviewContext.SetPreview(draftSnapshot, draftTheme, draftHomePage);
        }
        else
        {
            sitePreviewContext.SetPreview(null, null, null);
        }

        await _next(context);
    }

    public static bool IsPreviewRequested(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Query.TryGetValue(SitePublishingConstants.PreviewQueryParam, out var queryValues))
        {
            var raw = queryValues.ToString().Trim();
            if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "0", StringComparison.Ordinal))
            {
                return false;
            }

            if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(raw, "1", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return request.Cookies.TryGetValue(SitePublishingConstants.PreviewCookieName, out var cookieVal)
            && string.Equals(cookieVal?.Trim(), "1", StringComparison.Ordinal);
    }
}
