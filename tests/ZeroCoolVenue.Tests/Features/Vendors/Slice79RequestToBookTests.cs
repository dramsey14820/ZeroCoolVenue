using System.Net;
using System.Net.Http.Json;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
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

public sealed class Slice79RequestToBookIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";
    private const string StubWebhookSecret = "whsec_stub_slice79_test";

    private SqliteConnection _connection = null!;
    private MutableTimeProvider _timeProvider = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _packageId;
    private Guid _catererOfferingId;
    private Guid _bartenderOfferingId;
    private Guid _substituteBartenderOfferingId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _timeProvider = new MutableTimeProvider(new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero));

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
            Slug = "slice79-pkg",
            Name = "Grand Celebration",
            GuestTierLabel = "Up to 200",
            PriceDisplay = "$3,000",
            PriceCents = 300000,
            IsActive = true
        };
        _packageId = pkg.Id;
        db.EventPackages.Add(pkg);

        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "customer@oasisgrandhall.com", TestPassword, "Alex Host", AppRoles.VenueCustomer, _oasisTenantId);
        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "admin@oasisgrandhall.com", TestPassword, "Oasis Admin", AppRoles.VenueAdmin, _oasisTenantId);
        var catererUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "caterer@okc.example", TestPassword, "Chef One", AppRoles.Vendor, null);
        var barUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "bar1@okc.example", TestPassword, "Bar One", AppRoles.Vendor, null);
        var subBarUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "bar2@okc.example", TestPassword, "Bar Two", AppRoles.Vendor, null);

        var accCat = new VendorAccount { Id = Guid.NewGuid(), UserId = catererUser.Id, BusinessName = "Sooner Catering", ContactName = "Chef One", Email = "caterer@okc.example", CreatedAtUtc = now, UpdatedAtUtc = now };
        var accBar1 = new VendorAccount { Id = Guid.NewGuid(), UserId = barUser.Id, BusinessName = "Red River Bar", ContactName = "Bar One", Email = "bar1@okc.example", CreatedAtUtc = now, UpdatedAtUtc = now };
        var accBar2 = new VendorAccount { Id = Guid.NewGuid(), UserId = subBarUser.Id, BusinessName = "Backup Bar Co", ContactName = "Bar Two", Email = "bar2@okc.example", CreatedAtUtc = now, UpdatedAtUtc = now };
        db.VendorAccounts.AddRange(accCat, accBar1, accBar2);

        var vvCat = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = accCat.Id, PrimaryCategory = VendorCategories.Catering, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        var vvBar1 = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = accBar1.Id, PrimaryCategory = VendorCategories.Bartending, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        var vvBar2 = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = accBar2.Id, PrimaryCategory = VendorCategories.Bartending, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.VenueVendors.AddRange(vvCat, vvBar1, vvBar2);

        var offCat = new VendorOffering { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VenueVendorId = vvCat.Id, Name = "Buffet Dinner", Description = "Buffet", Category = VendorCategories.Catering, PricingModel = VendorPricingModels.Flat, UnitPriceCents = 200000, LeadTimeDays = 5, IsVisibleOnStorefront = true, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        var offBar1 = new VendorOffering { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VenueVendorId = vvBar1.Id, Name = "Main Bar", Description = "Licensed bar", Category = VendorCategories.Bartending, PricingModel = VendorPricingModels.Flat, UnitPriceCents = 100000, LeadTimeDays = 5, IsVisibleOnStorefront = true, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        var offBar2 = new VendorOffering { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VenueVendorId = vvBar2.Id, Name = "Substitute Bar", Description = "Backup licensed bar", Category = VendorCategories.Bartending, PricingModel = VendorPricingModels.Flat, UnitPriceCents = 110000, LeadTimeDays = 5, IsVisibleOnStorefront = true, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        _catererOfferingId = offCat.Id;
        _bartenderOfferingId = offBar1.Id;
        _substituteBartenderOfferingId = offBar2.Id;
        db.VendorOfferings.AddRange(offCat, offBar1, offBar2);

        // Seed an active HardBlock rule requiring Bartending whenever Bartending is part of the event
        db.VenueRequirementRules.Add(new VenueRequirementRule
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            Name = "Alcohol Requires Licensed Bartender",
            TriggerType = RequirementRuleTriggerTypes.CategorySelected,
            TriggerCategory = VendorCategories.Bartending,
            RequirementType = RequirementRuleRequirementTypes.RequireCategory,
            RequiredCategory = VendorCategories.Bartending,
            Severity = RequirementRuleSeverities.HardBlock,
            MinimumQuantity = 1,
            RuleVersion = 1,
            IsActive = true,
            IsSeedTemplate = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task CheckoutWebhookAndIdempotentAccept_NotifiesVendorRecordsChargeAndConfirmsOnce()
    {
        // Arrange
        using var customerClient = await CreateSignedInClientAsync("customer@oasisgrandhall.com");
        using var catererClient = await CreateSignedInClientAsync("caterer@okc.example");

        var session = await CheckoutAndPayAsync(customerClient, new DateOnly(2027, 5, 20), [_catererOfferingId]);
        var legId = session.LineItems!.Single(l => l.VendorLegId.HasValue).VendorLegId!.Value;

        // Verify VendorBookingRequest email & LegCharge ledger entry were created
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var reqNotif = await db.NotificationLogs.IgnoreQueryFilters()
                .FirstOrDefaultAsync(n => n.TemplateType == NotificationTemplates.VendorBookingRequest && n.Recipient == "caterer@okc.example");
            reqNotif.Should().NotBeNull();

            var chargeEntry = await db.SettlementLedgerEntries.IgnoreQueryFilters()
                .SingleOrDefaultAsync(e => e.ReservationVendorLegId == legId && e.EntryType == SettlementEntryTypes.LegCharge);
            chargeEntry.Should().NotBeNull();
            chargeEntry!.AmountCents.Should().Be(200000);
        }

        // Act: Accept twice (idempotency check)
        var accept1Resp = await catererClient.PostAsJsonAsync($"/api/vendor/bookings/{legId}/respond", new VendorLegDecisionRequest(true));
        var accept2Resp = await catererClient.PostAsJsonAsync($"/api/vendor/bookings/{legId}/respond", new VendorLegDecisionRequest(true));
        var conflictingDecline = await catererClient.PostAsJsonAsync($"/api/vendor/bookings/{legId}/respond", new VendorLegDecisionRequest(false));

        // Assert
        accept1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var d1 = (await accept1Resp.Content.ReadFromJsonAsync<VendorLegDecisionResponse>())!;
        d1.LegStatus.Should().Be(VendorLegStatuses.Confirmed);
        d1.AlreadyProcessed.Should().BeFalse();

        accept2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var d2 = (await accept2Resp.Content.ReadFromJsonAsync<VendorLegDecisionResponse>())!;
        d2.LegStatus.Should().Be(VendorLegStatuses.Confirmed);
        d2.AlreadyProcessed.Should().BeTrue();

        conflictingDecline.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task DeclineAnd48hExpiry_RefundInFullFlagNonCompliantAndSupportSubstituteVendor()
    {
        // Arrange
        using var customerClient = await CreateSignedInClientAsync("customer@oasisgrandhall.com");
        using var adminClient = await CreateSignedInClientAsync("admin@oasisgrandhall.com");
        using var barClient = await CreateSignedInClientAsync("bar1@okc.example");

        // Checkout with sole bartender leg
        var session1 = await CheckoutAndPayAsync(customerClient, new DateOnly(2027, 6, 10), [_bartenderOfferingId]);
        var barLegId = session1.LineItems!.Single(l => l.VendorLegId.HasValue).VendorLegId!.Value;

        // Act 1: Bartender declines -> full refund + NonCompliant flag
        var declineResp = await barClient.PostAsJsonAsync($"/api/vendor/bookings/{barLegId}/respond", new VendorLegDecisionRequest(false, "Fully booked"));
        declineResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var declined = (await declineResp.Content.ReadFromJsonAsync<VendorLegDecisionResponse>())!;
        declined.LegStatus.Should().Be(VendorLegStatuses.Declined);
        declined.RefundedCents.Should().Be(100000);
        declined.ReservationComplianceStatus.Should().Be(ReservationComplianceStatuses.NonCompliant);

        // Verify negative LegRefund entry in settlement ledger
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var refundEntry = await db.SettlementLedgerEntries.IgnoreQueryFilters()
                .SingleOrDefaultAsync(e => e.ReservationVendorLegId == barLegId && e.EntryType == SettlementEntryTypes.LegRefund);
            refundEntry.Should().NotBeNull();
            refundEntry!.AmountCents.Should().Be(-100000);
        }

        // Act 2: Venue assigns substitute bartender -> new Pending leg linked via ReplacedByLegId and compliance restored
        var subResp = await adminClient.PostAsJsonAsync(
            $"/api/admin/legs/{barLegId}/substitute",
            new CreateSubstituteLegRequest(_substituteBartenderOfferingId, 1, "Assigned backup bartender"));
        subResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var subLeg = (await subResp.Content.ReadFromJsonAsync<ReservationVendorLegDto>())!;
        subLeg.LegStatus.Should().Be(VendorLegStatuses.PendingVendorConfirmation);

        // Act 3: Second reservation lets 48h hold expire -> auto-expired & refunded
        var session2 = await CheckoutAndPayAsync(customerClient, new DateOnly(2027, 7, 15), [_catererOfferingId]);
        var expLegId = session2.LineItems!.Single(l => l.VendorLegId.HasValue).VendorLegId!.Value;

        _timeProvider.Advance(TimeSpan.FromHours(49));
        var sweepResp = await adminClient.PostAsync("/api/admin/legs/expire-overdue", null);
        sweepResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sweep = (await sweepResp.Content.ReadFromJsonAsync<VendorHoldExpirySweepResult>())!;
        sweep.ExpiredCount.Should().BeGreaterThanOrEqualTo(1);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var expiredLeg = await db.ReservationVendorLegs.IgnoreQueryFilters().SingleAsync(l => l.Id == expLegId);
            expiredLeg.LegStatus.Should().Be(VendorLegStatuses.Expired);
            expiredLeg.RefundedCents.Should().Be(200000);
        }
    }

    [Fact]
    public async Task CustomerCancellation_Applies50PercentTierInside14To30DayWindow()
    {
        // Arrange: Event is 20 days from _timeProvider (2026-12-26 -> 2027-01-15 = 20 days, inside 14-30d = 50% refund)
        using var customerClient = await CreateSignedInClientAsync("customer@oasisgrandhall.com");
        using var catererClient = await CreateSignedInClientAsync("caterer@okc.example");

        var session = await CheckoutAndPayAsync(customerClient, new DateOnly(2027, 1, 15), [_catererOfferingId]);
        var legId = session.LineItems!.Single(l => l.VendorLegId.HasValue).VendorLegId!.Value;
        (await catererClient.PostAsJsonAsync($"/api/vendor/bookings/{legId}/respond", new VendorLegDecisionRequest(true)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Act
        var cancelResp = await customerClient.PostAsJsonAsync(
            $"/api/portal/legs/{legId}/cancel",
            new CustomerCancelLegRequest("Changed menu plans"));

        // Assert: 50% of 200000 = 100000
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = (await cancelResp.Content.ReadFromJsonAsync<VendorLegDecisionResponse>())!;
        cancelled.LegStatus.Should().Be(VendorLegStatuses.Cancelled);
        cancelled.RefundedCents.Should().Be(100000);
    }

    private async Task<CheckoutSessionResponse> CheckoutAndPayAsync(
        HttpClient customerClient,
        DateOnly eventDate,
        IReadOnlyList<Guid> offeringIds)
    {
        var checkoutResp = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentTypes.Deposit,
                null,
                eventDate,
                "Alex Host",
                "customer@oasisgrandhall.com",
                "405-555-0144",
                "Wedding",
                "Grand Celebration",
                true,
                PackageId: _packageId,
                GuestCount: 80,
                EventDurationHours: 5m,
                VendorAddOns: offeringIds.Select(id => new CheckoutVendorAddOnInput(id, 1)).ToList()));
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
                    payment_intent = $"pi_test_{Guid.NewGuid():N}",
                    payment_status = "paid"
                }
            }
        });
        var sig = StripeSignatureVerifier.ComputeHeader(webhookPayload, StubWebhookSecret, _timeProvider.GetUtcNow());
        using var webhookClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"https://{OasisHost}") });
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhooks/stripe")
        {
            Content = new StringContent(webhookPayload, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Stripe-Signature", sig);
        var webhookResp = await webhookClient.SendAsync(req);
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
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword, RememberMe: false));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private sealed class MutableTimeProvider(DateTimeOffset currentUtc) : TimeProvider
    {
        private DateTimeOffset _currentUtc = currentUtc;
        public override DateTimeOffset GetUtcNow() => _currentUtc;
        public void Advance(TimeSpan delta) => _currentUtc = _currentUtc.Add(delta);
    }
}

public sealed class Slice79StripeRefundAndUiTests : TestContext
{
    [Fact]
    public async Task StripePaymentProvider_CreateRefundAsync_SendsPaymentIntentAmountAndIdempotencyKey()
    {
        // Arrange
        string? capturedForm = null;
        string? capturedIdempotency = null;
        var handler = new CaptureRefundHandler((body, idem) =>
        {
            capturedForm = body;
            capturedIdempotency = idem;
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.stripe.com/v1/") };
        var provider = new StripePaymentProvider(httpClient, PaymentProviders.StripeApiKeys, "sk_test_123", "whsec_test_123");

        // Act
        var refund = await provider.CreateRefundAsync(new ProviderRefundRequest("pi_test_123", 100000, "leg-refund-abc"));

        // Assert
        refund.ExternalRefundId.Should().Be("re_test_999");
        refund.AmountCents.Should().Be(100000);
        capturedIdempotency.Should().Be("leg-refund-abc");
        capturedForm.Should().Contain("payment_intent=pi_test_123");
        capturedForm.Should().Contain("amount=100000");
    }

    [Fact]
    public void VendorRequestsPortalAndVendorLegRespond_RenderCleanlyWithBUnit()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        var legId = Guid.NewGuid();
        var catalogService = Substitute.For<IVendorCatalogService>();
        catalogService.GetMyVendorBookingLegsAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorBookingLegDto>>(
            [
                new VendorBookingLegDto(
                    LegId: legId,
                    ReservationId: Guid.NewGuid(),
                    EventDate: new DateOnly(2027, 6, 12),
                    PackageName: "Grand Celebration",
                    GuestCount: 100,
                    EventDurationHours: 5m,
                    OfferingNameSnapshot: "Signature Buffet",
                    CategorySnapshot: VendorCategories.Catering,
                    PricingModelSnapshot: VendorPricingModels.PerGuest,
                    UnitPriceCentsSnapshot: 4500,
                    Quantity: 1,
                    SubtotalCents: 450000,
                    RefundedCents: 0,
                    LegStatus: VendorLegStatuses.PendingVendorConfirmation,
                    DecisionReason: null,
                    HoldExpiresAtUtc: now.AddHours(48),
                    RespondedAtUtc: null,
                    FinalCountDeadlineDate: new DateOnly(2027, 6, 2),
                    CustomerName: null,
                    CustomerEmail: null,
                    CustomerPhone: null,
                    CreatedAtUtc: now)
            ]));

        var bookingService = Substitute.For<IVendorBookingRequestService>();
        bookingService.PreviewLegResponseTokenAsync("tok-123", Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorLegTokenPreviewResponse(
                legId, "Oasis Grand Hall", "Sooner Catering", "Signature Buffet", VendorCategories.Catering,
                new DateOnly(2027, 6, 12), 100, 5m, 1, 450000, VendorLegStatuses.PendingVendorConfirmation, now.AddHours(48))));

        Services.AddSingleton(catalogService);
        Services.AddSingleton(bookingService);

        // Act
        var requestsCut = RenderComponent<VendorRequestsPortal>();
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/vendor/respond?token=tok-123");
        var respondCut = RenderComponent<VendorLegRespond>();

        // Assert
        requestsCut.Find("[data-testid='vendor-requests-hero']").Should().NotBeNull();
        requestsCut.Markup.Should().Contain("Signature Buffet");
        requestsCut.Markup.Should().Contain("Accept Request");

        respondCut.Find("[data-testid='vendor-respond-card']").Should().NotBeNull();
        respondCut.Markup.Should().Contain("Oasis Grand Hall");
        respondCut.Markup.Should().Contain("Accept Booking");
    }

    private sealed class CaptureRefundHandler(Action<string, string?> onRequest) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null ? await request.Content.ReadAsStringAsync(cancellationToken) : string.Empty;
            var idem = request.Headers.TryGetValues("Idempotency-Key", out var vals) ? vals.FirstOrDefault() : null;
            onRequest(body, idem);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"re_test_999","status":"succeeded"}""", Encoding.UTF8, "application/json")
            };
        }
    }
}
