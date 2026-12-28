using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.PackageModeler;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.PackageModeler;

public sealed class Slice98PackageModelerAndTourRegistrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123!";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private string _sqliteConnectionString = null!;
    private SqliteConnection _keepAliveConnection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;
    private Guid _oasisSpaceId;
    private Guid _oasisPackageId;
    private Guid _oasisOfferingId;
    private Guid _grandviewPackageId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice98_test_{Guid.NewGuid():N}";
        _sqliteConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _keepAliveConnection = new SqliteConnection(_sqliteConnectionString);
        await _keepAliveConnection.OpenAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Payments:DefaultProvider"] = PaymentProviders.Stub
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(fixedTime);

                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_sqliteConnectionString));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, fixedTime, CancellationToken.None);
        await OasisGrandHallSeeder.SeedExampleVendorsAsync(db, fixedTime, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        var oasisSpace = await db.VenueSpaces.IgnoreQueryFilters()
            .Where(s => s.TenantId == _oasisTenantId && s.IsActive)
            .OrderBy(s => s.SortOrder)
            .FirstAsync();
        _oasisSpaceId = oasisSpace.Id;

        var oasisPackage = await db.EventPackages.IgnoreQueryFilters()
            .Where(p => p.TenantId == _oasisTenantId && p.IsActive)
            .OrderBy(p => p.SortOrder)
            .FirstAsync();
        oasisPackage.PriceCents = 450000;
        oasisPackage.PriceDisplay = "$4,500";
        _oasisPackageId = oasisPackage.Id;

        var oasisOffering = await db.VendorOfferings.IgnoreQueryFilters()
            .Where(o => o.TenantId == _oasisTenantId && o.IsActive && o.IsVisibleOnStorefront)
            .OrderBy(o => o.SortOrder)
            .FirstAsync();
        _oasisOfferingId = oasisOffering.Id;

        _grandviewTenantId = Guid.NewGuid();
        _grandviewPackageId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            MaxAdminSeats = 3,
            TimeZoneId = "America/Chicago",
            ContactEmail = "events@grandviewmanor.com",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Historic Charm",
                PrimaryColor: "#2E4A3B",
                SecondaryColor: "#F4F6F4",
                AccentColor: "#D4AF37",
                TextColor: "#1F2421",
                HeadingFont: "'Playfair Display', serif",
                BodyFont: "'Inter', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(75000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = fixedTime.GetUtcNow(),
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

        db.EventPackages.Add(new EventPackage
        {
            Id = _grandviewPackageId,
            TenantId = _grandviewTenantId,
            Slug = "grandview-estate",
            Name = "Grandview Estate Package",
            GuestTierLabel = "Up to 250 Guests",
            PriceCents = 550000,
            PriceDisplay = "$5,500",
            IncludedSpacesJson = "[\"Main Hall\"]",
            FeaturesJson = "[\"Main Hall\"]",
            PresentationJson = "{}",
            IsActive = true,
            SortOrder = 1
        });

        await db.SaveChangesAsync();

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);
        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "customer1@oasisgrandhall.com",
            TestPassword,
            "Customer One",
            AppRoles.VenueCustomer,
            _oasisTenantId);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "customer2@oasisgrandhall.com",
            TestPassword,
            "Customer Two",
            AppRoles.VenueCustomer,
            _oasisTenantId);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "customer@grandviewmanor.com",
            TestPassword,
            "Grandview Customer",
            AppRoles.VenueCustomer,
            _grandviewTenantId);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _keepAliveConnection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task RegisterAndBookTour_AtomicallyCreatesCustomerLinksBookingAndRejectsBookedSlotBeforeUserCreation()
    {
        // Arrange
        using var guestClient = CreateClient(OasisHost);
        var slotStartUtc = new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero); // Fri 11:00 AM CST

        // Act 1: Register and book atomically
        var response = await guestClient.PostAsJsonAsync(
            "/api/tours/register-and-book",
            new RegisterAndBookTourRequest(
                TourStartUtc: slotStartUtc,
                FullName: "Avery Morgan",
                Email: "avery.morgan@example.com",
                Password: TestPassword,
                Phone: "+14055550199",
                EventType: "Wedding",
                PreferredEventDate: new DateOnly(2027, 9, 18),
                GuestCountRange: "150-200",
                Notes: "Looking forward to touring the ballroom."));

        // Assert 1: 201 Created + cookie session lets guest immediately see tour in /api/portal/overview
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var booked = await response.Content.ReadFromJsonAsync<TourBookingResponse>();
        booked.Should().NotBeNull();
        booked!.Status.Should().Be(TourBookingStatuses.Confirmed);

        var portalOverview = await guestClient.GetFromJsonAsync<CustomerPortalOverviewResponse>("/api/portal/overview");
        portalOverview.Should().NotBeNull();
        portalOverview!.Tours.Should().ContainSingle(t => t.BookingId == booked.BookingId);
        portalOverview.Requests.Should().ContainSingle(r => r.Email == "avery.morgan@example.com");

        // Act 2: Second guest attempts to register-and-book the already taken slot -> 409 Conflict, no orphan user created
        using var secondGuest = CreateClient(OasisHost);
        var conflictResponse = await secondGuest.PostAsJsonAsync(
            "/api/tours/register-and-book",
            new RegisterAndBookTourRequest(
                TourStartUtc: slotStartUtc,
                FullName: "Duplicate Slot Guest",
                Email: "orphan.check@example.com",
                Password: TestPassword,
                Phone: null,
                EventType: "Gala",
                PreferredEventDate: null,
                GuestCountRange: null,
                Notes: null));

        conflictResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var orphanUser = await userManager.FindByEmailAsync("orphan.check@example.com");
        orphanUser.Should().BeNull();
    }

    [Fact]
    public async Task PaymentCheckout_WhenAnonymous_Returns401Unauthorized()
    {
        // Arrange
        using var anonClient = CreateClient(OasisHost);

        // Act
        var response = await anonClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: new DateOnly(2027, 10, 2),
                FullName: "Anonymous Guest",
                Email: "anon@example.com",
                Phone: null,
                EventType: "Wedding",
                PackageName: null,
                AcceptedNonRefundableTerms: true));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PackageModelsApi_EnforcesServerPricingOwnershipAndCrossTenantIsolation()
    {
        // Arrange
        using var anonClient = CreateClient(OasisHost);
        using var customer1 = await CreateAuthenticatedClientAsync(OasisHost, "customer1@oasisgrandhall.com");
        using var customer2 = await CreateAuthenticatedClientAsync(OasisHost, "customer2@oasisgrandhall.com");
        using var grandviewCustomer = await CreateAuthenticatedClientAsync(GrandviewHost, "customer@grandviewmanor.com");

        // Anonymous cannot call /api/portal/package-models
        var anonGet = await anonClient.GetAsync("/api/portal/package-models");
        anonGet.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Cross-tenant package ID rejected with 400 Bad Request
        var badPkgResp = await customer1.PostAsJsonAsync(
            "/api/portal/package-models",
            new SavePackageModelRequest(
                Name: "Cross-Tenant Attempt",
                EventDate: new DateOnly(2027, 11, 6),
                EventType: "Wedding",
                GuestCount: 150,
                EventDurationHours: 5m,
                IncludesAlcoholService: true,
                SpaceId: _oasisSpaceId,
                PackageId: _grandviewPackageId,
                VendorAddOns: null,
                Notes: null));
        badPkgResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act: Customer 1 saves a valid package model with space, base package, and vendor add-on
        var saveResp = await customer1.PostAsJsonAsync(
            "/api/portal/package-models",
            new SavePackageModelRequest(
                Name: "Autumn Grand Wedding",
                EventDate: new DateOnly(2027, 10, 16),
                EventType: "Wedding",
                GuestCount: 150,
                EventDurationHours: 5m,
                IncludesAlcoholService: true,
                SpaceId: _oasisSpaceId,
                PackageId: _oasisPackageId,
                VendorAddOns: [new PackageAddOnSelectionInput(_oasisOfferingId, 1)],
                Notes: "Prefer candlelit centerpieces."));

        // Assert: Saved with server-calculated pricing
        saveResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var saved = await saveResp.Content.ReadFromJsonAsync<SavedPackageModelResponse>();
        saved.Should().NotBeNull();
        saved!.Name.Should().Be("Autumn Grand Wedding");
        saved.PackagePriceCents.Should().Be(450000);
        saved.VendorAddOns.Should().HaveCount(1);
        saved.AddOnsTotalCents.Should().BeGreaterThan(0);
        saved.EstimatedTotalCents.Should().Be(saved.PackagePriceCents + saved.AddOnsTotalCents);

        // Customer 1 lists and reads their model
        var myModels = await customer1.GetFromJsonAsync<List<SavedPackageModelResponse>>("/api/portal/package-models");
        myModels.Should().ContainSingle(m => m.Id == saved.Id);

        // Customer 2 on SAME tenant cannot read or delete Customer 1's model -> 404
        var c2Get = await customer2.GetAsync($"/api/portal/package-models/{saved.Id}");
        c2Get.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var c2Del = await customer2.DeleteAsync($"/api/portal/package-models/{saved.Id}");
        c2Del.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Customer on OTHER tenant calling Oasis host -> 403 Forbidden
        using var crossTenantReq = new HttpRequestMessage(HttpMethod.Get, $"/api/portal/package-models/{saved.Id}");
        crossTenantReq.Headers.Host = OasisHost;
        var crossTenantResp = await grandviewCustomer.SendAsync(crossTenantReq);
        crossTenantResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Customer 1 deletes their own model -> 204 No Content
        var deleteResp = await customer1.DeleteAsync($"/api/portal/package-models/{saved.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterDelete = await customer1.GetFromJsonAsync<List<SavedPackageModelResponse>>("/api/portal/package-models");
        afterDelete.Should().BeEmpty();
    }

    private HttpClient CreateClient(string host)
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
        var client = CreateClient(host);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
