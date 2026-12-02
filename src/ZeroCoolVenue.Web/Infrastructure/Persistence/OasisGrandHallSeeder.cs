using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Web.Features.Homepage;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public static class OasisGrandHallSeeder
{
    public const string OasisSlug = "oasis-grand-hall";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] GrandBallroomAmenities =
    [
        "Crystal Chandeliers",
        "Built-in Stage & Dance Floor",
        "Customizable LED Uplighting",
        "Dedicated Catering Prep Kitchen"
    ];

    private static readonly string[] GardenCourtyardAmenities =
    [
        "Stone Ceremony Arch",
        "Evening Bistro Lighting",
        "Outdoor Sound System",
        "Covered Cocktail Veranda"
    ];

    private static readonly string[] BridalGroomSuitesAmenities =
    [
        "Natural-Light Vanity Stations",
        "Private Restrooms",
        "Refreshment Bar",
        "Direct Ballroom Access"
    ];

    private static readonly string[] IntimateIncludedSpaces =
    [
        "Garden Courtyard",
        "Bridal & Groom Suites"
    ];

    private static readonly string[] IntimateFeatures =
    [
        "6-hour venue access",
        "Round banquet tables & Chiavari chairs",
        "On-site venue host",
        "Complimentary guest parking"
    ];

    private static readonly string[] FullVenueIncludedSpaces =
    [
        "Grand Ballroom",
        "Garden Courtyard",
        "Bridal & Groom Suites"
    ];

    private static readonly string[] SignatureGrandFeatures =
    [
        "10-hour full venue access",
        "Custom floor-plan setup & teardown",
        "Built-in A/V & uplighting package",
        "1-hour rehearsal session included"
    ];

    private static readonly string[] AllInclusiveFeatures =
    [
        "12-hour exclusive estate access",
        "Premium linen & tableware collection",
        "Dedicated day-of coordination team",
        "Extended catering kitchen & bar staffing support"
    ];

    public static async Task SeedAsync(
        AppDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var existingTenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Slug == OasisSlug, cancellationToken);

        Guid tenantId;
        if (existingTenant is null)
        {
            tenantId = Guid.NewGuid();
            var theme = HomePageDefaults.CreateOasisThemeConfig();
            var homePageContent = HomePageDefaults.CreateOasisContent();

            var bookingRules = new TenantBookingRules(
                AllowedDaysOfWeek: [1, 2, 3, 4, 5, 6],
                StartHourLocal: 11,
                EndHourLocal: 19,
                SlotDurationMinutes: 60,
                MinLeadHours: 48);

            var paymentRules = new TenantPaymentRules(
                DepositAmountCents: 50000,
                DepositNonRefundable: true,
                BalanceDueDaysBeforeEvent: 30);

            var tenant = new Tenant
            {
                Id = tenantId,
                Name = "Oasis Grand Hall",
                Slug = OasisSlug,
                IsActive = true,
                MaxAdminSeats = 5,
                TimeZoneId = "America/Chicago",
                ContactPhone = "(405) 506-0289",
                ContactEmail = "events@oasisgrandhall.com",
                AddressLine = "6009 Northwest Expy",
                CityStateZip = "Oklahoma City, OK 73132",
                ThemeJson = JsonSerializer.Serialize(theme),
                BookingRulesJson = JsonSerializer.Serialize(bookingRules),
                PaymentRulesJson = JsonSerializer.Serialize(paymentRules),
                ProviderConfigJson = "{}",
                HomePageConfigJson = JsonSerializer.Serialize(homePageContent),
                CreatedAtUtc = timeProvider.GetUtcNow(),
                Domains =
                [
                    new TenantDomain
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        HostName = "oasisgrandhall.com",
                        IsPrimary = true,
                        SslVerified = true
                    },
                    new TenantDomain
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        HostName = "oasis.zerocoolvenue.com",
                        IsPrimary = false,
                        SslVerified = true
                    }
                ]
            };

            dbContext.Tenants.Add(tenant);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        else
        {
            tenantId = existingTenant.Id;
            await BackfillDefaultVenueFilmAsync(dbContext, tenantId, cancellationToken);
        }

        await SeedSpacesAsync(dbContext, tenantId, cancellationToken);
        await SeedPackagesAsync(dbContext, tenantId, cancellationToken);
        await SeedHomepageMediaAsync(dbContext, tenantId, timeProvider, cancellationToken);
    }

    private static async Task BackfillDefaultVenueFilmAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null || string.IsNullOrWhiteSpace(tenant.HomePageConfigJson) || tenant.HomePageConfigJson.Trim() == "{}")
        {
            return;
        }

        ZeroCoolVenue.Shared.UI.Features.Homepage.HomePageContentDto? content;
        try
        {
            content = JsonSerializer.Deserialize<ZeroCoolVenue.Shared.UI.Features.Homepage.HomePageContentDto>(
                tenant.HomePageConfigJson,
                JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (content?.VenueFilm is null
            || !content.VenueFilm.Enabled
            || !string.IsNullOrWhiteSpace(content.VenueFilm.VideoUrlEn))
        {
            return;
        }

        var updatedContent = content with
        {
            VenueFilm = content.VenueFilm with
            {
                VideoUrlEn = HomePageDefaults.OasisDefaultFilmUrl
            }
        };

        tenant.HomePageConfigJson = JsonSerializer.Serialize(updatedContent);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedHomepageMediaAsync(
        AppDbContext dbContext,
        Guid tenantId,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var existingKeys = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId)
            .Select(m => m.StorageKey)
            .ToListAsync(cancellationToken);

        var existingKeySet = new HashSet<string>(existingKeys, StringComparer.OrdinalIgnoreCase);
        var now = timeProvider.GetUtcNow();
        var toAdd = new List<GalleryMedia>();

        foreach (var descriptor in HomePageDefaults.OasisSeedMedia)
        {
            var storageKey = $"tenants/{OasisSlug}/homepage/{descriptor.FileName}";
            if (existingKeySet.Contains(storageKey))
            {
                continue;
            }

            toAdd.Add(new GalleryMedia
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Title = descriptor.Title,
                Category = "Homepage",
                MediaType = "Image",
                StorageProvider = MediaStorageProviders.LocalDisk,
                StorageKey = storageKey,
                PublicUrl = $"{HomePageDefaults.OasisMediaBaseUrl}/{descriptor.FileName}",
                ThumbnailUrl = null,
                AltText = descriptor.AltText,
                SortOrder = descriptor.SortOrder,
                IsPublished = true,
                CreatedAtUtc = now
            });
        }

        if (toAdd.Count > 0)
        {
            dbContext.GalleryMedia.AddRange(toAdd);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task SeedSpacesAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var hasSpaces = await dbContext.VenueSpaces
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(s => s.TenantId == tenantId, cancellationToken);

        if (hasSpaces)
        {
            return;
        }

        VenueSpace[] spaces =
        [
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "grand-ballroom",
                Name = "Grand Ballroom",
                CapacityMin = 100,
                CapacityMax = 400,
                Description = "Our signature chandelier-lit ballroom featuring soaring ceilings, a built-in stage, and flexible floor plans for weddings, galas, and corporate celebrations.",
                AmenitiesJson = JsonSerializer.Serialize(GrandBallroomAmenities),
                SortOrder = 1,
                IsActive = true
            },
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "garden-courtyard",
                Name = "Garden Courtyard",
                CapacityMin = 40,
                CapacityMax = 180,
                Description = "A serene landscaped courtyard with stone ceremony archways and warm evening bistro lighting, ideal for outdoor vows and cocktail hours.",
                AmenitiesJson = JsonSerializer.Serialize(GardenCourtyardAmenities),
                SortOrder = 2,
                IsActive = true
            },
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "bridal-groom-suites",
                Name = "Bridal & Groom Suites",
                CapacityMin = 6,
                CapacityMax = 24,
                Description = "Private luxury preparation suites with natural-light vanity stations, lounge seating, and direct ballroom entry.",
                AmenitiesJson = JsonSerializer.Serialize(BridalGroomSuitesAmenities),
                SortOrder = 3,
                IsActive = true
            }
        ];

        dbContext.VenueSpaces.AddRange(spaces);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedPackagesAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var hasPackages = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(p => p.TenantId == tenantId, cancellationToken);

        if (hasPackages)
        {
            return;
        }

        EventPackage[] packages =
        [
            new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "intimate-celebration",
                Name = "Intimate Celebration",
                GuestTierLabel = "Up to 100 Guests",
                IncludedSpacesJson = JsonSerializer.Serialize(IntimateIncludedSpaces),
                FeaturesJson = JsonSerializer.Serialize(IntimateFeatures),
                PriceDisplay = "$3,500",
                PriceCents = 350000,
                SortOrder = 1,
                IsActive = true
            },
            new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "signature-grand-package",
                Name = "Signature Grand Package",
                GuestTierLabel = "Up to 250 Guests",
                IncludedSpacesJson = JsonSerializer.Serialize(FullVenueIncludedSpaces),
                FeaturesJson = JsonSerializer.Serialize(SignatureGrandFeatures),
                PriceDisplay = "$6,500",
                PriceCents = 650000,
                SortOrder = 2,
                IsActive = true
            },
            new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "all-inclusive-estate",
                Name = "All-Inclusive Estate Experience",
                GuestTierLabel = "Up to 400 Guests",
                IncludedSpacesJson = JsonSerializer.Serialize(FullVenueIncludedSpaces),
                FeaturesJson = JsonSerializer.Serialize(AllInclusiveFeatures),
                PriceDisplay = "$9,500",
                PriceCents = 950000,
                SortOrder = 3,
                IsActive = true
            }
        ];

        dbContext.EventPackages.AddRange(packages);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
