using System.Globalization;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.EventSheets;
using ZeroCoolVenue.Web.Features.Payments;
using ZeroCoolVenue.Web.Features.Pipeline;
using ZeroCoolVenue.Web.Features.Portal;
using ZeroCoolVenue.Web.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.EventSheets;

public sealed class Slice128EventSheetDataModelAndLifecycleTests
{
    [Fact]
    public async Task GlobalQueryFilters_IsolateAllEightTenantEntitiesAndScopeTemplatesCorrectly()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();
        var platformSeedTemplateId = Guid.NewGuid();
        var venueATemplateId = Guid.NewGuid();
        var venueBTemplateId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.AddRange(
                CreateTenant(venueAId, "venue-a", "Venue A", "America/Chicago", now),
                CreateTenant(venueBId, "venue-b", "Venue B", "America/New_York", now));
            await setupDb.SaveChangesAsync();

            SeedVenueEventSheetGraph(setupDb, venueAId, "a", now);
            SeedVenueEventSheetGraph(setupDb, venueBId, "b", now);

            setupDb.EventSheetTemplates.AddRange(
                new EventSheetTemplate
                {
                    Id = platformSeedTemplateId,
                    TenantId = null,
                    IsPlatformSeed = true,
                    Name = "Wedding Seed",
                    EventType = EventTemplateTypes.Wedding,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                },
                new EventSheetTemplate
                {
                    Id = venueATemplateId,
                    TenantId = venueAId,
                    IsPlatformSeed = false,
                    Name = "Venue A Custom",
                    EventType = EventTemplateTypes.Wedding,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                },
                new EventSheetTemplate
                {
                    Id = venueBTemplateId,
                    TenantId = venueBId,
                    IsPlatformSeed = false,
                    Name = "Venue B Custom",
                    EventType = EventTemplateTypes.Corporate,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });

            setupDb.EventSheetTemplateItems.AddRange(
                new EventSheetTemplateItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = null,
                    TemplateId = platformSeedTemplateId,
                    Title = "Ceremony",
                    SortOrder = 0
                },
                new EventSheetTemplateItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueAId,
                    TemplateId = venueATemplateId,
                    Title = "Venue A Welcome",
                    SortOrder = 0
                },
                new EventSheetTemplateItem
                {
                    Id = Guid.NewGuid(),
                    TenantId = venueBId,
                    TemplateId = venueBTemplateId,
                    Title = "Venue B Registration",
                    SortOrder = 0
                });

            await setupDb.SaveChangesAsync();
        }

        var venueAContext = new TenantContext();
        venueAContext.SetTenant(CreateResolvedTenant(venueAId, "venue-a", "Venue A", "America/Chicago"));

        await using var queryDb = new AppDbContext(options, venueAContext);

        var sheets = await queryDb.EventSheets.AsNoTracking().ToListAsync();
        var timelineItems = await queryDb.EventSheetTimelineItems.AsNoTracking().ToListAsync();
        var vendorEntries = await queryDb.EventSheetVendorEntries.AsNoTracking().ToListAsync();
        var contacts = await queryDb.EventSheetContacts.AsNoTracking().ToListAsync();
        var changeLogs = await queryDb.EventSheetChangeLogs.AsNoTracking().ToListAsync();
        var shareLinks = await queryDb.EventSheetShareLinks.AsNoTracking().ToListAsync();
        var actorPrefs = await queryDb.EventSheetActorPreferences.AsNoTracking().ToListAsync();
        var warningAcks = await queryDb.EventSheetWarningAcks.AsNoTracking().ToListAsync();
        var templates = await queryDb.EventSheetTemplates.AsNoTracking().ToListAsync();
        var templateItems = await queryDb.EventSheetTemplateItems.AsNoTracking().ToListAsync();

        sheets.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        timelineItems.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        vendorEntries.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        contacts.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        changeLogs.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        shareLinks.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        actorPrefs.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);
        warningAcks.Should().ContainSingle().Which.TenantId.Should().Be(venueAId);

        templates.Select(t => t.Id).Should().BeEquivalentTo([platformSeedTemplateId, venueATemplateId]);
        templates.Should().NotContain(t => t.Id == venueBTemplateId);
        templateItems.Should().HaveCount(2);
        templateItems.Should().NotContain(i => i.TenantId == venueBId);
    }

    [Fact]
    public async Task ConfirmingBooking_AutoCreatesExactlyOneEventSheetWithSnapshotAndActiveVendorLegs()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 8, 1, 15, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);
        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var confirmedLegId = Guid.NewGuid();
        var declinedLegId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueId, "venue-a", "Venue A", "America/Denver"));

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", "America/Denver", now));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Elena & Marco", "elena@example.com", "555-0199", now));
            setupDb.EventReservations.Add(new EventReservation
            {
                Id = reservationId,
                TenantId = venueId,
                LeadId = leadId,
                EventDate = new DateOnly(2026, 10, 10),
                GuestCount = 140,
                EventDurationHours = 8m,
                PackageName = "Grand Ballroom Wedding",
                Status = ReservationStatuses.PendingDeposit,
                TotalContractCents = 850000,
                DepositPaidCents = 0,
                CreatedAtUtc = now
            });

            var vendorAccount1 = CreateVendorAccount("Catering Co", "Chef Ana", "ana@catering.test", "555-0101", VendorCategories.Catering, now);
            var vendorAccount2 = CreateVendorAccount("DJ Spin", "DJ Mike", "mike@dj.test", "555-0102", VendorCategories.Other, now);
            var venueVendor1 = CreateVenueVendor(venueId, vendorAccount1.Id, VendorCategories.Catering, "Use rear kitchen dock", now);
            var venueVendor2 = CreateVenueVendor(venueId, vendorAccount2.Id, VendorCategories.Other, "Front lobby load-in", now);
            setupDb.VendorAccounts.AddRange(vendorAccount1, vendorAccount2);
            setupDb.VenueVendors.AddRange(venueVendor1, venueVendor2);

            setupDb.ReservationVendorLegs.AddRange(
                new ReservationVendorLeg
                {
                    Id = confirmedLegId,
                    TenantId = venueId,
                    ReservationId = reservationId,
                    VenueVendorId = venueVendor1.Id,
                    OfferingNameSnapshot = "Plated Dinner",
                    VendorNameSnapshot = "Catering Co",
                    CategorySnapshot = VendorCategories.Catering,
                    PricingModelSnapshot = VendorPricingModels.PerGuest,
                    UnitPriceCentsSnapshot = 5500,
                    Quantity = 1,
                    GuestCountSnapshot = 140,
                    SubtotalCents = 770000,
                    LegStatus = VendorLegStatuses.Confirmed,
                    HoldExpiresAtUtc = now.AddDays(2),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                },
                new ReservationVendorLeg
                {
                    Id = declinedLegId,
                    TenantId = venueId,
                    ReservationId = reservationId,
                    VenueVendorId = venueVendor2.Id,
                    OfferingNameSnapshot = "Evening DJ",
                    VendorNameSnapshot = "DJ Spin",
                    CategorySnapshot = VendorCategories.Other,
                    PricingModelSnapshot = VendorPricingModels.Flat,
                    UnitPriceCentsSnapshot = 150000,
                    Quantity = 1,
                    SubtotalCents = 150000,
                    LegStatus = VendorLegStatuses.Declined,
                    HoldExpiresAtUtc = now.AddDays(2),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });

            await setupDb.SaveChangesAsync();
        }

        var factory = new TestDbContextFactory(options, tenantContext);
        var currentUser = CreateVenueAdminUser(venueId);
        var lifecycleService = new EventSheetLifecycleService(
            factory,
            tenantContext,
            currentUser,
            Options.Create(new EventSheetPolicyOptions()),
            timeProvider);
        var calendarSync = Substitute.For<ICalendarSyncService>();
        var pipelineService = new PipelineService(
            factory,
            tenantContext,
            currentUser,
            calendarSync,
            timeProvider,
            languageContext: null,
            eventSheetLifecycleService: lifecycleService);

        var statusResult = await pipelineService.UpdateReservationStatusAsync(
            reservationId,
            new UpdateReservationStatusRequest(ReservationStatuses.DateHeld));

        statusResult.Succeeded.Should().BeTrue();

        var secondEnsure = await lifecycleService.EnsureSheetForReservationAsync(reservationId);
        secondEnsure.Succeeded.Should().BeTrue();

        await using var verifyDb = new AppDbContext(options, tenantContext);
        var sheets = await verifyDb.EventSheets
            .Include(s => s.VendorEntries)
            .Include(s => s.Contacts)
            .Include(s => s.ChangeLogs)
            .ToListAsync();

        sheets.Should().ContainSingle();
        var sheet = sheets[0];
        sheet.Id.Should().Be(secondEnsure.Value!.Id);
        sheet.State.Should().Be(EventSheetStates.Draft);
        sheet.EventDate.Should().Be(new DateOnly(2026, 10, 10));
        sheet.VenueTimeZoneId.Should().Be("America/Denver");
        sheet.RentalStartLocal.Should().Be(new TimeOnly(10, 0));
        sheet.RentalEndLocal.Should().Be(new TimeOnly(18, 0));
        sheet.PackageNameSnapshot.Should().Be("Grand Ballroom Wedding");
        sheet.BookedGuestCount.Should().Be(140);
        sheet.FinalGuestCount.Should().Be(140);

        sheet.VendorEntries.Should().ContainSingle();
        var vendorEntry = sheet.VendorEntries.Single();
        vendorEntry.ReservationVendorLegId.Should().Be(confirmedLegId);
        vendorEntry.VendorNameSnapshot.Should().Be("Catering Co");
        vendorEntry.DayOfContactName.Should().Be("Chef Ana");
        vendorEntry.LoadInNotes.Should().Be("Use rear kitchen dock");

        var coupleContact = sheet.Contacts.Single(c => c.OwnerType == TimelineOwnerTypes.Couple);
        coupleContact.Visibility.Should().Be(SheetContactVisibilities.VenueAndCouple);
        SheetContactVisibilities.IsVisibleToVendor(coupleContact.Visibility).Should().BeFalse();
        SheetContactVisibilities.IsVisibleToShareLink(coupleContact.Visibility).Should().BeFalse();

        var venueContact = sheet.Contacts.Single(c => c.OwnerType == TimelineOwnerTypes.Venue);
        venueContact.Visibility.Should().Be(SheetContactVisibilities.Shareable);

        sheet.ChangeLogs.Should().ContainSingle(l => l.ChangeType == EventSheetChangeTypes.SheetCreated);
    }

    [Fact]
    public async Task IdempotentBackfill_CreatesSheetsForConfirmedBookingsOnlyAndIsSafeToReRun()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 8, 1, 15, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);
        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var contractedWithoutSheetId = Guid.NewGuid();
        var dateHeldWithSheetId = Guid.NewGuid();
        var pendingDepositId = Guid.NewGuid();
        var cancelledId = Guid.NewGuid();

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", "America/Chicago", now));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Host One", "host@example.com", "555-0100", now));
            setupDb.EventReservations.AddRange(
                CreateReservation(contractedWithoutSheetId, venueId, leadId, new DateOnly(2026, 11, 1), ReservationStatuses.Contracted, 120, "Gold Package", now),
                CreateReservation(dateHeldWithSheetId, venueId, leadId, new DateOnly(2026, 11, 8), ReservationStatuses.DateHeld, 80, "Silver Package", now),
                CreateReservation(pendingDepositId, venueId, leadId, new DateOnly(2026, 11, 15), ReservationStatuses.PendingDeposit, 50, "Pending Pkg", now),
                CreateReservation(cancelledId, venueId, leadId, new DateOnly(2026, 11, 22), ReservationStatuses.Cancelled, 60, "Cancelled Pkg", now));
            setupDb.EventSheets.Add(new EventSheet
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                ReservationId = dateHeldWithSheetId,
                State = EventSheetStates.Draft,
                EventDate = new DateOnly(2026, 11, 8),
                VenueTimeZoneId = "America/Chicago",
                PackageNameSnapshot = "Silver Package",
                BookedGuestCount = 80,
                FinalGuestCount = 80,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
            await setupDb.SaveChangesAsync();
        }

        await using var backfillDb = new AppDbContext(options, new TenantContext());
        var run1 = await EventSheetBackfiller.BackfillConfirmedReservationsAsync(backfillDb, timeProvider);
        var run2 = await EventSheetBackfiller.BackfillConfirmedReservationsAsync(backfillDb, timeProvider);

        run1.ReservationsInspected.Should().Be(2);
        run1.SheetsCreated.Should().Be(1);
        run1.SheetsAlreadyExisted.Should().Be(1);

        run2.ReservationsInspected.Should().Be(2);
        run2.SheetsCreated.Should().Be(0);
        run2.SheetsAlreadyExisted.Should().Be(2);

        var allSheetReservationIds = await backfillDb.EventSheets
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(s => s.ReservationId)
            .ToListAsync();

        allSheetReservationIds.Should().BeEquivalentTo([contractedWithoutSheetId, dateHeldWithSheetId]);
        allSheetReservationIds.Should().NotContain(pendingDepositId);
        allSheetReservationIds.Should().NotContain(cancelledId);
    }

    [Fact]
    public async Task CancellingBooking_ArchivesEventSheetReadOnlyAndLogsReason()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 8, 5, 16, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);
        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueId, "venue-a", "Venue A", "America/Chicago"));

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", "America/Chicago", now));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Couple Cancel", "cancel@example.com", "555-0111", now));
            setupDb.EventReservations.Add(
                CreateReservation(reservationId, venueId, leadId, new DateOnly(2026, 10, 10), ReservationStatuses.DateHeld, 100, "Classic", now));
            setupDb.EventSheets.Add(new EventSheet
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                ReservationId = reservationId,
                State = EventSheetStates.Draft,
                EventDate = new DateOnly(2026, 10, 10),
                VenueTimeZoneId = "America/Chicago",
                PackageNameSnapshot = "Classic",
                BookedGuestCount = 100,
                FinalGuestCount = 100,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
            await setupDb.SaveChangesAsync();
        }

        var factory = new TestDbContextFactory(options, tenantContext);
        var currentUser = CreateVenueAdminUser(venueId);
        var lifecycleService = new EventSheetLifecycleService(factory, tenantContext, currentUser, Options.Create(new EventSheetPolicyOptions()), timeProvider);
        var pipelineService = new PipelineService(factory, tenantContext, currentUser, Substitute.For<ICalendarSyncService>(), timeProvider, null, lifecycleService);

        var result = await pipelineService.UpdateReservationStatusAsync(
            reservationId,
            new UpdateReservationStatusRequest(ReservationStatuses.Cancelled));

        result.Succeeded.Should().BeTrue();

        await using var verifyDb = new AppDbContext(options, tenantContext);
        var sheet = await verifyDb.EventSheets
            .Include(s => s.ChangeLogs)
            .SingleAsync(s => s.ReservationId == reservationId);

        sheet.State.Should().Be(EventSheetStates.Archived);
        sheet.ArchivedAtUtc.Should().Be(now);
        sheet.ArchivedReason.Should().Contain(ReservationStatuses.Cancelled);
        sheet.ChangeLogs.Should().ContainSingle(l =>
            l.ChangeType == EventSheetChangeTypes.SheetArchived
            && l.OldValue == EventSheetStates.Draft
            && l.NewValue == EventSheetStates.Archived);
    }

    [Fact]
    public async Task ReschedulingBooking_MovesExistingEventSheetInvalidatesWarningAcksLogsOldToNewAndRejectsConflicts()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 8, 10, 14, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);
        var venueId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var conflictingReservationId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();
        var warningAckId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueId, "venue-a", "Venue A", "America/Chicago"));

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", "America/Chicago", now));
            setupDb.Leads.Add(CreateLead(leadId, venueId, "Couple Move", "move@example.com", "555-0122", now));
            setupDb.EventReservations.AddRange(
                CreateReservation(reservationId, venueId, leadId, new DateOnly(2026, 10, 10), ReservationStatuses.DateHeld, 110, "Classic", now),
                CreateReservation(conflictingReservationId, venueId, leadId, new DateOnly(2026, 10, 24), ReservationStatuses.Contracted, 90, "Other", now));
            setupDb.EventSheets.Add(new EventSheet
            {
                Id = sheetId,
                TenantId = venueId,
                ReservationId = reservationId,
                State = EventSheetStates.Draft,
                EventDate = new DateOnly(2026, 10, 10),
                VenueTimeZoneId = "America/Chicago",
                PackageNameSnapshot = "Classic",
                BookedGuestCount = 110,
                FinalGuestCount = 110,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
            setupDb.EventSheetWarningAcks.Add(new EventSheetWarningAck
            {
                Id = warningAckId,
                TenantId = venueId,
                EventSheetId = sheetId,
                WarningCode = "LOAD_IN_BEFORE_WINDOW",
                WarningFingerprint = "fp-1",
                Reason = "Early florist drop-off approved",
                AcknowledgedByLabel = "Venue Manager",
                AcknowledgedAtUtc = now.AddDays(-1),
                IsActive = true
            });
            await setupDb.SaveChangesAsync();
        }

        var factory = new TestDbContextFactory(options, tenantContext);
        var currentUser = CreateVenueAdminUser(venueId);
        var lifecycleService = new EventSheetLifecycleService(factory, tenantContext, currentUser, Options.Create(new EventSheetPolicyOptions()), timeProvider);
        var pipelineService = new PipelineService(factory, tenantContext, currentUser, Substitute.For<ICalendarSyncService>(), timeProvider, null, lifecycleService);

        var moveResult = await pipelineService.RescheduleReservationAsync(
            reservationId,
            new RescheduleReservationRequest(new DateOnly(2026, 10, 17), "Couple requested Saturday shift"));

        moveResult.Succeeded.Should().BeTrue();
        moveResult.Value!.EventDate.Should().Be(new DateOnly(2026, 10, 17));

        var conflictResult = await pipelineService.RescheduleReservationAsync(
            reservationId,
            new RescheduleReservationRequest(new DateOnly(2026, 10, 24), "Conflict test"));

        conflictResult.Succeeded.Should().BeFalse();
        conflictResult.StatusCode.Should().Be(409);

        var pastDateResult = await pipelineService.RescheduleReservationAsync(
            reservationId,
            new RescheduleReservationRequest(new DateOnly(2026, 8, 1), "Past date test"));

        pastDateResult.Succeeded.Should().BeFalse();
        pastDateResult.StatusCode.Should().Be(400);

        await using var verifyDb = new AppDbContext(options, tenantContext);
        var sheets = await verifyDb.EventSheets
            .Include(s => s.WarningAcks)
            .Include(s => s.ChangeLogs)
            .ToListAsync();

        sheets.Should().ContainSingle();
        var sheet = sheets[0];
        sheet.Id.Should().Be(sheetId);
        sheet.EventDate.Should().Be(new DateOnly(2026, 10, 17));
        sheet.WarningAcks.Single(a => a.Id == warningAckId).IsActive.Should().BeFalse();
        sheet.ChangeLogs.Should().ContainSingle(l =>
            l.ChangeType == EventSheetChangeTypes.BookingDateChanged
            && l.OldValue == "2026-10-10"
            && l.NewValue == "2026-10-17");
    }

    [Fact]
    public async Task PaymentWebhookAndPortalPackageChange_SyncEventSheetAutomatically()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 8, 12, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);
        var venueId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var upgradedPackageId = Guid.NewGuid();

        var tenantContext = new TenantContext();
        tenantContext.SetTenant(CreateResolvedTenant(venueId, "venue-a", "Venue A", "America/Chicago"));

        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.Tenants.Add(CreateTenant(venueId, "venue-a", "Venue A", "America/Chicago", now));
            setupDb.Users.Add(new ApplicationUser
            {
                Id = customerId,
                TenantId = venueId,
                FullName = "Priya & Dev",
                UserName = "priya@example.com",
                NormalizedUserName = "PRIYA@EXAMPLE.COM",
                Email = "priya@example.com",
                NormalizedEmail = "PRIYA@EXAMPLE.COM",
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString("N"),
                CreatedAtUtc = now
            });
            setupDb.EventPackages.Add(new EventPackage
            {
                Id = upgradedPackageId,
                TenantId = venueId,
                Slug = "platinum-gala",
                Name = "Platinum Gala",
                GuestTierLabel = "Up to 250",
                PriceDisplay = "$12,000",
                PriceCents = 1200000,
                IsActive = true,
                IsSample = false,
                IsDraft = false
            });
            setupDb.Leads.Add(new Lead
            {
                Id = leadId,
                TenantId = venueId,
                CustomerUserId = customerId,
                FullName = "Priya & Dev",
                Email = "priya@example.com",
                Phone = "555-0133",
                Source = LeadSources.Inquiry,
                Status = LeadStatuses.New,
                CreatedAtUtc = now
            });
            setupDb.EventReservations.Add(new EventReservation
            {
                Id = reservationId,
                TenantId = venueId,
                LeadId = leadId,
                CustomerUserId = customerId,
                EventDate = new DateOnly(2026, 12, 5),
                GuestCount = 180,
                PackageName = "Standard Hall",
                Status = ReservationStatuses.PendingDeposit,
                TotalContractCents = 600000,
                DepositPaidCents = 0,
                CreatedAtUtc = now
            });
            setupDb.Payments.Add(new Payment
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                ReservationId = reservationId,
                CustomerUserId = customerId,
                LeadId = leadId,
                Provider = PaymentProviders.Stub,
                ExternalCheckoutId = "cs_test_evt_128",
                PaymentType = PaymentTypes.Deposit,
                AmountCents = 50000,
                Currency = "usd",
                Status = PaymentStatuses.Pending,
                TermsAcceptedAtUtc = now,
                CreatedAtUtc = now
            });
            await setupDb.SaveChangesAsync();
        }

        var factory = new TestDbContextFactory(options, tenantContext);
        var customerUser = CreateCustomerUser(venueId, customerId, "Priya & Dev", "priya@example.com");
        var lifecycleService = new EventSheetLifecycleService(factory, tenantContext, customerUser, Options.Create(new EventSheetPolicyOptions()), timeProvider);

        var providerFactory = Substitute.For<IPaymentProviderFactory>();
        var paymentProvider = Substitute.For<IPaymentProvider>();
        paymentProvider.TryVerifyAndParseWebhook(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<DateTimeOffset>(),
                out Arg.Any<VerifiedWebhookEvent?>(),
                out Arg.Any<string?>())
            .Returns(call =>
            {
                call[3] = new VerifiedWebhookEvent("checkout.session.completed", "cs_test_evt_128", "pi_test_128", true);
                call[4] = null;
                return true;
            });
        providerFactory.CreateProvider(Arg.Any<TenantPaymentProviderConfig>()).Returns(paymentProvider);

        var notificationService = Substitute.For<INotificationService>();
        notificationService.SendTemplatedEmailForTenantAsync(
                Arg.Any<Guid>(),
                Arg.Any<SendTemplatedEmailRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(NotificationResult.Ok(new NotificationDispatchResponse(
                Guid.NewGuid(), NotificationChannels.Email, EmailProviders.Stub, NotificationTemplates.PaymentReceipt,
                "priya@example.com", "Sent", null, null, now)));

        var paymentService = new PaymentService(
            factory,
            tenantContext,
            customerUser,
            providerFactory,
            notificationService,
            Options.Create(new PaymentOptions()),
            new EphemeralDataProtectionProvider(),
            timeProvider,
            NullLogger<PaymentService>.Instance,
            eventSheetLifecycleService: lifecycleService);

        var webhookResult = await paymentService.ProcessStripeWebhookAsync("{}", "sig");
        webhookResult.Succeeded.Should().BeTrue();

        var portalService = new CustomerPortalService(
            factory,
            tenantContext,
            customerUser,
            Substitute.For<ITourSlotEngine>(),
            Substitute.For<ICalendarSyncService>(),
            paymentService,
            timeProvider,
            lifecycleService);

        var portalUpdate = await portalService.UpdateReservationOptionsAsync(
            reservationId,
            new UpdateReservationOptionsRequest(SelectedSpaceIds: [], PackageId: upgradedPackageId, SelectedOptions: []));
        portalUpdate.Succeeded.Should().BeTrue();

        await using var verifyDb = new AppDbContext(options, tenantContext);
        var sheet = await verifyDb.EventSheets
            .Include(s => s.ChangeLogs)
            .SingleAsync(s => s.ReservationId == reservationId);

        sheet.PackageNameSnapshot.Should().Be("Platinum Gala");
        sheet.BookedGuestCount.Should().Be(180);
        sheet.ChangeLogs.Should().Contain(l =>
            l.ChangeType == EventSheetChangeTypes.BookingPackageChanged
            && l.OldValue == "Standard Hall"
            && l.NewValue == "Platinum Gala");
    }

    [Fact]
    public async Task PostgreSqlEventSheetsDdlStatements_BuildCleanlyAndCoverAllTenTables()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new AppDbContext(options, new TenantContext());
        var rawSqlBuilder = db.GetService<IRawSqlCommandBuilder>();

        var statements = DatabaseInitializer.NpgsqlEventSheetsSchemaStatements;
        statements.Should().NotBeEmpty();

        foreach (var statement in statements)
        {
            var act = () => rawSqlBuilder.Build(statement, []);
            act.Should().NotThrow($"DDL statement must not contain unescaped format braces: {statement}");
        }

        var combined = string.Join("\n", statements);
        var expectedTables = new[]
        {
            "event_sheets",
            "event_sheet_timeline_items",
            "event_sheet_vendor_entries",
            "event_sheet_contacts",
            "event_sheet_change_logs",
            "event_sheet_share_links",
            "event_sheet_actor_preferences",
            "event_sheet_warning_acks",
            "event_sheet_templates",
            "event_sheet_template_items"
        };

        foreach (var table in expectedTables)
        {
            combined.Should().Contain($"CREATE TABLE IF NOT EXISTS {table}");
        }

        combined.Should().Contain("ux_event_sheets_tenant_reservation");
        combined.Should().Contain("ux_event_sheet_vendor_entries_tenant_leg");
        combined.Should().Contain("ux_event_sheet_share_links_token_hash");
        combined.Should().Contain("ux_event_sheet_actor_prefs_sheet_actor");
    }

    [Fact]
    public void PolicyOptionsAndVisibilityMatrix_MatchApprovedDefaults()
    {
        var policy = new EventSheetPolicyOptions();
        policy.CoupleEditFreezeHoursBeforeEvent.Should().Be(0);
        policy.ReadOnlyLinkExpiryDaysAfterEvent.Should().Be(7);
        policy.CoupleEditLinkExpiryDaysAfterEvent.Should().Be(30);
        policy.DigestFarThresholdDays.Should().Be(7);
        policy.ImmediateThresholdHours.Should().Be(48);
        policy.ResolveDefaultRentalStart().Should().Be(new TimeOnly(10, 0));
        policy.ResolveDefaultRentalEnd().Should().Be(new TimeOnly(22, 0));
        policy.ResolveQuietHoursStart().Should().Be(new TimeOnly(22, 0));
        policy.ResolveQuietHoursEnd().Should().Be(new TimeOnly(7, 0));
        policy.IncludeVenueOnlyItemsDefaultForVenue.Should().BeTrue();
        policy.ShowUnacknowledgedWarningsOnVenuePrint.Should().BeTrue();
        MediaUsageScopes.All.Should().Contain(MediaUsageScopes.EventSheet);

        SheetContactVisibilities.IsVisibleToCouple(SheetContactVisibilities.VenueOnly).Should().BeFalse();
        SheetContactVisibilities.IsVisibleToCouple(SheetContactVisibilities.VenueAndCouple).Should().BeTrue();
        SheetContactVisibilities.IsVisibleToVendor(SheetContactVisibilities.VenueAndCouple).Should().BeFalse();
        SheetContactVisibilities.IsVisibleToVendor(SheetContactVisibilities.AllParticipants).Should().BeTrue();
        SheetContactVisibilities.IsVisibleToShareLink(SheetContactVisibilities.AllParticipants).Should().BeFalse();
        SheetContactVisibilities.IsVisibleToShareLink(SheetContactVisibilities.Shareable).Should().BeTrue();
    }

    private static void SeedVenueEventSheetGraph(AppDbContext db, Guid tenantId, string tag, DateTimeOffset now)
    {
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();

        db.Leads.Add(CreateLead(leadId, tenantId, $"Couple {tag}", $"couple-{tag}@example.com", "555-0000", now));
        db.EventReservations.Add(CreateReservation(
            reservationId,
            tenantId,
            leadId,
            new DateOnly(2026, 9, 15),
            ReservationStatuses.Contracted,
            100,
            $"Package {tag}",
            now));

        db.EventSheets.Add(new EventSheet
        {
            Id = sheetId,
            TenantId = tenantId,
            ReservationId = reservationId,
            State = EventSheetStates.Draft,
            EventDate = new DateOnly(2026, 9, 15),
            VenueTimeZoneId = "America/Chicago",
            PackageNameSnapshot = $"Package {tag}",
            BookedGuestCount = 100,
            FinalGuestCount = 100,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.EventSheetTimelineItems.Add(new EventSheetTimelineItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            StartTimeLocal = new TimeOnly(16, 0),
            DurationMinutes = 60,
            Title = $"Ceremony {tag}",
            Category = TimelineCategories.Ceremony,
            IsExclusive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.EventSheetVendorEntries.Add(new EventSheetVendorEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            VendorNameSnapshot = $"Florist {tag}",
            CategorySnapshot = VendorCategories.Decorating,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.EventSheetContacts.Add(new EventSheetContact
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            OwnerType = TimelineOwnerTypes.Venue,
            RoleLabel = "Manager",
            Name = $"Manager {tag}",
            Visibility = SheetContactVisibilities.Shareable,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.EventSheetChangeLogs.Add(new EventSheetChangeLog
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            ActorRole = EventSheetActorRoles.System,
            ActorDisplayName = "System",
            ChangeType = EventSheetChangeTypes.SheetCreated,
            Summary = $"Created {tag}",
            CreatedAtUtc = now
        });

        db.EventSheetShareLinks.Add(new EventSheetShareLink
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            TokenHash = $"hash-{tag}-{Guid.NewGuid():N}",
            Scope = SheetShareLinkScopes.ReadOnly,
            ExpiresAtUtc = now.AddDays(30),
            CreatedByRole = EventSheetActorRoles.VenueManager,
            CreatedAtUtc = now
        });

        db.EventSheetActorPreferences.Add(new EventSheetActorPreference
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            ActorKey = $"user:{tag}",
            ActorRole = EventSheetActorRoles.Couple,
            UpdatedAtUtc = now
        });

        db.EventSheetWarningAcks.Add(new EventSheetWarningAck
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EventSheetId = sheetId,
            WarningCode = "CHAIRS_BELOW_GUESTS",
            WarningFingerprint = $"fp-{tag}",
            Reason = "Standing cocktail layout",
            AcknowledgedByLabel = "Venue Manager",
            AcknowledgedAtUtc = now,
            IsActive = true
        });
    }

    private static Tenant CreateTenant(Guid id, string slug, string name, string timeZoneId, DateTimeOffset now) =>
        new()
        {
            Id = id,
            Slug = slug,
            Name = name,
            IsActive = true,
            IsSitePublished = true,
            TimeZoneId = timeZoneId,
            ContactPhone = "555-9000",
            ContactEmail = $"events@{slug}.test",
            CreatedAtUtc = now
        };

    private static ResolvedTenant CreateResolvedTenant(Guid id, string slug, string name, string timeZoneId) =>
        new(
            TenantId: id,
            Slug: slug,
            Name: name,
            TimeZoneId: timeZoneId,
            IsActive: true,
            Theme: new TenantThemeSnapshot(name, "Tagline", "#093d2f", "#faf7f2", "#a98754", "#000000", "Cormorant Garamond", "Inter"),
            IsSitePublished: true);

    private static Lead CreateLead(Guid id, Guid tenantId, string fullName, string email, string? phone, DateTimeOffset now) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            FullName = fullName,
            Email = email,
            Phone = phone,
            Source = LeadSources.Inquiry,
            Status = LeadStatuses.Booked,
            CreatedAtUtc = now
        };

    private static EventReservation CreateReservation(
        Guid id,
        Guid tenantId,
        Guid leadId,
        DateOnly eventDate,
        string status,
        int? guestCount,
        string packageName,
        DateTimeOffset now) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            LeadId = leadId,
            EventDate = eventDate,
            GuestCount = guestCount,
            PackageName = packageName,
            Status = status,
            TotalContractCents = 500000,
            DepositPaidCents = 50000,
            CreatedAtUtc = now
        };

    private static VendorAccount CreateVendorAccount(
        string businessName,
        string contactName,
        string email,
        string phone,
        string category,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            BusinessName = businessName,
            ContactName = contactName,
            Email = email,
            Phone = phone,
            PrimaryCategory = category,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

    private static VenueVendor CreateVenueVendor(
        Guid tenantId,
        Guid vendorAccountId,
        string category,
        string loadInNotes,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VendorAccountId = vendorAccountId,
            PrimaryCategory = category,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            LoadInNotes = loadInNotes,
            IsVisibleOnStorefront = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

    private static ICurrentUserService CreateVenueAdminUser(Guid tenantId)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(Guid.NewGuid());
        user.TenantId.Returns(tenantId);
        user.FullName.Returns("Venue Manager");
        user.Email.Returns("manager@venue.test");
        user.Roles.Returns(new[] { AppRoles.VenueAdmin });
        return user;
    }

    private static ICurrentUserService CreateCustomerUser(Guid tenantId, Guid userId, string fullName, string email)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(userId);
        user.TenantId.Returns(tenantId);
        user.FullName.Returns(fullName);
        user.Email.Returns(email);
        user.Roles.Returns(new[] { AppRoles.VenueCustomer });
        return user;
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppDbContext(options, tenantContext));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
