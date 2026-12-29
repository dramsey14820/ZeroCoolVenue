using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice114SetupVendorsServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 28, 22, 30, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private Guid _tenantAId;
    private Guid _ownerUserId;
    private Guid _managerUserId;
    private Guid _readOnlyUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice114_svc_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _connection = new SqliteConnection(connectionString);
        await _connection.OpenAsync();

        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        var bootstrapFactory = CreateDbContextFactory(tenantId: null);
        await using var db = await bootstrapFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, fixedTime);

        _tenantAId = Guid.NewGuid();
        _ownerUserId = Guid.NewGuid();
        _managerUserId = Guid.NewGuid();
        _readOnlyUserId = Guid.NewGuid();

        db.Tenants.Add(new Tenant
        {
            Id = _tenantAId,
            Name = "Willow Creek Barn",
            Slug = "willow-creek-barn",
            ContactEmail = "owner@willowcreek.com",
            AddressLine = "100 Creek Rd",
            CityStateZip = "Austin, TX 78701",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            IsSitePublished = false,
            ThemeJson = "{}",
            BookingRulesJson = "{}",
            PaymentRulesJson = "{}",
            ProviderConfigJson = "{}",
            CreatedAtUtc = FixedUtcNow.AddDays(-2)
        });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private TenantScopedDbContextFactory CreateDbContextFactory(Guid? tenantId)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(tenantId.HasValue);
        tenantContext.IsPlatformRoot.Returns(!tenantId.HasValue);
        tenantContext.TenantId.Returns(tenantId);
        return new TenantScopedDbContextFactory(_dbOptions, tenantContext);
    }

    private (
        SetupVendorsService SetupVendorsService,
        SetupChecklistService ChecklistService,
        IVendorManagementService VendorManagement,
        IVendorOfferingService VendorOfferings,
        IVendorComplianceService VendorCompliance) CreateServices(
        Guid tenantId,
        Guid userId,
        string role,
        IVendorManagementService? vendorManagement = null,
        IVendorOfferingService? vendorOfferings = null,
        IVendorComplianceService? vendorCompliance = null,
        bool staffCanCommitOwnerActions = false)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(true);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(userId);
        currentUser.IsAdministrator.Returns(false);

        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(userId, tenantId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                "member@willowcreek.com",
                "Venue Team Member",
                tenantId,
                "Willow Creek Barn",
                "willow-creek-barn",
                role,
                VenueMembershipRoles.IsOwner(role),
                true,
                FixedUtcNow.AddDays(-1),
                FixedUtcNow.AddDays(-1)));
        membershipService.HasAccessAsync(userId, tenantId, VenueMembershipRoles.ReadOnly, Arg.Any<CancellationToken>())
            .Returns(true);

        vendorManagement ??= Substitute.For<IVendorManagementService>();
        vendorOfferings ??= Substitute.For<IVendorOfferingService>();
        vendorCompliance ??= Substitute.For<IVendorComplianceService>();

        var policyOptions = Options.Create(new SelfServeSetupPolicyOptions
        {
            AllowPendingVendorsAtGoLive = true,
            StaffCanCommitOwnerActions = staffCanCommitOwnerActions
        });

        var timeProvider = new FixedTimeProvider(FixedUtcNow);
        var dbFactory = new TenantScopedDbContextFactory(_dbOptions, tenantContext);

        var setupVendorsService = new SetupVendorsService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            vendorManagement,
            vendorOfferings,
            vendorCompliance,
            policyOptions,
            timeProvider,
            NullLogger<SetupVendorsService>.Instance);

        var checklistService = new SetupChecklistService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            policyOptions,
            timeProvider);

        return (setupVendorsService, checklistService, vendorManagement, vendorOfferings, vendorCompliance);
    }

    private static VenueVendorSummaryDto CreateVendorSummary(
        Guid vendorId,
        string businessName,
        string category,
        string approvalStatus,
        bool visibleOnStorefront,
        VendorInviteSummaryDto? latestInvite = null) =>
        new(
            Id: vendorId,
            VendorAccountId: Guid.NewGuid(),
            HasLoginAccount: approvalStatus != VenueVendorApprovalStatuses.Invited,
            BusinessName: businessName,
            DisplayName: businessName,
            ContactName: "Jordan Taylor",
            Email: $"{businessName.Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant()}@example.com",
            Phone: null,
            WebsiteUrl: null,
            Description: null,
            EffectiveDescription: null,
            LogoUrl: null,
            PrimaryCategory: category,
            ApprovalStatus: approvalStatus,
            DisplayNameOverride: null,
            DescriptionOverride: null,
            PhotoUrls: [],
            LoadInNotes: null,
            ManagedByVenue: false,
            IsVisibleOnStorefront: visibleOnStorefront,
            ApprovedAtUtc: approvalStatus == VenueVendorApprovalStatuses.Approved ? FixedUtcNow.AddHours(-4) : null,
            SuspendedOrRemovedAtUtc: null,
            CreatedAtUtc: FixedUtcNow.AddDays(-1),
            UpdatedAtUtc: FixedUtcNow.AddHours(-1),
            LatestInvite: latestInvite);

    [Fact]
    public async Task GetOverview_AggregatesPerVendorStatusOfferingsAndComplianceFromExistingVendorServices()
    {
        // Arrange
        var catererId = Guid.NewGuid();
        var photoId = Guid.NewGuid();

        var inviteSummary = new VendorInviteSummaryDto(
            Guid.NewGuid(),
            photoId,
            "Lumiere Photo",
            VendorCategories.Other,
            "hello@lumierephoto.com",
            VendorInviteStatuses.Pending,
            FixedUtcNow.AddDays(6),
            null,
            FixedUtcNow.AddHours(-2));

        var vendorManagement = Substitute.For<IVendorManagementService>();
        vendorManagement.GetVenueVendorsAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VenueVendorSummaryDto>>([
                CreateVendorSummary(catererId, "Golden Spoon Catering", VendorCategories.Catering, VenueVendorApprovalStatuses.Approved, true),
                CreateVendorSummary(photoId, "Lumiere Photo", VendorCategories.Other, VenueVendorApprovalStatuses.Invited, false, inviteSummary)
            ]));

        var vendorOfferings = Substitute.For<IVendorOfferingService>();
        vendorOfferings.GetAdminOfferingsAsync(null, true, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorOfferingDto>>([
                new VendorOfferingDto(Guid.NewGuid(), catererId, "Golden Spoon Catering", "Plated Dinner", "3 courses", VendorCategories.Catering, VendorPricingModels.PerGuest, 8500, 50, null, null, 14, 14, null, true, true, 1, FixedUtcNow, FixedUtcNow),
                new VendorOfferingDto(Guid.NewGuid(), catererId, "Golden Spoon Catering", "Late Night Bites", "Sliders", VendorCategories.Catering, VendorPricingModels.Flat, 65000, null, null, null, 7, null, null, true, false, 2, FixedUtcNow, FixedUtcNow)
            ]));

        var vendorCompliance = Substitute.For<IVendorComplianceService>();
        vendorCompliance.GetAdminComplianceOverviewAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorComplianceOverviewDto(
                Documents:
                [
                    new VendorDocumentDto(
                        Guid.NewGuid(), catererId, "Golden Spoon Catering", null, null,
                        VendorDocumentTypes.CertificateOfInsurance, null, VendorCredentialScopes.Company,
                        "coi.pdf", "application/pdf", new DateOnly(2027, 6, 1),
                        VendorDocumentStatuses.Verified, null, null, _ownerUserId, FixedUtcNow, _ownerUserId, FixedUtcNow, null, null)
                ],
                Roster: [])));

        var (service, _, _, _, _) = CreateServices(
            _tenantAId, _ownerUserId, VenueMembershipRoles.Owner,
            vendorManagement, vendorOfferings, vendorCompliance);

        // Act
        var result = await service.GetOverviewAsync(CancellationToken.None);

        // Assert
        result.Succeeded.Should().BeTrue();
        var overview = result.Value!;
        overview.TotalVendorCount.Should().Be(2);
        overview.ApprovedVendorCount.Should().Be(1);
        overview.PendingVendorCount.Should().Be(1);
        overview.TotalOfferingsCount.Should().Be(2);
        overview.VerifiedDocumentsCount.Should().Be(1);
        overview.IsStepComplete.Should().BeTrue();

        var caterer = overview.Vendors.Single(v => v.VenueVendorId == catererId);
        caterer.TotalOfferingsCount.Should().Be(2);
        caterer.ActiveOfferingsCount.Should().Be(1);
        caterer.Compliance.VerifiedDocuments.Should().Be(1);
        caterer.Compliance.SummaryStatus.Should().Be("Verified");
        caterer.IsPendingOnboarding.Should().BeFalse();

        var invited = overview.Vendors.Single(v => v.VenueVendorId == photoId);
        invited.TotalOfferingsCount.Should().Be(0);
        invited.Compliance.SummaryStatus.Should().Be("NotUploaded");
        invited.LatestInviteStatus.Should().Be(VendorInviteStatuses.Pending);
        invited.IsPendingOnboarding.Should().BeTrue();
    }

    [Fact]
    public async Task InviteVendorFromSetup_DelegatesToExistingInviteFlowAuditsAndCompletesChecklistWhilePending()
    {
        // Arrange
        var invitedVendorId = Guid.NewGuid();
        var inviteId = Guid.NewGuid();
        var vendorManagement = Substitute.For<IVendorManagementService>();
        var vendorOfferings = Substitute.For<IVendorOfferingService>();
        var vendorCompliance = Substitute.For<IVendorComplianceService>();

        vendorOfferings.GetAdminOfferingsAsync(null, true, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorOfferingDto>>([]));
        vendorCompliance.GetAdminComplianceOverviewAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorComplianceOverviewDto([], [])));

        vendorManagement.InviteVendorAsync(Arg.Any<InviteVendorRequest>(), Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                await using var seedDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
                var account = new VendorAccount
                {
                    Id = Guid.NewGuid(),
                    BusinessName = "Golden Spoon Catering",
                    ContactName = "Golden Spoon Catering",
                    Email = "hello@goldenspoon.com",
                    PrimaryCategory = VendorCategories.Catering,
                    CreatedAtUtc = FixedUtcNow,
                    UpdatedAtUtc = FixedUtcNow
                };
                seedDb.VendorAccounts.Add(account);
                seedDb.VenueVendors.Add(new VenueVendor
                {
                    Id = invitedVendorId,
                    TenantId = _tenantAId,
                    VendorAccountId = account.Id,
                    PrimaryCategory = VendorCategories.Catering,
                    ApprovalStatus = VenueVendorApprovalStatuses.Invited,
                    CreatedAtUtc = FixedUtcNow,
                    UpdatedAtUtc = FixedUtcNow
                });
                await seedDb.SaveChangesAsync();

                return VendorResult.Ok(new InviteVendorResponse(
                    VenueVendorId: invitedVendorId,
                    InviteId: inviteId,
                    InviteeEmail: "hello@goldenspoon.com",
                    InviteUrl: "https://willow-creek-barn.zerocoolvenue.com/vendor/invite?token=abc",
                    ExpiresAtUtc: FixedUtcNow.AddDays(7),
                    NotificationDispatched: true), StatusCodes.Status201Created);
            });

        vendorManagement.GetVenueVendorsAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VenueVendorSummaryDto>>([
                CreateVendorSummary(invitedVendorId, "Golden Spoon Catering", VendorCategories.Catering, VenueVendorApprovalStatuses.Invited, false)
            ]));

        var (service, checklistService, _, _, _) = CreateServices(
            _tenantAId, _ownerUserId, VenueMembershipRoles.Owner,
            vendorManagement, vendorOfferings, vendorCompliance);

        // Act
        var inviteResult = await service.InviteVendorFromSetupAsync(
            new InviteVendorRequest("Golden Spoon Catering", VendorCategories.Catering, "hello@goldenspoon.com", 7),
            CancellationToken.None);

        var checklist = await checklistService.GetChecklistAsync(CancellationToken.None);

        // Assert
        inviteResult.Succeeded.Should().BeTrue();
        inviteResult.Value!.Invite.InviteUrl.Should().Contain("/vendor/invite?token=abc");
        inviteResult.Value.Overview.PendingVendorCount.Should().Be(1);
        inviteResult.Value.Overview.IsStepComplete.Should().BeTrue();

        var vendorsStep = checklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Vendors);
        vendorsStep.Status.Should().Be(SetupStepStatuses.Complete);
        vendorsStep.RouteHref.Should().Be("/admin/setup/vendors");

        await using var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
        var audit = await verifyDb.SetupAuditEntries.IgnoreQueryFilters()
            .SingleAsync(a => a.TenantId == _tenantAId && a.Action == "VendorInvitedFromSetup");
        audit.ActorUserId.Should().Be(_ownerUserId);
    }

    [Fact]
    public async Task AttestNoOutsideVendors_AndClearAttestation_TogglesChecklistCompletionAndAudits()
    {
        // Arrange
        var vendorManagement = Substitute.For<IVendorManagementService>();
        var vendorOfferings = Substitute.For<IVendorOfferingService>();
        var vendorCompliance = Substitute.For<IVendorComplianceService>();

        vendorManagement.GetVenueVendorsAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VenueVendorSummaryDto>>([]));
        vendorOfferings.GetAdminOfferingsAsync(null, true, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorOfferingDto>>([]));
        vendorCompliance.GetAdminComplianceOverviewAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorComplianceOverviewDto([], [])));

        var (service, checklistService, _, _, _) = CreateServices(
            _tenantAId, _ownerUserId, VenueMembershipRoles.Owner,
            vendorManagement, vendorOfferings, vendorCompliance);

        // Act — Attest none
        var attestResult = await service.AttestNoOutsideVendorsAsync(
            new AttestNoOutsideVendorsRequest("All catering and bar services are in-house."),
            CancellationToken.None);
        var afterAttestChecklist = await checklistService.GetChecklistAsync(CancellationToken.None);

        // Act — Clear attestation
        var clearResult = await service.ClearNoOutsideVendorsAttestationAsync(CancellationToken.None);
        var afterClearChecklist = await checklistService.GetChecklistAsync(CancellationToken.None);

        // Assert
        attestResult.Succeeded.Should().BeTrue();
        attestResult.Value!.AttestedNoOutsideVendors.Should().BeTrue();
        attestResult.Value.AttestationNote.Should().Contain("in-house");
        attestResult.Value.IsStepComplete.Should().BeTrue();

        afterAttestChecklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Vendors)
            .Status.Should().Be(SetupStepStatuses.Complete);

        clearResult.Succeeded.Should().BeTrue();
        clearResult.Value!.AttestedNoOutsideVendors.Should().BeFalse();
        clearResult.Value.IsStepComplete.Should().BeFalse();

        afterClearChecklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Vendors)
            .Status.Should().Be(SetupStepStatuses.NotStarted);

        await using var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
        var actions = await verifyDb.SetupAuditEntries.IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantAId)
            .Select(a => a.Action)
            .ToListAsync();
        actions.Should().Contain("NoOutsideVendorsAttested");
        actions.Should().Contain("NoOutsideVendorsCleared");
    }

    [Fact]
    public async Task AttestNoOutsideVendors_WhenActiveVendorsExist_Returns400BadRequest()
    {
        // Arrange
        var vendorManagement = Substitute.For<IVendorManagementService>();
        vendorManagement.GetVenueVendorsAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VenueVendorSummaryDto>>([
                CreateVendorSummary(Guid.NewGuid(), "Apex Bartending", VendorCategories.Bartending, VenueVendorApprovalStatuses.PendingSetup, false)
            ]));

        var (service, _, _, _, _) = CreateServices(
            _tenantAId, _ownerUserId, VenueMembershipRoles.Owner,
            vendorManagement);

        // Act
        var result = await service.AttestNoOutsideVendorsAsync(null, CancellationToken.None);

        // Assert
        result.Succeeded.Should().BeFalse();
        result.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
    }

    [Fact]
    public async Task RoleGuards_ManagerCannotApproveVendorAndReadOnlyCannotInviteOrAttest()
    {
        // Arrange
        var pendingVendorId = Guid.NewGuid();
        var vendorManagement = Substitute.For<IVendorManagementService>();

        var (managerService, _, _, _, _) = CreateServices(
            _tenantAId, _managerUserId, VenueMembershipRoles.Manager,
            vendorManagement);

        var (readOnlyService, _, _, _, _) = CreateServices(
            _tenantAId, _readOnlyUserId, VenueMembershipRoles.ReadOnly,
            vendorManagement);

        // Act
        var managerApprove = await managerService.ApproveVendorFromSetupAsync(pendingVendorId, true, CancellationToken.None);
        var readOnlyInvite = await readOnlyService.InviteVendorFromSetupAsync(
            new InviteVendorRequest("DJ Pulse", VendorCategories.Other, "dj@pulse.com", 7),
            CancellationToken.None);
        var readOnlyAttest = await readOnlyService.AttestNoOutsideVendorsAsync(null, CancellationToken.None);

        // Assert
        managerApprove.Succeeded.Should().BeFalse();
        managerApprove.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        readOnlyInvite.Succeeded.Should().BeFalse();
        readOnlyInvite.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        readOnlyAttest.Succeeded.Should().BeFalse();
        readOnlyAttest.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        await vendorManagement.DidNotReceive().SetVendorApprovalStatusAsync(
            Arg.Any<Guid>(), Arg.Any<SetVendorApprovalStatusRequest>(), Arg.Any<CancellationToken>());
        await vendorManagement.DidNotReceive().InviteVendorAsync(
            Arg.Any<InviteVendorRequest>(), Arg.Any<CancellationToken>());
    }

    private sealed class TenantScopedDbContextFactory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _options;
        private readonly ITenantContext _tenantContext;

        public TenantScopedDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        {
            _options = options;
            _tenantContext = tenantContext;
        }

        public AppDbContext CreateDbContext() => new(_options, _tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}

public sealed class Slice114SetupVendorsUiTests : TestContext
{
    [Fact]
    public void VenueAdminSetupVendors_RendersStatusSummariesInviteFormAndOwnerOnlyApprovalControls()
    {
        // Arrange — Owner view with 1 PendingSetup + 1 Approved vendor
        var pendingVendorId = Guid.NewGuid();
        var approvedVendorId = Guid.NewGuid();

        var ownerOverview = new SetupVendorsOverviewDto(
            TenantId: Guid.NewGuid(),
            VenueName: "Willow Creek Barn",
            VenueSlug: "willow-creek-barn",
            IsOwner: true,
            CanEdit: true,
            CanApproveVendors: true,
            AllowPendingVendorsAtGoLive: true,
            AttestedNoOutsideVendors: false,
            AttestedAtUtc: null,
            AttestationNote: null,
            IsStepComplete: true,
            StepCompletionNote: "2 vendor(s) invited or connected (1 pending onboarding — won't block go-live).",
            TotalVendorCount: 2,
            ApprovedVendorCount: 1,
            PendingVendorCount: 1,
            TotalOfferingsCount: 3,
            VerifiedDocumentsCount: 1,
            Vendors:
            [
                new SetupVendorStatusItemDto(
                    pendingVendorId, "Apex Bartending", "Apex Bartending", VendorCategories.Bartending,
                    "Sam Lee", "sam@apexbar.com", VenueVendorApprovalStatuses.PendingSetup, false,
                    VendorInviteStatuses.Accepted, null, 1, 1,
                    new SetupVendorComplianceSummaryDto(1, 0, 1, 0, "PendingReview", "1 awaiting verification"),
                    "Awaiting Owner Approval", IsPendingOnboarding: true),
                new SetupVendorStatusItemDto(
                    approvedVendorId, "Golden Spoon Catering", "Golden Spoon Catering", VendorCategories.Catering,
                    "Jordan Taylor", "jordan@goldenspoon.com", VenueVendorApprovalStatuses.Approved, true,
                    VendorInviteStatuses.Accepted, null, 2, 2,
                    new SetupVendorComplianceSummaryDto(1, 1, 0, 0, "Verified", "1 verified"),
                    "Ready on Storefront", IsPendingOnboarding: false)
            ]);

        var ownerService = Substitute.For<ISetupVendorsService>();
        ownerService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(ownerOverview));
        Services.AddSingleton(ownerService);

        // Act — Render as Owner
        var ownerCut = RenderComponent<VenueAdminSetupVendors>();

        // Assert — Owner sees pending-won't-block notice, vendor summaries, invite form, and Approve button
        ownerCut.Find("[data-testid='vendors-pending-policy-notice']").TextContent
            .Should().Contain("not block");
        ownerCut.Find("[data-testid='vendors-list']").TextContent
            .Should().Contain("Apex Bartending").And.Contain("Golden Spoon Catering");
        ownerCut.FindAll("[data-testid='vendors-invite-form']").Should().HaveCount(1);
        ownerCut.FindAll($"[data-testid='vendor-approve-btn-{pendingVendorId}']").Should().HaveCount(1);

        // Arrange — Manager view (CanEdit = true, CanApproveVendors = false)
        using var managerCtx = new TestContext();
        var managerService = Substitute.For<ISetupVendorsService>();
        managerService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(ownerOverview with { IsOwner = false, CanApproveVendors = false }));
        managerCtx.Services.AddSingleton(managerService);

        // Act — Render as Manager
        var managerCut = managerCtx.RenderComponent<VenueAdminSetupVendors>();

        // Assert — Manager sees owner-only approval notice and invite form, but no Approve button
        managerCut.FindAll("[data-testid='vendors-owner-approval-notice']").Should().HaveCount(1);
        managerCut.FindAll("[data-testid='vendors-invite-form']").Should().HaveCount(1);
        managerCut.FindAll($"[data-testid='vendor-approve-btn-{pendingVendorId}']").Should().BeEmpty();
    }
}
