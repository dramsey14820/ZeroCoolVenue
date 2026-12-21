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
        ITenantResolver tenantResolver,
        ITenantContext tenantContext)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(tenantContext);

        var path = context.Request.Path;
        if (ShouldBypassResolution(path))
        {
            await _next(context);
            return;
        }

        var host = context.Request.Host.Host;

        if (IsPlatformHost(host))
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

        if (!IsLocalHost(host) && IsSuperAdminPath(path))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var resolved = await tenantResolver.ResolveByHostAsync(host, context.RequestAborted);

        if (resolved is null && TryExtractPlatformSubdomainSlug(host, out var subdomainSlug))
        {
            resolved = await tenantResolver.ResolveBySlugAsync(subdomainSlug, context.RequestAborted);
        }

        if (resolved is null && IsLocalHost(host) && !string.IsNullOrWhiteSpace(_options.FallbackSlug))
        {
            resolved = await tenantResolver.ResolveBySlugAsync(_options.FallbackSlug, context.RequestAborted);
        }

        if (resolved is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (_options.EnableCanonicalCustomDomainRedirect
            && IsPlatformSubdomain(host)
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

    private bool IsPlatformHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host.Trim();
        return _options.PlatformHosts.Any(ph =>
            !string.IsNullOrWhiteSpace(ph)
            && string.Equals(trimmed, ph.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private bool IsPlatformSubdomain(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(_options.PlatformBaseDomain))
        {
            return false;
        }

        var trimmedHost = host.Trim();
        var suffix = $".{_options.PlatformBaseDomain.Trim()}";
        return trimmedHost.Length > suffix.Length
            && trimmedHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            && !IsPlatformHost(trimmedHost);
    }

    private bool TryExtractPlatformSubdomainSlug(string host, out string slug)
    {
        slug = string.Empty;
        if (!IsPlatformSubdomain(host))
        {
            return false;
        }

        var trimmedHost = host.Trim();
        var suffixLength = _options.PlatformBaseDomain.Trim().Length + 1;
        var label = trimmedHost[..^suffixLength];

        if (string.IsNullOrWhiteSpace(label)
            || label.Contains('.', StringComparison.Ordinal)
            || string.Equals(label, "www", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        slug = label;
        return true;
    }

    private static bool IsSuperAdminPath(PathString path) =>
        path.StartsWithSegments("/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/superadmin", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedPlatformRootPath(PathString path) =>
        !path.HasValue
        || string.Equals(path.Value, "/", StringComparison.Ordinal)
        || path.StartsWithSegments("/login", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/access-denied", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/superadmin", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/auth", StringComparison.OrdinalIgnoreCase)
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

    private static bool IsLocalHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "127.0.0.1", StringComparison.Ordinal);
}
