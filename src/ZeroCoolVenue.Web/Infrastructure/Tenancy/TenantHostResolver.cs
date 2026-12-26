using Microsoft.Extensions.Options;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed record TenantHostResolutionResult(
    bool IsPlatformRoot,
    ResolvedTenant? Tenant);

public interface ITenantHostResolver
{
    bool IsPlatformHost(string host);
    bool IsPlatformSubdomain(string host);
    bool IsLocalHost(string host);
    Task<TenantHostResolutionResult> ResolveAsync(string host, CancellationToken cancellationToken = default);
}

public sealed class TenantHostResolver : ITenantHostResolver
{
    private readonly ITenantResolver _tenantResolver;
    private readonly TenancyOptions _options;

    public TenantHostResolver(ITenantResolver tenantResolver, IOptions<TenancyOptions> options)
    {
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(options);
        _tenantResolver = tenantResolver;
        _options = options.Value;
    }

    public bool IsPlatformHost(string host)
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

    public bool IsPlatformSubdomain(string host)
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

    public bool IsLocalHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || string.Equals(host, "127.0.0.1", StringComparison.Ordinal);

    public async Task<TenantHostResolutionResult> ResolveAsync(
        string host,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return new TenantHostResolutionResult(false, null);
        }

        if (IsPlatformHost(host))
        {
            return new TenantHostResolutionResult(true, null);
        }

        var resolved = await _tenantResolver.ResolveByHostAsync(host, cancellationToken);

        if (resolved is null && TryExtractPlatformSubdomainSlug(host, out var subdomainSlug))
        {
            resolved = await _tenantResolver.ResolveBySlugAsync(subdomainSlug, cancellationToken);
        }

        if (resolved is null && IsLocalHost(host) && !string.IsNullOrWhiteSpace(_options.FallbackSlug))
        {
            resolved = await _tenantResolver.ResolveBySlugAsync(_options.FallbackSlug, cancellationToken);
        }

        return new TenantHostResolutionResult(false, resolved);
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
}
