using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Platform;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.Setup;

public sealed class Slice107ProgressFormulaUnitTests
{
    [Fact]
    public void Calculate_WeightsRequiredAndRecommendedEqually_AndExcludesOptionalAndNotAvailableYet()
    {
        var steps = new List<SetupStepEvaluationInput>
        {
            new(SetupStepKeys.VenueBasics, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.StartingDesign, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.PhotosHero, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.PhotosGallery, SetupStepClassifications.Recommended, SetupStepStatuses.Skipped),
            new(SetupStepKeys.PhotosLogo, SetupStepClassifications.Optional, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.Packages, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.AddOns, SetupStepClassifications.Recommended, SetupStepStatuses.NotAvailableYet),
            new(SetupStepKeys.Contract, SetupStepClassifications.Recommended, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.Vendors, SetupStepClassifications.Recommended, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.Languages, SetupStepClassifications.Recommended, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.Payments, SetupStepClassifications.Required, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.ReviewGoLive, SetupStepClassifications.Required, SetupStepStatuses.Blocked)
        };

        var result = SetupProgressCalculator.Calculate(steps, new SelfServeSetupPolicyOptions());

        // 12 total - 1 Optional (photos-logo) - 1 NotAvailableYet (addons) = 10 applicable steps
        // Addressed: 4 Complete + 1 Skipped Recommended = 5 / 10 = 50%
        result.TotalApplicableCount.Should().Be(10);
        result.CompletedApplicableCount.Should().Be(5);
        result.ProgressPercent.Should().Be(50);
        result.CanRequestGoLive.Should().BeFalse();
        result.RequiredRemainingCount.Should().Be(2); // payments + review-go-live
        result.RecommendedRemainingCount.Should().Be(3); // contract, vendors, languages
        result.RecommendedNextStepKey.Should().Be(SetupStepKeys.Payments);
    }

    [Fact]
    public void Calculate_AllowsGoLiveRequest_WhenAllRequiredStepsExceptReviewAreComplete()
    {
        var steps = new List<SetupStepEvaluationInput>
        {
            new(SetupStepKeys.VenueBasics, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.StartingDesign, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.PhotosHero, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.PhotosGallery, SetupStepClassifications.Recommended, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.PhotosLogo, SetupStepClassifications.Optional, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.Packages, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.AddOns, SetupStepClassifications.Recommended, SetupStepStatuses.Skipped),
            new(SetupStepKeys.Contract, SetupStepClassifications.Recommended, SetupStepStatuses.Skipped),
            new(SetupStepKeys.Vendors, SetupStepClassifications.Recommended, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.Languages, SetupStepClassifications.Recommended, SetupStepStatuses.NotStarted),
            new(SetupStepKeys.Payments, SetupStepClassifications.Required, SetupStepStatuses.Complete),
            new(SetupStepKeys.ReviewGoLive, SetupStepClassifications.Required, SetupStepStatuses.NotStarted)
        };

        var result = SetupProgressCalculator.Calculate(steps, new SelfServeSetupPolicyOptions());

        result.CanRequestGoLive.Should().BeTrue();
        result.RequiredRemainingCount.Should().Be(1); // review-go-live itself
        result.RecommendedNextStepKey.Should().Be(SetupStepKeys.ReviewGoLive);
    }
}

public sealed class Slice107SetupChecklistIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string DraftVenueSlug = "cedar-creek-hall";
    private const string DraftVenueHost = "cedar-creek-hall.zerocoolvenue.com";
    private const string OwnerEmail = "owner@cedarcreekhall.com";
    private const string OasisOwnerEmail = "oasis-owner@oasisgrandhall.com";
    private const string TestPassword = "VenueOwnerPass123!";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 28, 17, 0, 0, TimeSpan.Zero);

    private string _sqliteConnectionString = null!;
    private SqliteConnection _keepAliveConnection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _draftTenantId;
    private Guid _oasisTenantId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice107_test_{Guid.NewGuid():N}";
        _sqliteConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _keepAliveConnection = new SqliteConnection(_sqliteConnectionString);
        await _keepAliveConnection.OpenAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.AddDataProtection().UseEphemeralDataProtectionProvider();
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(fixedTime);

                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_sqliteConnectionString));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await db.Database.EnsureCreatedAsync();
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, fixedTime, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, fixedTime, CancellationToken.None);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, fixedTime, CancellationToken.None);
        await SelfServeSetupSeeder.BackfillExistingLiveVenuesAsync(db, fixedTime, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        var oasisOwner = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = OasisOwnerEmail,
            Email = OasisOwnerEmail,
            FullName = "Oasis Owner",
            TenantId = oasis.Id,
            IsActive = true,
            EmailConfirmed = true,
            CreatedAtUtc = FixedUtcNow
        };
        (await userManager.CreateAsync(oasisOwner, TestPassword)).Succeeded.Should().BeTrue();
        (await userManager.AddToRoleAsync(oasisOwner, AppRoles.VenueAdmin)).Succeeded.Should().BeTrue();
        db.UserVenueMemberships.Add(new UserVenueMembership
        {
            Id = Guid.NewGuid(),
            UserId = oasisOwner.Id,
            TenantId = oasis.Id,
            Role = VenueMembershipRoles.Owner,
            IsPrimaryOwner = true,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow,
            UpdatedAtUtc = FixedUtcNow
        });
        await db.SaveChangesAsync();

        // Register a fresh unpublished venue through self-registration
        using var platformClient = CreateClient(PlatformHost);
        var registerResp = await platformClient.PostAsJsonAsync(
            "/api/platform/register-venue",
            new RegisterVenueRequest(
                VenueName: "Cedar Creek Hall",
                Slug: DraftVenueSlug,
                OwnerFullName: "Jordan Owner",
                OwnerEmail: OwnerEmail,
                Password: TestPassword,
                TimeZoneId: "America/Chicago",
                ContactPhone: "405-555-0199",
                ContactEmail: "hello@cedarcreekhall.com",
                AddressLine: "100 Cedar Lane",
                CityStateZip: "Edmond, OK 73003",
                AcceptedTerms: true));
        registerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await registerResp.Content.ReadFromJsonAsync<VenueSelfRegistrationResponse>();
        created.Should().NotBeNull();
        created!.AdminUrl.Should().Be($"https://{DraftVenueHost}/admin/setup");
        _draftTenantId = created.TenantId;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _keepAliveConnection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task LiveDataReversion_DropsProgressAndBlocksGoLive_WhenLastRealPackageDeletedOrStripeDisconnected()
    {
        using var client = CreateClient(DraftVenueHost);
        await SignInAsync(client, OwnerEmail);

        Guid realPackageId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tenant = await db.Tenants.SingleAsync(t => t.Id == _draftTenantId);
            tenant.ThemeJson = "{\"PrimaryColor\":\"#123456\"}";

            db.GalleryMedia.Add(new GalleryMedia
            {
                Id = Guid.NewGuid(),
                TenantId = _draftTenantId,
                Title = "Main Hall Hero",
                Category = "Hero",
                MediaType = "Image",
                StorageProvider = "LocalDisk",
                StorageKey = "tenants/cedar/hero.jpg",
                PublicUrl = "/uploads/cedar/hero.jpg",
                AltText = "Cedar Creek Hall interior",
                SortOrder = 1,
                IsPublished = true,
                IsSample = false,
                MediaSlot = SetupMediaSlots.Hero,
                CreatedAtUtc = FixedUtcNow
            });

            realPackageId = Guid.NewGuid();
            db.EventPackages.Add(new EventPackage
            {
                Id = realPackageId,
                TenantId = _draftTenantId,
                Slug = "full-day-wedding",
                Name = "Full Day Wedding",
                GuestTierLabel = "Up to 200 Guests",
                PriceDisplay = "$4,500",
                PriceCents = 450000,
                SortOrder = 1,
                IsActive = true,
                IsSample = false,
                IsDraft = false
            });

            db.VenueStripeConnections.Add(new VenueStripeConnection
            {
                Id = Guid.NewGuid(),
                TenantId = _draftTenantId,
                StripeAccountId = "acct_cedar_123",
                State = StripeConnectionStates.Connected,
                ChargesEnabled = true,
                PayoutsEnabled = true,
                ConnectedAtUtc = FixedUtcNow,
                UpdatedAtUtc = FixedUtcNow
            });

            await db.SaveChangesAsync();
        }

        var before = await client.GetFromJsonAsync<SetupChecklistSummaryDto>("/api/admin/setup/checklist");
        before.Should().NotBeNull();
        before!.CanRequestGoLive.Should().BeTrue();
        before.Steps.Single(s => s.StepKey == SetupStepKeys.Packages).Status.Should().Be(SetupStepStatuses.Complete);
        before.Steps.Single(s => s.StepKey == SetupStepKeys.Payments).Status.Should().Be(SetupStepStatuses.Complete);
        var progressBefore = before.ProgressPercent;

        // Delete the only real active package -> immediate reversion
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var pkg = await db.EventPackages.IgnoreQueryFilters().SingleAsync(p => p.Id == realPackageId);
            db.EventPackages.Remove(pkg);
            await db.SaveChangesAsync();
        }

        var afterPackageDeleted = await client.GetFromJsonAsync<SetupChecklistSummaryDto>("/api/admin/setup/checklist");
        afterPackageDeleted!.Steps.Single(s => s.StepKey == SetupStepKeys.Packages).Status.Should().Be(SetupStepStatuses.NotStarted);
        afterPackageDeleted.CanRequestGoLive.Should().BeFalse();
        afterPackageDeleted.ProgressPercent.Should().BeLessThan(progressBefore);

        // Disconnect Stripe -> immediate reversion
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var conn = await db.VenueStripeConnections.IgnoreQueryFilters().SingleAsync(c => c.TenantId == _draftTenantId);
            conn.State = StripeConnectionStates.Disconnected;
            conn.ChargesEnabled = false;
            conn.DisconnectedAtUtc = FixedUtcNow;
            await db.SaveChangesAsync();
        }

        var afterStripeDisconnected = await client.GetFromJsonAsync<SetupChecklistSummaryDto>("/api/admin/setup/checklist");
        afterStripeDisconnected!.Steps.Single(s => s.StepKey == SetupStepKeys.Payments).Status.Should().Be(SetupStepStatuses.NotStarted);
        afterStripeDisconnected.CanRequestGoLive.Should().BeFalse();
        afterStripeDisconnected.ProgressPercent.Should().BeLessThan(afterPackageDeleted.ProgressPercent);
    }

    [Fact]
    public async Task SkipAndUnskip_AllowsRecommendedOnly_AndWritesAuditEntry()
    {
        using var client = CreateClient(DraftVenueHost);
        await SignInAsync(client, OwnerEmail);

        // Skipping Recommended step succeeds and records audit entry
        var skipResp = await client.PostAsJsonAsync(
            $"/api/admin/setup/steps/{SetupStepKeys.AddOns}/skip",
            new SkipSetupStepRequest("No extras needed yet"));
        skipResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterSkip = await skipResp.Content.ReadFromJsonAsync<SetupChecklistSummaryDto>();
        afterSkip!.Steps.Single(s => s.StepKey == SetupStepKeys.AddOns).Status.Should().Be(SetupStepStatuses.Skipped);

        // Skipping Required step is rejected with 400
        var requiredSkipResp = await client.PostAsJsonAsync(
            $"/api/admin/setup/steps/{SetupStepKeys.Payments}/skip",
            new SkipSetupStepRequest("Try skip"));
        requiredSkipResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Unskipping restores step status
        var unskipResp = await client.DeleteAsync($"/api/admin/setup/steps/{SetupStepKeys.AddOns}/skip");
        unskipResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterUnskip = await unskipResp.Content.ReadFromJsonAsync<SetupChecklistSummaryDto>();
        afterUnskip!.Steps.Single(s => s.StepKey == SetupStepKeys.AddOns).Status.Should().Be(SetupStepStatuses.NotStarted);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audits = (await db.SetupAuditEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _draftTenantId)
            .ToListAsync())
            .OrderBy(a => a.CreatedAtUtc)
            .ToList();
        audits.Should().Contain(a => a.Action == "StepSkipped" && a.TargetKey == SetupStepKeys.AddOns);
        audits.Should().Contain(a => a.Action == "StepUnskipped" && a.TargetKey == SetupStepKeys.AddOns);
    }

    [Fact]
    public async Task UnpublishedVenueGuard_BlocksPublicStorefrontAndBookingApis_WhileAllowingAuthorizedPreview()
    {
        using var anonClient = CreateClient(DraftVenueHost);

        // Anonymous public routes & APIs (including public customer registration) are blocked
        var homeResp = await anonClient.GetAsync("/");
        homeResp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var homeBody = await homeResp.Content.ReadAsStringAsync();
        homeBody.Should().Contain("Venue Setup in Progress");

        var customerRegResp = await anonClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterCustomerRequest("Anon Visitor", "anon@example.com", TestPassword));
        customerRegResp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        var tourResp = await anonClient.PostAsJsonAsync(
            "/api/tours/book",
            new BookTourRequest(
                TourStartUtc: FixedUtcNow.AddDays(4),
                FullName: "Prospective Client",
                Email: "client@example.com",
                Phone: "405-555-0111",
                EventType: "Wedding",
                PreferredEventDate: null,
                GuestCountRange: "100-150",
                Notes: null));
        tourResp.StatusCode.Should().BeOneOf(HttpStatusCode.ServiceUnavailable, HttpStatusCode.Forbidden);

        var inquiryResp = await anonClient.PostAsJsonAsync(
            "/api/pipeline/inquiries",
            new SubmitInquiryRequest(
                FullName: "Prospective Client",
                Email: "client@example.com",
                Phone: "405-555-0111",
                EventType: "Wedding",
                PreferredEventDate: DateOnly.FromDateTime(FixedUtcNow.AddMonths(3).Date),
                GuestCountRange: "100-150",
                Notes: "Looking for fall dates"));
        inquiryResp.StatusCode.Should().BeOneOf(HttpStatusCode.ServiceUnavailable, HttpStatusCode.Forbidden);

        var checkoutResp = await anonClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: DateOnly.FromDateTime(FixedUtcNow.AddMonths(3).Date),
                FullName: "Prospective Client",
                Email: "client@example.com",
                Phone: "405-555-0111",
                EventType: "Wedding",
                PackageName: null,
                AcceptedNonRefundableTerms: true));
        checkoutResp.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.ServiceUnavailable, HttpStatusCode.Forbidden);

        // Authorized owner preview works cleanly; direct checkout service still rejects unpublished venues
        using var ownerClient = CreateClient(DraftVenueHost);
        await SignInAsync(ownerClient, OwnerEmail);
        var previewResp = await ownerClient.GetAsync("/?preview=true");
        previewResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var ownerCheckoutResp = await ownerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: DateOnly.FromDateTime(FixedUtcNow.AddMonths(3).Date),
                FullName: "Prospective Client",
                Email: "client@example.com",
                Phone: "405-555-0111",
                EventType: "Wedding",
                PackageName: null,
                AcceptedNonRefundableTerms: true));
        ownerCheckoutResp.StatusCode.Should().BeOneOf(HttpStatusCode.ServiceUnavailable, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task FirstTimeDirectPublish_IsBlockedUnderReviewGate_WhileLiveVenuesStayUnaffected()
    {
        using var draftOwnerClient = CreateClient(DraftVenueHost);
        await SignInAsync(draftOwnerClient, OwnerEmail);

        var blockedPublish = await draftOwnerClient.PostAsJsonAsync(
            "/api/admin/site-publishing/publish",
            new PublishSiteDraftRequest("Try bypass"));
        blockedPublish.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Resume info directs draft venue owner to /admin/setup
        var draftResume = await draftOwnerClient.GetFromJsonAsync<SetupResumeInfoDto>("/api/admin/setup/resume");
        draftResume.Should().NotBeNull();
        draftResume!.ShouldLandOnSetup.Should().BeTrue();
        draftResume.NextStepRoute.Should().StartWith("/admin");

        // Existing live venue (Oasis Grand Hall) stays Live and is NOT forced into setup
        using var oasisClient = CreateClient(OasisHost);
        var oasisHome = await oasisClient.GetAsync("/");
        oasisHome.StatusCode.Should().Be(HttpStatusCode.OK);

        await SignInAsync(oasisClient, OasisOwnerEmail);
        var oasisResume = await oasisClient.GetFromJsonAsync<SetupResumeInfoDto>("/api/admin/setup/resume");
        oasisResume.Should().NotBeNull();
        oasisResume!.ShouldLandOnSetup.Should().BeFalse();
        oasisResume.State.Should().Be(SetupProgressStates.Live);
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

    private static async Task SignInAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
