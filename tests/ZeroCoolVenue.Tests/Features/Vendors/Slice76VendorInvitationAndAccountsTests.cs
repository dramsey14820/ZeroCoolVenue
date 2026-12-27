using System.Net;
using System.Net.Http.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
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
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice76VendorInvitationAndAccountsIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string AdminPassword = "AdminPass123";
    private const string VendorPassword = "VendorPass123";

    private SqliteConnection _connection = null!;
    private MutableTimeProvider _timeProvider = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _timeProvider = new MutableTimeProvider(new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero));

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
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

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            ContactEmail = "events@grandviewmanor.example",
            CreatedAtUtc = _timeProvider.GetUtcNow(),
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

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _timeProvider,
            "admin@oasisgrandhall.com",
            AdminPassword,
            "Oasis Admin",
            AppRoles.VenueAdmin,
            _oasisTenantId);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _timeProvider,
            "admin@grandviewmanor.example",
            AdminPassword,
            "Grandview Admin",
            AppRoles.VenueAdmin,
            _grandviewTenantId);
    }

    [Fact]
    public async Task InviteAcceptApproveFlow_CreatesSingleUseInviteAndStaysHiddenUntilVenueApproves()
    {
        // Arrange
        using var adminClient = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com", AdminPassword);
        using var vendorClient = CreateClient(OasisHost);

        // Act 1: Venue invites vendor
        var inviteResp = await adminClient.PostAsJsonAsync(
            "/api/admin/vendors/invite",
            new InviteVendorRequest("Sooner Catering", VendorCategories.Catering, "chef@soonercatering.example", ExpiryDays: 7));

        inviteResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var invite = await inviteResp.Content.ReadFromJsonAsync<InviteVendorResponse>();
        invite.Should().NotBeNull();
        invite!.InviteUrl.Should().StartWith("/vendor/invite?token=");
        var rawToken = ExtractToken(invite.InviteUrl);

        // Verify token is stored only as a hash and notification was logged
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var inviteRow = await db.VendorInvites.IgnoreQueryFilters().SingleAsync(i => i.Id == invite.InviteId);
            inviteRow.TokenHash.Should().NotBe(rawToken);
            inviteRow.TokenHash.Length.Should().Be(64);

            var notif = await db.NotificationLogs.IgnoreQueryFilters()
                .FirstOrDefaultAsync(n => n.TenantId == _oasisTenantId && n.TemplateType == NotificationTemplates.VendorInvite);
            notif.Should().NotBeNull();
            notif!.Recipient.Should().Be("chef@soonercatering.example");
        }

        // Act 2: Vendor previews and accepts invite
        var previewResp = await vendorClient.GetAsync($"/api/vendors/invites/preview?token={Uri.EscapeDataString(rawToken)}");
        previewResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var preview = await previewResp.Content.ReadFromJsonAsync<InvitePreviewResponse>();
        preview.Should().NotBeNull();
        preview!.AccountAlreadyExists.Should().BeFalse();
        preview.VenueName.Should().Be("Oasis Grand Hall");

        var acceptResp = await vendorClient.PostAsJsonAsync(
            "/api/vendors/invites/accept",
            new AcceptVendorInviteRequest(
                Token: rawToken,
                Password: VendorPassword,
                BusinessName: "Sooner Catering Co.",
                ContactName: "Jamie Chef",
                Phone: "405-555-0100",
                WebsiteUrl: "https://soonercatering.example",
                Description: "Full-service wedding and corporate catering."));

        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var accepted = await acceptResp.Content.ReadFromJsonAsync<AcceptVendorInviteResponse>();
        accepted.Should().NotBeNull();
        accepted!.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.PendingSetup);
        accepted.RedirectPath.Should().Be("/vendor");

        // Single-use check: second preview/accept must fail with 409 Conflict
        var reusePreview = await vendorClient.GetAsync($"/api/vendors/invites/preview?token={Uri.EscapeDataString(rawToken)}");
        reusePreview.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Before venue approval, vendor is PendingSetup and not visible on storefront
        var beforeApprove = await adminClient.GetFromJsonAsync<VenueVendorSummaryDto>($"/api/admin/vendors/{invite.VenueVendorId}");
        beforeApprove.Should().NotBeNull();
        beforeApprove!.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.PendingSetup);
        beforeApprove.IsVisibleOnStorefront.Should().BeFalse();
        beforeApprove.HasLoginAccount.Should().BeTrue();

        // Act 3: Venue approves vendor
        var approveResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/vendors/{invite.VenueVendorId}/status",
            new SetVendorApprovalStatusRequest(VenueVendorApprovalStatuses.Approved));

        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await approveResp.Content.ReadFromJsonAsync<VenueVendorSummaryDto>();
        approved.Should().NotBeNull();
        approved!.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.Approved);
        approved.IsVisibleOnStorefront.Should().BeTrue();
        approved.ApprovedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task ExpiredAndRevokedInvites_AreRejectedAndCreateNoAccounts()
    {
        // Arrange
        using var adminClient = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com", AdminPassword);
        using var anonClient = CreateClient(OasisHost);

        var invite1Resp = await adminClient.PostAsJsonAsync(
            "/api/admin/vendors/invite",
            new InviteVendorRequest("Expired Decor", VendorCategories.Decorating, "expired@decor.example", ExpiryDays: 1));
        var invite1 = (await invite1Resp.Content.ReadFromJsonAsync<InviteVendorResponse>())!;
        var token1 = ExtractToken(invite1.InviteUrl);

        var invite2Resp = await adminClient.PostAsJsonAsync(
            "/api/admin/vendors/invite",
            new InviteVendorRequest("Revoked Security", VendorCategories.Security, "revoked@security.example", ExpiryDays: 7));
        var invite2 = (await invite2Resp.Content.ReadFromJsonAsync<InviteVendorResponse>())!;
        var token2 = ExtractToken(invite2.InviteUrl);

        // Revoke invite 2 immediately
        var revokeResp = await adminClient.PostAsync($"/api/admin/vendors/invites/{invite2.InviteId}/revoke", null);
        revokeResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Advance clock past invite 1's 1-day expiry
        _timeProvider.Advance(TimeSpan.FromDays(2));

        // Act
        var expiredPreview = await anonClient.GetAsync($"/api/vendors/invites/preview?token={Uri.EscapeDataString(token1)}");
        var revokedAccept = await anonClient.PostAsJsonAsync(
            "/api/vendors/invites/accept",
            new AcceptVendorInviteRequest(token2, VendorPassword, "Revoked Security", "Sam Guard", null, null, null));

        // Assert
        expiredPreview.StatusCode.Should().Be(HttpStatusCode.Gone);
        revokedAccept.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await userManager.FindByEmailAsync("expired@decor.example")).Should().BeNull();
        (await userManager.FindByEmailAsync("revoked@security.example")).Should().BeNull();
    }

    [Fact]
    public async Task ExistingVendorApprovedAtVenueA_CanAcceptInviteAtVenueBIndependentlyWithoutCrossVenueLeakage()
    {
        // Arrange: Invite, accept, and approve vendor at Oasis (Venue A)
        using var oasisAdmin = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com", AdminPassword);
        using var grandviewAdmin = await CreateSignedInClientAsync(GrandviewHost, "admin@grandviewmanor.example", AdminPassword);
        using var vendorAtOasis = CreateClient(OasisHost);
        using var vendorAtGrandview = CreateClient(GrandviewHost);

        var inviteA = (await (await oasisAdmin.PostAsJsonAsync(
            "/api/admin/vendors/invite",
            new InviteVendorRequest("Red River Bar", VendorCategories.Bartending, "bar@redriver.example", 7)))
            .Content.ReadFromJsonAsync<InviteVendorResponse>())!;

        var acceptA = await vendorAtOasis.PostAsJsonAsync(
            "/api/vendors/invites/accept",
            new AcceptVendorInviteRequest(
                ExtractToken(inviteA.InviteUrl),
                VendorPassword,
                "Red River Bartending",
                "Jordan Pour",
                "405-555-0199",
                null,
                "Licensed bar team"));
        acceptA.StatusCode.Should().Be(HttpStatusCode.OK);

        await oasisAdmin.PutAsJsonAsync(
            $"/api/admin/vendors/{inviteA.VenueVendorId}/status",
            new SetVendorApprovalStatusRequest(VenueVendorApprovalStatuses.Approved));

        // Act: Venue B invites the SAME email
        var inviteB = (await (await grandviewAdmin.PostAsJsonAsync(
            "/api/admin/vendors/invite",
            new InviteVendorRequest("Red River Bar", VendorCategories.Bartending, "bar@redriver.example", 7)))
            .Content.ReadFromJsonAsync<InviteVendorResponse>())!;

        // Venue B preview detects existing vendor account
        var previewB = await vendorAtGrandview.GetFromJsonAsync<InvitePreviewResponse>(
            $"/api/vendors/invites/preview?token={Uri.EscapeDataString(ExtractToken(inviteB.InviteUrl))}");
        previewB.Should().NotBeNull();
        previewB!.AccountAlreadyExists.Should().BeTrue();

        // Wrong password fails
        var badPasswordAccept = await vendorAtGrandview.PostAsJsonAsync(
            "/api/vendors/invites/accept",
            new AcceptVendorInviteRequest(ExtractToken(inviteB.InviteUrl), "WrongPass999", "Red River Bartending", "Jordan Pour", null, null, null));
        badPasswordAccept.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Correct password links existing VendorAccount to Venue B in PendingSetup
        var acceptB = await vendorAtGrandview.PostAsJsonAsync(
            "/api/vendors/invites/accept",
            new AcceptVendorInviteRequest(ExtractToken(inviteB.InviteUrl), VendorPassword, "Red River Bartending", "Jordan Pour", null, null, null));
        acceptB.StatusCode.Should().Be(HttpStatusCode.OK);

        // Assert independent venue state
        var oasisList = await oasisAdmin.GetFromJsonAsync<List<VenueVendorSummaryDto>>("/api/admin/vendors");
        var grandviewList = await grandviewAdmin.GetFromJsonAsync<List<VenueVendorSummaryDto>>("/api/admin/vendors");

        oasisList.Should().ContainSingle(v => v.Id == inviteA.VenueVendorId && v.ApprovalStatus == VenueVendorApprovalStatuses.Approved);
        grandviewList.Should().ContainSingle(v => v.Id == inviteB.VenueVendorId && v.ApprovalStatus == VenueVendorApprovalStatuses.PendingSetup && !v.IsVisibleOnStorefront);
        oasisList![0].VendorAccountId.Should().Be(grandviewList![0].VendorAccountId);
    }

    [Fact]
    public async Task VenueManagedVendorAndRemoval_SupportsEditOnBehalfAndPreservesExistingOrderLegs()
    {
        // Arrange
        using var oasisAdmin = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com", AdminPassword);

        // Act 1: Create venue-managed vendor without login
        var createResp = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/vendors/managed",
            new CreateVenueManagedVendorRequest(
                BusinessName: "Heritage Chair Covers",
                ContactName: "Dana Rentals",
                Email: "dana@heritagechairs.example",
                PrimaryCategory: VendorCategories.Rentals,
                Phone: "405-555-0122",
                WebsiteUrl: null,
                Description: "Custom sashes and chiavari chairs",
                LoadInNotes: "Use south dock before 2 PM",
                PhotoUrls: ["/uploads/chairs.jpg"],
                ApproveImmediately: true));

        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<VenueVendorSummaryDto>())!;
        created.ManagedByVenue.Should().BeTrue();
        created.HasLoginAccount.Should().BeFalse();
        created.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.Approved);
        created.IsVisibleOnStorefront.Should().BeTrue();

        // Seed an existing ReservationVendorLeg referencing this vendor
        Guid legId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = _timeProvider.GetUtcNow();
            var lead = new Lead
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                FullName = "Existing Bride",
                Email = "bride@example.com",
                Source = LeadSources.Inquiry,
                Status = LeadStatuses.Booked,
                CreatedAtUtc = now
            };
            var res = new EventReservation
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                LeadId = lead.Id,
                EventDate = new DateOnly(2027, 8, 15),
                PackageName = "Grand Celebration",
                Status = ReservationStatuses.DateHeld,
                TotalContractCents = 500000,
                DepositPaidCents = 500000,
                CreatedAtUtc = now
            };
            var leg = new ReservationVendorLeg
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                ReservationId = res.Id,
                VenueVendorId = created.Id,
                OfferingNameSnapshot = "Gold Chiavari Package",
                VendorNameSnapshot = "Heritage Chair Covers",
                CategorySnapshot = VendorCategories.Rentals,
                PricingModelSnapshot = VendorPricingModels.Flat,
                UnitPriceCentsSnapshot = 85000,
                Quantity = 1,
                SubtotalCents = 85000,
                LegStatus = VendorLegStatuses.Confirmed,
                HoldExpiresAtUtc = now.AddHours(48),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            legId = leg.Id;
            db.Leads.Add(lead);
            db.EventReservations.Add(res);
            db.ReservationVendorLegs.Add(leg);
            await db.SaveChangesAsync();
        }

        // Act 2: Edit vendor on their behalf, then remove them
        var editResp = await oasisAdmin.PutAsJsonAsync(
            $"/api/admin/vendors/{created.Id}",
            new UpdateVenueVendorAdminRequest(
                BusinessName: "Heritage Chair & Linen Co.",
                ContactName: "Dana Rentals",
                Phone: "405-555-0122",
                WebsiteUrl: "https://heritagechairs.example",
                Description: "Updated luxury chair treatments",
                PrimaryCategory: VendorCategories.Rentals,
                DisplayNameOverride: "Heritage Linens",
                DescriptionOverride: "Preferred chair treatments for Oasis",
                LoadInNotes: "Use east loading dock",
                PhotoUrls: ["/uploads/chairs-v2.jpg"],
                IsVisibleOnStorefront: true));
        editResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var edited = (await editResp.Content.ReadFromJsonAsync<VenueVendorSummaryDto>())!;
        edited.DisplayName.Should().Be("Heritage Linens");

        var removeResp = await oasisAdmin.PutAsJsonAsync(
            $"/api/admin/vendors/{created.Id}/status",
            new SetVendorApprovalStatusRequest(VenueVendorApprovalStatuses.Removed));
        removeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var removed = (await removeResp.Content.ReadFromJsonAsync<VenueVendorSummaryDto>())!;
        removed.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.Removed);
        removed.IsVisibleOnStorefront.Should().BeFalse();

        // Assert historical order leg is untouched
        using (var verifyScope = _factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var existingLeg = await db.ReservationVendorLegs.IgnoreQueryFilters().SingleOrDefaultAsync(l => l.Id == legId);
            existingLeg.Should().NotBeNull();
            existingLeg!.VendorNameSnapshot.Should().Be("Heritage Chair Covers");
            existingLeg.LegStatus.Should().Be(VendorLegStatuses.Confirmed);
        }
    }

    [Fact]
    public async Task VendorSelfProfile_IsolatesEachVendorBlocksAdminApisAndNeverSelfApproves()
    {
        // Arrange: Invite & accept two different vendors at Oasis
        using var oasisAdmin = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com", AdminPassword);
        using var vendor1Client = CreateClient(OasisHost);
        using var vendor2Client = CreateClient(OasisHost);

        var inv1 = (await (await oasisAdmin.PostAsJsonAsync(
            "/api/admin/vendors/invite",
            new InviteVendorRequest("Vendor One", VendorCategories.Catering, "v1@vendors.example", 7)))
            .Content.ReadFromJsonAsync<InviteVendorResponse>())!;
        var inv2 = (await (await oasisAdmin.PostAsJsonAsync(
            "/api/admin/vendors/invite",
            new InviteVendorRequest("Vendor Two", VendorCategories.Decorating, "v2@vendors.example", 7)))
            .Content.ReadFromJsonAsync<InviteVendorResponse>())!;

        (await vendor1Client.PostAsJsonAsync(
            "/api/vendors/invites/accept",
            new AcceptVendorInviteRequest(ExtractToken(inv1.InviteUrl), VendorPassword, "Vendor One LLC", "Alice One", null, null, "Catering")))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await vendor2Client.PostAsJsonAsync(
            "/api/vendors/invites/accept",
            new AcceptVendorInviteRequest(ExtractToken(inv2.InviteUrl), VendorPassword, "Vendor Two LLC", "Bob Two", null, null, "Decor")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Act: Vendor 1 loads and updates own profile, and attempts admin endpoint
        var myProfile = await vendor1Client.GetFromJsonAsync<VenueVendorSummaryDto>("/api/vendor/profile");
        var updateResp = await vendor1Client.PutAsJsonAsync(
            "/api/vendor/profile",
            new UpdateVendorSelfProfileRequest(
                BusinessName: "Vendor One Fine Catering",
                ContactName: "Alice One",
                Phone: "405-555-1111",
                WebsiteUrl: "https://vendorone.example",
                Description: "Updated catering bio",
                LogoUrl: "/uploads/v1-logo.png",
                DisplayNameOverride: null,
                DescriptionOverride: null,
                LoadInNotes: "Needs 2 prep tables",
                PhotoUrls: ["/uploads/v1-photo.jpg"]));
        var forbiddenAdmin = await vendor1Client.GetAsync("/api/admin/vendors");
        var vendor2Profile = await vendor2Client.GetFromJsonAsync<VenueVendorSummaryDto>("/api/vendor/profile");

        // Assert
        myProfile.Should().NotBeNull();
        myProfile!.Id.Should().Be(inv1.VenueVendorId);
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await updateResp.Content.ReadFromJsonAsync<VenueVendorSummaryDto>())!;
        updated.BusinessName.Should().Be("Vendor One Fine Catering");
        updated.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.PendingSetup);
        updated.IsVisibleOnStorefront.Should().BeFalse();

        forbiddenAdmin.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        vendor2Profile.Should().NotBeNull();
        vendor2Profile!.Id.Should().Be(inv2.VenueVendorId);
        vendor2Profile.BusinessName.Should().Be("Vendor Two LLC");
    }

    [Fact]
    public void LocalizationContentMerger_MergesVenueVendorTranslationWithEnglishFallback()
    {
        // Arrange
        var now = _timeProvider.GetUtcNow();
        var english = new VenueVendorSummaryDto(
            Id: Guid.NewGuid(),
            VendorAccountId: Guid.NewGuid(),
            HasLoginAccount: true,
            BusinessName: "Sooner Catering Co.",
            DisplayName: "Sooner Catering Co.",
            ContactName: "Jamie Chef",
            Email: "chef@soonercatering.example",
            Phone: null,
            WebsiteUrl: null,
            Description: "English catering description",
            EffectiveDescription: "English catering description",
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
            LatestInvite: null);

        var overlays = new List<VenueVendorTranslationPayload>
        {
            new(DisplayName: "Banquetes Sooner", Description: null)
        };

        // Act
        var merged = LocalizationContentMerger.MergeVenueVendor(english, overlays);

        // Assert
        LocalizableEntityTypes.All.Should().Contain(LocalizableEntityTypes.VenueVendor);
        merged.DisplayName.Should().Be("Banquetes Sooner");
        merged.EffectiveDescription.Should().Be("English catering description");
    }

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

    private static string ExtractToken(string inviteUrl)
    {
        var idx = inviteUrl.IndexOf("token=", StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0);
        return Uri.UnescapeDataString(inviteUrl[(idx + 6)..]);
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

public sealed class Slice76VendorUiTests : TestContext
{
    [Fact]
    public void VenueAdminVendors_RendersAdminNavVendorsAndInviteForm()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        var vendorService = Substitute.For<IVendorManagementService>();
        vendorService.GetVenueVendorsAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VenueVendorSummaryDto>>(
            [
                new VenueVendorSummaryDto(
                    Id: Guid.NewGuid(),
                    VendorAccountId: Guid.NewGuid(),
                    HasLoginAccount: true,
                    BusinessName: "Sooner Catering Co.",
                    DisplayName: "Sooner Catering Co.",
                    ContactName: "Jamie Chef",
                    Email: "chef@soonercatering.example",
                    Phone: "405-555-0100",
                    WebsiteUrl: null,
                    Description: "Full-service catering",
                    EffectiveDescription: "Full-service catering",
                    LogoUrl: null,
                    PrimaryCategory: VendorCategories.Catering,
                    ApprovalStatus: VenueVendorApprovalStatuses.PendingSetup,
                    DisplayNameOverride: null,
                    DescriptionOverride: null,
                    PhotoUrls: [],
                    LoadInNotes: null,
                    ManagedByVenue: false,
                    IsVisibleOnStorefront: false,
                    ApprovedAtUtc: null,
                    SuspendedOrRemovedAtUtc: null,
                    CreatedAtUtc: now,
                    UpdatedAtUtc: now,
                    LatestInvite: null)
            ]));
        Services.AddSingleton(vendorService);

        // Act
        var cut = RenderComponent<VenueAdminVendors>();

        // Assert
        cut.Find("[data-testid='venue-admin-vendors-hero']").Should().NotBeNull();
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(13);
        cut.Markup.Should().Contain("Sooner Catering Co.");
        cut.Markup.Should().Contain("PendingSetup");
    }

    [Fact]
    public void VendorInviteAccept_RendersInvitePreviewForValidToken()
    {
        // Arrange
        var vendorService = Substitute.For<IVendorManagementService>();
        vendorService.PreviewInviteAsync("sample-token", Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new InvitePreviewResponse(
                InviteId: Guid.NewGuid(),
                VenueName: "Oasis Grand Hall",
                InviteeName: "Sooner Catering",
                Category: VendorCategories.Catering,
                InviteeEmail: "chef@soonercatering.example",
                ExpiresAtUtc: new DateTimeOffset(2027, 1, 2, 18, 0, 0, TimeSpan.Zero),
                AccountAlreadyExists: false)));
        Services.AddSingleton(vendorService);
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/vendor/invite?token=sample-token");

        // Act
        var cut = RenderComponent<VendorInviteAccept>();

        // Assert
        cut.Find("[data-testid='vendor-invite-card']").Should().NotBeNull();
        cut.Markup.Should().Contain("Oasis Grand Hall");
        cut.Markup.Should().Contain("chef@soonercatering.example");
    }

    [Fact]
    public void VendorPortal_RendersVendorApprovalStatusAndSelfProfileEditor()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        var vendorService = Substitute.For<IVendorManagementService>();
        vendorService.GetMyVendorProfileAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VenueVendorSummaryDto(
                Id: Guid.NewGuid(),
                VendorAccountId: Guid.NewGuid(),
                HasLoginAccount: true,
                BusinessName: "Red River Bartending",
                DisplayName: "Red River Bartending",
                ContactName: "Jordan Pour",
                Email: "bar@redriver.example",
                Phone: "405-555-0199",
                WebsiteUrl: "https://redriver.example",
                Description: "Licensed bartending team",
                EffectiveDescription: "Licensed bartending team",
                LogoUrl: null,
                PrimaryCategory: VendorCategories.Bartending,
                ApprovalStatus: VenueVendorApprovalStatuses.Approved,
                DisplayNameOverride: null,
                DescriptionOverride: null,
                PhotoUrls: [],
                LoadInNotes: "Bring portable bar",
                ManagedByVenue: false,
                IsVisibleOnStorefront: true,
                ApprovedAtUtc: now,
                SuspendedOrRemovedAtUtc: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now,
                LatestInvite: null)));
        Services.AddSingleton(vendorService);

        // Act
        var cut = RenderComponent<VendorPortal>();

        // Assert
        cut.Find("[data-testid='vendor-portal-hero']").Should().NotBeNull();
        cut.Markup.Should().Contain("Red River Bartending");
        cut.Markup.Should().Contain("Approved");
    }
}
