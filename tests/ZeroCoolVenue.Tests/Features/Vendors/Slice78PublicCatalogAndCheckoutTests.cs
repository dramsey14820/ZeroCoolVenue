using System.Net;
using System.Net.Http.Json;
using System.Text;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice78PublicCatalogAndCheckoutIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;
    private Guid _oasisPackageId;
    private Guid _caterer1OfferingId;
    private Guid _caterer2OfferingId;
    private Guid _bartenderOfferingId;
    private Guid _hiddenOfferingId;
    private Guid _grandviewOfferingId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(fixedTime);
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await db.Database.EnsureCreatedAsync();
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, fixedTime, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, fixedTime, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        var pkg = new EventPackage
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            Slug = "grand-celebration-pkg",
            Name = "Grand Celebration",
            GuestTierLabel = "Up to 250 guests",
            PriceDisplay = "$3,000",
            PriceCents = 300000,
            IsActive = true,
            SortOrder = 1
        };
        _oasisPackageId = pkg.Id;
        db.EventPackages.Add(pkg);

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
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

        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, fixedTime, "customer@oasisgrandhall.com", TestPassword, "Alex Host", AppRoles.VenueCustomer, _oasisTenantId);
        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, fixedTime, "admin@oasisgrandhall.com", TestPassword, "Oasis Admin", AppRoles.VenueAdmin, _oasisTenantId);
        var caterer1User = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, fixedTime, "caterer1@okc.example", TestPassword, "Chef One", AppRoles.Vendor, null);
        var caterer2User = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, fixedTime, "caterer2@okc.example", TestPassword, "Chef Two", AppRoles.Vendor, null);
        var bartenderUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, fixedTime, "bar@okc.example", TestPassword, "Bar Lead", AppRoles.Vendor, null);
        var pendingUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, fixedTime, "pending@okc.example", TestPassword, "Pending Decor", AppRoles.Vendor, null);

        var acc1 = NewAccount(caterer1User.Id, "Prairie Feast Catering", "Chef One", "caterer1@okc.example");
        var acc2 = NewAccount(caterer2User.Id, "Sweet Briar Desserts", "Chef Two", "caterer2@okc.example");
        var acc3 = NewAccount(bartenderUser.Id, "Red River Bartending", "Bar Lead", "bar@okc.example");
        var acc4 = NewAccount(pendingUser.Id, "Unapproved Decor", "Pending Decor", "pending@okc.example");
        db.VendorAccounts.AddRange(acc1, acc2, acc3, acc4);

        var vv1 = NewVenueVendor(_oasisTenantId, acc1.Id, VendorCategories.Catering, VenueVendorApprovalStatuses.Approved, true);
        var vv2 = NewVenueVendor(_oasisTenantId, acc2.Id, VendorCategories.Catering, VenueVendorApprovalStatuses.Approved, true);
        var vv3 = NewVenueVendor(_oasisTenantId, acc3.Id, VendorCategories.Bartending, VenueVendorApprovalStatuses.Approved, true);
        var vvPending = NewVenueVendor(_oasisTenantId, acc4.Id, VendorCategories.Decorating, VenueVendorApprovalStatuses.PendingSetup, false);
        var vvGrandview = NewVenueVendor(_grandviewTenantId, acc1.Id, VendorCategories.Catering, VenueVendorApprovalStatuses.Approved, true);
        db.VenueVendors.AddRange(vv1, vv2, vv3, vvPending, vvGrandview);

        var off1 = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = vv1.Id,
            Name = "Signature Dinner Buffet",
            Description = "Main buffet",
            Category = VendorCategories.Catering,
            PricingModel = VendorPricingModels.PerGuest,
            UnitPriceCents = 4500,
            MinimumGuestCount = 50,
            MinimumChargeCents = 250000,
            LeadTimeDays = 14,
            FinalCountDeadlineDaysBeforeEvent = 10,
            IsVisibleOnStorefront = true,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };
        var off2 = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = vv2.Id,
            Name = "Artisan Dessert Bar",
            Description = "Pastries and coffee",
            Category = VendorCategories.Catering,
            PricingModel = VendorPricingModels.PerGuest,
            UnitPriceCents = 1500,
            MinimumGuestCount = 40,
            LeadTimeDays = 7,
            IsVisibleOnStorefront = true,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };
        var off3 = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = vv3.Id,
            Name = "Licensed Bar Service",
            Description = "Bartenders for full evening",
            Category = VendorCategories.Bartending,
            PricingModel = VendorPricingModels.PerHour,
            UnitPriceCents = 12000,
            MaxQuantity = 3,
            LeadTimeDays = 7,
            IsVisibleOnStorefront = true,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };
        var offHidden = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = vv1.Id,
            Name = "Hidden VIP Menu",
            Description = "Hidden",
            Category = VendorCategories.Catering,
            PricingModel = VendorPricingModels.Flat,
            UnitPriceCents = 100000,
            IsVisibleOnStorefront = false,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };
        var offPending = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = vvPending.Id,
            Name = "Unapproved Florals",
            Description = "Not approved",
            Category = VendorCategories.Decorating,
            PricingModel = VendorPricingModels.Flat,
            UnitPriceCents = 50000,
            IsVisibleOnStorefront = true,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };
        var offGrandview = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _grandviewTenantId,
            VenueVendorId = vvGrandview.Id,
            Name = "Grandview Exclusive Buffet",
            Description = "Other venue only",
            Category = VendorCategories.Catering,
            PricingModel = VendorPricingModels.Flat,
            UnitPriceCents = 200000,
            IsVisibleOnStorefront = true,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };

        _caterer1OfferingId = off1.Id;
        _caterer2OfferingId = off2.Id;
        _bartenderOfferingId = off3.Id;
        _hiddenOfferingId = offHidden.Id;
        _grandviewOfferingId = offGrandview.Id;

        db.VendorOfferings.AddRange(off1, off2, off3, offHidden, offPending, offGrandview);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task PublicCatalog_ReturnsOnlyApprovedVisibleOfferingsForResolvedVenueAndIncludesCancellationPolicy()
    {
        // Arrange
        using var oasisAnon = CreateClient(OasisHost);
        using var grandviewAnon = CreateClient(GrandviewHost);

        // Act
        var oasisCatalog = await oasisAnon.GetFromJsonAsync<PublicVendorCatalogResponse>("/api/vendors/catalog");
        var grandviewCatalog = await grandviewAnon.GetFromJsonAsync<PublicVendorCatalogResponse>("/api/vendors/catalog");

        // Assert
        oasisCatalog.Should().NotBeNull();
        oasisCatalog!.Offerings.Select(o => o.OfferingId)
            .Should().BeEquivalentTo([_caterer1OfferingId, _caterer2OfferingId, _bartenderOfferingId]);
        oasisCatalog.VendorConfirmationHoldHours.Should().Be(48);
        oasisCatalog.CancellationPolicy.FullRefundMinDaysBeforeEvent.Should().Be(30);
        oasisCatalog.CancellationPolicy.PartialRefundPercent.Should().Be(50);

        grandviewCatalog.Should().NotBeNull();
        grandviewCatalog!.Offerings.Should().ContainSingle(o => o.OfferingId == _grandviewOfferingId);
    }

    [Fact]
    public async Task CheckoutWithTwoCaterersAndBartender_CreatesSingleChargeAndThreePendingImmutableLegsWithPrivacyIsolation()
    {
        // Arrange
        using var customerClient = await CreateSignedInClientAsync(OasisHost, "customer@oasisgrandhall.com", TestPassword);
        using var adminClient = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com", TestPassword);
        using var caterer1Client = await CreateSignedInClientAsync(OasisHost, "caterer1@okc.example", TestPassword);
        using var bartenderClient = await CreateSignedInClientAsync(OasisHost, "bar@okc.example", TestPassword);

        var eventDate = new DateOnly(2027, 6, 15);

        // Act: Book package ($3,000) + Caterer 1 (80 * $45 = $3,600) + Caterer 2 (80 * $15 = $1,200) + Bartender (2 * 5h * $120 = $1,200)
        // Total = 300000 + 360000 + 120000 + 120000 = 900000 cents ($9,000.00)
        var checkoutResp = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: eventDate,
                FullName: "Alex Host",
                Email: "customer@oasisgrandhall.com",
                Phone: "405-555-0144",
                EventType: "Wedding",
                PackageName: "Grand Celebration",
                AcceptedNonRefundableTerms: true,
                PackageId: _oasisPackageId,
                GuestCount: 80,
                EventDurationHours: 5m,
                VendorAddOns:
                [
                    new CheckoutVendorAddOnInput(_caterer1OfferingId, Quantity: 1),
                    new CheckoutVendorAddOnInput(_caterer2OfferingId, Quantity: 1),
                    new CheckoutVendorAddOnInput(_bartenderOfferingId, Quantity: 2)
                ]));

        checkoutResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var session = (await checkoutResp.Content.ReadFromJsonAsync<CheckoutSessionResponse>())!;
        session.AmountCents.Should().Be(900000);
        session.LineItems.Should().HaveCount(4);
        session.ReservationId.Should().NotBeNull();

        // Mutate Caterer 1 offering price afterward to prove snapshot immutability
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var offering = await db.VendorOfferings.IgnoreQueryFilters().SingleAsync(o => o.Id == _caterer1OfferingId);
            offering.UnitPriceCents = 9999;
            offering.Name = "Renamed Expensive Buffet";
            await db.SaveChangesAsync();
        }

        // Verify customer & admin leg breakdowns
        var customerLegs = await customerClient.GetFromJsonAsync<List<ReservationVendorLegDto>>($"/api/portal/reservations/{session.ReservationId}/legs");
        var adminLegs = await adminClient.GetFromJsonAsync<List<ReservationVendorLegDto>>($"/api/admin/reservations/{session.ReservationId}/legs");

        customerLegs.Should().HaveCount(3);
        adminLegs.Should().HaveCount(3);
        customerLegs!.Should().OnlyContain(l => l.LegStatus == VendorLegStatuses.PendingVendorConfirmation);
        customerLegs.Should().Contain(l =>
            l.OfferingNameSnapshot == "Signature Dinner Buffet"
            && l.UnitPriceCentsSnapshot == 4500
            && l.SubtotalCents == 360000
            && l.HoldExpiresAtUtc == FixedUtcNow.AddHours(48));

        // Mark bartender leg Confirmed in DB to verify vendor privacy rule (Pending omits customer contact; Confirmed reveals it)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var barLeg = await db.ReservationVendorLegs.IgnoreQueryFilters()
                .SingleAsync(l => l.ReservationId == session.ReservationId && l.VendorOfferingId == _bartenderOfferingId);
            barLeg.LegStatus = VendorLegStatuses.Confirmed;
            await db.SaveChangesAsync();
        }

        var caterer1Bookings = await caterer1Client.GetFromJsonAsync<List<VendorBookingLegDto>>("/api/vendor/bookings");
        var bartenderBookings = await bartenderClient.GetFromJsonAsync<List<VendorBookingLegDto>>("/api/vendor/bookings");

        caterer1Bookings.Should().ContainSingle();
        caterer1Bookings![0].OfferingNameSnapshot.Should().Be("Signature Dinner Buffet");
        caterer1Bookings[0].CustomerEmail.Should().BeNull();
        caterer1Bookings[0].CustomerPhone.Should().BeNull();

        bartenderBookings.Should().ContainSingle();
        bartenderBookings![0].OfferingNameSnapshot.Should().Be("Licensed Bar Service");
        bartenderBookings[0].CustomerName.Should().Be("Alex Host");
        bartenderBookings[0].CustomerEmail.Should().Be("customer@oasisgrandhall.com");
    }

    [Fact]
    public async Task Checkout_EnforcesLeadTimeAndRejectsHiddenOrCrossVenueOfferings()
    {
        // Arrange
        using var customerClient = await CreateSignedInClientAsync(OasisHost, "customer@oasisgrandhall.com", TestPassword);
        var tooSoonDate = new DateOnly(2026, 12, 31); // 5 days from FixedUtcNow; Caterer 1 requires 14 days

        // Act
        var leadTimeFail = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentTypes.Deposit, null, tooSoonDate, "Alex Host", "customer@oasisgrandhall.com",
                null, "Wedding", "Grand Celebration", true,
                PackageId: _oasisPackageId, GuestCount: 60, EventDurationHours: 4m,
                VendorAddOns: [new CheckoutVendorAddOnInput(_caterer1OfferingId, 1)]));

        var hiddenFail = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentTypes.Deposit, null, new DateOnly(2027, 7, 10), "Alex Host", "customer@oasisgrandhall.com",
                null, "Wedding", "Grand Celebration", true,
                PackageId: _oasisPackageId, GuestCount: 60, EventDurationHours: 4m,
                VendorAddOns: [new CheckoutVendorAddOnInput(_hiddenOfferingId, 1)]));

        var crossVenueFail = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentTypes.Deposit, null, new DateOnly(2027, 7, 10), "Alex Host", "customer@oasisgrandhall.com",
                null, "Wedding", "Grand Celebration", true,
                PackageId: _oasisPackageId, GuestCount: 60, EventDurationHours: 4m,
                VendorAddOns: [new CheckoutVendorAddOnInput(_grandviewOfferingId, 1)]));

        // Assert
        leadTimeFail.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        hiddenFail.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        crossVenueFail.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static VendorAccount NewAccount(Guid userId, string business, string contact, string email) =>
        new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            BusinessName = business,
            ContactName = contact,
            Email = email,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };

    private static VenueVendor NewVenueVendor(Guid tenantId, Guid accountId, string category, string status, bool visible) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VendorAccountId = accountId,
            PrimaryCategory = category,
            ApprovalStatus = status,
            IsVisibleOnStorefront = visible,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        };

    private HttpClient CreateClient(string host) =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{host}"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private async Task<HttpClient> CreateSignedInClientAsync(string host, string email, string password)
    {
        var client = CreateClient(host);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password, RememberMe: false));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

public sealed class Slice78StripeAndUiTests : TestContext
{
    [Fact]
    public async Task StripePaymentProvider_EncodesMultipleItemizedLineItemsInSingleCheckoutSession()
    {
        // Arrange
        string? capturedForm = null;
        var handler = new CaptureHttpMessageHandler(body => capturedForm = body);
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.stripe.com/v1/") };
        var provider = new StripePaymentProvider(httpClient, PaymentProviders.StripeApiKeys, "sk_test_123", "whsec_test_123");

        // Act
        var result = await provider.CreateCheckoutSessionAsync(new ProviderCheckoutRequest(
            PaymentType: PaymentTypes.Deposit,
            AmountCents: 660000,
            Currency: "usd",
            Description: "Oasis — Package + Add-ons",
            CustomerEmail: "alex@example.com",
            SuccessUrl: "https://oasisgrandhall.com/payment?status=success",
            CancelUrl: "https://oasisgrandhall.com/payment?status=cancelled",
            Metadata: new Dictionary<string, string> { ["reservation_id"] = "res-1" },
            LineItems:
            [
                new ProviderCheckoutLineItem("Grand Celebration", 300000, 1, "Venue rental"),
                new ProviderCheckoutLineItem("Signature Buffet (Prairie Feast)", 360000, 1, "Catering · 80 guests")
            ]));

        // Assert
        result.ExternalCheckoutId.Should().Be("cs_test_multi_1");
        capturedForm.Should().NotBeNull();
        capturedForm!.Should().Contain("line_items%5B0%5D%5Bprice_data%5D%5Bunit_amount%5D=300000");
        capturedForm.Should().Contain("line_items%5B1%5D%5Bprice_data%5D%5Bunit_amount%5D=360000");
    }

    [Fact]
    public void PaymentPage_WithZeroApprovedVendors_RendersZeroAddOnMarkup()
    {
        // Arrange
        var auth = this.AddTestAuthorization();
        auth.SetAuthorized("customer@oasisgrandhall.com");
        auth.SetPolicies(AppPolicies.RequireTenantAccess);

        var paymentService = Substitute.For<IPaymentService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();
        var catalogService = Substitute.For<IVendorCatalogService>();

        paymentService.GetPublicPolicyAsync(Arg.Any<CancellationToken>())
            .Returns(PaymentResult.Ok(new PublicPaymentPolicyResponse("Oasis Grand Hall", PaymentProviders.Stub, 50000, true, 30, "usd")));
        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "None"));
        catalogService.GetPublicCatalogAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new PublicVendorCatalogResponse("Oasis Grand Hall", 48, PartialFailurePolicies.VenueConfirmedVendorLegsPending, new VendorCancellationPolicyTemplate(), [])));

        Services.AddSingleton(paymentService);
        Services.AddSingleton(storefrontService);
        Services.AddSingleton(catalogService);

        // Act
        var cut = RenderComponent<PaymentPage>();

        // Assert
        cut.FindAll("[data-testid='checkout-vendor-addons']").Should().BeEmpty();
    }

    [Fact]
    public void PaymentPage_WithApprovedVendorOfferings_RendersAddOnPickerAndCancellationPolicy()
    {
        // Arrange
        var auth = this.AddTestAuthorization();
        auth.SetAuthorized("customer@oasisgrandhall.com");
        auth.SetPolicies(AppPolicies.RequireTenantAccess);

        var paymentService = Substitute.For<IPaymentService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();
        var catalogService = Substitute.For<IVendorCatalogService>();

        paymentService.GetPublicPolicyAsync(Arg.Any<CancellationToken>())
            .Returns(PaymentResult.Ok(new PublicPaymentPolicyResponse("Oasis Grand Hall", PaymentProviders.Stub, 50000, true, 30, "usd")));
        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "None"));
        catalogService.GetPublicCatalogAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new PublicVendorCatalogResponse(
                VenueName: "Oasis Grand Hall",
                VendorConfirmationHoldHours: 48,
                PartialFailurePolicy: PartialFailurePolicies.VenueConfirmedVendorLegsPending,
                CancellationPolicy: new VendorCancellationPolicyTemplate(),
                Offerings:
                [
                    new PublicVendorCatalogOfferingDto(
                        OfferingId: Guid.NewGuid(),
                        VenueVendorId: Guid.NewGuid(),
                        VendorDisplayName: "Prairie Feast Catering",
                        VendorDescription: "Oklahoma catering",
                        Name: "Signature Dinner Buffet",
                        Description: "Three-course buffet",
                        Category: VendorCategories.Catering,
                        PricingModel: VendorPricingModels.PerGuest,
                        UnitPriceCents: 4500,
                        MinimumGuestCount: 50,
                        MinimumChargeCents: null,
                        MaxQuantity: 1,
                        LeadTimeDays: 14,
                        FinalCountDeadlineDaysBeforeEvent: 10,
                        CapacityNote: "2/day")
                ])));

        Services.AddSingleton(paymentService);
        Services.AddSingleton(storefrontService);
        Services.AddSingleton(catalogService);

        // Act
        var cut = RenderComponent<PaymentPage>();

        // Assert
        cut.Find("[data-testid='checkout-vendor-addons']").Should().NotBeNull();
        cut.Find("[data-testid='checkout-cancellation-policy']").Should().NotBeNull();
        cut.Markup.Should().Contain("Signature Dinner Buffet");
        cut.Markup.Should().Contain("request-to-book");
        cut.Markup.Should().Contain("50% refund");
    }

    private sealed class CaptureHttpMessageHandler(Action<string> onBody) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;
            onBody(body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"cs_test_multi_1","url":"https://checkout.stripe.com/c/pay/cs_test_multi_1"}""", Encoding.UTF8, "application/json")
            };
        }
    }
}
