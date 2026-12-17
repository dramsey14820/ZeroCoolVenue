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

        if (ShouldBypassResolution(context.Request.Path))
        {
            await _next(context);
            return;
        }

        var host = context.Request.Host.Host;
        var resolved = await tenantResolver.ResolveByHostAsync(host, context.RequestAborted);

        if (resolved is null && IsLocalHost(host) && !string.IsNullOrWhiteSpace(_options.FallbackSlug))
        {
            resolved = await tenantResolver.ResolveBySlugAsync(_options.FallbackSlug, context.RequestAborted);
        }

        if (resolved is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        tenantContext.SetTenant(resolved);
        await _next(context);
    }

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
