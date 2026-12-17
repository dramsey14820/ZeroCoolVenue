using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Storefront;

public sealed class StorefrontEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandviewmanor.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            MaxAdminSeats = 3,
            TimeZoneId = "America/Chicago",
            ContactPhone = "(405) 555-0199",
            ContactEmail = "events@grandviewmanor.com",
            AddressLine = "100 Grandview Blvd",
            CityStateZip = "Edmond, OK 73034",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Historic Charm for Modern Events",
                PrimaryColor: "#2E4A3B",
                SecondaryColor: "#F4F6F4",
                AccentColor: "#D4AF37",
                TextColor: "#1F2421",
                HeadingFont: "'Playfair Display', serif",
                BodyFont: "'Inter', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(75000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = _grandviewTenantId,
                    HostName = GrandviewHost,
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });
        await db.SaveChangesAsync();

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "admin@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "admin@grandviewmanor.com",
            password: TestPassword,
            fullName: "Grandview Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _grandviewTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "bride@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Customer",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private HttpClient CreateHostClient(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string host, string email)
    {
        var client = CreateHostClient(host);
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, TestPassword));
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    [Fact]
    public async Task SeededStorefront_PublicEndpointsReturnActiveOrderedItemsOnly_AdminIncludesInactive()
    {
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        var createHiddenSpace = await adminClient.PostAsJsonAsync(
            "/api/admin/catalog/spaces",
            new UpsertVenueSpaceRequest(
                Slug: "hidden-loft",
                Name: "Hidden Loft",
                CapacityMin: 10,
                CapacityMax: 30,
                Description: "Private draft space.",
                Amenities: ["Private bar"],
                SortOrder: 99,
                IsActive: false));
        createHiddenSpace.StatusCode.Should().Be(HttpStatusCode.Created);

        var createDraftPkg = await adminClient.PostAsJsonAsync(
            "/api/admin/catalog/packages",
            new UpsertEventPackageRequest(
                Slug: "draft-tier",
                Name: "Draft Tier",
                GuestTierLabel: "Up to 50 Guests",
                IncludedSpaces: ["Hidden Loft"],
                Features: ["Draft feature"],
                PriceDisplay: "$1,500",
                PriceCents: 150000,
                SortOrder: 99,
                IsActive: false));
        createDraftPkg.StatusCode.Should().Be(HttpStatusCode.Created);

        var publicSpacesResp = await publicClient.GetAsync("/api/storefront/spaces");
        publicSpacesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var publicSpaces = await publicSpacesResp.Content.ReadFromJsonAsync<List<VenueSpaceResponse>>();
        publicSpaces.Should().NotBeNull();
        publicSpaces!.Count.Should().BeGreaterThanOrEqualTo(3);
        publicSpaces.Should().OnlyContain(s => s.IsActive);
        publicSpaces.Should().NotContain(s => s.Slug == "hidden-loft");
        publicSpaces.Select(s => s.SortOrder).Should().BeInAscendingOrder();

        var publicPackagesResp = await publicClient.GetAsync("/api/storefront/packages");
        publicPackagesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var publicPackages = await publicPackagesResp.Content.ReadFromJsonAsync<List<EventPackageResponse>>();
        publicPackages.Should().NotBeNull();
        publicPackages!.Count.Should().BeGreaterThanOrEqualTo(3);
        publicPackages.Should().OnlyContain(p => p.IsActive);
        publicPackages.Should().NotContain(p => p.Slug == "draft-tier");
        publicPackages.Select(p => p.SortOrder).Should().BeInAscendingOrder();

        var adminSpaces = await adminClient.GetFromJsonAsync<List<VenueSpaceResponse>>("/api/admin/catalog/spaces");
        adminSpaces.Should().Contain(s => s.Slug == "hidden-loft" && !s.IsActive);

        var adminPackages = await adminClient.GetFromJsonAsync<List<EventPackageResponse>>("/api/admin/catalog/packages");
        adminPackages.Should().Contain(p => p.Slug == "draft-tier" && !p.IsActive);
    }

    [Fact]
    public async Task AdminCatalogCrud_EnforcesValidation_PerTenantSlugUniqueness_AndTenantIsolation()
    {
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        var createOasis = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/catalog/spaces",
            new UpsertVenueSpaceRequest(
                Slug: "crystal-pavilion",
                Name: "Crystal Pavilion",
                CapacityMin: 50,
                CapacityMax: 300,
                Description: "Sunlit glass pavilion.",
                Amenities: ["Chandeliers", "Sound system"],
                SortOrder: 10,
                IsActive: true));
        createOasis.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdSpace = await createOasis.Content.ReadFromJsonAsync<VenueSpaceResponse>();
        createdSpace.Should().NotBeNull();

        // Duplicate slug within same tenant -> 409 Conflict
        var duplicateOasis = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/catalog/spaces",
            new UpsertVenueSpaceRequest(
                Slug: "crystal-pavilion",
                Name: "Crystal Pavilion 2",
                CapacityMin: 40,
                CapacityMax: 120,
                Description: "Duplicate slug.",
                Amenities: ["Chandeliers"],
                SortOrder: 11,
                IsActive: true));
        duplicateOasis.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Same slug in another tenant -> 201 Created
        var createGrandview = await grandviewAdmin.PostAsJsonAsync(
            "/api/admin/catalog/spaces",
            new UpsertVenueSpaceRequest(
                Slug: "crystal-pavilion",
                Name: "Grandview Crystal Pavilion",
                CapacityMin: 30,
                CapacityMax: 150,
                Description: "Another tenant using same slug.",
                Amenities: ["Patio"],
                SortOrder: 1,
                IsActive: true));
        createGrandview.StatusCode.Should().Be(HttpStatusCode.Created);

        // Invalid capacity (CapacityMin > CapacityMax) -> 400 Bad Request
        var invalidCapacity = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/catalog/spaces",
            new UpsertVenueSpaceRequest(
                Slug: "bad-capacity",
                Name: "Bad Capacity",
                CapacityMin: 200,
                CapacityMax: 100,
                Description: "Invalid range.",
                Amenities: [],
                SortOrder: 12,
                IsActive: true));
        invalidCapacity.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Invalid slug -> 400 Bad Request
        var invalidSlug = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/catalog/spaces",
            new UpsertVenueSpaceRequest(
                Slug: "Invalid Slug!!",
                Name: "Invalid Slug",
                CapacityMin: 10,
                CapacityMax: 50,
                Description: "Invalid slug.",
                Amenities: [],
                SortOrder: 13,
                IsActive: true));
        invalidSlug.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Cross-tenant PUT and DELETE -> 404 Not Found
        var crossTenantPut = await grandviewAdmin.PutAsJsonAsync(
            $"/api/admin/catalog/spaces/{createdSpace!.Id}",
            new UpsertVenueSpaceRequest(
                Slug: "hijacked",
                Name: "Hijacked",
                CapacityMin: 10,
                CapacityMax: 50,
                Description: "Should fail.",
                Amenities: [],
                SortOrder: 1,
                IsActive: true));
        crossTenantPut.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var crossTenantDelete = await grandviewAdmin.DeleteAsync($"/api/admin/catalog/spaces/{createdSpace.Id}");
        crossTenantDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner delete -> 204 No Content
        var ownerDelete = await oasisAdmin.DeleteAsync($"/api/admin/catalog/spaces/{createdSpace.Id}");
        ownerDelete.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AdminCatalogEndpoints_BlockAnonymous_VenueCustomer_AndCrossTenantAdmin()
    {
        using var anonymousClient = CreateHostClient(OasisHost);
        var anonResponse = await anonymousClient.GetAsync("/api/admin/catalog/spaces");
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var customerClient = await CreateAuthenticatedClientAsync(OasisHost, "bride@oasisgrandhall.com");
        var customerResponse = await customerClient.GetAsync("/api/admin/catalog/spaces");
        customerResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var grandviewClient = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");
        grandviewClient.DefaultRequestHeaders.Host = OasisHost;
        var crossTenantResponse = await grandviewClient.GetAsync("/api/admin/catalog/spaces");
        crossTenantResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SitemapXml_ReturnsCanonicalUrlsForResolvedTenant()
    {
        using var publicClient = CreateHostClient(OasisHost);

        var response = await publicClient.GetAsync("/sitemap.xml");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/xml");

        var xml = await response.Content.ReadAsStringAsync();
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var locs = doc.Descendants(ns + "loc").Select(e => e.Value).ToList();

        locs.Should().Contain("https://oasisgrandhall.com/");
        locs.Should().Contain("https://oasisgrandhall.com/weddings-events");
        locs.Should().Contain("https://oasisgrandhall.com/gallery");
        locs.Should().Contain("https://oasisgrandhall.com/about");
        locs.Should().Contain("https://oasisgrandhall.com/book-a-tour");
    }

    [Fact]
    public async Task OasisSeed_ExposesAuthenticSuitesEventSpacesPackagesAndMedia()
    {
        using var publicClient = CreateHostClient(OasisHost);

        var spacesResp = await publicClient.GetAsync("/api/storefront/spaces");
        spacesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var spaces = await spacesResp.Content.ReadFromJsonAsync<List<VenueSpaceResponse>>();
        spaces.Should().NotBeNull();

        var suites = spaces!.Where(s => s.Category == SpaceCategories.Suite).ToList();
        suites.Select(s => s.Slug).Should().Equal("bridal-suite", "grooms-room");
        suites.Should().OnlyContain(s =>
            s.AvailabilityLabel == "Available beginning at 9 am"
            && s.BadgeLabel == "Included with select events"
            && s.ImageUrls != null
            && s.ImageUrls.Count == 1);

        var eventSpaces = spaces.Where(s => s.Category == SpaceCategories.EventSpace).ToList();
        eventSpaces.Select(s => s.Slug).Should().Equal(
            "rock-garden-room",
            "fireside-room",
            "both-rooms",
            "intimate-gathering-space");
        eventSpaces.Should().OnlyContain(s =>
            s.AvailabilityLabel == "Available 9 am to 11 pm"
            && !string.IsNullOrWhiteSpace(s.BestFor));
        eventSpaces.Single(s => s.Slug == "both-rooms").ImageUrls.Should().HaveCount(2);

        var packagesResp = await publicClient.GetAsync("/api/storefront/packages");
        packagesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var packages = await packagesResp.Content.ReadFromJsonAsync<List<EventPackageResponse>>();
        packages.Should().NotBeNull();
        packages!.Select(p => p.Slug).Should().Equal("platinum", "gold", "silver", "bronze");
        packages.Should().OnlyContain(p =>
            p.PriceDisplay == "Call for pricing"
            && p.PriceCents == null
            && !string.IsNullOrWhiteSpace(p.Summary));
    }

    [Fact]
    public async Task OasisSeed_UpgradesLegacyPlaceholderCatalogIdempotently()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var existingSpaces = await db.VenueSpaces.IgnoreQueryFilters().Where(s => s.TenantId == _oasisTenantId).ToListAsync();
            var existingPackages = await db.EventPackages.IgnoreQueryFilters().Where(p => p.TenantId == _oasisTenantId).ToListAsync();
            db.VenueSpaces.RemoveRange(existingSpaces);
            db.EventPackages.RemoveRange(existingPackages);
            await db.SaveChangesAsync();

            db.VenueSpaces.Add(new VenueSpace
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                Slug = "grand-ballroom",
                Name = "Grand Ballroom",
                CapacityMin = 100,
                CapacityMax = 400,
                Description = "Legacy placeholder.",
                AmenitiesJson = "[]",
                SortOrder = 1,
                IsActive = true
            });
            db.EventPackages.Add(new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                Slug = "intimate-celebration",
                Name = "Intimate Celebration",
                GuestTierLabel = "Up to 100 Guests",
                IncludedSpacesJson = "[]",
                FeaturesJson = "[]",
                PriceDisplay = "$3,500",
                PriceCents = 350000,
                SortOrder = 1,
                IsActive = true
            });
            await db.SaveChangesAsync();

            await OasisGrandHallSeeder.SeedAsync(db, TimeProvider.System);
            await OasisGrandHallSeeder.SeedAsync(db, TimeProvider.System);

            var upgradedSpaces = await db.VenueSpaces.IgnoreQueryFilters().AsNoTracking()
                .Where(s => s.TenantId == _oasisTenantId).ToListAsync();
            var upgradedPackages = await db.EventPackages.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.TenantId == _oasisTenantId).ToListAsync();

            upgradedSpaces.Should().HaveCount(6);
            upgradedSpaces.Should().NotContain(s => s.Slug == "grand-ballroom");
            upgradedSpaces.Should().Contain(s => s.Slug == "rock-garden-room");
            upgradedPackages.Should().HaveCount(4);
            upgradedPackages.Should().NotContain(p => p.Slug == "intimate-celebration");
            upgradedPackages.Should().Contain(p => p.Slug == "platinum");
        }
    }
}
