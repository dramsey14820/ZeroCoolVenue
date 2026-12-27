using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Storefront;

public sealed class OwnerLocationsDirectoryService : IOwnerLocationsDirectoryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly MultiVenueOptions _multiVenueOptions;
    private readonly TenancyOptions _tenancyOptions;

    public OwnerLocationsDirectoryService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        IOptions<MultiVenueOptions> multiVenueOptions,
        IOptions<TenancyOptions> tenancyOptions)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(multiVenueOptions);
        ArgumentNullException.ThrowIfNull(tenancyOptions);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _multiVenueOptions = multiVenueOptions.Value;
        _tenancyOptions = tenancyOptions.Value;
    }

    public async Task<PublicOwnerLocationsDirectoryResponse> GetPublicLocationsForCurrentVenueAsync(
        CancellationToken cancellationToken = default)
    {
        var currentName = _tenantContext.Name ?? string.Empty;

        // Gate 1: platform-level feature flag must be enabled
        if (!_multiVenueOptions.EnableOwnerPublicLanding
            || !_tenantContext.IsResolved
            || !_tenantContext.TenantId.HasValue)
        {
            return new PublicOwnerLocationsDirectoryResponse(false, currentName, []);
        }

        var currentTenantId = _tenantContext.TenantId.Value;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var currentTenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == currentTenantId && t.IsActive, cancellationToken);

        if (currentTenant is null)
        {
            return new PublicOwnerLocationsDirectoryResponse(false, currentName, []);
        }

        // Gate 2: current venue must explicitly opt in
        var currentTheme = ParseTheme(currentTenant.ThemeJson);
        if (currentTheme is null || !currentTheme.IncludeInOwnerPublicDirectory)
        {
            return new PublicOwnerLocationsDirectoryResponse(false, currentTenant.Name, []);
        }

        // Resolve the primary owner (or first active Owner) of this venue — strictly single-owner scope
        var ownerMemberships = await dbContext.UserVenueMemberships
            .AsNoTracking()
            .Where(m => m.TenantId == currentTenantId && m.IsActive && m.Role == VenueMembershipRoles.Owner)
            .ToListAsync(cancellationToken);

        var ownerMembership = ownerMemberships
            .OrderByDescending(m => m.IsPrimaryOwner)
            .ThenBy(m => m.CreatedAtUtc)
            .FirstOrDefault();

        if (ownerMembership is null)
        {
            return new PublicOwnerLocationsDirectoryResponse(false, currentTenant.Name, []);
        }

        var ownerUserId = ownerMembership.UserId;
        var ownedTenantIds = await dbContext.UserVenueMemberships
            .AsNoTracking()
            .Where(m => m.UserId == ownerUserId && m.IsActive && m.Role == VenueMembershipRoles.Owner)
            .Select(m => m.TenantId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (ownedTenantIds.Count < 2)
        {
            return new PublicOwnerLocationsDirectoryResponse(false, currentTenant.Name, []);
        }

        var candidateTenants = await dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .Where(t => ownedTenantIds.Contains(t.Id) && t.IsActive)
            .OrderBy(t => t.Name)
            .ToListAsync(cancellationToken);

        var baseDomain = string.IsNullOrWhiteSpace(_tenancyOptions.PlatformBaseDomain)
            ? "zerocoolvenue.com"
            : _tenancyOptions.PlatformBaseDomain.Trim().ToLowerInvariant();

        var optedInCards = new List<PublicOwnerLocationCardDto>();
        foreach (var tenant in candidateTenants)
        {
            var theme = ParseTheme(tenant.ThemeJson);
            if (theme is null || !theme.IncludeInOwnerPublicDirectory)
            {
                continue;
            }

            var primaryHost = tenant.Domains
                .OrderByDescending(d => d.IsPrimary)
                .ThenBy(d => d.HostName, StringComparer.OrdinalIgnoreCase)
                .Select(d => d.HostName)
                .FirstOrDefault() ?? $"{tenant.Slug}.{baseDomain}";

            optedInCards.Add(new PublicOwnerLocationCardDto(
                TenantId: tenant.Id,
                Name: tenant.Name,
                Slug: tenant.Slug,
                Tagline: theme.Tagline,
                AddressLine: tenant.AddressLine,
                CityStateZip: tenant.CityStateZip,
                PrimaryUrl: $"https://{primaryHost}/",
                IsCurrentVenue: tenant.Id == currentTenantId));
        }

        if (optedInCards.Count < 2)
        {
            return new PublicOwnerLocationsDirectoryResponse(false, currentTenant.Name, []);
        }

        return new PublicOwnerLocationsDirectoryResponse(true, currentTenant.Name, optedInCards);
    }

    private static TenantThemeConfig? ParseTheme(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}")
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<TenantThemeConfig>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
