using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Web.Features.Cms;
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

    private static readonly HashSet<string> LegacyPlaceholderSpaceSlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        "grand-ballroom",
        "garden-courtyard",
        "bridal-groom-suites"
    };

    private static readonly HashSet<string> LegacyPlaceholderPackageSlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        "intimate-celebration",
        "signature-grand-package",
        "all-inclusive-estate"
    };

    private static readonly string[] BridalSuiteAmenities =
    [
        "Six stations for hair and makeup",
        "Mini fridge in room for drinks",
        "Separate heat and air source",
        "Additional seating for the bridal party"
    ];

    private static readonly string[] GroomsRoomAmenities =
    [
        "Television in room",
        "Mini fridge behind the bar",
        "Restroom in the room",
        "Seating for the groom and groomsmen"
    ];

    private static readonly string[] RockGardenAmenities =
    [
        "Tables and chairs",
        "Setup and cleanup",
        "Free Wi-Fi",
        "Free on-site parking",
        "Staff on site all day",
        "Dance floor",
        "Outside caterers welcome",
        "Disposable tablecloths available on request in white or black"
    ];

    private static readonly string[] FiresideRoomAmenities =
    [
        "Tables and chairs",
        "Setup and cleanup",
        "Free Wi-Fi",
        "Free on-site parking",
        "On-site prep kitchen",
        "Staff on site all day",
        "Working fireplace",
        "Outside caterers welcome",
        "Disposable tablecloths available on request in white or black"
    ];

    private static readonly string[] BothRoomsAmenities =
    [
        "Tables and chairs",
        "Setup and cleanup",
        "Free Wi-Fi",
        "Free on-site parking",
        "Staff on site all day",
        "Outside caterers welcome",
        "Combined room access for broader event flow"
    ];

    private static readonly string[] IntimateGatheringAmenities =
    [
        "Tables and chairs",
        "Setup and cleanup"
    ];

    private static readonly string[] PlatinumIncludedSpaces =
    [
        "Ballroom",
        "Fireside Room",
        "Bride and groom rooms",
        "Nursery room"
    ];

    private static readonly string[] PlatinumFeatures =
    [
        "Ballroom",
        "Fireside Room",
        "Bride and groom rooms",
        "Nursery room",
        "Tables and chairs",
        "AV sound systems and projection",
        "Microphones",
        "Bluetooth speakers",
        "Linen packages"
    ];

    private static readonly string[] GoldIncludedSpaces =
    [
        "Ballroom",
        "Fireside Room",
        "Bride and groom room"
    ];

    private static readonly string[] GoldFeatures =
    [
        "Ballroom",
        "Fireplace",
        "Bride and groom room",
        "Kitchen",
        "Waiting area",
        "Bluetooth speakers",
        "Projector screen",
        "Handheld microphone"
    ];

    private static readonly string[] SilverIncludedSpaces =
    [
        "Fireside room"
    ];

    private static readonly string[] SilverFeatures =
    [
        "Fireside room",
        "Kitchen",
        "Waiting area"
    ];

    private static readonly string[] BronzeIncludedSpaces =
    [
        "Intimacy room",
        "Nursery room"
    ];

    private static readonly string[] BronzeFeatures =
    [
        "Intimacy room",
        "Nursery room",
        "No kitchen access"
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
                SiteNavigationJson = CmsDefaults.SerializePublishedNavigationEnvelope(
                    CmsDefaults.CreateOasisNavigation(),
                    timeProvider.GetUtcNow()),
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
            await BackfillDefaultNavigationAsync(dbContext, tenantId, timeProvider, cancellationToken);
        }

        await SeedSpacesAsync(dbContext, tenantId, cancellationToken);
        await SeedPackagesAsync(dbContext, tenantId, cancellationToken);
        await SeedHomepageMediaAsync(dbContext, tenantId, timeProvider, cancellationToken);
        await SeedCmsPagesAsync(dbContext, tenantId, timeProvider, cancellationToken);
    }

    private static async Task BackfillDefaultNavigationAsync(
        AppDbContext dbContext,
        Guid tenantId,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null
            || (!string.IsNullOrWhiteSpace(tenant.SiteNavigationJson) && tenant.SiteNavigationJson.Trim() != "{}"))
        {
            return;
        }

        tenant.SiteNavigationJson = CmsDefaults.SerializePublishedNavigationEnvelope(
            CmsDefaults.CreateOasisNavigation(),
            timeProvider.GetUtcNow());

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedCmsPagesAsync(
        AppDbContext dbContext,
        Guid tenantId,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var existingSlugs = await dbContext.CmsPages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .Select(p => p.Slug)
            .ToListAsync(cancellationToken);

        var existingSlugSet = new HashSet<string>(existingSlugs, StringComparer.OrdinalIgnoreCase);
        var seededPages = CmsDefaults.CreateOasisBuiltInPages(tenantId, timeProvider.GetUtcNow());
        var missingPages = seededPages.Where(p => !existingSlugSet.Contains(p.Slug)).ToList();

        if (missingPages.Count > 0)
        {
            dbContext.CmsPages.AddRange(missingPages);
            await dbContext.SaveChangesAsync(cancellationToken);
        }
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
                UsageScope = MediaUsageScopes.Both,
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
        var existingSpaces = await dbContext.VenueSpaces
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        if (existingSpaces.Count > 0)
        {
            var hasAuthenticSpaces = existingSpaces.Any(s => string.Equals(s.Slug, "rock-garden-room", StringComparison.OrdinalIgnoreCase));
            var isOnlyLegacyPlaceholders = existingSpaces.All(s => LegacyPlaceholderSpaceSlugs.Contains(s.Slug));
            if (hasAuthenticSpaces || !isOnlyLegacyPlaceholders)
            {
                return;
            }

            dbContext.VenueSpaces.RemoveRange(existingSpaces);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        VenueSpace[] spaces =
        [
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "bridal-suite",
                Name = "Bridal Suite",
                CapacityMin = 2,
                CapacityMax = 12,
                Description = "A calm, comfortable getting-ready space designed for a polished start to the day.",
                AmenitiesJson = JsonSerializer.Serialize(BridalSuiteAmenities),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Category = SpaceCategories.Suite,
                    AvailabilityLabel = "Available beginning at 9 am",
                    BadgeLabel = "Included with select events",
                    BestFor = (string?)null,
                    ImageUrls = new[] { $"{HomePageDefaults.OasisMediaBaseUrl}/bridal-suite.png" }
                }),
                SortOrder = 1,
                IsActive = true
            },
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "grooms-room",
                Name = "Groom's Room",
                CapacityMin = 2,
                CapacityMax = 12,
                Description = "A private lounge-style space where the groom and groomsmen can settle in before the celebration begins.",
                AmenitiesJson = JsonSerializer.Serialize(GroomsRoomAmenities),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Category = SpaceCategories.Suite,
                    AvailabilityLabel = "Available beginning at 9 am",
                    BadgeLabel = "Included with select events",
                    BestFor = (string?)null,
                    ImageUrls = new[] { $"{HomePageDefaults.OasisMediaBaseUrl}/grooms-room.png" }
                }),
                SortOrder = 2,
                IsActive = true
            },
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "rock-garden-room",
                Name = "Rock Garden Room",
                CapacityMin = 100,
                CapacityMax = 350,
                Description = "The largest room offering for receptions, weddings, and celebrations that want a generous footprint with room to dine and dance.",
                AmenitiesJson = JsonSerializer.Serialize(RockGardenAmenities),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Category = SpaceCategories.EventSpace,
                    AvailabilityLabel = "Available 9 am to 11 pm",
                    BadgeLabel = (string?)null,
                    BestFor = "Best for weddings, receptions, and high-capacity celebrations",
                    ImageUrls = new[] { $"{HomePageDefaults.OasisMediaBaseUrl}/rock-garden-room-new.png" }
                }),
                SortOrder = 3,
                IsActive = true
            },
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "fireside-room",
                Name = "Fireside Room",
                CapacityMin = 50,
                CapacityMax = 150,
                Description = "A warm, inviting room sized for more intimate receptions and gatherings, with character details that make the space feel especially cozy.",
                AmenitiesJson = JsonSerializer.Serialize(FiresideRoomAmenities),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Category = SpaceCategories.EventSpace,
                    AvailabilityLabel = "Available 9 am to 11 pm",
                    BadgeLabel = (string?)null,
                    BestFor = "Best for intimate weddings, showers, dinners, and milestone events",
                    ImageUrls = new[] { $"{HomePageDefaults.OasisMediaBaseUrl}/fireside-room.png" }
                }),
                SortOrder = 4,
                IsActive = true
            },
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "both-rooms",
                Name = "Both Rooms",
                CapacityMin = 200,
                CapacityMax = 550,
                Description = "Reserve both rooms together for expanded flow, flexible staging, and a fuller venue experience for large guest lists.",
                AmenitiesJson = JsonSerializer.Serialize(BothRoomsAmenities),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Category = SpaceCategories.EventSpace,
                    AvailabilityLabel = "Available 9 am to 11 pm",
                    BadgeLabel = (string?)null,
                    BestFor = "Best for weddings and large-format celebrations that need the full venue",
                    ImageUrls = new[]
                    {
                        $"{HomePageDefaults.OasisMediaBaseUrl}/both-rooms-daylight-reception.png",
                        $"{HomePageDefaults.OasisMediaBaseUrl}/both-rooms-fireplace-ceremony.png"
                    }
                }),
                SortOrder = 5,
                IsActive = true
            },
            new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "intimate-gathering-space",
                Name = "Intimate Gathering Space",
                CapacityMin = 20,
                CapacityMax = 75,
                Description = "A simple, flexible option for smaller celebrations that still deserve a polished setting and easy setup.",
                AmenitiesJson = JsonSerializer.Serialize(IntimateGatheringAmenities),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Category = SpaceCategories.EventSpace,
                    AvailabilityLabel = "Available 9 am to 11 pm",
                    BadgeLabel = (string?)null,
                    BestFor = "Ideal for bridal showers, baby showers, and birthday parties",
                    ImageUrls = new[] { $"{HomePageDefaults.OasisMediaBaseUrl}/intimate-gathering-space-room.jpg" }
                }),
                SortOrder = 6,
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
        var existingPackages = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        if (existingPackages.Count > 0)
        {
            var hasAuthenticPackages = existingPackages.Any(p => string.Equals(p.Slug, "platinum", StringComparison.OrdinalIgnoreCase));
            var isOnlyLegacyPlaceholders = existingPackages.All(p => LegacyPlaceholderPackageSlugs.Contains(p.Slug));
            if (hasAuthenticPackages || !isOnlyLegacyPlaceholders)
            {
                return;
            }

            dbContext.EventPackages.RemoveRange(existingPackages);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        EventPackage[] packages =
        [
            new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "platinum",
                Name = "Platinum",
                GuestTierLabel = "Up to 500 people",
                IncludedSpacesJson = JsonSerializer.Serialize(PlatinumIncludedSpaces),
                FeaturesJson = JsonSerializer.Serialize(PlatinumFeatures),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Summary = "The full Oasis Grand Hall experience with every major room and core event amenity included."
                }),
                PriceDisplay = "Call for pricing",
                PriceCents = null,
                SortOrder = 1,
                IsActive = true
            },
            new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "gold",
                Name = "Gold",
                GuestTierLabel = "Up to 350 people",
                IncludedSpacesJson = JsonSerializer.Serialize(GoldIncludedSpaces),
                FeaturesJson = JsonSerializer.Serialize(GoldFeatures),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Summary = "A generous event package for weddings, receptions, and celebrations that need elegant space and practical support."
                }),
                PriceDisplay = "Call for pricing",
                PriceCents = null,
                SortOrder = 2,
                IsActive = true
            },
            new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "silver",
                Name = "Silver",
                GuestTierLabel = "Up to 150 people",
                IncludedSpacesJson = JsonSerializer.Serialize(SilverIncludedSpaces),
                FeaturesJson = JsonSerializer.Serialize(SilverFeatures),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Summary = "A polished package for mid-sized celebrations and warm gatherings."
                }),
                PriceDisplay = "Call for pricing",
                PriceCents = null,
                SortOrder = 3,
                IsActive = true
            },
            new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Slug = "bronze",
                Name = "Bronze",
                GuestTierLabel = "50-75 people",
                IncludedSpacesJson = JsonSerializer.Serialize(BronzeIncludedSpaces),
                FeaturesJson = JsonSerializer.Serialize(BronzeFeatures),
                PresentationJson = JsonSerializer.Serialize(new
                {
                    Summary = "Designed for small get-togethers in the intimacy room with access to the nursery room."
                }),
                PriceDisplay = "Call for pricing",
                PriceCents = null,
                SortOrder = 4,
                IsActive = true
            }
        ];

        dbContext.EventPackages.AddRange(packages);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
