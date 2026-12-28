using Microsoft.Extensions.Options;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed class TenantResolutionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly TenancyOptions _options;

    public TenantResolutionMiddleware(RequestDelegate next, IOptions<TenancyOptions> options)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(options);
        _next = next;
        _options = options.Value;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ITenantHostResolver hostResolver,
        ITenantContext tenantContext)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(hostResolver);
        ArgumentNullException.ThrowIfNull(tenantContext);

        var path = context.Request.Path;
        if (ShouldBypassResolution(path))
        {
            await _next(context);
            return;
        }

        var host = context.Request.Host.Host;

        if (hostResolver.IsPlatformHost(host))
        {
            tenantContext.SetPlatformRoot();
            if (!IsAllowedPlatformRootPath(path))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await _next(context);
            return;
        }

        if (!hostResolver.IsLocalHost(host) && (IsSuperAdminPath(path) || IsPlatformOnlyRegistrationPath(path)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var resolution = await hostResolver.ResolveAsync(host, context.RequestAborted);
        var resolved = resolution.Tenant;

        if (resolved is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (_options.EnableCanonicalCustomDomainRedirect
            && hostResolver.IsPlatformSubdomain(host)
            && !string.IsNullOrWhiteSpace(resolved.CanonicalCustomHost)
            && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
            && !path.StartsWithSegments("/api/payments/webhooks", StringComparison.OrdinalIgnoreCase))
        {
            var location = $"https://{resolved.CanonicalCustomHost}{context.Request.PathBase}{path}{context.Request.QueryString}";
            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = location;
            return;
        }

        tenantContext.SetTenant(resolved);
        await _next(context);
    }

    private static bool IsSuperAdminPath(PathString path) =>
        path.StartsWithSegments("/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/superadmin", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlatformOnlyRegistrationPath(PathString path) =>
        path.StartsWithSegments("/register-venue", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/platform/register-venue", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/platform/slug-availability", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedPlatformRootPath(PathString path) =>
        !path.HasValue
        || string.Equals(path.Value, "/", StringComparison.Ordinal)
        || path.StartsWithSegments("/login", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/logout", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/access-denied", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/account", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/register-venue", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/register-vendor", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/vendor", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/marketplace", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/platform/register-venue", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/platform/slug-availability", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_blazor", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/uploads", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path.Value, "/favicon.ico", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path.Value, "/robots.txt", StringComparison.OrdinalIgnoreCase);

    private static bool ShouldBypassResolution(PathString path) =>
        path.StartsWithSegments("/api/health", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/_content", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/css", StringComparison.OrdinalIgnoreCase)
        || (path.HasValue && path.Value.EndsWith(".styles.css", StringComparison.OrdinalIgnoreCase));
}
