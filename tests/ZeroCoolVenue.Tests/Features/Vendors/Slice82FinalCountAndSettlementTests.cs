using System.Net;
using System.Net.Http.Json;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice82SettlementCsvUnitTests
{
    [Fact]
    public void SettlementCsvFormatter_EscapesCommasQuotesAndNeutralizesFormulaInjection()
    {
        var row = new VendorEventSettlementRowDto(
            ReservationId: Guid.NewGuid(),
            EventDate: new DateOnly(2027, 6, 15),
            PackageName: "Grand, \"Gold\" Package",
            CustomerName: "=HYPERLINK(\"http://evil\")",
            VenueVendorId: Guid.NewGuid(),
            VendorName: "+Sooner Catering",
            Category: VendorCategories.Catering,
            CollectedCents: 200000,
            RefundsCents: -50000,
            AdjustmentsCents: 10000,
            NetOwedCents: 160000,
            PaidCents: 160000,
            UnpaidCents: 0,
            IsFullyPaid: true,
            LatestPaymentReference: "CHK-4021",
            LatestPaidAtUtc: new DateTimeOffset(2027, 6, 20, 12, 0, 0, TimeSpan.Zero),
            Entries: []);

        var csv = SettlementCsvFormatter.BuildCsv([row]);

        csv.Should().Contain("EventDate,Package,Customer,Vendor,Category,CollectedUSD,RefundsUSD,AdjustmentsUSD,NetOwedUSD,PaidStatus,PaymentReference,PaidAtUtc");
        csv.Should().Contain("\"'=HYPERLINK(\"\"http://evil\"\")\"");
        csv.Should().Contain("'+Sooner Catering");
        csv.Should().Contain("2000.00,-500.00,100.00,1600.00,Paid,CHK-4021");
    }
}

public sealed class Slice82FinalCountAndSettlementIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";
    private const string StubWebhookSecret = "whsec_stub_slice82_test";

    private SqliteConnection _connection = null!;
    private MutableTimeProvider _timeProvider = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _packageId;
    private Guid _catererVendorId;
    private Guid _catererOfferingId;
    private Guid _securityVendorId;
    private Guid _securityOfferingId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _timeProvider = new MutableTimeProvider(new DateTimeOffset(2027, 5, 1, 12, 0, 0, TimeSpan.Zero));

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Payments:DefaultProvider"] = PaymentProviders.Stub,
                        ["Payments:StubWebhookSecret"] = StubWebhookSecret
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(_timeProvider);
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
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, _timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, _timeProvider, CancellationToken.None);

        var now = _timeProvider.GetUtcNow();
        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;
        oasis.ContactEmail = "events@oasisgrandhall.com";
        oasis.ProviderConfigJson = """{"Storage":{"Provider":"LocalDisk"},"Notifications":{"EmailProvider":"Stub","SmsProvider":"Stub"},"Payments":{"Provider":"Stub"}}""";

        var pkg = new EventPackage
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            Slug = "slice82-pkg",
            Name = "Grand Celebration",
            GuestTierLabel = "Up to 200",
            PriceDisplay = "$3,000",
            PriceCents = 300000,
            IsActive = true
        };
        _packageId = pkg.Id;
        db.EventPackages.Add(pkg);

        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "admin@oasisgrandhall.com", TestPassword, "Oasis Admin", AppRoles.VenueAdmin, _oasisTenantId);
        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "customer@oasisgrandhall.com", TestPassword, "Alex Host", AppRoles.VenueCustomer, _oasisTenantId);
        var catUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "caterer@okc.example", TestPassword, "Chef Taylor", AppRoles.Vendor, null);
        var secUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "security@okc.example", TestPassword, "Guard Lead", AppRoles.Vendor, null);

        var catAcc = new VendorAccount { Id = Guid.NewGuid(), UserId = catUser.Id, BusinessName = "Sooner Catering", ContactName = "Chef Taylor", Email = "caterer@okc.example", Phone = "405-555-1111", CreatedAtUtc = now, UpdatedAtUtc = now };
        var secAcc = new VendorAccount { Id = Guid.NewGuid(), UserId = secUser.Id, BusinessName = "Heartland Security", ContactName = "Guard Lead", Email = "security@okc.example", Phone = "405-555-2222", CreatedAtUtc = now, UpdatedAtUtc = now };
        db.VendorAccounts.AddRange(catAcc, secAcc);

        var vvCat = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = catAcc.Id, PrimaryCategory = VendorCategories.Catering, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, LoadInNotes = "Use north service dock 2h prior", CreatedAtUtc = now, UpdatedAtUtc = now };
        var vvSec = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = secAcc.Id, PrimaryCategory = VendorCategories.Security, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, LoadInNotes = "Check in at front lobby", CreatedAtUtc = now, UpdatedAtUtc = now };
        _catererVendorId = vvCat.Id;
        _securityVendorId = vvSec.Id;
        db.VenueVendors.AddRange(vvCat, vvSec);

        // Per-guest catering: $45/guest, minimum 60 guests, deadline T-14 days
        var offCat = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = vvCat.Id,
            Name = "Plated Dinner",
            Description = "Per-guest plated dinner",
            Category = VendorCategories.Catering,
            PricingModel = VendorPricingModels.PerGuest,
            UnitPriceCents = 4500,
            MinimumGuestCount = 60,
            FinalCountDeadlineDaysBeforeEvent = 14,
            LeadTimeDays = 5,
            IsVisibleOnStorefront = true,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var offSec = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = vvSec.Id,
            Name = "Event Security Officer",
            Description = "Uniformed officer",
            Category = VendorCategories.Security,
            PricingModel = VendorPricingModels.Quantity,
            UnitPriceCents = 50000,
            MaxQuantity = 10,
            LeadTimeDays = 5,
            IsVisibleOnStorefront = true,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _catererOfferingId = offCat.Id;
        _securityOfferingId = offSec.Id;
        db.VendorOfferings.AddRange(offCat, offSec);

        // Verified COI on Sooner Catering valid through 2027-12-31
        db.VendorDocuments.Add(new VendorDocument
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = vvCat.Id,
            DocumentType = VendorDocumentTypes.CertificateOfInsurance,
            CredentialScope = VendorCredentialScopes.Company,
            OriginalFileName = "coi.pdf",
            ContentType = "application/pdf",
            StorageKey = "test/coi.pdf",
            ExpiresOn = new DateOnly(2027, 12, 31),
            VerificationStatus = VendorDocumentStatuses.Verified,
            UploadedAtUtc = now,
            VerifiedAtUtc = now
        });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task PerGuestFinalCount_AdjustsUpAndDownRespectingMinimumsAndEnforcesDeadline()
    {
        using var customerClient = await CreateSignedInClientAsync("customer@oasisgrandhall.com");

        // Event date 2027-06-15 -> T-14 deadline is 2027-06-01; today is 2027-05-01
        var eventDate = new DateOnly(2027, 6, 15);
        var session = await CheckoutAndPayAsync(customerClient, eventDate, guestCount: 100, [new CheckoutVendorAddOnInput(_catererOfferingId, 1)]);
        var reservationId = session.ReservationId!.Value;

        // 1. Upward adjustment: 100 -> 120 (+$900 = +90000 cents) -> returns Stripe balance checkout link
        var upResp = await customerClient.PostAsJsonAsync(
            $"/api/portal/reservations/{reservationId}/final-count",
            new UpdateFinalGuestCountRequest(120, "Added 20 guests"));
        upResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var up = (await upResp.Content.ReadFromJsonAsync<FinalCountAdjustmentResponse>())!;
        up.NetDeltaCents.Should().Be(90000);
        up.AdditionalBalanceDueCents.Should().Be(90000);
        up.BalanceCheckoutUrl.Should().NotBeNullOrWhiteSpace();
        up.AdjustedLegs.Should().ContainSingle(l => l.OldSubtotalCents == 450000 && l.NewSubtotalCents == 540000 && l.EffectiveGuestCount == 120);

        // 2. Downward adjustment below minimum: 120 -> 50 -> minimum 60 enforced ($2,700) -> refund $2,700 (270000 cents)
        var downResp = await customerClient.PostAsJsonAsync(
            $"/api/portal/reservations/{reservationId}/final-count",
            new UpdateFinalGuestCountRequest(50, "Reduced guest list"));
        downResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var down = (await downResp.Content.ReadFromJsonAsync<FinalCountAdjustmentResponse>())!;
        down.NetDeltaCents.Should().Be(-270000);
        down.TotalRefundedCents.Should().Be(270000);
        down.AdjustedLegs.Should().ContainSingle(l => l.EffectiveGuestCount == 60 && l.NewSubtotalCents == 270000 && !string.IsNullOrWhiteSpace(l.ExternalRefundId));

        // 3. Advance past deadline (2027-06-02) -> customer adjustment rejected 409 Conflict
        _timeProvider.Advance(TimeSpan.FromDays(32));
        using var customerAfter = await CreateSignedInClientAsync("customer@oasisgrandhall.com");
        var lateResp = await customerAfter.PostAsJsonAsync(
            $"/api/portal/reservations/{reservationId}/final-count",
            new UpdateFinalGuestCountRequest(80));
        lateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task SettlementLedgerReflectsDeclineRefundPersistsPaidMarkingExportsCsvAndBuildsEventDayRoster()
    {
        using var customerClient = await CreateSignedInClientAsync("customer@oasisgrandhall.com");
        using var catClient = await CreateSignedInClientAsync("caterer@okc.example");
        using var secClient = await CreateSignedInClientAsync("security@okc.example");
        using var adminClient = await CreateSignedInClientAsync("admin@oasisgrandhall.com");

        var eventDate = new DateOnly(2027, 6, 20);
        var session = await CheckoutAndPayAsync(
            customerClient,
            eventDate,
            guestCount: 80,
            [new CheckoutVendorAddOnInput(_catererOfferingId, 1), new CheckoutVendorAddOnInput(_securityOfferingId, 2)]);

        var reservationId = session.ReservationId!.Value;
        var catLegId = session.LineItems!.Single(l => l.Category == VendorCategories.Catering).VendorLegId!.Value;
        var secLegId = session.LineItems!.Single(l => l.Category == VendorCategories.Security).VendorLegId!.Value;

        // Caterer accepts ($3,600); Security declines (-$1,000 refund)
        (await catClient.PostAsJsonAsync($"/api/vendor/bookings/{catLegId}/respond", new VendorLegDecisionRequest(true))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await secClient.PostAsJsonAsync($"/api/vendor/bookings/{secLegId}/respond", new VendorLegDecisionRequest(false, "Unavailable"))).StatusCode.Should().Be(HttpStatusCode.OK);

        // Mark caterer paid offline with check reference
        var markResp = await adminClient.PostAsJsonAsync(
            "/api/admin/vendors/settlement/mark-paid",
            new MarkSettlementPaidRequest(reservationId, _catererVendorId, IsPaid: true, PaymentReference: "CHK-8841"));
        markResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Fetch settlement summary -> verify persisted paid marking & zero net owed for declined security
        var summaryResp = await adminClient.GetAsync($"/api/admin/vendors/settlement?reservationId={reservationId}");
        summaryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var summary = (await summaryResp.Content.ReadFromJsonAsync<SettlementSummaryResponse>())!;

        var catRow = summary.Rows.Single(r => r.VenueVendorId == _catererVendorId);
        catRow.CollectedCents.Should().Be(360000);
        catRow.NetOwedCents.Should().Be(360000);
        catRow.IsFullyPaid.Should().BeTrue();
        catRow.LatestPaymentReference.Should().Be("CHK-8841");

        var secRow = summary.Rows.Single(r => r.VenueVendorId == _securityVendorId);
        secRow.CollectedCents.Should().Be(100000);
        secRow.RefundsCents.Should().Be(-100000);
        secRow.NetOwedCents.Should().Be(0);

        // Export CSV -> contains both rows & exact net owed totals
        var csvResp = await adminClient.GetAsync($"/api/admin/vendors/settlement/export.csv?reservationId={reservationId}");
        csvResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var csv = await csvResp.Content.ReadAsStringAsync();
        csv.Should().Contain("Sooner Catering").And.Contain("3600.00,Paid,CHK-8841");
        csv.Should().Contain("Heartland Security").And.Contain("1000.00,-1000.00,0.00,0.00");

        // Event-day vendor roster includes confirmed caterer with load-in notes & verified COI (excludes declined security)
        var rosterResp = await adminClient.GetAsync($"/api/admin/vendors/roster/event-day?reservationId={reservationId}");
        rosterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rosters = (await rosterResp.Content.ReadFromJsonAsync<List<EventDayRosterDto>>())!;
        rosters.Should().ContainSingle();
        rosters[0].Vendors.Should().ContainSingle(v =>
            v.VendorName == "Sooner Catering"
            && v.LoadInNotes == "Use north service dock 2h prior"
            && v.ContactPhone == "405-555-1111"
            && !v.HasComplianceIssues);
    }

    private async Task<CheckoutSessionResponse> CheckoutAndPayAsync(
        HttpClient customerClient,
        DateOnly eventDate,
        int guestCount,
        IReadOnlyList<CheckoutVendorAddOnInput> addOns)
    {
        var checkoutResp = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                ReservationId: null,
                PaymentType: PaymentTypes.Deposit,
                FullName: "Alex Host",
                Email: "customer@oasisgrandhall.com",
                Phone: "405-555-0199",
                EventDate: eventDate,
                EventType: "Wedding",
                PackageName: "Grand Celebration",
                AcceptedNonRefundableTerms: true,
                PackageId: _packageId,
                GuestCount: guestCount,
                EventDurationHours: 5m,
                VendorAddOns: addOns));
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var session = (await checkoutResp.Content.ReadFromJsonAsync<CheckoutSessionResponse>())!;

        var webhookPayload = System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "checkout.session.completed",
            data = new
            {
                @object = new
                {
                    id = session.ExternalCheckoutId,
                    payment_intent = $"pi_{Guid.NewGuid():N}",
                    payment_status = "paid"
                }
            }
        });

        var sig = StripeSignatureVerifier.ComputeHeader(webhookPayload, StubWebhookSecret, _timeProvider.GetUtcNow());
        using var webhookReq = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhooks/stripe");
        webhookReq.Headers.Add("Stripe-Signature", sig);
        webhookReq.Content = new StringContent(webhookPayload, Encoding.UTF8, "application/json");
        var webhookResp = await customerClient.SendAsync(webhookReq);
        webhookResp.StatusCode.Should().Be(HttpStatusCode.OK);

        return session;
    }

    private async Task<HttpClient> CreateSignedInClientAsync(string email)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{OasisHost}"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword, false));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}

public sealed class Slice82SettlementUiTests : TestContext
{
    [Fact]
    public void VenueAdminVendorSettlement_RendersAdminNavRecordsOnlyNoticeLedgerAndRoster()
    {
        var mockService = Substitute.For<IVendorSettlementService>();
        mockService.GetSettlementSummaryAsync(null, null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new SettlementSummaryResponse(
                TotalCollectedCents: 360000,
                TotalRefundsCents: -100000,
                TotalAdjustmentsCents: 0,
                TotalNetOwedCents: 260000,
                TotalPaidCents: 0,
                TotalUnpaidCents: 260000,
                Rows:
                [
                    new VendorEventSettlementRowDto(
                        Guid.NewGuid(), new DateOnly(2027, 6, 20), "Grand Celebration", "Alex Host",
                        Guid.NewGuid(), "Sooner Catering", VendorCategories.Catering,
                        360000, 0, 0, 360000, 0, 360000, false, null, null, [])
                ])));
        mockService.GetEventDayRostersAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<EventDayRosterDto>>(
            [
                new EventDayRosterDto(
                    Guid.NewGuid(), new DateOnly(2027, 6, 20), "Grand Celebration", "Alex Host", 80, 5m,
                    ReservationComplianceStatuses.Compliant,
                    [
                        new EventDayVendorRosterItemDto(
                            Guid.NewGuid(), Guid.NewGuid(), "Sooner Catering", VendorCategories.Catering,
                            "Chef Taylor", "caterer@okc.example", "405-555-1111", "Plated Dinner", 1, 80, 5m,
                            VendorLegStatuses.Confirmed, "North dock", null, null, null, "1 document type(s) verified", false)
                    ])
            ]));

        Services.AddSingleton(mockService);

        var cut = RenderComponent<VenueAdminVendorSettlement>();

        cut.FindAll("[data-testid='venue-admin-nav'] a").Should().HaveCount(13);
        cut.Find("[data-testid='settlement-records-only-notice']").TextContent
            .Should().Contain("Merchant of Record")
            .And.Contain("never holds");
        cut.Find("[data-testid='export-settlement-csv-link']").GetAttribute("href")
            .Should().Be("/api/admin/vendors/settlement/export.csv");
        cut.Find("[data-testid='settlement-ledger-section']").TextContent.Should().Contain("Sooner Catering");
        cut.Find("[data-testid='event-day-roster-section']").TextContent.Should().Contain("North dock");
    }
}
