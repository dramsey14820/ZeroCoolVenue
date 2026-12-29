using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.PackageModeler;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.PackageModeler;
using ZeroCoolVenue.Web.Features.Payments;
using ZeroCoolVenue.Web.Features.Portal;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Features.Storefront;
using ZeroCoolVenue.Web.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice110SetupPackagesServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 28, 19, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _managerUserId;
    private Guid _readOnlyUserId;
    private Guid _customerUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice110_svc_{Guid.NewGuid():N}";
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
        _tenantBId = Guid.NewGuid();
        _managerUserId = Guid.NewGuid();
        _readOnlyUserId = Guid.NewGuid();
        _customerUserId = Guid.NewGuid();

        db.Tenants.AddRange(
            new Tenant
            {
                Id = _tenantAId,
                Name = "Willow Creek Barn",
                Slug = "willow-creek-barn",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                BookingRulesJson = "{\"AllowedDaysOfWeek\":[1,2,3,4,5,6],\"StartHourLocal\":11,\"EndHourLocal\":19,\"SlotDurationMinutes\":60,\"MinLeadHours\":48}",
                PaymentRulesJson = "{\"DepositAmountCents\":50000,\"DepositNonRefundable\":true,\"BalanceDueDaysBeforeEvent\":30}",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
            },
            new Tenant
            {
                Id = _tenantBId,
                Name = "Maplewood Hall",
                Slug = "maplewood-hall",
                IsActive = true,
                IsSitePublished = true,
                ThemeJson = "{}",
                BookingRulesJson = "{\"AllowedDaysOfWeek\":[1,2,3,4,5,6],\"StartHourLocal\":11,\"EndHourLocal\":19,\"SlotDurationMinutes\":60,\"MinLeadHours\":48}",
                PaymentRulesJson = "{\"DepositAmountCents\":50000,\"DepositNonRefundable\":true,\"BalanceDueDaysBeforeEvent\":30}",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
            });

        db.Users.Add(new ApplicationUser
        {
            Id = _customerUserId,
            TenantId = _tenantBId,
            UserName = "alex@example.com",
            NormalizedUserName = "ALEX@EXAMPLE.COM",
            Email = "alex@example.com",
            NormalizedEmail = "ALEX@EXAMPLE.COM",
            FullName = "Alex Customer",
            IsActive = true,
            CreatedAtUtc = FixedUtcNow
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
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);
        return new TenantScopedDbContextFactory(_dbOptions, tenantContext);
    }

    private (SetupPackagesService PackagesService, SetupChecklistService ChecklistService) CreateSetupServices(
        Guid tenantId,
        Guid userId,
        string membershipRole)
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
                "manager@willowcreek.com",
                "Venue Manager",
                tenantId,
                "Willow Creek Barn",
                "willow-creek-barn",
                membershipRole,
                string.Equals(membershipRole, VenueMembershipRoles.Owner, StringComparison.Ordinal),
                true,
                FixedUtcNow,
                FixedUtcNow));

        var dbFactory = new TenantScopedDbContextFactory(_dbOptions, tenantContext);
        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        var packagesService = new SetupPackagesService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            fixedTime,
            NullLogger<SetupPackagesService>.Instance);

        var checklistService = new SetupChecklistService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            Options.Create(new SelfServeSetupPolicyOptions()),
            fixedTime);

        return (packagesService, checklistService);
    }

    [Fact]
    public async Task DraftAndSamplePackages_SaveIncrementallyWithoutCompletingStep_UntilPublishedReal()
    {
        var (packagesService, checklistService) = CreateSetupServices(
            _tenantAId,
            _managerUserId,
            VenueMembershipRoles.Manager);

        var draftResult = await packagesService.CreatePackageAsync(new SaveSetupPackageRequest(
            Name: "Weekend Wedding Draft",
            IsDraft: true,
            IsSample: false,
            IsActive: true));

        draftResult.Succeeded.Should().BeTrue();
        draftResult.StatusCode.Should().Be(201);
        draftResult.Value!.Slug.Should().Be("weekend-wedding-draft");
        draftResult.Value.IsDraft.Should().BeTrue();
        draftResult.Value.IsBookable.Should().BeFalse();

        var checklistAfterDraft = await checklistService.GetChecklistAsync();
        checklistAfterDraft.Succeeded.Should().BeTrue();
        checklistAfterDraft.Value!.Steps
            .Single(s => s.StepKey == SetupStepKeys.Packages)
            .Status.Should().Be(SetupStepStatuses.InProgress);

        var publishResult = await packagesService.UpdatePackageAsync(
            draftResult.Value.Id,
            new SaveSetupPackageRequest(
                Name: "Weekend Wedding",
                GuestTierLabel: "Up to 200 guests",
                DurationLabel: "10 hours",
                Description: "Full access to barn, lawn, and prep suites.",
                PriceCents: 650000,
                Features: ["Tables & chairs", "Bridal suite"],
                IsDraft: false,
                IsSample: false,
                IsActive: true));

        publishResult.Succeeded.Should().BeTrue();
        publishResult.Value!.IsDraft.Should().BeFalse();
        publishResult.Value.IsSample.Should().BeFalse();
        publishResult.Value.IsBookable.Should().BeTrue();
        publishResult.Value.PriceDisplay.Should().Be("$6,500");

        var checklistAfterPublish = await checklistService.GetChecklistAsync();
        checklistAfterPublish.Succeeded.Should().BeTrue();
        checklistAfterPublish.Value!.Steps
            .Single(s => s.StepKey == SetupStepKeys.Packages)
            .Status.Should().Be(SetupStepStatuses.Complete);

        await using var db = await CreateDbContextFactory(null).CreateDbContextAsync();
        var auditActions = await db.SetupAuditEntries
            .IgnoreQueryFilters()
            .Where(a => a.TenantId == _tenantAId)
            .Select(a => a.Action)
            .ToListAsync();
        auditActions.Should().Contain("SetupPackageCreated");
        auditActions.Should().Contain("SetupPackageUpdated");
    }

    [Fact]
    public async Task SampleAndDraftPackages_AreExcludedFromStorefront_AndBlockedInCheckoutModelerAndPortal()
    {
        var realPkgId = Guid.NewGuid();
        var samplePkgId = Guid.NewGuid();
        var draftPkgId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var leadId = Guid.NewGuid();

        await using (var db = await CreateDbContextFactory(null).CreateDbContextAsync())
        {
            db.EventPackages.AddRange(
                new EventPackage
                {
                    Id = realPkgId,
                    TenantId = _tenantBId,
                    Slug = "real-wedding",
                    Name = "Real Wedding Package",
                    GuestTierLabel = "Up to 150 guests",
                    PriceDisplay = "$4,500",
                    PriceCents = 450000,
                    IsActive = true,
                    IsSample = false,
                    IsDraft = false
                },
                new EventPackage
                {
                    Id = samplePkgId,
                    TenantId = _tenantBId,
                    Slug = "sample-wedding",
                    Name = "Sample Wedding Package",
                    GuestTierLabel = "Up to 150 guests",
                    PriceDisplay = "$3,000",
                    PriceCents = 300000,
                    IsActive = true,
                    IsSample = true,
                    IsDraft = false
                },
                new EventPackage
                {
                    Id = draftPkgId,
                    TenantId = _tenantBId,
                    Slug = "draft-wedding",
                    Name = "Draft Wedding Package",
                    GuestTierLabel = "Up to 100 guests",
                    PriceDisplay = "$2,500",
                    PriceCents = 250000,
                    IsActive = true,
                    IsSample = false,
                    IsDraft = true
                });

            db.Leads.Add(new Lead
            {
                Id = leadId,
                TenantId = _tenantBId,
                CustomerUserId = _customerUserId,
                FullName = "Alex Customer",
                Email = "alex@example.com",
                Source = "Inquiry",
                Status = "New",
                CreatedAtUtc = FixedUtcNow
            });

            db.EventReservations.Add(new EventReservation
            {
                Id = reservationId,
                TenantId = _tenantBId,
                LeadId = leadId,
                CustomerUserId = _customerUserId,
                EventDate = new DateOnly(2027, 6, 15),
                SelectedSpaceIdsJson = "[]",
                PackageId = realPkgId,
                PackageName = "Real Wedding Package",
                SelectedOptionsJson = "[]",
                Status = "PendingDeposit",
                TotalContractCents = 450000,
                DepositPaidCents = 0,
                CreatedAtUtc = FixedUtcNow
            });

            await db.SaveChangesAsync();
        }

        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(true);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(_tenantBId);

        var customerUser = Substitute.For<ICurrentUserService>();
        customerUser.IsAuthenticated.Returns(true);
        customerUser.UserId.Returns(_customerUserId);
        customerUser.TenantId.Returns(_tenantBId);
        customerUser.FullName.Returns("Alex Customer");
        customerUser.Email.Returns("alex@example.com");
        customerUser.Roles.Returns(new[] { AppRoles.VenueCustomer });

        var dbFactory = new TenantScopedDbContextFactory(_dbOptions, tenantContext);
        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        // 1. Storefront excludes sample & draft packages
        var storefrontService = new StorefrontCatalogService(dbFactory, tenantContext);
        var publicPackages = await storefrontService.GetPublicPackagesAsync();
        publicPackages.Succeeded.Should().BeTrue();
        publicPackages.Value!.Select(p => p.Id).Should().Equal(realPkgId);

        var snapshot = await storefrontService.GetStorefrontSnapshotAsync();
        snapshot.Succeeded.Should().BeTrue();
        snapshot.Value!.Packages.Select(p => p.Id).Should().Equal(realPkgId);

        // 2. Payment checkout rejects sample by ID and draft by Name
        var paymentProviderFactory = Substitute.For<IPaymentProviderFactory>();
        var notificationService = Substitute.For<INotificationService>();
        var paymentService = new PaymentService(
            dbFactory,
            tenantContext,
            customerUser,
            paymentProviderFactory,
            notificationService,
            Options.Create(new PaymentOptions()),
            new EphemeralDataProtectionProvider(),
            fixedTime,
            NullLogger<PaymentService>.Instance);

        var sampleIdCheckout = await paymentService.CreateCheckoutSessionAsync(new CreateCheckoutRequest(
            PaymentType: PaymentTypes.Deposit,
            ReservationId: null,
            EventDate: new DateOnly(2027, 7, 10),
            FullName: "Alex Customer",
            Email: "alex@example.com",
            Phone: null,
            EventType: "Wedding",
            PackageName: "Sample Wedding Package",
            AcceptedNonRefundableTerms: true,
            PackageId: samplePkgId));
        sampleIdCheckout.Succeeded.Should().BeFalse();
        sampleIdCheckout.StatusCode.Should().Be(400);

        var draftNameCheckout = await paymentService.CreateCheckoutSessionAsync(new CreateCheckoutRequest(
            PaymentType: PaymentTypes.Deposit,
            ReservationId: null,
            EventDate: new DateOnly(2027, 7, 11),
            FullName: "Alex Customer",
            Email: "alex@example.com",
            Phone: null,
            EventType: "Wedding",
            PackageName: "Draft Wedding Package",
            AcceptedNonRefundableTerms: true,
            PackageId: null));
        draftNameCheckout.Succeeded.Should().BeFalse();
        draftNameCheckout.StatusCode.Should().Be(400);

        // 3. Package modeler rejects sample package ID
        var modelerService = new PackageModelerService(dbFactory, tenantContext, customerUser, fixedTime);
        var modelerResult = await modelerService.SaveModelAsync(new SavePackageModelRequest(
            Name: "My Estimate",
            EventDate: new DateOnly(2027, 7, 12),
            EventType: "Wedding",
            GuestCount: 120,
            EventDurationHours: 6m,
            IncludesAlcoholService: false,
            SpaceId: null,
            PackageId: samplePkgId,
            VendorAddOns: null,
            Notes: null));
        modelerResult.Succeeded.Should().BeFalse();
        modelerResult.StatusCode.Should().Be(400);

        // 4. Customer portal excludes sample/draft in overview & rejects sample in reservation update
        var portalService = new CustomerPortalService(
            dbFactory,
            tenantContext,
            customerUser,
            Substitute.For<ITourSlotEngine>(),
            Substitute.For<ICalendarSyncService>(),
            paymentService,
            fixedTime);

        var portalOverview = await portalService.GetOverviewAsync();
        portalOverview.Succeeded.Should().BeTrue();
        portalOverview.Value!.AvailablePackages.Select(p => p.Id).Should().Equal(realPkgId);

        var portalUpdate = await portalService.UpdateReservationOptionsAsync(
            reservationId,
            new UpdateReservationOptionsRequest(
                SelectedSpaceIds: [],
                PackageId: samplePkgId,
                SelectedOptions: []));
        portalUpdate.Succeeded.Should().BeFalse();
        portalUpdate.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task DeletingLastRealPackage_RevertsPackagesStep_AndEnforcesTenantIsolation()
    {
        var tenantBPackageId = Guid.NewGuid();
        await using (var db = await CreateDbContextFactory(null).CreateDbContextAsync())
        {
            db.EventPackages.Add(new EventPackage
            {
                Id = tenantBPackageId,
                TenantId = _tenantBId,
                Slug = "other-tenant-pkg",
                Name = "Other Venue Package",
                GuestTierLabel = "Up to 100",
                PriceDisplay = "$2,000",
                PriceCents = 200000,
                IsActive = true,
                IsSample = false,
                IsDraft = false
            });
            await db.SaveChangesAsync();
        }

        var (packagesService, checklistService) = CreateSetupServices(
            _tenantAId,
            _managerUserId,
            VenueMembershipRoles.Manager);

        var created = await packagesService.CreatePackageAsync(new SaveSetupPackageRequest(
            Name: "Signature Reception",
            GuestTierLabel: "Up to 150 guests",
            PriceCents: 400000,
            IsDraft: false,
            IsSample: false,
            IsActive: true));
        created.Succeeded.Should().BeTrue();

        var beforeDelete = await checklistService.GetChecklistAsync();
        beforeDelete.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Packages).Status
            .Should().Be(SetupStepStatuses.Complete);

        // Cross-tenant delete rejected with 404
        var crossTenantDelete = await packagesService.DeletePackageAsync(tenantBPackageId);
        crossTenantDelete.Succeeded.Should().BeFalse();
        crossTenantDelete.StatusCode.Should().Be(404);

        // Delete last real active package reverts step
        var deleteResult = await packagesService.DeletePackageAsync(created.Value!.Id);
        deleteResult.Succeeded.Should().BeTrue();
        deleteResult.Value!.RealActivePackageCount.Should().Be(0);

        var afterDelete = await checklistService.GetChecklistAsync();
        afterDelete.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Packages).Status
            .Should().Be(SetupStepStatuses.NotStarted);
    }

    [Fact]
    public async Task VenueOwnedAddOns_ValidatePricingModels_CompleteAddOnsStep_AndRecordAudit()
    {
        var (packagesService, checklistService) = CreateSetupServices(
            _tenantAId,
            _managerUserId,
            VenueMembershipRoles.Manager);

        var invalidModel = await packagesService.CreateAddOnAsync(new SaveSetupAddOnRequest(
            Name: "Bad Model Extra",
            PricingModel: "UnknownModel",
            UnitPriceCents: 10000));
        invalidModel.Succeeded.Should().BeFalse();
        invalidModel.StatusCode.Should().Be(400);

        var negativePrice = await packagesService.CreateAddOnAsync(new SaveSetupAddOnRequest(
            Name: "Negative Price Extra",
            PricingModel: VendorPricingModels.Flat,
            UnitPriceCents: -500));
        negativePrice.Succeeded.Should().BeFalse();
        negativePrice.StatusCode.Should().Be(400);

        var created = await packagesService.CreateAddOnAsync(new SaveSetupAddOnRequest(
            Name: "Extra Event Hour",
            Description: "Extend reception time by one hour.",
            PricingModel: VendorPricingModels.PerHour,
            UnitPriceCents: 25000,
            IsDraft: false,
            IsSample: false,
            IsActive: true));

        created.Succeeded.Should().BeTrue();
        created.StatusCode.Should().Be(201);
        created.Value!.PricingModel.Should().Be(VendorPricingModels.PerHour);
        created.Value.UnitPriceCents.Should().Be(25000);

        var checklist = await checklistService.GetChecklistAsync();
        checklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.AddOns).Status
            .Should().Be(SetupStepStatuses.Complete);

        await using var db = await CreateDbContextFactory(null).CreateDbContextAsync();
        var audit = await db.SetupAuditEntries
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _tenantAId && a.Action == "SetupAddOnCreated");
        audit.Should().NotBeNull();
    }

    [Fact]
    public async Task UpdatePaymentRulesAsync_ValidatesBounds_UpdatesTenantRules_AndReturnsFeeDisclosure()
    {
        var (packagesService, _) = CreateSetupServices(
            _tenantAId,
            _managerUserId,
            VenueMembershipRoles.Manager);

        var invalidDeposit = await packagesService.UpdatePaymentRulesAsync(
            new UpdateSetupPaymentRulesRequest(-100, true, 30));
        invalidDeposit.Succeeded.Should().BeFalse();
        invalidDeposit.StatusCode.Should().Be(400);

        var invalidDays = await packagesService.UpdatePaymentRulesAsync(
            new UpdateSetupPaymentRulesRequest(50000, true, 500));
        invalidDays.Succeeded.Should().BeFalse();
        invalidDays.StatusCode.Should().Be(400);

        var updated = await packagesService.UpdatePaymentRulesAsync(
            new UpdateSetupPaymentRulesRequest(75000, true, 45));
        updated.Succeeded.Should().BeTrue();
        updated.Value!.DepositAmountCents.Should().Be(75000);
        updated.Value.BalanceDueDaysBeforeEvent.Should().Be(45);

        var overview = await packagesService.GetOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.PaymentRules.DepositAmountCents.Should().Be(75000);
        overview.Value.PaymentRules.BalanceDueDaysBeforeEvent.Should().Be(45);
        overview.Value.FeeDisclosureTitle.Should().Contain("100%");
        overview.Value.FeeDisclosureBody.Should().Contain("Stripe");
    }

    [Fact]
    public async Task ReadOnlyMember_CanViewOverview_ButAllMutationsReturn403Forbidden()
    {
        var (packagesService, _) = CreateSetupServices(
            _tenantAId,
            _readOnlyUserId,
            VenueMembershipRoles.ReadOnly);

        var overview = await packagesService.GetOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.CanEdit.Should().BeFalse();

        var createPkg = await packagesService.CreatePackageAsync(new SaveSetupPackageRequest(
            Name: "Blocked Package",
            IsDraft: true));
        createPkg.Succeeded.Should().BeFalse();
        createPkg.StatusCode.Should().Be(403);

        var updateRules = await packagesService.UpdatePaymentRulesAsync(
            new UpdateSetupPaymentRulesRequest(50000, true, 30));
        updateRules.Succeeded.Should().BeFalse();
        updateRules.StatusCode.Should().Be(403);

        var createAddOn = await packagesService.CreateAddOnAsync(new SaveSetupAddOnRequest(
            Name: "Blocked Add-On",
            PricingModel: VendorPricingModels.Flat,
            UnitPriceCents: 10000));
        createAddOn.Succeeded.Should().BeFalse();
        createAddOn.StatusCode.Should().Be(403);
    }

    private sealed class TenantScopedDbContextFactory(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

public sealed class Slice110SetupPackagesUiTests : TestContext
{
    private static SetupPackagesOverviewDto CreateOverview(bool canEdit) =>
        new(
            VenueName: "Willow Creek Barn",
            CanEdit: canEdit,
            IsPackagesStepComplete: false,
            IsAddOnsStepComplete: true,
            RealActivePackageCount: 0,
            DraftOrSamplePackageCount: 1,
            RealActiveAddOnCount: 1,
            DraftOrSampleAddOnCount: 0,
            FeeDisclosureTitle: "100% of customer payments go directly to your venue",
            FeeDisclosureBody: "Customers pay your venue's own Stripe account directly. ZeroCoolVenue charges zero commission and zero split payouts—only your separate monthly SaaS subscription.",
            PaymentRules: new SetupPaymentRulesDto(50000, true, 30),
            Packages:
            [
                new SetupPackageItemDto(
                    Id: Guid.NewGuid(),
                    Slug: "starter-sample",
                    Name: "Starter Wedding Sample",
                    GuestTierLabel: "Up to 150 guests",
                    DurationLabel: "8 hours",
                    Description: "Sample wedding package",
                    IncludedSpaces: [],
                    Features: ["Tables & chairs"],
                    PriceDisplay: "$3,500",
                    PriceCents: 350000,
                    SortOrder: 1,
                    IsActive: true,
                    IsSample: true,
                    IsDraft: false,
                    IsBookable: false)
            ],
            AddOns:
            [
                new SetupAddOnItemDto(
                    Id: Guid.NewGuid(),
                    Name: "Extra Event Hour",
                    Description: "Add one extra hour to your event.",
                    PricingModel: VendorPricingModels.PerHour,
                    UnitPriceCents: 25000,
                    IsSample: false,
                    IsDraft: false,
                    IsActive: true,
                    SortOrder: 1,
                    UpdatedAtUtc: DateTimeOffset.UtcNow)
            ],
            PackageExamples: SetupPackageExamples.Packages,
            AddOnExamples: SetupPackageExamples.AddOns);

    [Fact]
    public void VenueAdminSetupPackages_RendersFeeDisclosureSampleWarningAndStarterExamples()
    {
        var service = Substitute.For<ISetupPackagesService>();
        service.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(CreateOverview(canEdit: true)));

        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminSetupPackages>();

        cut.Find("[data-testid='setup-fee-disclosure']").TextContent.Should().Contain("100%");
        cut.Find("[data-testid='setup-fee-disclosure']").TextContent.Should().Contain("Stripe");
        cut.Find("[data-testid='setup-packages-sample-warning']").TextContent.Should().Contain("cannot be booked");
        cut.Find("[data-testid='setup-addons-list']").TextContent.Should().Contain("Extra Event Hour");

        // Clicking a starter example pre-fills the package name input
        var firstExampleKey = SetupPackageExamples.Packages[0].Key;
        cut.Find($"[data-testid='use-package-example-{firstExampleKey}']").Click();
        cut.Find("[data-testid='pkg-name-input']").GetAttribute("value")
            .Should().Be(SetupPackageExamples.Packages[0].Name);
    }

    [Fact]
    public void VenueAdminSetupPackages_WhenReadOnly_DisablesControlsAndShowsNotice()
    {
        var service = Substitute.For<ISetupPackagesService>();
        service.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(CreateOverview(canEdit: false)));

        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminSetupPackages>();

        cut.Find("[data-testid='setup-packages-readonly-notice']").TextContent.Should().Contain("read-only access");
        cut.Find("[data-testid='save-pkg-draft-btn']").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='publish-pkg-btn']").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='save-payment-rules-btn']").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='publish-addon-btn']").HasAttribute("disabled").Should().BeTrue();
    }
}
