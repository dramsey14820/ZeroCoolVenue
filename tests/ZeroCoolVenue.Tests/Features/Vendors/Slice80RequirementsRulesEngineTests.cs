using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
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

public sealed class Slice80RuleEvaluatorUnitTests
{
    [Fact]
    public void Evaluate_QuantityFormulaDeadlineAndWaiver_ComputesExpectedComplianceStatus()
    {
        var now = DateTimeOffset.UtcNow;
        var vendorId = Guid.NewGuid();
        var secRuleId = Guid.NewGuid();
        var coiRuleId = Guid.NewGuid();
        var eventDate = new DateOnly(2027, 8, 20);

        var rules = new List<VenueRequirementRuleDto>
        {
            new(secRuleId, "Security Ratio", null, RequirementRuleTriggerTypes.CategorySelected, VendorCategories.Bartending, null,
                RequirementRuleRequirementTypes.RequireCategory, VendorCategories.Security, null, null,
                RequirementRuleSeverities.HardBlock, null, QuantityPerGuests: 75, MinimumQuantity: 1, RuleVersion: 1, IsActive: true, IsSeedTemplate: true, now, now),
            new(coiRuleId, "COI Deadline", null, RequirementRuleTriggerTypes.CategorySelected, VendorCategories.Bartending, null,
                RequirementRuleRequirementTypes.RequireDocument, null, VendorDocumentTypes.CertificateOfInsurance, null,
                RequirementRuleSeverities.Deadline, DeadlineDaysBeforeEvent: 14, QuantityPerGuests: null, MinimumQuantity: 1, RuleVersion: 1, IsActive: true, IsSeedTemplate: true, now, now)
        };

        // 160 guests with 1 security officer -> needs 3 (HardBlock unsatisfied) + COI missing (Deadline)
        var eval1 = VenueRequirementRuleEvaluator.Evaluate(
            rules,
            eventDate,
            guestCount: 160,
            includesAlcoholService: true,
            activeLegs: [new CheckoutRuleLegCandidate(vendorId, VendorCategories.Security, 1)]);

        eval1.HasHardBlock.Should().BeTrue();
        eval1.OverallComplianceStatus.Should().Be(ReservationComplianceStatuses.NonCompliant);
        eval1.Items.Single(i => i.RuleId == secRuleId).RequiredQuantity.Should().Be(3);
        eval1.Items.Single(i => i.RuleId == coiRuleId).DeadlineDate.Should().Be(new DateOnly(2027, 8, 6));
        eval1.Items.Single(i => i.RuleId == coiRuleId).IsHardBlocked.Should().BeFalse();

        // 160 guests with 3 security officers and no COI yet -> passes checkout (no hard block), ActionRequired for deadline COI
        var eval2 = VenueRequirementRuleEvaluator.Evaluate(
            rules,
            eventDate,
            guestCount: 160,
            includesAlcoholService: true,
            activeLegs: [new CheckoutRuleLegCandidate(vendorId, VendorCategories.Security, 3)]);

        eval2.HasHardBlock.Should().BeFalse();
        eval2.OverallComplianceStatus.Should().Be(ReservationComplianceStatuses.ActionRequired);

        // With verified COI valid on eventDate -> Compliant
        var eval3 = VenueRequirementRuleEvaluator.Evaluate(
            rules,
            eventDate,
            guestCount: 160,
            includesAlcoholService: true,
            activeLegs: [new CheckoutRuleLegCandidate(vendorId, VendorCategories.Security, 3)],
            verifiedDocuments: [new VerifiedVendorDocumentSnapshot(vendorId, VendorDocumentTypes.CertificateOfInsurance, new DateOnly(2027, 9, 1))]);

        eval3.OverallComplianceStatus.Should().Be(ReservationComplianceStatuses.Compliant);

        // With COI expiring BEFORE eventDate -> still ActionRequired
        var evalExpiredCoi = VenueRequirementRuleEvaluator.Evaluate(
            rules,
            eventDate,
            guestCount: 160,
            includesAlcoholService: true,
            activeLegs: [new CheckoutRuleLegCandidate(vendorId, VendorCategories.Security, 3)],
            verifiedDocuments: [new VerifiedVendorDocumentSnapshot(vendorId, VendorDocumentTypes.CertificateOfInsurance, new DateOnly(2027, 8, 1))]);

        evalExpiredCoi.OverallComplianceStatus.Should().Be(ReservationComplianceStatuses.ActionRequired);
    }
}

public sealed class Slice80RequirementsRulesIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";
    private const string StubWebhookSecret = "whsec_stub_slice80";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _packageId;
    private Guid _bartenderOfferingId;
    private Guid _securityOfferingId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        var fixedNow = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedNow);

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
                    services.AddSingleton<TimeProvider>(timeProvider);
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
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;
        oasis.ContactEmail = "events@oasisgrandhall.com";
        oasis.ProviderConfigJson = """{"Storage":{"Provider":"LocalDisk"},"Notifications":{"EmailProvider":"Stub","SmsProvider":"Stub"},"Payments":{"Provider":"Stub"}}""";

        var pkg = new EventPackage
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            Slug = "slice80-pkg",
            Name = "Grand Celebration",
            GuestTierLabel = "Up to 250",
            PriceDisplay = "$3,000",
            PriceCents = 300000,
            IsActive = true
        };
        _packageId = pkg.Id;
        db.EventPackages.Add(pkg);

        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, timeProvider, "admin@oasisgrandhall.com", TestPassword, "Oasis Admin", AppRoles.VenueAdmin, _oasisTenantId);
        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, timeProvider, "customer@oasisgrandhall.com", TestPassword, "Alex Host", AppRoles.VenueCustomer, _oasisTenantId);
        var barUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, timeProvider, "bar@okc.example", TestPassword, "Bar Lead", AppRoles.Vendor, null);
        var secUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, timeProvider, "sec@okc.example", TestPassword, "Sec Lead", AppRoles.Vendor, null);

        var accBar = new VendorAccount { Id = Guid.NewGuid(), UserId = barUser.Id, BusinessName = "Red River Bar", ContactName = "Bar Lead", Email = "bar@okc.example", CreatedAtUtc = fixedNow, UpdatedAtUtc = fixedNow };
        var accSec = new VendorAccount { Id = Guid.NewGuid(), UserId = secUser.Id, BusinessName = "Sooner Security", ContactName = "Sec Lead", Email = "sec@okc.example", CreatedAtUtc = fixedNow, UpdatedAtUtc = fixedNow };
        db.VendorAccounts.AddRange(accBar, accSec);

        var vvBar = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = accBar.Id, PrimaryCategory = VendorCategories.Bartending, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, CreatedAtUtc = fixedNow, UpdatedAtUtc = fixedNow };
        var vvSec = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = accSec.Id, PrimaryCategory = VendorCategories.Security, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, CreatedAtUtc = fixedNow, UpdatedAtUtc = fixedNow };
        db.VenueVendors.AddRange(vvBar, vvSec);

        var offBar = new VendorOffering { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VenueVendorId = vvBar.Id, Name = "Licensed Bartender", Description = "ABLE licensed", Category = VendorCategories.Bartending, PricingModel = VendorPricingModels.Quantity, UnitPriceCents = 50000, MaxQuantity = 10, LeadTimeDays = 5, IsVisibleOnStorefront = true, IsActive = true, CreatedAtUtc = fixedNow, UpdatedAtUtc = fixedNow };
        var offSec = new VendorOffering { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VenueVendorId = vvSec.Id, Name = "Event Security Officer", Description = "Trained guard", Category = VendorCategories.Security, PricingModel = VendorPricingModels.Quantity, UnitPriceCents = 40000, MaxQuantity = 10, LeadTimeDays = 5, IsVisibleOnStorefront = true, IsActive = true, CreatedAtUtc = fixedNow, UpdatedAtUtc = fixedNow };
        _bartenderOfferingId = offBar.Id;
        _securityOfferingId = offSec.Id;
        db.VendorOfferings.AddRange(offBar, offSec);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task SeedAlcoholTemplate_HardBlocksCheckoutWithoutBartenderAndSecurity_ReevaluatesOnDecline_AndLogsWaiver()
    {
        // Arrange
        using var adminClient = await CreateSignedInClientAsync("admin@oasisgrandhall.com");
        using var customerClient = await CreateSignedInClientAsync("customer@oasisgrandhall.com");
        using var barClient = await CreateSignedInClientAsync("bar@okc.example");

        // Act 1: Seed Oklahoma alcohol template (idempotent)
        var seedResp = await adminClient.PostAsync("/api/admin/vendor-rules/seed-alcohol-template", null);
        seedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rules = (await seedResp.Content.ReadFromJsonAsync<List<VenueRequirementRuleDto>>())!;
        rules.Should().HaveCount(3);
        var bartenderRule = rules.Single(r => r.RequiredCategory == VendorCategories.Bartending);

        // Act 2: Customer attempts checkout with alcohol service and NO bartender/security -> HARD BLOCKED (400)
        var blockedCheckout = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentTypes.Deposit, null, new DateOnly(2027, 9, 10), "Alex Host", "customer@oasisgrandhall.com",
                null, "Wedding", "Grand Celebration", true,
                PackageId: _packageId, GuestCount: 150, EventDurationHours: 5m,
                VendorAddOns: null, IncludesAlcoholService: true));
        blockedCheckout.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act 3: Customer adds 2 bartenders (1/100 for 150 = 2) and 2 security officers (1/75 for 150 = 2) -> SUCCEEDS
        var validCheckout = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentTypes.Deposit, null, new DateOnly(2027, 9, 10), "Alex Host", "customer@oasisgrandhall.com",
                null, "Wedding", "Grand Celebration", true,
                PackageId: _packageId, GuestCount: 150, EventDurationHours: 5m,
                VendorAddOns:
                [
                    new CheckoutVendorAddOnInput(_bartenderOfferingId, 2),
                    new CheckoutVendorAddOnInput(_securityOfferingId, 2)
                ],
                IncludesAlcoholService: true));
        validCheckout.StatusCode.Should().Be(HttpStatusCode.Created);
        var session = (await validCheckout.Content.ReadFromJsonAsync<CheckoutSessionResponse>())!;
        var reservationId = session.ReservationId!.Value;
        var barLegId = session.LineItems!.Single(l => l.Category == VendorCategories.Bartending).VendorLegId!.Value;

        // Verify rule version & acknowledgments persisted on reservation
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var res = await db.EventReservations.IgnoreQueryFilters().SingleAsync(r => r.Id == reservationId);
            res.AcceptedRuleSetVersion.Should().Be(3);
            res.RuleAcknowledgmentsJson.Should().Contain("\"IncludesAlcoholService\":true");
            res.ComplianceStatus.Should().Be(ReservationComplianceStatuses.ActionRequired); // COI deadline pending
        }

        // Act 4: Bartender declines -> reservation re-evaluates to NonCompliant
        var declineResp = await barClient.PostAsJsonAsync($"/api/vendor/bookings/{barLegId}/respond", new VendorLegDecisionRequest(false, "Unavailable"));
        declineResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var declined = (await declineResp.Content.ReadFromJsonAsync<VendorLegDecisionResponse>())!;
        declined.ReservationComplianceStatus.Should().Be(ReservationComplianceStatuses.NonCompliant);

        // Act 5: Venue admin waives the Bartender rule with a logged reason -> Compliance moves out of NonCompliant
        var waiveResp = await adminClient.PostAsJsonAsync(
            $"/api/admin/reservations/{reservationId}/waivers",
            new WaiveRequirementRequest(bartenderRule.Id, "Client switched to dry reception; alcohol service cancelled"));
        waiveResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var report = (await waiveResp.Content.ReadFromJsonAsync<ReservationComplianceReportDto>())!;
        report.Waivers.Should().ContainSingle(w => w.RuleId == bartenderRule.Id && w.WaivedByName == "Oasis Admin");
        report.Evaluation.HasHardBlock.Should().BeFalse();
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

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

public sealed class Slice80VendorRulesUiTests : TestContext
{
    [Fact]
    public void VenueAdminVendorRules_RendersDisclaimerSeedButtonAndRulesList()
    {
        // Arrange
        var now = DateTimeOffset.UtcNow;
        var ruleService = Substitute.For<IVenueRequirementRuleService>();
        ruleService.GetRulesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VenueRequirementRuleDto>>(
            [
                new VenueRequirementRuleDto(
                    Guid.NewGuid(),
                    "Alcohol Service — Licensed Bartender Required",
                    "Tracks venue rules only; does not certify legal compliance.",
                    RequirementRuleTriggerTypes.CategorySelected,
                    VendorCategories.Bartending,
                    null,
                    RequirementRuleRequirementTypes.RequireCategory,
                    VendorCategories.Bartending,
                    null,
                    null,
                    RequirementRuleSeverities.HardBlock,
                    null,
                    100,
                    1,
                    1,
                    true,
                    true,
                    now,
                    now)
            ]));
        Services.AddSingleton(ruleService);

        // Act
        var cut = RenderComponent<VenueAdminVendorRules>();

        // Assert
        cut.Find("[data-testid='admin-rules-hero']").Should().NotBeNull();
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(13);
        cut.Find("[data-testid='rules-legal-disclaimer']").TextContent.Should().Contain("certify legal");
        cut.Find("[data-testid='seed-alcohol-template-btn']").Should().NotBeNull();
        cut.Markup.Should().Contain("Alcohol Service — Licensed Bartender Required");
    }
}
