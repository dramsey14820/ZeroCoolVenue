using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed class TenantResolver : ITenantResolver
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppDbContext _dbContext;
    private readonly IMemoryCache _cache;
    private readonly TenancyOptions _options;

    public TenantResolver(
        AppDbContext dbContext,
        IMemoryCache cache,
        IOptions<TenancyOptions> options)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(options);
        _dbContext = dbContext;
        _cache = cache;
        _options = options.Value;
    }

    public async Task<ResolvedTenant?> ResolveByHostAsync(string host, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        var normalizedHost = NormalizeKey(host);
        var cacheKey = GetHostCacheKey(normalizedHost);

        if (_cache.TryGetValue<ResolvedTenant>(cacheKey, out var cached))
        {
            return cached;
        }

        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(
                t => t.IsActive && t.Domains.Any(d => d.HostName == normalizedHost),
                cancellationToken);

        if (tenant is null)
        {
            return null;
        }

        var resolved = MapToResolvedTenant(tenant);
        _cache.Set(cacheKey, resolved, CacheDuration);
        return resolved;
    }

    public async Task<ResolvedTenant?> ResolveBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        var normalizedSlug = NormalizeKey(slug);
        var cacheKey = GetSlugCacheKey(normalizedSlug);

        if (_cache.TryGetValue<ResolvedTenant>(cacheKey, out var cached))
        {
            return cached;
        }

        var tenant = await _dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Slug == normalizedSlug && t.IsActive, cancellationToken);

        if (tenant is null)
        {
            return null;
        }

        var resolved = MapToResolvedTenant(tenant);
        _cache.Set(cacheKey, resolved, CacheDuration);
        return resolved;
    }

    public void EvictHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        _cache.Remove(GetHostCacheKey(NormalizeKey(host)));
    }

    public void EvictSlug(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return;
        }

        _cache.Remove(GetSlugCacheKey(NormalizeKey(slug)));
    }

    private static string GetHostCacheKey(string normalizedHost) => $"tenant:host:{normalizedHost}";

    private static string GetSlugCacheKey(string normalizedSlug) => $"tenant:slug:{normalizedSlug}";

    private static string NormalizeKey(string value) =>
        string.Create(value.Trim().Length, value.Trim(), static (span, input) =>
        {
            for (var i = 0; i < input.Length; i++)
            {
                span[i] = char.ToLowerInvariant(input[i]);
            }
        });

    private ResolvedTenant MapToResolvedTenant(Tenant tenant)
    {
        var themeConfig = JsonSerializer.Deserialize<TenantThemeConfig>(tenant.ThemeJson, JsonOptions)
            ?? new TenantThemeConfig(
                Tagline: "Where Milestones Become Masterpieces.",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
                BodyFont: "\"Inter\", \"Segoe UI\", sans-serif");

        var snapshot = new TenantThemeSnapshot(
            VenueName: tenant.Name,
            Tagline: themeConfig.Tagline,
            PrimaryColor: themeConfig.PrimaryColor,
            SecondaryColor: themeConfig.SecondaryColor,
            AccentColor: themeConfig.AccentColor,
            TextColor: themeConfig.TextColor,
            HeadingFont: themeConfig.HeadingFont,
            BodyFont: themeConfig.BodyFont,
            HeaderByline: string.IsNullOrWhiteSpace(themeConfig.HeaderByline) ? "Luxury Wedding and Event Venue" : themeConfig.HeaderByline,
            SurfaceWarmColor: string.IsNullOrWhiteSpace(themeConfig.SurfaceWarmColor) ? "#f4ede3" : themeConfig.SurfaceWarmColor,
            ErrorColor: string.IsNullOrWhiteSpace(themeConfig.ErrorColor) ? "#600a0a" : themeConfig.ErrorColor,
            ButtonShape: string.IsNullOrWhiteSpace(themeConfig.ButtonShape) ? ButtonShapes.Pill : themeConfig.ButtonShape,
            EnableAnimations: themeConfig.EnableAnimations,
            HeroOverlayOpacity: themeConfig.HeroOverlayOpacity,
            TourBannerOverlayOpacity: themeConfig.TourBannerOverlayOpacity,
            FilmSectionBg: themeConfig.FilmSectionBg,
            AboutSectionBg: themeConfig.AboutSectionBg,
            ExperiencesSectionBg: themeConfig.ExperiencesSectionBg,
            GallerySectionBg: themeConfig.GallerySectionBg,
            FooterBg: themeConfig.FooterBg,
            LogoUrl: themeConfig.LogoUrl,
            FaviconUrl: themeConfig.FaviconUrl,
            HeaderVariant: string.IsNullOrWhiteSpace(themeConfig.HeaderVariant) ? HeaderVariants.Floating : themeConfig.HeaderVariant,
            FooterVariant: string.IsNullOrWhiteSpace(themeConfig.FooterVariant) ? FooterVariants.Classic : themeConfig.FooterVariant);

        var canonicalCustomHost = tenant.Domains
            .Where(d => d.IsPrimary && d.SslVerified && !string.IsNullOrWhiteSpace(d.HostName))
            .Select(d => NormalizeKey(d.HostName))
            .FirstOrDefault(hostName => !IsPlatformOrSubdomainHost(hostName));

        return new ResolvedTenant(
            TenantId: tenant.Id,
            Slug: tenant.Slug,
            Name: tenant.Name,
            TimeZoneId: tenant.TimeZoneId,
            IsActive: tenant.IsActive,
            Theme: snapshot,
            CanonicalCustomHost: canonicalCustomHost,
            IsSitePublished: tenant.IsSitePublished);
    }

    private bool IsPlatformOrSubdomainHost(string normalizedHost)
    {
        if (_options.PlatformHosts.Any(h =>
                !string.IsNullOrWhiteSpace(h)
                && string.Equals(normalizedHost, NormalizeKey(h), StringComparison.Ordinal)))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(_options.PlatformBaseDomain))
        {
            return false;
        }

        var normalizedBaseDomain = NormalizeKey(_options.PlatformBaseDomain);
        return string.Equals(normalizedHost, normalizedBaseDomain, StringComparison.Ordinal)
            || normalizedHost.EndsWith($".{normalizedBaseDomain}", StringComparison.Ordinal);
    }
}
