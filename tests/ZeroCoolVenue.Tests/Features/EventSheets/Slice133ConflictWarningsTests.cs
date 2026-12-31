using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.EventSheets;

public sealed class Slice133ConflictWarningsTests
{
    [Fact]
    public void Evaluator_DetectsAllTimingOverlapCapacityAndMissingArrivalConflictsDeterministically()
    {
        var sheetId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var sheet = new EventSheet
        {
            Id = sheetId,
            TenantId = tenantId,
            ReservationId = Guid.NewGuid(),
            State = EventSheetStates.Draft,
            EventDate = new DateOnly(2026, 10, 18),
            RentalStartLocal = new TimeOnly(10, 0),
            RentalEndLocal = new TimeOnly(22, 0),
            VenueTimeZoneId = "America/Chicago",
            PackageNameSnapshot = "Grand Ballroom",
            BookedGuestCount = 150,
            FinalGuestCount = 150,
            ChairsCount = 120,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        sheet.TimelineItems.Add(new EventSheetTimelineItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            DayOffset = 0,
            StartTimeLocal = new TimeOnly(16, 0),
            DurationMinutes = 60,
            Title = "Ceremony",
            Category = TimelineCategories.Ceremony,
            OwnerType = TimelineOwnerTypes.Venue,
            Location = "Main Hall",
            Visibility = TimelineVisibilities.Shared,
            IsExclusive = true,
            Source = TimelineItemSources.Manual,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        sheet.TimelineItems.Add(new EventSheetTimelineItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            DayOffset = 0,
            StartTimeLocal = new TimeOnly(16, 30),
            DurationMinutes = 90,
            Title = "Reception",
            Category = TimelineCategories.Reception,
            OwnerType = TimelineOwnerTypes.Venue,
            Location = "main hall",
            Visibility = TimelineVisibilities.Shared,
            IsExclusive = true,
            Source = TimelineItemSources.Manual,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        sheet.TimelineItems.Add(new EventSheetTimelineItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            DayOffset = 0,
            StartTimeLocal = new TimeOnly(18, 0),
            DurationMinutes = 60,
            Title = "Dinner Service",
            Category = TimelineCategories.MealService,
            OwnerType = TimelineOwnerTypes.Vendor,
            Location = "Main Hall",
            Visibility = TimelineVisibilities.Shared,
            IsExclusive = false,
            Source = TimelineItemSources.Manual,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        sheet.TimelineItems.Add(new EventSheetTimelineItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            DayOffset = 0,
            StartTimeLocal = new TimeOnly(22, 15),
            DurationMinutes = 45,
            Title = "Afterparty",
            Category = TimelineCategories.Entertainment,
            OwnerType = TimelineOwnerTypes.Couple,
            Location = "Patio",
            Visibility = TimelineVisibilities.Shared,
            IsExclusive = false,
            Source = TimelineItemSources.Manual,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        sheet.VendorEntries.Add(new EventSheetVendorEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            VendorNameSnapshot = "Savory Catering",
            CategorySnapshot = VendorCategories.Catering,
            IsDeparted = false,
            ArrivalLocal = new TimeOnly(16, 30),
            SetupReadyLocal = new TimeOnly(18, 30),
            TeardownStartLocal = new TimeOnly(17, 30),
            DepartureLocal = new TimeOnly(23, 0),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        sheet.VendorEntries.Add(new EventSheetVendorEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            VendorNameSnapshot = "Shield Security",
            CategorySnapshot = VendorCategories.Security,
            IsDeparted = false,
            ArrivalLocal = new TimeOnly(9, 0),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        sheet.VendorEntries.Add(new EventSheetVendorEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            VendorNameSnapshot = "Bloom Florals",
            CategorySnapshot = VendorCategories.Decorating,
            IsDeparted = false,
            ArrivalLocal = null,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        var firstRun = EventSheetConflictEvaluator.Evaluate(sheet);
        var secondRun = EventSheetConflictEvaluator.Evaluate(sheet);

        firstRun.Select(w => w.Code).Should().Contain(
        [
            EventSheetWarningCodes.VendorArrivalAfterEventStart,
            EventSheetWarningCodes.VendorSetupReadyAfterServedItem,
            EventSheetWarningCodes.TeardownBeforeEventEnd,
            EventSheetWarningCodes.TeardownPastRentalWindow,
            EventSheetWarningCodes.LoadInBeforeRentalOpens,
            EventSheetWarningCodes.OverlappingExclusiveItems,
            EventSheetWarningCodes.TimelineItemOutsideRentalWindow,
            EventSheetWarningCodes.ChairsBelowFinalGuestCount,
            EventSheetWarningCodes.RequiredVendorMissingArrivalTime
        ]);

        firstRun.Select(w => (w.Code, w.Fingerprint))
            .Should()
            .Equal(secondRun.Select(w => (w.Code, w.Fingerprint)));
    }

    [Fact]
    public async Task SavingConflictingTimesCountsAndFinalizing_NeverBlocksAndReturnsLiveWarnings()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var (tenantId, reservationId, _) = await SeedSheetAsync(options, now);
        var managerId = Guid.NewGuid();
        var managerUser = CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager");
        var sheetService = CreateEventSheetService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);

        var layoutResult = await sheetService.UpdateLayoutAsync(
            reservationId,
            new UpdateEventSheetLayoutRequest("Tight layout", 12, "Round", 80, null, null));
        layoutResult.Succeeded.Should().BeTrue();

        var item1 = await sheetService.CreateTimelineItemAsync(
            reservationId,
            new UpsertTimelineItemRequest(
                0, new TimeOnly(21, 30), 60, "Late Ceremony",
                TimelineCategories.Ceremony, TimelineOwnerTypes.Venue, null, null,
                "Main Hall", null, TimelineVisibilities.Shared, IsExclusive: true));
        item1.Succeeded.Should().BeTrue();

        var item2 = await sheetService.CreateTimelineItemAsync(
            reservationId,
            new UpsertTimelineItemRequest(
                0, new TimeOnly(21, 45), 60, "Overlapping Reception",
                TimelineCategories.Reception, TimelineOwnerTypes.Venue, null, null,
                "Main Hall", null, TimelineVisibilities.Shared, IsExclusive: true));
        item2.Succeeded.Should().BeTrue();

        var finalized = await sheetService.SetFinalizedStateAsync(reservationId, finalized: true);
        finalized.Succeeded.Should().BeTrue();
        finalized.Value!.State.Should().Be(EventSheetStates.Finalized);

        var loaded = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        loaded.Succeeded.Should().BeTrue();
        loaded.Value!.Warnings.Should().NotBeNull();
        loaded.Value.Warnings!.Select(w => w.Code).Should().Contain(
        [
            EventSheetWarningCodes.ChairsBelowFinalGuestCount,
            EventSheetWarningCodes.OverlappingExclusiveItems,
            EventSheetWarningCodes.TimelineItemOutsideRentalWindow
        ]);
    }

    [Fact]
    public async Task AcknowledgeWarning_PersistsAckAndChangeLog_AndReSurfacesWhenCountsOrDateChange()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var (tenantId, reservationId, sheetId) = await SeedSheetAsync(options, now);
        var managerId = Guid.NewGuid();
        var managerUser = CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager");
        var sheetService = CreateEventSheetService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);
        var conflictService = CreateConflictService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);
        var lifecycleService = CreateLifecycleService(options, tenantId, managerUser, now);

        var layoutResult = await sheetService.UpdateLayoutAsync(
            reservationId,
            new UpdateEventSheetLayoutRequest(null, 15, "Round", 120, null, null));
        layoutResult.Succeeded.Should().BeTrue();

        var warningsBefore = await conflictService.GetWarningsAsync(reservationId);
        warningsBefore.Succeeded.Should().BeTrue();
        var chairsWarning = warningsBefore.Value!.Single(w => w.Code == EventSheetWarningCodes.ChairsBelowFinalGuestCount);
        chairsWarning.IsAcknowledged.Should().BeFalse();

        var ackResult = await conflictService.AcknowledgeWarningAsync(
            reservationId,
            new AcknowledgeWarningRequest(
                chairsWarning.Code,
                chairsWarning.Fingerprint,
                "Couple bringing 30 extra folding chairs"));

        ackResult.Succeeded.Should().BeTrue();
        ackResult.Value!.IsAcknowledged.Should().BeTrue();
        ackResult.Value.AcknowledgedReason.Should().Be("Couple bringing 30 extra folding chairs");
        ackResult.Value.AcknowledgedByLabel.Should().Be("Alice Manager");

        var warningsAfterAck = await conflictService.GetWarningsAsync(reservationId);
        warningsAfterAck.Succeeded.Should().BeTrue();
        warningsAfterAck.Value!.Single(w => w.Code == EventSheetWarningCodes.ChairsBelowFinalGuestCount)
            .IsAcknowledged.Should().BeTrue();

        await using (var verifyDb = new AppDbContext(options, CreateTenantContext(tenantId)))
        {
            var ackRows = await verifyDb.EventSheetWarningAcks
                .Where(a => a.EventSheetId == sheetId && a.IsActive)
                .ToListAsync();
            ackRows.Should().HaveCount(1);
            ackRows[0].Reason.Should().Be("Couple bringing 30 extra folding chairs");

            var logExists = await verifyDb.EventSheetChangeLogs
                .AnyAsync(l => l.EventSheetId == sheetId && l.ChangeType == EventSheetChangeTypes.WarningAcknowledged);
            logExists.Should().BeTrue();
        }

        // Updating chairs count invalidates ack and re-surfaces warning
        var updateChairs = await sheetService.UpdateLayoutAsync(
            reservationId,
            new UpdateEventSheetLayoutRequest(null, 15, "Round", 110, null, null));
        updateChairs.Succeeded.Should().BeTrue();

        var warningsAfterEdit = await conflictService.GetWarningsAsync(reservationId);
        warningsAfterEdit.Succeeded.Should().BeTrue();
        var resurfaced = warningsAfterEdit.Value!.Single(w => w.Code == EventSheetWarningCodes.ChairsBelowFinalGuestCount);
        resurfaced.IsAcknowledged.Should().BeFalse();
        resurfaced.Fingerprint.Should().NotBe(chairsWarning.Fingerprint);

        // Re-acknowledge, then reschedule -> must also invalidate and re-surface
        var reAck = await conflictService.AcknowledgeWarningAsync(
            reservationId,
            new AcknowledgeWarningRequest(resurfaced.Code, resurfaced.Fingerprint, "Verified with couple"));
        reAck.Succeeded.Should().BeTrue();

        await using (var rescheduleDb = new AppDbContext(options, CreateTenantContext(tenantId)))
        {
            var res = await rescheduleDb.EventReservations.FirstAsync(r => r.Id == reservationId);
            res.EventDate = new DateOnly(2026, 10, 25);
            await rescheduleDb.SaveChangesAsync();
        }

        var rescheduled = await lifecycleService.SyncReservationDetailsToSheetAsync(
            reservationId,
            previousEventDate: new DateOnly(2026, 10, 18),
            changeSource: "TestReschedule");
        rescheduled.Succeeded.Should().BeTrue();

        var warningsAfterReschedule = await conflictService.GetWarningsAsync(reservationId);
        warningsAfterReschedule.Succeeded.Should().BeTrue();
        warningsAfterReschedule.Value!.Single(w => w.Code == EventSheetWarningCodes.ChairsBelowFinalGuestCount)
            .IsAcknowledged.Should().BeFalse();
    }

    [Fact]
    public async Task ReadOnlyStaff_BlankReason_AndArchivedSheet_AreRejected()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var (tenantId, reservationId, _) = await SeedSheetAsync(options, now);
        var managerId = Guid.NewGuid();
        var managerUser = CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager");
        var readOnlyUser = CreateUser(Guid.NewGuid(), tenantId, AppRoles.VenueAdmin, "Bob ReadOnly");

        var sheetService = CreateEventSheetService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);
        var managerConflicts = CreateConflictService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);
        var readOnlyConflicts = CreateConflictService(options, tenantId, readOnlyUser, VenueMembershipRoles.ReadOnly, now);
        var lifecycleService = CreateLifecycleService(options, tenantId, managerUser, now);

        await sheetService.UpdateLayoutAsync(
            reservationId,
            new UpdateEventSheetLayoutRequest(null, 10, "Round", 100, null, null));

        var readOnlyView = await readOnlyConflicts.GetWarningsAsync(reservationId);
        readOnlyView.Succeeded.Should().BeTrue();
        var warning = readOnlyView.Value!.Single(w => w.Code == EventSheetWarningCodes.ChairsBelowFinalGuestCount);

        var readOnlyAck = await readOnlyConflicts.AcknowledgeWarningAsync(
            reservationId,
            new AcknowledgeWarningRequest(warning.Code, warning.Fingerprint, "Should not be allowed"));
        readOnlyAck.Succeeded.Should().BeFalse();
        readOnlyAck.StatusCode.Should().Be(403);

        var blankReasonAck = await managerConflicts.AcknowledgeWarningAsync(
            reservationId,
            new AcknowledgeWarningRequest(warning.Code, warning.Fingerprint, "   "));
        blankReasonAck.Succeeded.Should().BeFalse();
        blankReasonAck.StatusCode.Should().Be(400);

        await lifecycleService.ArchiveSheetForReservationAsync(reservationId, "Cancelled");
        var archivedAck = await managerConflicts.AcknowledgeWarningAsync(
            reservationId,
            new AcknowledgeWarningRequest(warning.Code, warning.Fingerprint, "Archived attempt"));
        archivedAck.Succeeded.Should().BeFalse();
        archivedAck.StatusCode.Should().Be(409);
    }

    [Fact]
    public void VenueAdminEventSheet_RendersConflictWarningsAndSubmitsAcknowledgmentWithReason()
    {
        using var ctx = new TestContext();
        var reservationId = Guid.NewGuid();
        var warning = new EventSheetConflictWarningDto(
            Code: EventSheetWarningCodes.ChairsBelowFinalGuestCount,
            Fingerprint: "abc123fingerprint",
            Severity: EventSheetWarningSeverities.Warning,
            Summary: "Chairs count (120) is below the final guest count (150).",
            RelatedItemId: null,
            RelatedVendorEntryId: null,
            IsAcknowledged: false,
            AcknowledgedReason: null,
            AcknowledgedByLabel: null,
            AcknowledgedAtUtc: null);

        var detail = new EventSheetDetailDto(
            Id: Guid.NewGuid(),
            ReservationId: reservationId,
            TenantId: Guid.NewGuid(),
            State: EventSheetStates.Draft,
            EventDate: new DateOnly(2026, 10, 18),
            RentalStartLocal: new TimeOnly(10, 0),
            RentalEndLocal: new TimeOnly(22, 0),
            VenueTimeZoneId: "America/Chicago",
            PackageNameSnapshot: "Grand Ballroom",
            CustomerName: "Jordan Couple",
            BookedGuestCount: 150,
            FinalGuestCount: 150,
            FinalGuestCountUpdatedByLabel: null,
            FinalGuestCountUpdatedAtUtc: null,
            AllDayNotes: null,
            LayoutNotes: null,
            TablesCount: 15,
            TablesType: "Round",
            ChairsCount: 120,
            HeadTableStageNotes: null,
            ChairsBelowFinalGuestCount: true,
            PrimaryDiagram: null,
            AdditionalDiagrams: [],
            AppliedTemplateId: null,
            AppliedTemplateNameSnapshot: null,
            CanEdit: true,
            FinalizedAtUtc: null,
            ArchivedAtUtc: null,
            ArchivedReason: null,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            TimelineItems: [],
            Contacts: [],
            VendorEntries: [],
            Warnings: [warning]);

        var ackedDetail = detail with
        {
            Warnings =
            [
                warning with
                {
                    IsAcknowledged = true,
                    AcknowledgedReason = "Extra folding chairs confirmed",
                    AcknowledgedByLabel = "Alice Manager",
                    AcknowledgedAtUtc = DateTimeOffset.UtcNow
                }
            ]
        };

        var sheetService = Substitute.For<IEventSheetService>();
        sheetService.GetVenueSheetByReservationAsync(reservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(detail), EventSheetResult.Ok(ackedDetail));

        var conflictService = Substitute.For<IEventSheetConflictService>();
        conflictService.AcknowledgeWarningAsync(reservationId, Arg.Any<AcknowledgeWarningRequest>(), Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(ackedDetail.Warnings![0]));

        ctx.Services.AddSingleton(sheetService);
        ctx.Services.AddSingleton(conflictService);

        var cut = ctx.RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, reservationId));

        cut.Find("[data-testid='eventsheet-warnings-panel']").Should().NotBeNull();
        cut.Find($"[data-testid='eventsheet-warning-item-{EventSheetWarningCodes.ChairsBelowFinalGuestCount}']")
            .TextContent.Should().Contain("120");

        cut.Find($"[data-testid='eventsheet-warning-ack-input-{EventSheetWarningCodes.ChairsBelowFinalGuestCount}']")
            .Change("Extra folding chairs confirmed");
        cut.Find($"[data-testid='eventsheet-warning-ack-form-{EventSheetWarningCodes.ChairsBelowFinalGuestCount}']")
            .Submit();

        conflictService.Received(1).AcknowledgeWarningAsync(
            reservationId,
            Arg.Is<AcknowledgeWarningRequest>(r =>
                r.WarningCode == EventSheetWarningCodes.ChairsBelowFinalGuestCount
                && r.WarningFingerprint == "abc123fingerprint"
                && r.Reason == "Extra folding chairs confirmed"),
            Arg.Any<CancellationToken>());

        cut.Find($"[data-testid='eventsheet-warning-ack-item-{EventSheetWarningCodes.ChairsBelowFinalGuestCount}']")
            .TextContent.Should().Contain("Extra folding chairs confirmed");
    }

    private static async Task<(Guid TenantId, Guid ReservationId, Guid SheetId)> SeedSheetAsync(
        DbContextOptions<AppDbContext> options,
        DateTimeOffset now)
    {
        var tenantId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();

        await using var db = new AppDbContext(options, CreateTenantContext(tenantId));
        await db.Database.EnsureCreatedAsync();

        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Slug = "oasis-133",
            Name = "Oasis Grand Hall",
            TimeZoneId = "America/Chicago",
            ContactEmail = "events@oasis.example",
            IsActive = true,
            CreatedAtUtc = now
        });

        db.Leads.Add(new Lead
        {
            Id = leadId,
            TenantId = tenantId,
            FullName = "Jordan Couple",
            Email = "jordan@example.com",
            Phone = "555-0133",
            Status = LeadStatuses.Booked,
            Source = LeadSources.Inquiry,
            CreatedAtUtc = now
        });

        db.EventReservations.Add(new EventReservation
        {
            Id = reservationId,
            TenantId = tenantId,
            LeadId = leadId,
            EventDate = new DateOnly(2026, 10, 18),
            GuestCount = 150,
            PackageName = "Grand Ballroom",
            Status = ReservationStatuses.Contracted,
            CreatedAtUtc = now
        });

        db.EventSheets.Add(new EventSheet
        {
            Id = sheetId,
            TenantId = tenantId,
            ReservationId = reservationId,
            State = EventSheetStates.Draft,
            EventDate = new DateOnly(2026, 10, 18),
            RentalStartLocal = new TimeOnly(10, 0),
            RentalEndLocal = new TimeOnly(22, 0),
            VenueTimeZoneId = "America/Chicago",
            PackageNameSnapshot = "Grand Ballroom",
            BookedGuestCount = 150,
            FinalGuestCount = 150,
            AdditionalDiagramsJson = "[]",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        await db.SaveChangesAsync();
        return (tenantId, reservationId, sheetId);
    }

    private static TenantContext CreateTenantContext(Guid tenantId)
    {
        var tc = new TenantContext();
        tc.SetTenant(new ResolvedTenant(
            tenantId,
            "oasis-133",
            "Oasis Grand Hall",
            "America/Chicago",
            true,
            new TenantThemeSnapshot("Oasis Grand Hall", "Tagline", "#1b3a2d", "#f8f5ef", "#b9935a", "#000000", "Playfair Display", "Inter"),
            IsSitePublished: true));
        return tc;
    }

    private static EventSheetService CreateEventSheetService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        string membershipRole,
        DateTimeOffset now)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var membership = Substitute.For<IVenueMembershipService>();
        membership.GetEffectiveRoleAsync(Arg.Any<Guid>(), tenantId, Arg.Any<CancellationToken>())
            .Returns(membershipRole);
        var policy = Options.Create(new EventSheetPolicyOptions());
        var factory = new TestDbContextFactory(options, tenantContext);
        var lifecycle = new EventSheetLifecycleService(factory, tenantContext, currentUser, policy, new FixedTimeProvider(now));

        return new EventSheetService(
            factory,
            tenantContext,
            currentUser,
            membership,
            lifecycle,
            Substitute.For<IGalleryMediaService>(),
            policy,
            new FixedTimeProvider(now));
    }

    private static EventSheetConflictService CreateConflictService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        string membershipRole,
        DateTimeOffset now)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var membership = Substitute.For<IVenueMembershipService>();
        membership.GetEffectiveRoleAsync(Arg.Any<Guid>(), tenantId, Arg.Any<CancellationToken>())
            .Returns(membershipRole);

        return new EventSheetConflictService(
            new TestDbContextFactory(options, tenantContext),
            tenantContext,
            currentUser,
            membership,
            Options.Create(new EventSheetPolicyOptions()),
            new FixedTimeProvider(now));
    }

    private static EventSheetLifecycleService CreateLifecycleService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        DateTimeOffset now)
    {
        var tenantContext = CreateTenantContext(tenantId);
        return new EventSheetLifecycleService(
            new TestDbContextFactory(options, tenantContext),
            tenantContext,
            currentUser,
            Options.Create(new EventSheetPolicyOptions()),
            new FixedTimeProvider(now));
    }

    private static ICurrentUserService CreateUser(Guid userId, Guid? tenantId, string role, string fullName)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(userId);
        user.TenantId.Returns(tenantId);
        user.FullName.Returns(fullName);
        user.Email.Returns($"{role.ToLowerInvariant()}@example.com");
        user.Roles.Returns([role]);
        user.IsInRole(role).Returns(true);
        return user;
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
