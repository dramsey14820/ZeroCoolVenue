using System.Net;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

/// <summary>
/// Blocks public storefront pages and public booking/inquiry/checkout APIs on venues whose
/// site is not yet published (<see cref="ITenantContext.IsSitePublished"/> == false),
/// while allowing authorized preview mode (<see cref="ISitePreviewContext.IsPreviewActive"/>),
/// admin portals, authentication, webhooks, and static assets.
/// </summary>
public sealed class UnpublishedVenueGuardMiddleware
{
    private readonly RequestDelegate _next;

    public UnpublishedVenueGuardMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITenantContext tenantContext,
        ISitePreviewContext sitePreviewContext)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(sitePreviewContext);

        if (!tenantContext.IsResolved
            || tenantContext.IsPlatformRoot
            || tenantContext.IsSitePublished
            || sitePreviewContext.IsPreviewActive
            || IsAllowedUnpublishedPath(context.Request.Path))
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.CacheControl = "no-store, private";

        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await Results.Problem(
                title: "Venue setup in progress",
                detail: "This venue is still being set up and is not accepting public visitors or bookings yet.",
                statusCode: StatusCodes.Status503ServiceUnavailable).ExecuteAsync(context);
            return;
        }

        var encodedName = WebUtility.HtmlEncode(tenantContext.Name ?? "This Venue");
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(
            $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                <title>{encodedName} — Venue Setup in Progress</title>
                <link rel="stylesheet" href="/_content/ZeroCoolVenue.Shared.UI/css/app.css" />
            </head>
            <body>
                <main class="unpublished-gate">
                    <section class="unpublished-gate__card" aria-labelledby="unpublished-heading">
                        <p class="unpublished-gate__eyebrow">Coming Soon</p>
                        <h1 id="unpublished-heading">{encodedName} — Venue Setup in Progress</h1>
                        <p class="unpublished-gate__body">This venue website is being prepared and is not yet open for public browsing or online bookings. Please check back soon.</p>
                        <p class="unpublished-gate__owner-link"><a class="btn-luxury btn-luxury--outline" href="/login?ReturnUrl=%2Fadmin%2Fsetup">Venue Owner Sign In</a></p>
                    </section>
                </main>
            </body>
            </html>
            """,
            context.RequestAborted);
    }

    private static bool IsAllowedUnpublishedPath(PathString path) =>
        path.StartsWithSegments("/admin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/admin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/login", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/logout", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/access-denied", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/account", StringComparison.OrdinalIgnoreCase)
        || (path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase)
            && !path.StartsWithSegments("/api/auth/register", StringComparison.OrdinalIgnoreCase))
        || path.StartsWithSegments("/api/mfa", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/health", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/payments/webhooks", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/vendor-documents", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/vendor", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/vendor", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/marketplace", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_blazor", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_content", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/css", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/uploads", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path.Value, "/favicon.ico", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path.Value, "/robots.txt", StringComparison.OrdinalIgnoreCase)
        || (path.HasValue && path.Value.EndsWith(".styles.css", StringComparison.OrdinalIgnoreCase));
}
