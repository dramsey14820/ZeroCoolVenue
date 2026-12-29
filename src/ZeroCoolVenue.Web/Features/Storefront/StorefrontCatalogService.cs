using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Storefront;

public sealed partial class StorefrontCatalogService : IStorefrontCatalogService
{
    private const int MaxListItems = 30;
    private static readonly string[] CoreSitemapPaths =
    [
        "/",
        "/weddings-events",
        "/gallery",
        "/book-a-tour",
        "/availability",
        "/payment"
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ILocalizationService? _localizationService;
    private readonly ILanguageContext? _languageContext;

    public StorefrontCatalogService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ILocalizationService? localizationService = null,
        ILanguageContext? languageContext = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _localizationService = localizationService;
        _languageContext = languageContext;
    }

    public async Task<StorefrontResult<StorefrontSnapshotResponse>> GetStorefrontSnapshotAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "No active venue tenant resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenantId = _tenantContext.TenantId.Value;
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

        if (tenant is null)
        {
            return StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Venue tenant not found.");
        }

        var spaces = await dbContext.VenueSpaces
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);

        var packages = await dbContext.EventPackages
            .AsNoTracking()
            .Where(p => p.IsActive && !p.IsSample && !p.IsDraft)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);

        var publishedGallery = await dbContext.GalleryMedia
            .AsNoTracking()
            .Where(g => g.IsPublished
                && (g.UsageScope == MediaUsageScopes.Gallery || g.UsageScope == MediaUsageScopes.Both))
            .ToListAsync(cancellationToken);

        var galleryItems = publishedGallery
            .OrderBy(g => g.SortOrder)
            .ThenBy(g => g.CreatedAtUtc)
            .Take(6)
            .ToList();

        var profile = MapProfile(tenant);
        var mappedSpaces = await ResolveSpacesIfLocalizedAsync(spaces.Select(MapSpace).ToList(), cancellationToken);
        var mappedPackages = await ResolvePackagesIfLocalizedAsync(packages.Select(MapPackage).ToList(), cancellationToken);
        var snapshot = new StorefrontSnapshotResponse(
            Profile: profile,
            Spaces: mappedSpaces,
            Packages: mappedPackages,
            FeaturedGallery: galleryItems.Select(MapGalleryItem).ToList());

        return StorefrontResult.Ok(snapshot);
    }

    public async Task<StorefrontResult<IReadOnlyList<VenueSpaceResponse>>> GetPublicSpacesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<IReadOnlyList<VenueSpaceResponse>>(404, "No active venue tenant resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var spaces = await dbContext.VenueSpaces
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);

        var result = await ResolveSpacesIfLocalizedAsync(spaces.Select(MapSpace).ToList(), cancellationToken);
        return StorefrontResult.Ok(result);
    }

    public async Task<StorefrontResult<IReadOnlyList<EventPackageResponse>>> GetPublicPackagesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<IReadOnlyList<EventPackageResponse>>(404, "No active venue tenant resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var packages = await dbContext.EventPackages
            .AsNoTracking()
            .Where(p => p.IsActive && !p.IsSample && !p.IsDraft)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);

        var result = await ResolvePackagesIfLocalizedAsync(packages.Select(MapPackage).ToList(), cancellationToken);
        return StorefrontResult.Ok(result);
    }

    private async Task<IReadOnlyList<VenueSpaceResponse>> ResolveSpacesIfLocalizedAsync(
        List<VenueSpaceResponse> spaces,
        CancellationToken cancellationToken)
    {
        if (_localizationService is null || _languageContext is null || _languageContext.IsDefaultLanguage || spaces.Count == 0)
        {
            return spaces;
        }

        var cultureCode = _languageContext.CurrentCultureCode;
        var localized = new List<VenueSpaceResponse>(spaces.Count);
        foreach (var space in spaces)
        {
            localized.Add(await _localizationService.ResolveVenueSpaceAsync(
                space,
                cultureCode,
                includeDraft: false,
                cancellationToken));
        }

        return localized;
    }

    private async Task<IReadOnlyList<EventPackageResponse>> ResolvePackagesIfLocalizedAsync(
        List<EventPackageResponse> packages,
        CancellationToken cancellationToken)
    {
        if (_localizationService is null || _languageContext is null || _languageContext.IsDefaultLanguage || packages.Count == 0)
        {
            return packages;
        }

        var cultureCode = _languageContext.CurrentCultureCode;
        var localized = new List<EventPackageResponse>(packages.Count);
        foreach (var pkg in packages)
        {
            localized.Add(await _localizationService.ResolveEventPackageAsync(
                pkg,
                cultureCode,
                includeDraft: false,
                cancellationToken));
        }

        return localized;
    }

    public async Task<StorefrontResult<string>> GenerateSitemapXmlAsync(
        string scheme,
        string requestHost,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<string>(404, "No active venue tenant resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenantId = _tenantContext.TenantId.Value;
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);

        if (tenant is null)
        {
            return StorefrontResult.Fail<string>(404, "Venue tenant not found.");
        }

        var primaryHost = tenant.Domains
            .OrderByDescending(d => d.IsPrimary)
            .Select(d => d.HostName)
            .FirstOrDefault();

        var host = !string.IsNullOrWhiteSpace(primaryHost)
            ? primaryHost.Trim()
            : SanitizeHost(requestHost);

        if (string.IsNullOrWhiteSpace(host))
        {
            return StorefrontResult.Fail<string>(400, "Unable to determine canonical host for sitemap.");
        }

        var normalizedScheme = string.Equals(scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                               host.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
            ? "http"
            : "https";

        var cmsSlugs = await dbContext.CmsPages
            .AsNoTracking()
            .Where(p => p.IsEnabled && p.IncludeInSitemap && p.Status == CmsPageStatuses.Published)
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Slug)
            .Select(p => p.Slug)
            .ToListAsync(cancellationToken);

        var allPaths = new List<string>(CoreSitemapPaths.Length + cmsSlugs.Count);
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in CoreSitemapPaths)
        {
            if (seenPaths.Add(path))
            {
                allPaths.Add(path);
            }
        }

        foreach (var slug in cmsSlugs)
        {
            var cmsPath = $"/{slug.Trim().Trim('/')}";
            if (cmsPath.Length > 1 && seenPaths.Add(cmsPath))
            {
                allPaths.Add(cmsPath);
            }
        }

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var urlset = new XElement(
            ns + "urlset",
            allPaths.Select(path =>
                new XElement(
                    ns + "url",
                    new XElement(ns + "loc", $"{normalizedScheme}://{host}{path}"))));

        var document = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), urlset);
        return StorefrontResult.Ok(document.ToString(SaveOptions.DisableFormatting));
    }

    public async Task<StorefrontResult<IReadOnlyList<VenueSpaceResponse>>> GetAdminSpacesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<IReadOnlyList<VenueSpaceResponse>>(404, "No active venue tenant resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var spaces = await dbContext.VenueSpaces
            .AsNoTracking()
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);

        IReadOnlyList<VenueSpaceResponse> result = spaces.Select(MapSpace).ToList();
        return StorefrontResult.Ok(result);
    }

    public async Task<StorefrontResult<VenueSpaceResponse>> CreateSpaceAsync(
        UpsertVenueSpaceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<VenueSpaceResponse>(404, "No active venue tenant resolved.");
        }

        var validationError = ValidateSpaceRequest(request, out var normalizedSlug, out var cleanedAmenities);
        if (validationError is not null)
        {
            return StorefrontResult.Fail<VenueSpaceResponse>(400, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var slugExists = await dbContext.VenueSpaces
            .AsNoTracking()
            .AnyAsync(s => s.Slug == normalizedSlug, cancellationToken);

        if (slugExists)
        {
            return StorefrontResult.Fail<VenueSpaceResponse>(409, $"Space slug '{normalizedSlug}' already exists for this venue.");
        }

        var entity = new VenueSpace
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId.Value,
            Slug = normalizedSlug,
            Name = request.Name.Trim(),
            CapacityMin = request.CapacityMin,
            CapacityMax = request.CapacityMax,
            Description = request.Description.Trim(),
            AmenitiesJson = JsonSerializer.Serialize(cleanedAmenities),
            PresentationJson = SerializeSpacePresentation(request),
            SortOrder = request.SortOrder,
            IsActive = request.IsActive
        };

        dbContext.VenueSpaces.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return StorefrontResult.Ok(MapSpace(entity), 201);
    }

    public async Task<StorefrontResult<VenueSpaceResponse>> UpdateSpaceAsync(
        Guid spaceId,
        UpsertVenueSpaceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<VenueSpaceResponse>(404, "No active venue tenant resolved.");
        }

        var validationError = ValidateSpaceRequest(request, out var normalizedSlug, out var cleanedAmenities);
        if (validationError is not null)
        {
            return StorefrontResult.Fail<VenueSpaceResponse>(400, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.VenueSpaces
            .FirstOrDefaultAsync(s => s.Id == spaceId, cancellationToken);

        if (entity is null)
        {
            return StorefrontResult.Fail<VenueSpaceResponse>(404, "Venue space not found.");
        }

        var slugTaken = await dbContext.VenueSpaces
            .AsNoTracking()
            .AnyAsync(s => s.Slug == normalizedSlug && s.Id != spaceId, cancellationToken);

        if (slugTaken)
        {
            return StorefrontResult.Fail<VenueSpaceResponse>(409, $"Space slug '{normalizedSlug}' already exists for this venue.");
        }

        entity.Slug = normalizedSlug;
        entity.Name = request.Name.Trim();
        entity.CapacityMin = request.CapacityMin;
        entity.CapacityMax = request.CapacityMax;
        entity.Description = request.Description.Trim();
        entity.AmenitiesJson = JsonSerializer.Serialize(cleanedAmenities);
        entity.PresentationJson = SerializeSpacePresentation(request);
        entity.SortOrder = request.SortOrder;
        entity.IsActive = request.IsActive;

        await dbContext.SaveChangesAsync(cancellationToken);
        if (_localizationService is not null)
        {
            await _localizationService.MarkSourceUpdatedAsync(
                LocalizableEntityTypes.VenueSpace,
                spaceId,
                cancellationToken);
        }

        return StorefrontResult.Ok(MapSpace(entity));
    }

    public async Task<StorefrontResult> DeleteSpaceAsync(
        Guid spaceId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail(404, "No active venue tenant resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.VenueSpaces
            .FirstOrDefaultAsync(s => s.Id == spaceId, cancellationToken);

        if (entity is null)
        {
            return StorefrontResult.Fail(404, "Venue space not found.");
        }

        dbContext.VenueSpaces.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return StorefrontResult.Ok(204);
    }

    public async Task<StorefrontResult<IReadOnlyList<EventPackageResponse>>> GetAdminPackagesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<IReadOnlyList<EventPackageResponse>>(404, "No active venue tenant resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var packages = await dbContext.EventPackages
            .AsNoTracking()
            .OrderBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);

        IReadOnlyList<EventPackageResponse> result = packages.Select(MapPackage).ToList();
        return StorefrontResult.Ok(result);
    }

    public async Task<StorefrontResult<EventPackageResponse>> CreatePackageAsync(
        UpsertEventPackageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<EventPackageResponse>(404, "No active venue tenant resolved.");
        }

        var validationError = ValidatePackageRequest(
            request,
            out var normalizedSlug,
            out var cleanedSpaces,
            out var cleanedFeatures);

        if (validationError is not null)
        {
            return StorefrontResult.Fail<EventPackageResponse>(400, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var slugExists = await dbContext.EventPackages
            .AsNoTracking()
            .AnyAsync(p => p.Slug == normalizedSlug, cancellationToken);

        if (slugExists)
        {
            return StorefrontResult.Fail<EventPackageResponse>(409, $"Package slug '{normalizedSlug}' already exists for this venue.");
        }

        var entity = new EventPackage
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantContext.TenantId.Value,
            Slug = normalizedSlug,
            Name = request.Name.Trim(),
            GuestTierLabel = request.GuestTierLabel.Trim(),
            IncludedSpacesJson = JsonSerializer.Serialize(cleanedSpaces),
            FeaturesJson = JsonSerializer.Serialize(cleanedFeatures),
            PresentationJson = SerializePackagePresentation(request),
            PriceDisplay = request.PriceDisplay.Trim(),
            PriceCents = request.PriceCents,
            SortOrder = request.SortOrder,
            IsActive = request.IsActive
        };

        dbContext.EventPackages.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        return StorefrontResult.Ok(MapPackage(entity), 201);
    }

    public async Task<StorefrontResult<EventPackageResponse>> UpdatePackageAsync(
        Guid packageId,
        UpsertEventPackageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail<EventPackageResponse>(404, "No active venue tenant resolved.");
        }

        var validationError = ValidatePackageRequest(
            request,
            out var normalizedSlug,
            out var cleanedSpaces,
            out var cleanedFeatures);

        if (validationError is not null)
        {
            return StorefrontResult.Fail<EventPackageResponse>(400, validationError);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.EventPackages
            .FirstOrDefaultAsync(p => p.Id == packageId, cancellationToken);

        if (entity is null)
        {
            return StorefrontResult.Fail<EventPackageResponse>(404, "Event package not found.");
        }

        var slugTaken = await dbContext.EventPackages
            .AsNoTracking()
            .AnyAsync(p => p.Slug == normalizedSlug && p.Id != packageId, cancellationToken);

        if (slugTaken)
        {
            return StorefrontResult.Fail<EventPackageResponse>(409, $"Package slug '{normalizedSlug}' already exists for this venue.");
        }

        entity.Slug = normalizedSlug;
        entity.Name = request.Name.Trim();
        entity.GuestTierLabel = request.GuestTierLabel.Trim();
        entity.IncludedSpacesJson = JsonSerializer.Serialize(cleanedSpaces);
        entity.FeaturesJson = JsonSerializer.Serialize(cleanedFeatures);
        entity.PresentationJson = SerializePackagePresentation(request);
        entity.PriceDisplay = request.PriceDisplay.Trim();
        entity.PriceCents = request.PriceCents;
        entity.SortOrder = request.SortOrder;
        entity.IsActive = request.IsActive;

        await dbContext.SaveChangesAsync(cancellationToken);
        if (_localizationService is not null)
        {
            await _localizationService.MarkSourceUpdatedAsync(
                LocalizableEntityTypes.EventPackage,
                packageId,
                cancellationToken);
        }

        return StorefrontResult.Ok(MapPackage(entity));
    }

    public async Task<StorefrontResult> DeletePackageAsync(
        Guid packageId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.TenantId.HasValue)
        {
            return StorefrontResult.Fail(404, "No active venue tenant resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.EventPackages
            .FirstOrDefaultAsync(p => p.Id == packageId, cancellationToken);

        if (entity is null)
        {
            return StorefrontResult.Fail(404, "Event package not found.");
        }

        dbContext.EventPackages.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return StorefrontResult.Ok(204);
    }

    private static string? ValidateSpaceRequest(
        UpsertVenueSpaceRequest request,
        out string normalizedSlug,
        out List<string> cleanedAmenities)
    {
        normalizedSlug = (request.Slug ?? string.Empty).Trim().ToLowerInvariant();
        cleanedAmenities = [];

        if (string.IsNullOrWhiteSpace(normalizedSlug) || normalizedSlug.Length > 100 || !SlugRegex().IsMatch(normalizedSlug))
        {
            return "Slug must be lowercase alphanumeric with single hyphens (max 100 characters).";
        }

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150)
        {
            return "Space name is required and must be 150 characters or fewer.";
        }

        if (request.CapacityMin < 1 || request.CapacityMax < request.CapacityMin)
        {
            return "CapacityMin must be at least 1 and CapacityMax must be greater than or equal to CapacityMin.";
        }

        if (string.IsNullOrWhiteSpace(request.Description) || request.Description.Trim().Length > 2000)
        {
            return "Description is required and must be 2000 characters or fewer.";
        }

        var amenitiesError = CleanStringList(request.Amenities, maxItemLength: 100, "Amenities", out cleanedAmenities);
        return amenitiesError;
    }

    private static string? ValidatePackageRequest(
        UpsertEventPackageRequest request,
        out string normalizedSlug,
        out List<string> cleanedSpaces,
        out List<string> cleanedFeatures)
    {
        normalizedSlug = (request.Slug ?? string.Empty).Trim().ToLowerInvariant();
        cleanedSpaces = [];
        cleanedFeatures = [];

        if (string.IsNullOrWhiteSpace(normalizedSlug) || normalizedSlug.Length > 100 || !SlugRegex().IsMatch(normalizedSlug))
        {
            return "Slug must be lowercase alphanumeric with single hyphens (max 100 characters).";
        }

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 150)
        {
            return "Package name is required and must be 150 characters or fewer.";
        }

        if (string.IsNullOrWhiteSpace(request.GuestTierLabel) || request.GuestTierLabel.Trim().Length > 100)
        {
            return "Guest tier label is required and must be 100 characters or fewer.";
        }

        if (string.IsNullOrWhiteSpace(request.PriceDisplay) || request.PriceDisplay.Trim().Length > 100)
        {
            return "Price display is required and must be 100 characters or fewer.";
        }

        if (request.PriceCents.HasValue && request.PriceCents.Value < 0)
        {
            return "PriceCents must be zero or greater.";
        }

        var spacesError = CleanStringList(request.IncludedSpaces, maxItemLength: 150, "IncludedSpaces", out cleanedSpaces);
        if (spacesError is not null)
        {
            return spacesError;
        }

        return CleanStringList(request.Features, maxItemLength: 150, "Features", out cleanedFeatures);
    }

    private static string? CleanStringList(
        IReadOnlyList<string>? items,
        int maxItemLength,
        string fieldName,
        out List<string> cleaned)
    {
        cleaned = [];
        if (items is null)
        {
            return null;
        }

        foreach (var item in items)
        {
            var trimmed = item?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.Length > maxItemLength)
            {
                return $"Each entry in {fieldName} must be {maxItemLength} characters or fewer.";
            }

            cleaned.Add(trimmed);
            if (cleaned.Count > MaxListItems)
            {
                return $"{fieldName} cannot contain more than {MaxListItems} entries.";
            }
        }

        return null;
    }

    private static StorefrontVenueProfileResponse MapProfile(Tenant tenant)
    {
        var theme = DeserializeOrDefault(
            tenant.ThemeJson,
            new TenantThemeConfig(
                Tagline: string.Empty,
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F8F5F0",
                AccentColor: "#C5A059",
                TextColor: "#222222",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif"));

        var booking = DeserializeOrDefault(
            tenant.BookingRulesJson,
            new TenantBookingRules([1, 2, 3, 4, 5, 6], 11, 19, 60, 48));

        var payment = DeserializeOrDefault(
            tenant.PaymentRulesJson,
            new TenantPaymentRules(50000, true, 30));

        var primaryHost = tenant.Domains
            .OrderByDescending(d => d.IsPrimary)
            .Select(d => d.HostName)
            .FirstOrDefault() ?? $"{tenant.Slug}.zerocoolvenue.com";

        return new StorefrontVenueProfileResponse(
            VenueName: tenant.Name,
            Slug: tenant.Slug,
            Tagline: theme.Tagline,
            PrimaryHost: primaryHost,
            TimeZoneId: tenant.TimeZoneId,
            ContactPhone: tenant.ContactPhone,
            ContactEmail: tenant.ContactEmail,
            AddressLine: tenant.AddressLine,
            CityStateZip: tenant.CityStateZip,
            DepositAmountCents: payment.DepositAmountCents,
            DepositNonRefundable: payment.DepositNonRefundable,
            BalanceDueDaysBeforeEvent: payment.BalanceDueDaysBeforeEvent,
            TourHoursSummary: FormatTourHoursSummary(booking, tenant.TimeZoneId));
    }

    private static string FormatTourHoursSummary(TenantBookingRules booking, string timeZoneId)
    {
        var days = booking.AllowedDaysOfWeek.Count == 6 &&
                   !booking.AllowedDaysOfWeek.Contains(0)
            ? "Monday–Saturday"
            : string.Join(", ", booking.AllowedDaysOfWeek.Select(d => ((DayOfWeek)(d % 7)).ToString()));

        var start = new TimeOnly(Math.Clamp(booking.StartHourLocal, 0, 23), 0)
            .ToString("h:mm tt", CultureInfo.InvariantCulture);
        var end = new TimeOnly(Math.Clamp(booking.EndHourLocal, 0, 23), 0)
            .ToString("h:mm tt", CultureInfo.InvariantCulture);

        return $"{days}, {start}–{end} ({timeZoneId})";
    }

    private static VenueSpaceResponse MapSpace(VenueSpace entity)
    {
        var presentation = DeserializeOrDefault(entity.PresentationJson, SpacePresentationMetadata.Empty);
        var category = string.Equals(presentation.Category, SpaceCategories.Suite, StringComparison.OrdinalIgnoreCase)
            ? SpaceCategories.Suite
            : SpaceCategories.EventSpace;

        return new VenueSpaceResponse(
            Id: entity.Id,
            Slug: entity.Slug,
            Name: entity.Name,
            CapacityMin: entity.CapacityMin,
            CapacityMax: entity.CapacityMax,
            Description: entity.Description,
            Amenities: DeserializeStringList(entity.AmenitiesJson),
            SortOrder: entity.SortOrder,
            IsActive: entity.IsActive,
            Category: category,
            AvailabilityLabel: presentation.AvailabilityLabel,
            BadgeLabel: presentation.BadgeLabel,
            BestFor: presentation.BestFor,
            ImageUrls: presentation.ImageUrls is { Count: > 0 } ? presentation.ImageUrls : null);
    }

    private static EventPackageResponse MapPackage(EventPackage entity)
    {
        var presentation = DeserializeOrDefault(entity.PresentationJson, PackagePresentationMetadata.Empty);
        return new EventPackageResponse(
            Id: entity.Id,
            Slug: entity.Slug,
            Name: entity.Name,
            GuestTierLabel: entity.GuestTierLabel,
            IncludedSpaces: DeserializeStringList(entity.IncludedSpacesJson),
            Features: DeserializeStringList(entity.FeaturesJson),
            PriceDisplay: entity.PriceDisplay,
            PriceCents: entity.PriceCents,
            SortOrder: entity.SortOrder,
            IsActive: entity.IsActive,
            Summary: presentation.Summary);
    }

    private static string SerializeSpacePresentation(UpsertVenueSpaceRequest request)
    {
        var category = string.Equals(request.Category?.Trim(), SpaceCategories.Suite, StringComparison.OrdinalIgnoreCase)
            ? SpaceCategories.Suite
            : SpaceCategories.EventSpace;
        var imageUrls = request.ImageUrls?
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Where(u => u.StartsWith('/') || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            .Take(4)
            .ToList();

        var metadata = new SpacePresentationMetadata(
            Category: category,
            AvailabilityLabel: NormalizeOptionalText(request.AvailabilityLabel, 120),
            BadgeLabel: NormalizeOptionalText(request.BadgeLabel, 120),
            BestFor: NormalizeOptionalText(request.BestFor, 300),
            ImageUrls: imageUrls is { Count: > 0 } ? imageUrls : null);

        return JsonSerializer.Serialize(metadata);
    }

    private static string SerializePackagePresentation(UpsertEventPackageRequest request)
    {
        var metadata = new PackagePresentationMetadata(
            Summary: NormalizeOptionalText(request.Summary, 400));

        return JsonSerializer.Serialize(metadata);
    }

    private static string? NormalizeOptionalText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private sealed record SpacePresentationMetadata(
        string? Category,
        string? AvailabilityLabel,
        string? BadgeLabel,
        string? BestFor,
        List<string>? ImageUrls)
    {
        public static SpacePresentationMetadata Empty { get; } = new(null, null, null, null, null);
    }

    private sealed record PackagePresentationMetadata(string? Summary)
    {
        public static PackagePresentationMetadata Empty { get; } = new((string?)null);
    }

    private static GalleryMediaItemResponse MapGalleryItem(GalleryMedia entity) =>
        new(
            Id: entity.Id,
            Title: entity.Title,
            Category: entity.Category,
            MediaType: entity.MediaType,
            StorageProvider: entity.StorageProvider,
            StorageKey: entity.StorageKey,
            PublicUrl: entity.PublicUrl,
            ThumbnailUrl: entity.ThumbnailUrl,
            AltText: entity.AltText,
            SortOrder: entity.SortOrder,
            IsPublished: entity.IsPublished,
            CreatedAtUtc: entity.CreatedAtUtc,
            UsageScope: entity.UsageScope,
            VideoProvider: entity.VideoProvider,
            EmbedUrl: entity.EmbedUrl);

    private static List<string> DeserializeStringList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static T DeserializeOrDefault<T>(string json, T fallback)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static string SanitizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return string.Empty;
        }

        var trimmed = host.Trim();
        return HostRegex().IsMatch(trimmed) ? trimmed : string.Empty;
    }

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    [GeneratedRegex("^[a-zA-Z0-9.-]+(?::[0-9]{1,5})?$", RegexOptions.CultureInvariant)]
    private static partial Regex HostRegex();
}
