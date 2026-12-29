using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice115SetupGoLiveServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private Guid _readyTenantId;
    private Guid _incompleteTenantId;
    private Guid _ownerUserId;
    private Guid _managerUserId;
    private Guid _readOnlyUserId;
    private Guid _adminUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice115_golive_{Guid.NewGuid():N}";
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

        _readyTenantId = Guid.NewGuid();
        _incompleteTenantId = Guid.NewGuid();
        _ownerUserId = Guid.NewGuid();
        _managerUserId = Guid.NewGuid();
        _readOnlyUserId = Guid.NewGuid();
        _adminUserId = Guid.NewGuid();

        var adminRoleId = Guid.NewGuid();
        db.Roles.Add(new IdentityRole<Guid>
        {
            Id = adminRoleId,
            Name = AppRoles.Administrator,
            NormalizedName = AppRoles.Administrator.ToUpperInvariant()
        });

        db.Users.AddRange(
            new ApplicationUser
            {
                Id = _ownerUserId,
                UserName = "owner@grandview.com",
                NormalizedUserName = "OWNER@GRANDVIEW.COM",
                Email = "owner@grandview.com",
                NormalizedEmail = "OWNER@GRANDVIEW.COM",
                FullName = "Alex Owner",
                TenantId = _readyTenantId,
                IsActive = true,
                CreatedAtUtc = FixedUtcNow.AddDays(-5)
            },
            new ApplicationUser
            {
                Id = _adminUserId,
                UserName = "david@zerocoolvenue.com",
                NormalizedUserName = "DAVID@ZEROCOOLVENUE.COM",
                Email = "david@zerocoolvenue.com",
                NormalizedEmail = "DAVID@ZEROCOOLVENUE.COM",
                FullName = "David Platform Admin",
                TenantId = null,
                IsActive = true,
                CreatedAtUtc = FixedUtcNow.AddDays(-30)
            });

        db.UserRoles.Add(new IdentityUserRole<Guid>
        {
            UserId = _adminUserId,
            RoleId = adminRoleId
        });

        var readyTenant = new Tenant
        {
            Id = _readyTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            ContactEmail = "events@grandview.com",
            ContactPhone = "512-555-0100",
            AddressLine = "500 Manor Way",
            CityStateZip = "Austin, TX 78701",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            IsSitePublished = false,
            ThemeJson = """{"PrimaryColor":"#1b3b2b"}""",
            BookingRulesJson = "{}",
            PaymentRulesJson = "{}",
            ProviderConfigJson = "{}",
            HomePageConfigJson = """{"Hero":{"BackgroundImageUrl":"/uploads/hero.jpg"}}""",
            LocalizationConfigJson = """{"EnabledCultureCodes":["en-US","es-MX"]}""",
            CreatedAtUtc = FixedUtcNow.AddDays(-3)
        };

        var incompleteTenant = new Tenant
        {
            Id = _incompleteTenantId,
            Name = "Incomplete Hall",
            Slug = "incomplete-hall",
            ContactEmail = string.Empty,
            AddressLine = string.Empty,
            CityStateZip = string.Empty,
            TimeZoneId = "America/Chicago",
            IsActive = true,
            IsSitePublished = false,
            ThemeJson = "{}",
            BookingRulesJson = "{}",
            PaymentRulesJson = "{}",
            ProviderConfigJson = "{}",
            CreatedAtUtc = FixedUtcNow.AddDays(-1)
        };

        db.Tenants.AddRange(readyTenant, incompleteTenant);

        db.TenantDomains.Add(new TenantDomain
        {
            Id = Guid.NewGuid(),
            TenantId = _readyTenantId,
            HostName = "grandview-manor.zerocoolvenue.com",
            IsPrimary = true,
            VerificationStatus = DomainVerificationStatuses.Verified,
            VerifiedAtUtc = FixedUtcNow.AddDays(-3)
        });

        db.UserVenueMemberships.Add(new UserVenueMembership
        {
            Id = Guid.NewGuid(),
            UserId = _ownerUserId,
            TenantId = _readyTenantId,
            Role = VenueMembershipRoles.Owner,
            IsPrimaryOwner = true,
            IsActive = true,
            CreatedAtUtc = FixedUtcNow.AddDays(-3),
            UpdatedAtUtc = FixedUtcNow.AddDays(-3)
        });

        // Satisfy required steps on readyTenant: Basics (above), StartingDesign (ThemeJson),
        // PhotosHero (Hero media), Packages (1 real active package), Payments (Connected Stripe)
        db.GalleryMedia.Add(new GalleryMedia
        {
            Id = Guid.NewGuid(),
            TenantId = _readyTenantId,
            Title = "Main Hall Hero",
            Category = "Ceremony",
            StorageKey = "hero-1.jpg",
            PublicUrl = "/uploads/hero-1.jpg",
            AltText = "Main Hall Hero",
            MediaSlot = SetupMediaSlots.Hero,
            UsageScope = "Gallery",
            IsPublished = true,
            IsSample = false,
            SortOrder = 1,
            CreatedAtUtc = FixedUtcNow.AddDays(-2)
        });

        db.EventPackages.Add(new EventPackage
        {
            Id = Guid.NewGuid(),
            TenantId = _readyTenantId,
            Slug = "classic-wedding",
            Name = "Classic Wedding",
            GuestTierLabel = "Up to 150 guests",
            PriceDisplay = "$5,500",
            PriceCents = 550000,
            IsActive = true,
            IsSample = false,
            IsDraft = false,
            SortOrder = 1
        });

        db.VenueStripeConnections.Add(new VenueStripeConnection
        {
            Id = Guid.NewGuid(),
            TenantId = _readyTenantId,
            StripeAccountId = "acct_ready_test",
            State = StripeConnectionStates.Connected,
            ChargesEnabled = true,
            PayoutsEnabled = true,
            DetailsSubmitted = true,
            IsLiveMode = false,
            RequirementsDueJson = "[]",
            ConnectedAtUtc = FixedUtcNow.AddHours(-6),
            LastRefreshedAtUtc = FixedUtcNow.AddHours(-1),
            UpdatedAtUtc = FixedUtcNow.AddHours(-1)
        });

        // Add non-blocking warnings: deferred contract + 1 pending vendor
        db.VenueSetupProgress.Add(new VenueSetupProgress
        {
            Id = Guid.NewGuid(),
            TenantId = _readyTenantId,
            State = SetupProgressStates.InSetup,
            ProgressPercent = 80,
            ContractDeferred = true,
            ContractDeferredAtUtc = FixedUtcNow.AddHours(-5),
            ContractDeferredByUserId = _ownerUserId,
            StartedAtUtc = FixedUtcNow.AddDays(-3),
            LastActivityAtUtc = FixedUtcNow.AddHours(-1),
            CreatedAtUtc = FixedUtcNow.AddDays(-3),
            UpdatedAtUtc = FixedUtcNow.AddHours(-1)
        });

        var vendorAccountId = Guid.NewGuid();
        db.VendorAccounts.Add(new VendorAccount
        {
            Id = vendorAccountId,
            BusinessName = "Sunburst Catering",
            PrimaryCategory = "Catering",
            ContactName = "Chef Sam",
            Email = "sam@sunburst.com",
            CreatedAtUtc = FixedUtcNow.AddDays(-2),
            UpdatedAtUtc = FixedUtcNow.AddDays(-2)
        });

        db.VenueVendors.Add(new VenueVendor
        {
            Id = Guid.NewGuid(),
            TenantId = _readyTenantId,
            VendorAccountId = vendorAccountId,
            ApprovalStatus = VenueVendorApprovalStatuses.Invited,
            IsVisibleOnStorefront = false,
            CreatedAtUtc = FixedUtcNow.AddDays(-1),
            UpdatedAtUtc = FixedUtcNow.AddDays(-1)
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
        SetupGoLiveService GoLiveService,
        ITenantResolver TenantResolver,
        INotificationService NotificationService) CreateVenueGoLiveService(
        Guid tenantId,
        Guid userId,
        string role,
        int translationNeededCount = 2,
        int placeholderCopyWarningCount = 0,
        SelfServeSetupPolicyOptions? policyOptions = null)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(true);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(userId);
        currentUser.IsAdministrator.Returns(false);
        currentUser.FullName.Returns("Alex Owner");

        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(userId, tenantId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                "owner@grandview.com",
                "Alex Owner",
                tenantId,
                "Grandview Manor",
                "grandview-manor",
                role,
                role == VenueMembershipRoles.Owner,
                true,
                FixedUtcNow.AddDays(-3),
                FixedUtcNow.AddDays(-3)));

        var effectivePolicy = policyOptions ?? new SelfServeSetupPolicyOptions();
        var dbFactory = CreateDbContextFactory(tenantId);
        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        var checklistService = new SetupChecklistService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            Options.Create(effectivePolicy),
            fixedTime);

        var languagesService = Substitute.For<ISetupLanguagesService>();
        languagesService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new SetupLanguagesOverviewDto(
                VenueName: "Grandview Manor",
                VenueSlug: "grandview-manor",
                CanEdit: true,
                IsStepComplete: true,
                CompletionSource: SetupCompletionSources.Automatic,
                SingleLanguageConfirmed: false,
                EnabledNonDefaultCount: 1,
                TotalAreaCount: 2,
                TotalTranslationNeededCount: translationNeededCount,
                TotalNeedsHelpCount: 0,
                TotalOwnerTodoCount: translationNeededCount,
                TotalTranslatedCount: 0,
                PlaceholderCopyWarningCount: placeholderCopyWarningCount,
                BlocksGoLiveOnMissingTranslations: effectivePolicy.BlockGoLiveOnMissingTranslations,
                FallbackPolicyNote: "English fallback active.",
                NonBlockingPolicyNote: "Translations do not block go-live.",
                SupportedLanguages:
                [
                    new SetupLanguageOptionDto("en-US", "English (US)", "English", string.Empty, true, true, false, "ltr", 2, 2, 0, 0, 0),
                    new SetupLanguageOptionDto("es-MX", "Spanish (Mexico)", "Español", "es", false, true, false, "ltr", 0, 2, translationNeededCount, 0, placeholderCopyWarningCount)
                ],
                PlaceholderWarnings: [],
                Areas: [])));

        var tenantResolver = Substitute.For<ITenantResolver>();
        var notificationService = Substitute.For<INotificationService>();
        notificationService.SendPlatformEmailAsync(Arg.Any<SendTemplatedEmailRequest>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(NotificationResult.Ok(new NotificationDispatchResponse(
                Guid.NewGuid(), NotificationChannels.Email, EmailProviders.Stub, NotificationTemplates.SetupGoLiveRequested,
                "david@zerocoolvenue.com", "Sent", "stub-1", null, FixedUtcNow)));
        notificationService.SendTemplatedEmailForTenantAsync(Arg.Any<Guid>(), Arg.Any<SendTemplatedEmailRequest>(), Arg.Any<CancellationToken>())
            .Returns(NotificationResult.Ok(new NotificationDispatchResponse(
                Guid.NewGuid(), NotificationChannels.Email, EmailProviders.Stub, NotificationTemplates.SetupGoLiveApproved,
                "owner@grandview.com", "Sent", "stub-2", null, FixedUtcNow)));

        var service = new SetupGoLiveService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            checklistService,
            languagesService,
            tenantResolver,
            notificationService,
            Options.Create(effectivePolicy),
            Options.Create(new NotificationOptions()),
            fixedTime,
            NullLogger<SetupGoLiveService>.Instance);

        return (service, tenantResolver, notificationService);
    }

    private (
        PlatformGoLiveReviewService ReviewService,
        ITenantResolver TenantResolver,
        INotificationService NotificationService) CreatePlatformReviewService(
        bool isAdministrator = true,
        SelfServeSetupPolicyOptions? policyOptions = null)
    {
        var dbFactory = CreateDbContextFactory(tenantId: null);
        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(isAdministrator ? _adminUserId : _ownerUserId);
        currentUser.IsAdministrator.Returns(isAdministrator);
        currentUser.FullName.Returns(isAdministrator ? "David Platform Admin" : "Alex Owner");

        var tenantResolver = Substitute.For<ITenantResolver>();
        var notificationService = Substitute.For<INotificationService>();
        notificationService.SendTemplatedEmailForTenantAsync(Arg.Any<Guid>(), Arg.Any<SendTemplatedEmailRequest>(), Arg.Any<CancellationToken>())
            .Returns(NotificationResult.Ok(new NotificationDispatchResponse(
                Guid.NewGuid(), NotificationChannels.Email, EmailProviders.Stub, NotificationTemplates.SetupGoLiveApproved,
                "owner@grandview.com", "Sent", "stub-3", null, FixedUtcNow)));

        var service = new PlatformGoLiveReviewService(
            dbFactory,
            currentUser,
            tenantResolver,
            notificationService,
            Options.Create(policyOptions ?? new SelfServeSetupPolicyOptions()),
            Options.Create(new TenancyOptions()),
            new FixedTimeProvider(FixedUtcNow),
            NullLogger<PlatformGoLiveReviewService>.Instance);

        return (service, tenantResolver, notificationService);
    }

    [Fact]
    public async Task GetOverviewAsync_BuildsLanguagePreviewLinksAndExplicitNonBlockingWarnings()
    {
        var (service, _, _) = CreateVenueGoLiveService(_readyTenantId, _ownerUserId, VenueMembershipRoles.Owner);

        var result = await service.GetOverviewAsync();

        result.Succeeded.Should().BeTrue();
        var overview = result.Value!;
        overview.CanRequestGoLive.Should().BeTrue();
        overview.Blockers.Should().BeEmpty();
        overview.ContractDeferred.Should().BeTrue();
        overview.PendingVendorCount.Should().Be(1);
        overview.TranslationNeededCount.Should().Be(2);
        overview.Warnings.Should().Contain(w => w.Category == SetupGoLiveWarningCategories.Contract);
        overview.Warnings.Should().Contain(w => w.Category == SetupGoLiveWarningCategories.Vendors);
        overview.Warnings.Should().Contain(w => w.Category == SetupGoLiveWarningCategories.Translations);
        overview.PreviewLinks.Should().Contain(l => l.CultureCode == "en-US" && l.PreviewPath == "/?preview=true");
        overview.PreviewLinks.Should().Contain(l => l.CultureCode == "es-MX" && l.PreviewPath == "/es/?preview=true");
    }

    [Fact]
    public async Task RequestGoLiveAsync_UnderFirstGoLiveOnly_QueuesPendingSnapshotAndRejectsDuplicate()
    {
        var (service, _, notifications) = CreateVenueGoLiveService(_readyTenantId, _ownerUserId, VenueMembershipRoles.Owner);

        var first = await service.RequestGoLiveAsync(new RequestGoLiveRequest("Ready for launch check!"));

        first.Succeeded.Should().BeTrue();
        first.Value!.WentLiveImmediately.Should().BeFalse();
        first.Value.SetupState.Should().Be(SetupProgressStates.AwaitingReview);
        first.Value.Review.Decision.Should().Be(GoLiveReviewDecisions.Pending);
        first.Value.Review.GateModeApplied.Should().Be(GoLiveGateModes.FirstGoLiveOnly);

        var dbFactory = CreateDbContextFactory(null);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _readyTenantId);
            tenant.IsSitePublished.Should().BeFalse();

            var progress = await db.VenueSetupProgress.IgnoreQueryFilters().AsNoTracking().SingleAsync(p => p.TenantId == _readyTenantId);
            progress.State.Should().Be(SetupProgressStates.AwaitingReview);

            var review = await db.GoLiveReviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.TenantId == _readyTenantId);
            review.Decision.Should().Be(GoLiveReviewDecisions.Pending);
            using var snap = JsonDocument.Parse(review.ChecklistSnapshotJson);
            snap.RootElement.GetProperty("contractDeferred").GetBoolean().Should().BeTrue();
            snap.RootElement.GetProperty("pendingVendorCount").GetInt32().Should().Be(1);

            var audit = await db.SetupAuditEntries.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(a => a.TenantId == _readyTenantId && a.Action == "GoLiveRequested");
            audit.Should().NotBeNull();
        }

        await notifications.Received(1).SendPlatformEmailAsync(
            Arg.Is<SendTemplatedEmailRequest>(r =>
                r.ToEmail == "david@zerocoolvenue.com"
                && r.TemplateType == NotificationTemplates.SetupGoLiveRequested),
            _readyTenantId,
            Arg.Any<CancellationToken>());

        // Duplicate while pending returns 409 Conflict
        var duplicate = await service.RequestGoLiveAsync(new RequestGoLiveRequest("Second click"));
        duplicate.Succeeded.Should().BeFalse();
        duplicate.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task ApproveReviewAsync_PublishesVenueEvictsCachesAndPreventsReDecision()
    {
        var (venueService, _, _) = CreateVenueGoLiveService(_readyTenantId, _ownerUserId, VenueMembershipRoles.Owner);
        var submitted = await venueService.RequestGoLiveAsync(new RequestGoLiveRequest("Please approve"));
        submitted.Succeeded.Should().BeTrue();
        var reviewId = submitted.Value!.Review.Id;

        var (platformService, tenantResolver, notifications) = CreatePlatformReviewService(isAdministrator: true);

        var queue = await platformService.GetReviewQueueAsync();
        queue.Succeeded.Should().BeTrue();
        queue.Value!.PendingCount.Should().Be(1);
        queue.Value.PendingReviews[0].ReviewId.Should().Be(reviewId);
        queue.Value.PendingReviews[0].WarningsSnapshot.Should().NotBeEmpty();

        var approved = await platformService.ApproveReviewAsync(reviewId, new DecideGoLiveReviewRequest("Looks great!"));
        approved.Succeeded.Should().BeTrue();
        approved.Value!.Decision.Should().Be(GoLiveReviewDecisions.Approved);
        approved.Value.IsSitePublished.Should().BeTrue();
        approved.Value.SetupState.Should().Be(SetupProgressStates.Live);

        var dbFactory = CreateDbContextFactory(null);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _readyTenantId);
            tenant.IsSitePublished.Should().BeTrue();
            tenant.SitePublishedAtUtc.Should().Be(FixedUtcNow);

            var progress = await db.VenueSetupProgress.IgnoreQueryFilters().AsNoTracking().SingleAsync(p => p.TenantId == _readyTenantId);
            progress.State.Should().Be(SetupProgressStates.Live);
            progress.GoLiveAtUtc.Should().Be(FixedUtcNow);

            var review = await db.GoLiveReviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == reviewId);
            review.Decision.Should().Be(GoLiveReviewDecisions.Approved);
            review.DecidedByUserId.Should().Be(_adminUserId);
            review.DecidedAtUtc.Should().Be(FixedUtcNow);
            review.Note.Should().Be("Looks great!");
        }

        tenantResolver.Received(1).EvictSlug("grandview-manor");
        tenantResolver.Received(1).EvictHost("grandview-manor.zerocoolvenue.com");

        await notifications.Received(1).SendTemplatedEmailForTenantAsync(
            _readyTenantId,
            Arg.Is<SendTemplatedEmailRequest>(r =>
                r.ToEmail == "owner@grandview.com"
                && r.TemplateType == NotificationTemplates.SetupGoLiveApproved),
            Arg.Any<CancellationToken>());

        // Re-deciding an already-approved review fails with 409 Conflict
        var secondDecision = await platformService.ApproveReviewAsync(reviewId, new DecideGoLiveReviewRequest("Again"));
        secondDecision.Succeeded.Should().BeFalse();
        secondDecision.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task RequestChangesAsync_RequiresClearNotesKeepsUnpublishedAndAllowsNewResubmissionRow()
    {
        var (venueService, _, _) = CreateVenueGoLiveService(_readyTenantId, _ownerUserId, VenueMembershipRoles.Owner);
        var submitted = await venueService.RequestGoLiveAsync();
        var reviewId = submitted.Value!.Review.Id;

        var (platformService, _, notifications) = CreatePlatformReviewService(isAdministrator: true);

        var blankNotes = await platformService.RequestChangesAsync(reviewId, new DecideGoLiveReviewRequest("   "));
        blankNotes.Succeeded.Should().BeFalse();
        blankNotes.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        var rejected = await platformService.RequestChangesAsync(
            reviewId,
            new DecideGoLiveReviewRequest("Please replace the temporary hero caption."));

        rejected.Succeeded.Should().BeTrue();
        rejected.Value!.Decision.Should().Be(GoLiveReviewDecisions.ChangesRequested);
        rejected.Value.IsSitePublished.Should().BeFalse();
        rejected.Value.SetupState.Should().Be(SetupProgressStates.ChangesRequested);

        await notifications.Received(1).SendTemplatedEmailForTenantAsync(
            _readyTenantId,
            Arg.Is<SendTemplatedEmailRequest>(r =>
                r.TemplateType == NotificationTemplates.SetupGoLiveChangesRequested
                && r.Tokens["ReviewerNote"].Contains("temporary hero caption", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());

        // Owner can now resubmit, creating a second immutable GoLiveReview row
        var resubmitted = await venueService.RequestGoLiveAsync(new RequestGoLiveRequest("Updated hero caption."));
        resubmitted.Succeeded.Should().BeTrue();
        resubmitted.Value!.Review.Id.Should().NotBe(reviewId);

        var dbFactory = CreateDbContextFactory(null);
        await using var db = await dbFactory.CreateDbContextAsync();
        var reviews = await db.GoLiveReviews.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.TenantId == _readyTenantId)
            .ToListAsync();
        reviews.Should().HaveCount(2);
        reviews.Should().Contain(r => r.Id == reviewId && r.Decision == GoLiveReviewDecisions.ChangesRequested);
        reviews.Should().Contain(r => r.Id == resubmitted.Value.Review.Id && r.Decision == GoLiveReviewDecisions.Pending);
    }

    [Fact]
    public async Task AutoApproveGateOverride_PublishesImmediatelyWithImmutableApprovedReview()
    {
        var (platformService, _, _) = CreatePlatformReviewService(isAdministrator: true);
        var gateUpdate = await platformService.UpdateTenantGateModeOverrideAsync(
            _readyTenantId,
            new UpdateVenueGoLiveGateModeRequest(GoLiveGateModes.AutoApprove));
        gateUpdate.Succeeded.Should().BeTrue();

        var (venueService, tenantResolver, notifications) = CreateVenueGoLiveService(
            _readyTenantId,
            _ownerUserId,
            VenueMembershipRoles.Owner);

        var goLive = await venueService.RequestGoLiveAsync();

        goLive.Succeeded.Should().BeTrue();
        goLive.Value!.WentLiveImmediately.Should().BeTrue();
        goLive.Value.SetupState.Should().Be(SetupProgressStates.Live);
        goLive.Value.EffectiveGateMode.Should().Be(GoLiveGateModes.AutoApprove);
        goLive.Value.Review.Decision.Should().Be(GoLiveReviewDecisions.Approved);
        goLive.Value.Review.GateModeApplied.Should().Be(GoLiveGateModes.AutoApprove);

        tenantResolver.Received(1).EvictSlug("grandview-manor");
        await notifications.Received(1).SendTemplatedEmailForTenantAsync(
            _readyTenantId,
            Arg.Is<SendTemplatedEmailRequest>(r => r.TemplateType == NotificationTemplates.SetupGoLiveApproved),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AuthorizationAndReadinessGuards_EnforceOwnerAdminAndRequiredSteps()
    {
        var (incompleteOwnerService, _, _) = CreateVenueGoLiveService(_incompleteTenantId, _ownerUserId, VenueMembershipRoles.Owner);
        var blocked = await incompleteOwnerService.RequestGoLiveAsync();
        blocked.Succeeded.Should().BeFalse();
        blocked.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        var (managerService, _, _) = CreateVenueGoLiveService(_readyTenantId, _managerUserId, VenueMembershipRoles.Manager);
        var managerAttempt = await managerService.RequestGoLiveAsync();
        managerAttempt.Succeeded.Should().BeFalse();
        managerAttempt.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var (readOnlyService, _, _) = CreateVenueGoLiveService(_readyTenantId, _readOnlyUserId, VenueMembershipRoles.ReadOnly);
        var readOnlyAttempt = await readOnlyService.RequestGoLiveAsync();
        readOnlyAttempt.Succeeded.Should().BeFalse();
        readOnlyAttempt.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var (nonAdminPlatformService, _, _) = CreatePlatformReviewService(isAdministrator: false);
        (await nonAdminPlatformService.GetReviewQueueAsync()).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await nonAdminPlatformService.ApproveReviewAsync(Guid.NewGuid())).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await nonAdminPlatformService.RequestChangesAsync(Guid.NewGuid(), new DecideGoLiveReviewRequest("note"))).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await nonAdminPlatformService.UpdateTenantGateModeOverrideAsync(_readyTenantId, new UpdateVenueGoLiveGateModeRequest(GoLiveGateModes.AutoApprove)))
            .StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class TenantScopedDbContextFactory(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}

public sealed class Slice115SetupGoLiveUiTests : TestContext
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void VenueAdminSetupGoLive_RendersPreviewControlsWarningsFeedbackAndOwnerOnlySubmit()
    {
        var overviewOwner = BuildOverview(isOwner: true, canEdit: true, setupState: SetupProgressStates.ChangesRequested);
        var service = Substitute.For<ISetupGoLiveService>();
        service.GetOverviewAsync(Arg.Any<CancellationToken>()).Returns(SetupResult.Ok(overviewOwner));
        Services.AddSingleton(service);

        var ownerCut = RenderComponent<VenueAdminSetupGoLive>();
        ownerCut.Find("[data-testid='golive-preview-desktop']").Should().NotBeNull();
        ownerCut.Find("[data-testid='golive-preview-mobile']").Should().NotBeNull();
        ownerCut.Find("[data-testid='golive-preview-lang-es-MX']").Should().NotBeNull();
        ownerCut.Find("[data-testid='golive-warnings-list']").TextContent.Should().Contain("Deferred contract");
        ownerCut.Find("[data-testid='golive-changes-feedback']").TextContent.Should().Contain("Fix hero caption");
        ownerCut.Find("[data-testid='golive-submit-btn']").Should().NotBeNull();

        // Manager sees owner-only notice and no submit button
        var overviewManager = BuildOverview(isOwner: false, canEdit: true, setupState: SetupProgressStates.InSetup);
        service.GetOverviewAsync(Arg.Any<CancellationToken>()).Returns(SetupResult.Ok(overviewManager));

        var managerCut = RenderComponent<VenueAdminSetupGoLive>();
        managerCut.Find("[data-testid='golive-owner-only-notice']").Should().NotBeNull();
        managerCut.FindAll("[data-testid='golive-submit-btn']").Should().BeEmpty();
    }

    [Fact]
    public void SuperAdminGoLiveQueue_RendersPendingReviewsWarningsGateModeAndDecisionControls()
    {
        var reviewId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var queueService = Substitute.For<IPlatformGoLiveReviewService>();
        queueService.GetReviewQueueAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new PlatformGoLiveQueueResponse(
                PlatformDefaultGateMode: GoLiveGateModes.FirstGoLiveOnly,
                PendingCount: 1,
                ChangesRequestedCount: 0,
                ApprovedCount: 2,
                PendingReviews:
                [
                    new PlatformGoLiveQueueItemDto(
                        ReviewId: reviewId,
                        TenantId: tenantId,
                        VenueName: "Grandview Manor",
                        VenueSlug: "grandview-manor",
                        PrimaryHostName: "grandview-manor.zerocoolvenue.com",
                        PreviewUrl: "https://grandview-manor.zerocoolvenue.com/?preview=true",
                        SetupState: SetupProgressStates.AwaitingReview,
                        IsSitePublished: false,
                        Decision: GoLiveReviewDecisions.Pending,
                        GateModeApplied: GoLiveGateModes.FirstGoLiveOnly,
                        TenantGateModeOverride: null,
                        RequestedAtUtc: FixedUtcNow,
                        DecidedAtUtc: null,
                        Note: "Ready!",
                        ProgressPercent: 90,
                        WarningCount: 1,
                        ContractDeferred: true,
                        PendingVendorCount: 1,
                        TranslationNeededCount: 2,
                        PlaceholderWarningCount: 0,
                        WarningsSnapshot:
                        [
                            new SetupGoLiveWarningDto(
                                SetupGoLiveWarningCategories.Contract,
                                "Warning",
                                "Contract deferred",
                                "Contract upload was deferred until after launch.",
                                "/admin/setup/contract")
                        ])
                ],
                RecentDecisions: [])));

        Services.AddSingleton(queueService);

        var cut = RenderComponent<SuperAdminGoLiveQueue>();
        cut.Find($"[data-testid='queue-item-{reviewId}']").TextContent.Should().Contain("Grandview Manor");
        cut.Find($"[data-testid='queue-warnings-{reviewId}']").TextContent.Should().Contain("Contract deferred");
        cut.Find($"[data-testid='queue-gate-select-{tenantId}']").Should().NotBeNull();
        cut.Find($"[data-testid='queue-approve-{reviewId}']").Should().NotBeNull();
        cut.Find($"[data-testid='queue-request-changes-{reviewId}']").Should().NotBeNull();
    }

    private static SetupGoLiveOverviewDto BuildOverview(bool isOwner, bool canEdit, string setupState)
    {
        var latestReview = setupState == SetupProgressStates.ChangesRequested
            ? new SetupGoLiveReviewHistoryItemDto(
                Guid.NewGuid(), Guid.NewGuid(), GoLiveReviewDecisions.ChangesRequested,
                GoLiveGateModes.FirstGoLiveOnly, Guid.NewGuid(), FixedUtcNow.AddHours(-2),
                Guid.NewGuid(), FixedUtcNow.AddHours(-1), "Fix hero caption", 90, 2)
            : null;

        return new SetupGoLiveOverviewDto(
            TenantId: Guid.NewGuid(),
            VenueName: "Grandview Manor",
            VenueSlug: "grandview-manor",
            SetupState: setupState,
            IsSitePublished: false,
            SitePublishedAtUtc: null,
            GoLiveAtUtc: null,
            ProgressPercent: 90,
            CompletedApplicableCount: 9,
            TotalApplicableCount: 10,
            EffectiveGateMode: GoLiveGateModes.FirstGoLiveOnly,
            TenantGateModeOverride: null,
            PlatformDefaultGateMode: GoLiveGateModes.FirstGoLiveOnly,
            RequiresPlatformReviewOnNextGoLive: true,
            IsOwner: isOwner,
            CanEdit: canEdit,
            CanRequestGoLive: isOwner,
            HasPendingReview: false,
            CannotRequestReason: isOwner ? null : "Only a Venue Owner can submit a go-live request.",
            ContractDeferred: true,
            PendingVendorCount: 1,
            TranslationNeededCount: 2,
            PlaceholderWarningCount: 0,
            RemainingRecommendedCount: 1,
            Blockers: [],
            Warnings:
            [
                new SetupGoLiveWarningDto(
                    SetupGoLiveWarningCategories.Contract,
                    "Warning",
                    "Deferred contract",
                    "You deferred uploading your rental contract template.",
                    "/admin/setup/contract")
            ],
            PreviewLinks:
            [
                new SetupGoLivePreviewLinkDto("en-US", "English (US)", string.Empty, "/?preview=true", true, false),
                new SetupGoLivePreviewLinkDto("es-MX", "Spanish (Mexico)", "es", "/es/?preview=true", false, false)
            ],
            LatestReview: latestReview,
            ReviewHistory: latestReview is null ? [] : [latestReview]);
    }
}
