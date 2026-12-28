using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Setup;

public sealed class Slice106SetupDataModelTests
{
    [Fact]
    public async Task GlobalQueryFilters_IsolateAllTenTenantScopedSetupEntities_WhileDefinitionsStayGlobal()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 28, 16, 0, 0, TimeSpan.Zero);
        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.AddRange(
                CreateTenant(venueAId, "venue-a", "Venue A", isSitePublished: false, now),
                CreateTenant(venueBId, "venue-b", "Venue B", isSitePublished: false, now));
            await setupDb.SaveChangesAsync();

            await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(setupDb, new FixedTimeProvider(now));

            SeedVenueSetupGraph(setupDb, venueAId, "acct_venue_a", now);
            SeedVenueSetupGraph(setupDb, venueBId, "acct_venue_b", now);
            await setupDb.SaveChangesAsync();
        }

        var venueAContext = new TenantContext();
        venueAContext.SetTenant(CreateResolvedTenant(venueAId, "venue-a", "Venue A"));

        await using var queryDb = new AppDbContext(options, venueAContext);

        var definitions = await queryDb.SetupStepDefinitions.AsNoTracking().ToListAsync();
        var progress = await queryDb.VenueSetupProgress.AsNoTracking().ToListAsync();
        var stepStates = await queryDb.VenueSetupStepStates.AsNoTracking().ToListAsync();
        var addOns = await queryDb.VenueAddOns.AsNoTracking().ToListAsync();
        var contracts = await queryDb.ContractTemplates.AsNoTracking().ToListAsync();
        var stripeConnections = await queryDb.VenueStripeConnections.AsNoTracking().ToListAsync();
        var dfyRequests = await queryDb.DoneForYouRequests.AsNoTracking().ToListAsync();
        var timeEntries = await queryDb.OnboardingTimeEntries.AsNoTracking().ToListAsync();
        var supportTouches = await queryDb.SupportTouches.AsNoTracking().ToListAsync();
        var goLiveReviews = await queryDb.GoLiveReviews.AsNoTracking().ToListAsync();
        var auditEntries = await queryDb.SetupAuditEntries.AsNoTracking().ToListAsync();

        definitions.Should().HaveCount(12);
        progress.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        stepStates.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        addOns.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        contracts.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        stripeConnections.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        dfyRequests.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        timeEntries.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        supportTouches.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        goLiveReviews.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        auditEntries.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
    }

    [Fact]
    public async Task SeedDefaultStepDefinitionsAsync_IsIdempotentAndPreservesAdminReclassification()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 28, 16, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);

        await using var db = new AppDbContext(options, new TenantContext());
        await db.Database.EnsureCreatedAsync();

        var firstAdded = await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, timeProvider);
        firstAdded.Should().Be(12);

        var contractStep = await db.SetupStepDefinitions.SingleAsync(s => s.StepKey == SetupStepKeys.Contract);
        contractStep.Classification.Should().Be(SetupStepClassifications.Recommended);
        contractStep.Classification = SetupStepClassifications.Required;
        await db.SaveChangesAsync();

        var secondAdded = await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, timeProvider);
        secondAdded.Should().Be(0);

        var allSteps = await db.SetupStepDefinitions.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
        allSteps.Should().HaveCount(12);
        allSteps.Select(s => s.StepKey).Should().ContainInOrder(SetupStepKeys.DefaultOrder);
        allSteps.Single(s => s.StepKey == SetupStepKeys.Contract).Classification.Should().Be(SetupStepClassifications.Required);
        allSteps.Single(s => s.StepKey == SetupStepKeys.StartingDesign).DependencyFeature.Should().Be(SetupDependencyFeatures.Presets);
        allSteps.Single(s => s.StepKey == SetupStepKeys.Vendors).DependencyFeature.Should().Be(SetupDependencyFeatures.Marketplace);
        allSteps.Single(s => s.StepKey == SetupStepKeys.PhotosLogo).Classification.Should().Be(SetupStepClassifications.Optional);
    }

    [Fact]
    public async Task BackfillExistingLiveVenuesAsync_MarksPublishedVenuesLiveIdempotentlyAndSkipsDraftVenues()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var createdAt = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var publishedAt = new DateTimeOffset(2026, 11, 5, 15, 30, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 12, 28, 16, 0, 0, TimeSpan.Zero);
        var liveVenueId = Guid.NewGuid();
        var draftVenueId = Guid.NewGuid();

        await using var db = new AppDbContext(options, new TenantContext());
        await db.Database.EnsureCreatedAsync();

        var liveTenant = CreateTenant(liveVenueId, "live-hall", "Live Hall", isSitePublished: true, createdAt);
        liveTenant.SitePublishedAtUtc = publishedAt;
        var draftTenant = CreateTenant(draftVenueId, "draft-hall", "Draft Hall", isSitePublished: false, now);
        db.Tenants.AddRange(liveTenant, draftTenant);
        await db.SaveChangesAsync();

        var timeProvider = new FixedTimeProvider(now);
        var firstBackfilled = await SelfServeSetupSeeder.BackfillExistingLiveVenuesAsync(db, timeProvider);
        var secondBackfilled = await SelfServeSetupSeeder.BackfillExistingLiveVenuesAsync(db, timeProvider);

        firstBackfilled.Should().Be(1);
        secondBackfilled.Should().Be(0);

        var rows = await db.VenueSetupProgress.IgnoreQueryFilters().AsNoTracking().ToListAsync();
        rows.Should().ContainSingle();
        var liveRow = rows[0];
        liveRow.TenantId.Should().Be(liveVenueId);
        liveRow.State.Should().Be(SetupProgressStates.Live);
        liveRow.ProgressPercent.Should().Be(100);
        liveRow.GoLiveAtUtc.Should().Be(publishedAt);
    }

    [Fact]
    public async Task ExistingEntities_PersistAndLoadWithBackwardCompatibleDefaults()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 28, 16, 0, 0, TimeSpan.Zero);
        var tenantId = Guid.NewGuid();
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(tenantId, "oasis", "Oasis Grand Hall"));

        await using var db = new AppDbContext(options, tenantContext);
        await db.Database.EnsureCreatedAsync();

        db.Tenants.Add(CreateTenant(tenantId, "oasis", "Oasis Grand Hall", isSitePublished: true, now));
        db.GalleryMedia.Add(new GalleryMedia
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Title = "Grand Ballroom",
            Category = "Ballroom",
            StorageKey = "tenants/oasis/ballroom.jpg",
            PublicUrl = "/uploads/tenants/oasis/ballroom.jpg",
            AltText = "Grand Ballroom chandelier view",
            CreatedAtUtc = now
        });
        db.EventPackages.Add(new EventPackage
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Slug = "signature-wedding",
            Name = "Signature Wedding",
            GuestTierLabel = "Up to 250 guests",
            PriceDisplay = "$6,500",
            PriceCents = 650000
        });
        await db.SaveChangesAsync();

        var loadedTenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenantId);
        var loadedMedia = await db.GalleryMedia.AsNoTracking().SingleAsync();
        var loadedPackage = await db.EventPackages.AsNoTracking().SingleAsync();

        loadedTenant.GoLiveGateModeOverride.Should().BeNull();
        loadedTenant.MaxGuestCapacity.Should().BeNull();
        loadedTenant.BusinessHoursSummary.Should().BeNull();
        loadedTenant.ShortDescription.Should().BeNull();

        loadedMedia.IsSample.Should().BeFalse();
        loadedMedia.StockConfirmedAtUtc.Should().BeNull();
        loadedMedia.StockConfirmedByUserId.Should().BeNull();
        loadedMedia.MediaSlot.Should().BeNull();

        loadedPackage.IsSample.Should().BeFalse();
        loadedPackage.IsDraft.Should().BeFalse();
        loadedPackage.DurationLabel.Should().BeNull();
        loadedPackage.Description.Should().BeNull();
    }

    [Fact]
    public void SelfServeSetupPolicyOptions_ExposesAllNineApprovedPolicyDefaults()
    {
        var options = new SelfServeSetupPolicyOptions();

        options.DefaultGoLiveGateMode.Should().Be(GoLiveGateModes.FirstGoLiveOnly);
        options.RecommendedGalleryPhotoCount.Should().Be(5);
        options.AllowDeferredContractAtGoLive.Should().BeTrue();
        options.AllowPendingVendorsAtGoLive.Should().BeTrue();
        options.BlockGoLiveOnMissingTranslations.Should().BeFalse();
        options.ProgressFormula.Should().Be("EqualWeightRequiredAndRecommended");
        options.DoneForYouEnabled.Should().BeTrue();
        options.DoneForYouDisplayPriceCents.Should().BeNull();
        options.StaffCanCommitOwnerActions.Should().BeFalse();
        options.StallReminderDays.Should().Equal(3, 10);
        options.AbandonedAfterDays.Should().Be(14);
        options.IdleGapExclusionMinutes.Should().Be(15);
        options.TargetPlatformMinutesPerVenue.Should().Be(120);
    }

    [Fact]
    public void NpgsqlSelfServeSetupSchemaStatements_FormatCleanlyAndIncludeAllTablesAndAdditiveColumns()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        using var dbContext = new AppDbContext(options, new TenantContext());
        var rawSqlBuilder = dbContext.GetService<IRawSqlCommandBuilder>();

        var formattedCommands = new List<string>();
        foreach (var statement in DatabaseInitializer.NpgsqlSelfServeSetupSchemaStatements)
        {
            var act = () => rawSqlBuilder.Build(statement, Array.Empty<object>(), dbContext.Model);
            var rawCommand = act.Should().NotThrow().Subject;
            formattedCommands.Add(rawCommand.RelationalCommand.CommandText);
        }

        var combined = string.Join("\n", formattedCommands);

        combined.Should().Contain("ALTER TABLE tenants ADD COLUMN IF NOT EXISTS go_live_gate_mode_override");
        combined.Should().Contain("ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS is_sample");
        combined.Should().Contain("ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS is_sample");
        combined.Should().Contain("ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS is_draft");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS setup_step_definitions");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS venue_setup_progress");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS venue_setup_step_states");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS venue_add_ons");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS contract_templates");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS venue_stripe_connections");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS done_for_you_requests");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS onboarding_time_entries");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS support_touches");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS go_live_reviews");
        combined.Should().Contain("CREATE TABLE IF NOT EXISTS setup_audit_entries");
    }

    private static void SeedVenueSetupGraph(
        AppDbContext db,
        Guid tenantId,
        string stripeAccountId,
        DateTimeOffset now)
    {
        db.VenueSetupProgress.Add(new VenueSetupProgress
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            State = SetupProgressStates.InSetup,
            ProgressPercent = 40,
            StartedAtUtc = now,
            LastActivityAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.VenueSetupStepStates.Add(new VenueSetupStepState
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            StepKey = SetupStepKeys.VenueBasics,
            Status = SetupStepStatuses.Complete,
            CompletionSource = SetupCompletionSources.Automatic,
            CompletedAtUtc = now,
            VisitCount = 2,
            ActiveMinutes = 6,
            UpdatedAtUtc = now
        });

        db.VenueAddOns.Add(new VenueAddOn
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = "Extra Hour",
            Description = "Additional event hour",
            PricingModel = VendorPricingModels.PerHour,
            UnitPriceCents = 35000,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.ContractTemplates.Add(new ContractTemplate
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VersionNumber = 1,
            FileName = "rental-agreement-v1.pdf",
            ContentType = "application/pdf",
            StorageProvider = "LocalDisk",
            StorageKey = $"private/tenants/{tenantId:N}/contracts/v1.pdf",
            FileSizeBytes = 12048,
            UploadedAtUtc = now,
            IsCurrent = true
        });

        db.VenueStripeConnections.Add(new VenueStripeConnection
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            StripeAccountId = stripeAccountId,
            State = StripeConnectionStates.Connected,
            ChargesEnabled = true,
            PayoutsEnabled = true,
            DetailsSubmitted = true,
            IsLiveMode = false,
            ConnectedAtUtc = now,
            LastRefreshedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.DoneForYouRequests.Add(new DoneForYouRequest
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            RequestedAtUtc = now,
            Scope = DoneForYouScopes.WholeSetup,
            ContactPreference = SupportTouchChannels.Call,
            ContactValue = "405-555-0199",
            Status = DoneForYouStatuses.Requested,
            UpdatedAtUtc = now
        });

        db.OnboardingTimeEntries.Add(new OnboardingTimeEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorType = OnboardingActorTypes.Owner,
            StepKey = SetupStepKeys.VenueBasics,
            StartedAtUtc = now.AddMinutes(-8),
            EndedAtUtc = now,
            ActiveMinutes = 8,
            Source = OnboardingTimeSources.Automatic,
            CreatedAtUtc = now
        });

        db.SupportTouches.Add(new SupportTouch
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            OccurredAtUtc = now,
            Channel = SupportTouchChannels.Call,
            StepKey = SetupStepKeys.Payments,
            Topic = "Stripe onboarding walkthrough",
            Minutes = 10,
            InitiatedBy = SupportTouchInitiators.Platform,
            IsResolved = true,
            CreatedAtUtc = now
        });

        db.GoLiveReviews.Add(new GoLiveReview
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            RequestedAtUtc = now,
            Decision = GoLiveReviewDecisions.Pending,
            GateModeApplied = GoLiveGateModes.FirstGoLiveOnly,
            ChecklistSnapshotJson = """{"progressPercent":100}"""
        });

        db.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorRole = "Owner",
            Action = "SetupStarted",
            TargetType = nameof(VenueSetupProgress),
            TargetKey = tenantId.ToString("D"),
            Summary = "Started guided setup",
            CreatedAtUtc = now
        });
    }

    private static Tenant CreateTenant(
        Guid id,
        string slug,
        string name,
        bool isSitePublished,
        DateTimeOffset createdAt) =>
        new()
        {
            Id = id,
            Slug = slug,
            Name = name,
            IsActive = true,
            IsSitePublished = isSitePublished,
            CreatedAtUtc = createdAt
        };

    private static ResolvedTenant CreateResolvedTenant(Guid id, string slug, string name) =>
        new(
            id,
            slug,
            name,
            "America/Chicago",
            true,
            new TenantThemeSnapshot(name, "Tagline", "#093d2f", "#faf7f2", "#a98754", "#141414", "serif", "sans-serif"));

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
