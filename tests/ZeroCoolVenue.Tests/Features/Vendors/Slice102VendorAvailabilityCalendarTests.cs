using System.Net;
using System.Net.Http.Json;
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
using ZeroCoolVenue.Shared.UI.Features.PackageModeler;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice102VendorAvailabilityCalendarTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VendorPass123!";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 10, 18, 0, 0, TimeSpan.Zero);

    private string _sqliteConnectionString = null!;
    private SqliteConnection _keepAliveConnection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice102_test_{Guid.NewGuid():N}";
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

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        var grandview = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Grandview Ballroom",
            Slug = "grandview",
            IsActive = true,
            IsSitePublished = true,
            TimeZoneId = "America/Chicago",
            ContactEmail = "events@grandview.example",
            ThemeJson = "{}",
            BookingRulesJson = "{}",
            PaymentRulesJson = "{}",
            ProviderConfigJson = "{}",
            HomePageConfigJson = "{}",
            SiteNavigationJson = "{}",
            LocalizationConfigJson = "{}",
            VendorPolicyJson = "{}",
            CreatedAtUtc = FixedUtcNow
        };
        db.Tenants.Add(grandview);
        db.TenantDomains.Add(new TenantDomain
        {
            Id = Guid.NewGuid(),
            TenantId = grandview.Id,
            HostName = GrandviewHost,
            IsPrimary = true,
            SslVerified = true,
            VerificationStatus = "Verified",
            VerificationToken = "seed"
        });
        await db.SaveChangesAsync();
        _grandviewTenantId = grandview.Id;

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);
        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "customer@oasisgrandhall.com",
            TestPassword,
            "Oasis Customer",
            AppRoles.VenueCustomer,
            _oasisTenantId);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _keepAliveConnection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task VendorConfiguresWeeklyScheduleAndOverrides_CalendarMonthReflectsPrecedence()
    {
        using var vendorClient = CreateClient(PlatformHost);
        await RegisterVendorAsync(vendorClient, "Sol & Maiz Elotes", "elotes@solmaiz.example", VendorCategories.Catering);

        // Disable Mondays (DayOfWeek == 1)
        var weeklyResp = await vendorClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/weekly",
            new UpdateVendorWeeklyAvailabilityRequest(
            [
                new VendorWeeklyAvailabilityDayDto(DayOfWeek: (int)DayOfWeek.Monday, IsAvailable: false, MaxEventsPerDay: 1),
                new VendorWeeklyAvailabilityDayDto(DayOfWeek: (int)DayOfWeek.Saturday, IsAvailable: true, StartTime: "10:00", EndTime: "23:00", MaxEventsPerDay: 2)
            ]));
        weeklyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2027-06-12 is Saturday (blackout), 2027-06-14 is Monday (override Available), 2027-06-07 is Monday (regular closed)
        var blackoutResp = await vendorClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/overrides",
            new UpsertVendorAvailabilityOverrideRequest(
                Date: new DateOnly(2027, 6, 12),
                Status: VendorAvailabilityOverrideStatuses.Unavailable,
                Note: "Family wedding"));
        blackoutResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var openMondayResp = await vendorClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/overrides",
            new UpsertVendorAvailabilityOverrideRequest(
                Date: new DateOnly(2027, 6, 14),
                Status: VendorAvailabilityOverrideStatuses.Available,
                MaxEventsOverride: 1,
                Note: "Special holiday opening"));
        openMondayResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Fetch June 2027 calendar
        var calResp = await vendorClient.GetAsync("/api/marketplace/me/availability/calendar?year=2027&month=6");
        calResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var calendar = await calResp.Content.ReadFromJsonAsync<VendorCalendarMonthResponse>();
        calendar.Should().NotBeNull();
        calendar!.Days.Should().HaveCount(30);

        var regularMonday = calendar.Days.Single(d => d.Date == new DateOnly(2027, 6, 7));
        regularMonday.IsAvailable.Should().BeFalse();
        regularMonday.Reason.Should().Be(VendorAvailabilityReasons.ClosedDayOfWeek);

        var blackedOutSaturday = calendar.Days.Single(d => d.Date == new DateOnly(2027, 6, 12));
        blackedOutSaturday.IsAvailable.Should().BeFalse();
        blackedOutSaturday.Reason.Should().Be(VendorAvailabilityReasons.BlackoutDate);
        blackedOutSaturday.OverrideNote.Should().Be("Family wedding");

        var overriddenMonday = calendar.Days.Single(d => d.Date == new DateOnly(2027, 6, 14));
        overriddenMonday.IsAvailable.Should().BeTrue();
        overriddenMonday.Reason.Should().Be(VendorAvailabilityReasons.Available);
    }

    [Fact]
    public async Task PublicVendorCatalog_ReflectsDateSpecificVendorBlackoutAvailability()
    {
        using var vendorClient = CreateClient(PlatformHost);
        var profile = await RegisterVendorAsync(vendorClient, "Boba Luxe Bar", "boba@bobaluxe.example", VendorCategories.Bartending);
        var (_, offeringId) = await SeedApprovedVendorOfferingAsync(_oasisTenantId, profile.VendorAccountId, "Signature Boba Bar", VendorCategories.Bartending);

        // Black out 2027-06-12
        var ovResp = await vendorClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/overrides",
            new UpsertVendorAvailabilityOverrideRequest(new DateOnly(2027, 6, 12), VendorAvailabilityOverrideStatuses.Unavailable, Note: "Booked privately"));
        ovResp.StatusCode.Should().Be(HttpStatusCode.Created);

        using var publicClient = CreateClient(OasisHost);

        // Unavailable date
        var blackedCatalogResp = await publicClient.GetAsync("/api/vendors/catalog?eventDate=2027-06-12");
        blackedCatalogResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var blackedCatalog = await blackedCatalogResp.Content.ReadFromJsonAsync<PublicVendorCatalogResponse>();
        var blackedOffering = blackedCatalog!.Offerings.Single(o => o.OfferingId == offeringId);
        blackedOffering.IsAvailableForDate.Should().BeFalse();
        blackedOffering.AvailabilityReason.Should().Be(VendorAvailabilityReasons.BlackoutDate);
        blackedOffering.AvailabilityMessage.Should().NotContain("Booked privately");

        // Available date
        var openCatalogResp = await publicClient.GetAsync("/api/vendors/catalog?eventDate=2027-06-19");
        openCatalogResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var openCatalog = await openCatalogResp.Content.ReadFromJsonAsync<PublicVendorCatalogResponse>();
        var openOffering = openCatalog!.Offerings.Single(o => o.OfferingId == offeringId);
        openOffering.IsAvailableForDate.Should().BeTrue();
        openOffering.AvailabilityReason.Should().Be(VendorAvailabilityReasons.Available);
    }

    [Fact]
    public async Task CrossVenueConfirmedBooking_BlocksSecondVenueUntilCapacityRaised()
    {
        using var vendorClient = CreateClient(PlatformHost);
        var profile = await RegisterVendorAsync(vendorClient, "Premier Event Security", "ops@premiersec.example", VendorCategories.Security);

        // Approved at BOTH Oasis and Grandview
        var (_, oasisOfferingId) = await SeedApprovedVendorOfferingAsync(_oasisTenantId, profile.VendorAccountId, "Uniformed Event Guards", VendorCategories.Security);
        var (grandviewVenueVendorId, grandviewOfferingId) = await SeedApprovedVendorOfferingAsync(_grandviewTenantId, profile.VendorAccountId, "Uniformed Event Guards", VendorCategories.Security);

        var eventDate = new DateOnly(2027, 7, 10); // Saturday

        // Seed a Confirmed reservation leg at Grandview Ballroom on 2027-07-10
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lead = new Lead
            {
                Id = Guid.NewGuid(),
                TenantId = _grandviewTenantId,
                FullName = "Grandview Host",
                Email = "host@grandview.example",
                Phone = "4055550100",
                EventType = "Wedding",
                PreferredEventDate = eventDate,
                Source = "Web",
                Status = "Booked",
                CreatedAtUtc = FixedUtcNow
            };
            var res = new EventReservation
            {
                Id = Guid.NewGuid(),
                TenantId = _grandviewTenantId,
                LeadId = lead.Id,
                EventDate = eventDate,
                GuestCount = 150,
                PackageName = "Grandview Gala",
                Status = ReservationStatuses.Contracted,
                TotalContractCents = 500000,
                DepositPaidCents = 150000,
                CreatedAtUtc = FixedUtcNow
            };
            var leg = new ReservationVendorLeg
            {
                Id = Guid.NewGuid(),
                TenantId = _grandviewTenantId,
                ReservationId = res.Id,
                VenueVendorId = grandviewVenueVendorId,
                VendorOfferingId = grandviewOfferingId,
                OfferingNameSnapshot = "Uniformed Event Guards",
                VendorNameSnapshot = "Premier Event Security",
                CategorySnapshot = VendorCategories.Security,
                PricingModelSnapshot = VendorPricingModels.Flat,
                UnitPriceCentsSnapshot = 75000,
                Quantity = 1,
                SubtotalCents = 75000,
                LegStatus = VendorLegStatuses.Confirmed,
                HoldExpiresAtUtc = FixedUtcNow.AddDays(2),
                CreatedAtUtc = FixedUtcNow,
                UpdatedAtUtc = FixedUtcNow
            };
            db.Leads.Add(lead);
            db.EventReservations.Add(res);
            db.ReservationVendorLegs.Add(leg);
            await db.SaveChangesAsync();
        }

        // Act 1: Oasis catalog shows AlreadyBooked on 2027-07-10
        using var customerClient = CreateClient(OasisHost);
        await LoginAsync(customerClient, "customer@oasisgrandhall.com", TestPassword);

        var catResp = await customerClient.GetAsync("/api/vendors/catalog?eventDate=2027-07-10");
        catResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var catalog = await catResp.Content.ReadFromJsonAsync<PublicVendorCatalogResponse>();
        var oasisOffering = catalog!.Offerings.Single(o => o.OfferingId == oasisOfferingId);
        oasisOffering.IsAvailableForDate.Should().BeFalse();
        oasisOffering.AvailabilityReason.Should().Be(VendorAvailabilityReasons.AlreadyBooked);

        // Act 2: Checkout at Oasis with this vendor on 2027-07-10 returns 409 Conflict
        var blockedCheckout = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: eventDate,
                FullName: "Oasis Customer",
                Email: "customer@oasisgrandhall.com",
                Phone: "4055550199",
                EventType: "Wedding",
                PackageName: "Signature Wedding",
                AcceptedNonRefundableTerms: true,
                GuestCount: 120,
                EventDurationHours: 5m,
                VendorAddOns: [new CheckoutVendorAddOnInput(oasisOfferingId, 1)]));
        blockedCheckout.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Act 3: Vendor raises Saturday MaxEventsPerDay to 2 -> Checkout at Oasis now succeeds!
        var capResp = await vendorClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/weekly",
            new UpdateVendorWeeklyAvailabilityRequest(
            [
                new VendorWeeklyAvailabilityDayDto(DayOfWeek: (int)DayOfWeek.Saturday, IsAvailable: true, MaxEventsPerDay: 2)
            ]));
        capResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var allowedCheckout = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: eventDate,
                FullName: "Oasis Customer",
                Email: "customer@oasisgrandhall.com",
                Phone: "4055550199",
                EventType: "Wedding",
                PackageName: "Signature Wedding",
                AcceptedNonRefundableTerms: true,
                GuestCount: 120,
                EventDurationHours: 5m,
                VendorAddOns: [new CheckoutVendorAddOnInput(oasisOfferingId, 1)]));
        allowedCheckout.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task PackageModeler_RejectsUnavailableVendorOnEventDate_AndAllowsAvailableDate()
    {
        using var vendorClient = CreateClient(PlatformHost);
        var profile = await RegisterVendorAsync(vendorClient, "Artisan Catering Co", "chef@artisancat.example", VendorCategories.Catering);
        var (_, offeringId) = await SeedApprovedVendorOfferingAsync(_oasisTenantId, profile.VendorAccountId, "Plated Dinner Service", VendorCategories.Catering);

        // Close Mondays
        var weeklyResp = await vendorClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/weekly",
            new UpdateVendorWeeklyAvailabilityRequest(
            [
                new VendorWeeklyAvailabilityDayDto(DayOfWeek: (int)DayOfWeek.Monday, IsAvailable: false, MaxEventsPerDay: 1)
            ]));
        weeklyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using var customerClient = CreateClient(OasisHost);
        await LoginAsync(customerClient, "customer@oasisgrandhall.com", TestPassword);

        // 2027-08-09 is Monday -> 409 Conflict
        var blockedSave = await customerClient.PostAsJsonAsync(
            "/api/portal/package-models",
            new SavePackageModelRequest(
                Name: "Monday Gala",
                EventDate: new DateOnly(2027, 8, 9),
                EventType: "Corporate",
                GuestCount: 100,
                EventDurationHours: 4m,
                IncludesAlcoholService: false,
                SpaceId: null,
                PackageId: null,
                VendorAddOns: [new PackageAddOnSelectionInput(offeringId, 1)],
                Notes: null));
        blockedSave.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 2027-08-14 is Saturday -> 201 Created
        var allowedSave = await customerClient.PostAsJsonAsync(
            "/api/portal/package-models",
            new SavePackageModelRequest(
                Name: "Saturday Gala",
                EventDate: new DateOnly(2027, 8, 14),
                EventType: "Wedding",
                GuestCount: 100,
                EventDurationHours: 4m,
                IncludesAlcoholService: false,
                SpaceId: null,
                PackageId: null,
                VendorAddOns: [new PackageAddOnSelectionInput(offeringId, 1)],
                Notes: null));
        allowedSave.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task ValidationAndCrossVendorIsolation_AreStrictlyEnforced()
    {
        using var vendorAClient = CreateClient(PlatformHost);
        await RegisterVendorAsync(vendorAClient, "Vendor A Catering", "va@example.test", VendorCategories.Catering);

        using var vendorBClient = CreateClient(PlatformHost);
        await RegisterVendorAsync(vendorBClient, "Vendor B Catering", "vb@example.test", VendorCategories.Catering);

        // Invalid time range (StartTime >= EndTime) -> 400
        var badTimeResp = await vendorAClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/weekly",
            new UpdateVendorWeeklyAvailabilityRequest(
            [
                new VendorWeeklyAvailabilityDayDto(DayOfWeek: 6, IsAvailable: true, StartTime: "18:00", EndTime: "12:00", MaxEventsPerDay: 1)
            ]));
        badTimeResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Invalid MaxEventsPerDay == 0 -> 400
        var badMaxResp = await vendorAClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/weekly",
            new UpdateVendorWeeklyAvailabilityRequest(
            [
                new VendorWeeklyAvailabilityDayDto(DayOfWeek: 6, IsAvailable: true, MaxEventsPerDay: 0)
            ]));
        badMaxResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Vendor A sets blackout date; Vendor B cannot delete it -> 404
        var blackoutDate = new DateOnly(2027, 9, 18);
        var setResp = await vendorAClient.PutAsJsonAsync(
            "/api/marketplace/me/availability/overrides",
            new UpsertVendorAvailabilityOverrideRequest(blackoutDate, VendorAvailabilityOverrideStatuses.Unavailable));
        setResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var crossDeleteResp = await vendorBClient.DeleteAsync("/api/marketplace/me/availability/overrides/2027-09-18");
        crossDeleteResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Vendor A can delete their own override -> 204
        var ownDeleteResp = await vendorAClient.DeleteAsync("/api/marketplace/me/availability/overrides/2027-09-18");
        ownDeleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private async Task<(Guid VenueVendorId, Guid OfferingId)> SeedApprovedVendorOfferingAsync(
        Guid tenantId,
        Guid vendorAccountId,
        string offeringName,
        string category)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var venueVendor = new VenueVendor
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VendorAccountId = vendorAccountId,
            PrimaryCategory = category,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            PhotoUrlsJson = "[]",
            ManagedByVenue = false,
            IsVisibleOnStorefront = true,
            ApprovedAtUtc = FixedUtcNow,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };
        var offering = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VenueVendorId = venueVendor.Id,
            Name = offeringName,
            Description = "Full service add-on.",
            Category = category,
            PricingModel = VendorPricingModels.Flat,
            UnitPriceCents = 85000,
            LeadTimeDays = 0,
            IsVisibleOnStorefront = true,
            IsActive = true,
            SortOrder = 1,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };

        db.VenueVendors.Add(venueVendor);
        db.VendorOfferings.Add(offering);
        await db.SaveChangesAsync();
        return (venueVendor.Id, offering.Id);
    }

    private HttpClient CreateClient(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri($"https://{host}")
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private static async Task<VendorMarketplaceProfileDto> RegisterVendorAsync(
        HttpClient platformClient,
        string businessName,
        string email,
        string category)
    {
        var response = await platformClient.PostAsJsonAsync(
            "/api/marketplace/register",
            new VendorSelfRegisterRequest(
                BusinessName: businessName,
                ContactName: "Vendor Owner",
                Email: email,
                Password: TestPassword,
                PrimaryCategory: category,
                Phone: "(405) 555-0190",
                WebsiteUrl: "https://vendor.example",
                Description: "Event services.",
                Bio: "Experienced team.",
                ServiceAreaCity: "Oklahoma City",
                ServiceAreaState: "OK",
                ServiceAreaZip: "73102",
                ServiceRadiusMiles: 50,
                YearsInBusiness: 5,
                PriceTier: "$$"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var dto = await response.Content.ReadFromJsonAsync<VendorMarketplaceProfileDto>();
        dto.Should().NotBeNull();
        return dto!;
    }

    private static async Task LoginAsync(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, password, RememberMe: false));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
