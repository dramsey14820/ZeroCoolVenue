using System.Net;
using System.Net.Http.Json;
using Bunit;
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
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice77PricingCalculatorUnitTests
{
    [Fact]
    public void Calculate_FlatPricing_ComputesExactCentsAndMinimumFloor()
    {
        var result = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
            PricingModel: VendorPricingModels.Flat,
            UnitPriceCents: 125000,
            Quantity: 1,
            GuestCount: 150,
            DurationHours: 6m,
            MinimumGuestCount: null,
            MinimumChargeCents: null));

        result.SubtotalCents.Should().Be(125000);
        result.MinimumGuestCountApplied.Should().BeFalse();
        result.MinimumChargeApplied.Should().BeFalse();
    }

    [Fact]
    public void Calculate_PerHourPricing_MultipliesDurationAndQuantity()
    {
        var result = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
            PricingModel: VendorPricingModels.PerHour,
            UnitPriceCents: 7500,
            Quantity: 2,
            GuestCount: 120,
            DurationHours: 5.5m,
            MinimumGuestCount: null,
            MinimumChargeCents: 60000));

        // 7500 * 5.5 * 2 = 82500
        result.SubtotalCents.Should().Be(82500);
        result.EffectiveDurationHours.Should().Be(5.5m);
        result.MinimumChargeApplied.Should().BeFalse();
    }

    [Fact]
    public void Calculate_PerGuestPricing_EnforcesMinimumGuestCountAndMinimumCharge()
    {
        // Guest count 30 below minimum 50 => 50 * 4500 = 225000, but minimum charge is 250000 => 250000
        var floorBoth = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
            PricingModel: VendorPricingModels.PerGuest,
            UnitPriceCents: 4500,
            Quantity: 1,
            GuestCount: 30,
            DurationHours: null,
            MinimumGuestCount: 50,
            MinimumChargeCents: 250000));

        floorBoth.EffectiveGuestCount.Should().Be(50);
        floorBoth.MinimumGuestCountApplied.Should().BeTrue();
        floorBoth.MinimumChargeApplied.Should().BeTrue();
        floorBoth.SubtotalCents.Should().Be(250000);

        // Guest count 80 above minimum 50 => 80 * 4500 = 360000 (> 250000)
        var aboveMin = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
            PricingModel: VendorPricingModels.PerGuest,
            UnitPriceCents: 4500,
            Quantity: 1,
            GuestCount: 80,
            DurationHours: null,
            MinimumGuestCount: 50,
            MinimumChargeCents: 250000));

        aboveMin.EffectiveGuestCount.Should().Be(80);
        aboveMin.MinimumGuestCountApplied.Should().BeFalse();
        aboveMin.MinimumChargeApplied.Should().BeFalse();
        aboveMin.SubtotalCents.Should().Be(360000);
    }

    [Fact]
    public void Calculate_QuantityPricing_MultipliesByQuantity()
    {
        var result = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
            PricingModel: VendorPricingModels.Quantity,
            UnitPriceCents: 35000,
            Quantity: 3,
            GuestCount: 200,
            DurationHours: 6m,
            MinimumGuestCount: null,
            MinimumChargeCents: null));

        result.SubtotalCents.Should().Be(105000);
    }
}

public sealed class Slice77VendorOfferingsIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string AdminPassword = "AdminPass123";
    private const string VendorPassword = "VendorPass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;
    private Guid _approvedVendorId;
    private Guid _pendingVendorId;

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
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var now = timeProvider.GetUtcNow();
        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            CreatedAtUtc = now,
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

        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, timeProvider, "admin@oasisgrandhall.com", AdminPassword, "Oasis Admin", AppRoles.VenueAdmin, _oasisTenantId);
        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, timeProvider, "admin@grandviewmanor.example", AdminPassword, "Grandview Admin", AppRoles.VenueAdmin, _grandviewTenantId);

        var vendor1User = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, timeProvider, "caterer@soonercatering.example", VendorPassword, "Jamie Caterer", AppRoles.Vendor, null);
        var vendor2User = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, timeProvider, "bar@pendingbar.example", VendorPassword, "Jordan Pending", AppRoles.Vendor, null);

        var acc1 = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = vendor1User.Id,
            BusinessName = "Sooner Catering Co.",
            ContactName = "Jamie Caterer",
            Email = "caterer@soonercatering.example",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var acc2 = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = vendor2User.Id,
            BusinessName = "Pending Bar Co.",
            ContactName = "Jordan Pending",
            Email = "bar@pendingbar.example",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _approvedVendorId = Guid.NewGuid();
        _pendingVendorId = Guid.NewGuid();

        db.VendorAccounts.AddRange(acc1, acc2);
        db.VenueVendors.AddRange(
            new VenueVendor
            {
                Id = _approvedVendorId,
                TenantId = _oasisTenantId,
                VendorAccountId = acc1.Id,
                PrimaryCategory = VendorCategories.Catering,
                ApprovalStatus = VenueVendorApprovalStatuses.Approved,
                IsVisibleOnStorefront = true,
                ApprovedAtUtc = now,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new VenueVendor
            {
                Id = _pendingVendorId,
                TenantId = _oasisTenantId,
                VendorAccountId = acc2.Id,
                PrimaryCategory = VendorCategories.Bartending,
                ApprovalStatus = VenueVendorApprovalStatuses.PendingSetup,
                IsVisibleOnStorefront = false,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task VendorOfferingCrud_StaysHiddenUntilVenueEnablesVisibilityAndBlocksUnapprovedVendorVisibility()
    {
        // Arrange
        using var adminClient = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com", AdminPassword);
        using var vendor1Client = await CreateSignedInClientAsync(OasisHost, "caterer@soonercatering.example", VendorPassword);
        using var vendor2Client = await CreateSignedInClientAsync(OasisHost, "bar@pendingbar.example", VendorPassword);

        // Act 1: Approved vendor creates a PerGuest offering
        var createResp = await vendor1Client.PostAsJsonAsync(
            "/api/vendor/offerings",
            new UpsertVendorOfferingRequest(
                Name: "Signature Plated Dinner",
                Description: "Three-course plated dinner with service staff.",
                Category: VendorCategories.Catering,
                PricingModel: VendorPricingModels.PerGuest,
                UnitPriceCents: 6500,
                MinimumGuestCount: 50,
                MinimumChargeCents: 300000,
                MaxQuantity: 1,
                LeadTimeDays: 14,
                FinalCountDeadlineDaysBeforeEvent: 10,
                CapacityNote: "Up to 2 events per day"));

        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<VendorOfferingDto>())!;
        created.IsVisibleOnStorefront.Should().BeFalse();
        created.MinimumGuestCount.Should().Be(50);
        created.LeadTimeDays.Should().Be(14);

        // Act 2: Venue admin toggles visibility on for Approved vendor's offering
        var showResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/vendor-offerings/{created.Id}/visibility",
            new SetOfferingVisibilityRequest(true));
        showResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var visible = (await showResp.Content.ReadFromJsonAsync<VendorOfferingDto>())!;
        visible.IsVisibleOnStorefront.Should().BeTrue();

        // Act 3: PendingSetup vendor creates an offering -> admin trying to make it visible gets 409 Conflict
        var pendingCreate = await vendor2Client.PostAsJsonAsync(
            "/api/vendor/offerings",
            new UpsertVendorOfferingRequest(
                Name: "Licensed Bar Package",
                Description: "Full bar setup.",
                Category: VendorCategories.Bartending,
                PricingModel: VendorPricingModels.PerHour,
                UnitPriceCents: 15000,
                MinimumGuestCount: null,
                MinimumChargeCents: 45000,
                MaxQuantity: 4,
                LeadTimeDays: 7,
                FinalCountDeadlineDaysBeforeEvent: null,
                CapacityNote: "1 event per evening"));
        pendingCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var pendingOffering = (await pendingCreate.Content.ReadFromJsonAsync<VendorOfferingDto>())!;

        var blockedShow = await adminClient.PutAsJsonAsync(
            $"/api/admin/vendor-offerings/{pendingOffering.Id}/visibility",
            new SetOfferingVisibilityRequest(true));
        blockedShow.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AdminOnBehalfOfferingCrud_AndCrossVendorCrossVenueIsolation()
    {
        // Arrange
        using var oasisAdmin = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com", AdminPassword);
        using var grandviewAdmin = await CreateSignedInClientAsync(GrandviewHost, "admin@grandviewmanor.example", AdminPassword);
        using var vendor1Client = await CreateSignedInClientAsync(OasisHost, "caterer@soonercatering.example", VendorPassword);
        using var vendor2Client = await CreateSignedInClientAsync(OasisHost, "bar@pendingbar.example", VendorPassword);

        // Act 1: Oasis admin creates an offering on Vendor 1's behalf
        var adminCreate = await oasisAdmin.PostAsJsonAsync(
            $"/api/admin/vendor-offerings/vendor/{_approvedVendorId}?visibleOnStorefront=true",
            new UpsertVendorOfferingRequest(
                Name: "Late-Night Taco Bar",
                Description: "Passed tacos and salsa bar.",
                Category: VendorCategories.Catering,
                PricingModel: VendorPricingModels.PerGuest,
                UnitPriceCents: 1800,
                MinimumGuestCount: 40,
                MinimumChargeCents: null,
                MaxQuantity: 2,
                LeadTimeDays: 7,
                FinalCountDeadlineDaysBeforeEvent: 7,
                CapacityNote: "Up to 3 events per day"));
        adminCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await adminCreate.Content.ReadFromJsonAsync<VendorOfferingDto>())!;
        created.IsVisibleOnStorefront.Should().BeTrue();

        // Vendor 1 sees it in GET /api/vendor/offerings
        var vendor1List = await vendor1Client.GetFromJsonAsync<List<VendorOfferingDto>>("/api/vendor/offerings");
        vendor1List.Should().Contain(o => o.Id == created.Id);

        // Vendor 2 cannot edit or archive Vendor 1's offering (404 NotFound)
        var crossVendorEdit = await vendor2Client.PutAsJsonAsync(
            $"/api/vendor/offerings/{created.Id}",
            new UpsertVendorOfferingRequest(
                Name: "Hijacked",
                Description: "Should fail.",
                Category: VendorCategories.Catering,
                PricingModel: VendorPricingModels.Flat,
                UnitPriceCents: 100,
                MinimumGuestCount: null,
                MinimumChargeCents: null,
                MaxQuantity: null,
                LeadTimeDays: 0,
                FinalCountDeadlineDaysBeforeEvent: null,
                CapacityNote: null));
        crossVendorEdit.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var crossVendorDelete = await vendor2Client.DeleteAsync($"/api/vendor/offerings/{created.Id}");
        crossVendorDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Grandview admin never sees Oasis offerings
        var grandviewOfferings = await grandviewAdmin.GetFromJsonAsync<List<VendorOfferingDto>>("/api/admin/vendor-offerings");
        grandviewOfferings.Should().BeEmpty();

        // Oasis admin archives the offering -> soft deactivated & hidden
        var archiveResp = await oasisAdmin.DeleteAsync($"/api/admin/vendor-offerings/{created.Id}");
        archiveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterArchive = await oasisAdmin.GetFromJsonAsync<List<VendorOfferingDto>>($"/api/admin/vendor-offerings?venueVendorId={_approvedVendorId}");
        afterArchive.Should().Contain(o => o.Id == created.Id && !o.IsActive && !o.IsVisibleOnStorefront);
    }

    [Fact]
    public void LocalizationContentMerger_MergesVendorOfferingTranslationWithEnglishFallback()
    {
        var now = DateTimeOffset.UtcNow;
        var english = new VendorOfferingDto(
            Id: Guid.NewGuid(),
            VenueVendorId: _approvedVendorId,
            VendorDisplayName: "Sooner Catering Co.",
            Name: "Signature Buffet",
            Description: "English buffet description",
            Category: VendorCategories.Catering,
            PricingModel: VendorPricingModels.PerGuest,
            UnitPriceCents: 4500,
            MinimumGuestCount: 50,
            MinimumChargeCents: null,
            MaxQuantity: 1,
            LeadTimeDays: 14,
            FinalCountDeadlineDaysBeforeEvent: 10,
            CapacityNote: "2/day",
            IsVisibleOnStorefront: true,
            IsActive: true,
            SortOrder: 0,
            CreatedAtUtc: now,
            UpdatedAtUtc: now);

        var merged = LocalizationContentMerger.MergeVendorOffering(
            english,
            [new VendorOfferingTranslationPayload(Name: "Buffet Exclusivo", Description: null)]);

        LocalizableEntityTypes.All.Should().Contain(LocalizableEntityTypes.VendorOffering);
        merged.Name.Should().Be("Buffet Exclusivo");
        merged.Description.Should().Be("English buffet description");
    }

    private async Task<HttpClient> CreateSignedInClientAsync(string host, string email, string password)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{host}"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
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
}

public sealed class Slice77VendorOfferingsUiTests : TestContext
{
    [Fact]
    public void VendorOfferingsPortal_RendersOfferingsFormAndReadOnlyVisibilityBadge()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 26, 22, 0, 0, TimeSpan.Zero);
        var offeringService = Substitute.For<IVendorOfferingService>();
        offeringService.GetMyOfferingsAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorOfferingDto>>(
            [
                new VendorOfferingDto(
                    Id: Guid.NewGuid(),
                    VenueVendorId: Guid.NewGuid(),
                    VendorDisplayName: "Sooner Catering Co.",
                    Name: "Signature Plated Dinner",
                    Description: "Three-course plated service",
                    Category: VendorCategories.Catering,
                    PricingModel: VendorPricingModels.PerGuest,
                    UnitPriceCents: 6500,
                    MinimumGuestCount: 50,
                    MinimumChargeCents: 300000,
                    MaxQuantity: 1,
                    LeadTimeDays: 14,
                    FinalCountDeadlineDaysBeforeEvent: 10,
                    CapacityNote: "2 events/day",
                    IsVisibleOnStorefront: false,
                    IsActive: true,
                    SortOrder: 0,
                    CreatedAtUtc: now,
                    UpdatedAtUtc: now)
            ]));
        Services.AddSingleton(offeringService);

        // Act
        var cut = RenderComponent<VendorOfferingsPortal>();

        // Assert
        cut.Find("[data-testid='vendor-offerings-hero']").Should().NotBeNull();
        cut.Markup.Should().Contain("Signature Plated Dinner");
        cut.Markup.Should().Contain("Hidden");
    }

    [Fact]
    public void VenueAdminVendorOfferings_RendersAdminNavOfferingsAndVisibilityControls()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 26, 22, 0, 0, TimeSpan.Zero);
        var vendorId = Guid.NewGuid();
        var vendorMgmt = Substitute.For<IVendorManagementService>();
        vendorMgmt.GetVenueVendorsAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VenueVendorSummaryDto>>(
            [
                new VenueVendorSummaryDto(
                    Id: vendorId,
                    VendorAccountId: Guid.NewGuid(),
                    HasLoginAccount: true,
                    BusinessName: "Sooner Catering Co.",
                    DisplayName: "Sooner Catering Co.",
                    ContactName: "Jamie Chef",
                    Email: "chef@soonercatering.example",
                    Phone: null,
                    WebsiteUrl: null,
                    Description: "Full service catering",
                    EffectiveDescription: "Full service catering",
                    LogoUrl: null,
                    PrimaryCategory: VendorCategories.Catering,
                    ApprovalStatus: VenueVendorApprovalStatuses.Approved,
                    DisplayNameOverride: null,
                    DescriptionOverride: null,
                    PhotoUrls: [],
                    LoadInNotes: null,
                    ManagedByVenue: false,
                    IsVisibleOnStorefront: true,
                    ApprovedAtUtc: now,
                    SuspendedOrRemovedAtUtc: null,
                    CreatedAtUtc: now,
                    UpdatedAtUtc: now,
                    LatestInvite: null)
            ]));

        var offeringService = Substitute.For<IVendorOfferingService>();
        offeringService.GetAdminOfferingsAsync(Arg.Any<Guid?>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorOfferingDto>>(
            [
                new VendorOfferingDto(
                    Id: Guid.NewGuid(),
                    VenueVendorId: vendorId,
                    VendorDisplayName: "Sooner Catering Co.",
                    Name: "Late-Night Taco Bar",
                    Description: "Passed tacos",
                    Category: VendorCategories.Catering,
                    PricingModel: VendorPricingModels.PerGuest,
                    UnitPriceCents: 1800,
                    MinimumGuestCount: 40,
                    MinimumChargeCents: null,
                    MaxQuantity: 2,
                    LeadTimeDays: 7,
                    FinalCountDeadlineDaysBeforeEvent: 7,
                    CapacityNote: "3 events/day",
                    IsVisibleOnStorefront: true,
                    IsActive: true,
                    SortOrder: 0,
                    CreatedAtUtc: now,
                    UpdatedAtUtc: now)
            ]));

        Services.AddSingleton(vendorMgmt);
        Services.AddSingleton(offeringService);

        // Act
        var cut = RenderComponent<VenueAdminVendorOfferings>();

        // Assert
        cut.Find("[data-testid='admin-offerings-hero']").Should().NotBeNull();
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(13);
        cut.Markup.Should().Contain("Late-Night Taco Bar");
        cut.Markup.Should().Contain("Sooner Catering Co.");
    }
}
