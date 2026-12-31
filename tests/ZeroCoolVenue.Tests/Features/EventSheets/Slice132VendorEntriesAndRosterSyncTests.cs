using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.EventSheets;
using ZeroCoolVenue.Web.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.EventSheets;

public sealed class Slice132VendorEntriesAndRosterSyncTests
{
    [Fact]
    public async Task ManualVendorEntry_CreatesLinkedLoadInAndTeardownTimelineItems_AndUpdatesWithoutDuplicates()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var (tenantId, reservationId, _) = await SeedSheetAsync(options, now);
        var managerId = Guid.NewGuid();
        var vendorService = CreateVendorService(options, tenantId, CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager"), VenueMembershipRoles.Manager, now);
        var sheetService = CreateEventSheetService(options, tenantId, CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager"), VenueMembershipRoles.Manager, now);

        var created = await vendorService.CreateManualVendorEntryAsync(
            reservationId,
            new CreateManualVendorEntryRequest(
                VendorName: "Bloom Florals",
                Category: VendorCategories.Decorating,
                OfferingName: "Ceremony Arch & Centerpieces",
                DayOfContactName: "Clara Florist",
                DayOfContactPhone: "555-0101",
                ArrivalLocal: new TimeOnly(12, 0),
                SetupReadyLocal: new TimeOnly(13, 30),
                TeardownStartLocal: new TimeOnly(22, 0),
                DepartureLocal: new TimeOnly(23, 0),
                LoadInNotes: "Use garden gate"));

        created.Succeeded.Should().BeTrue();
        created.StatusCode.Should().Be(201);
        created.Value!.ReservationVendorLegId.Should().BeNull();
        created.Value.VendorNameSnapshot.Should().Be("Bloom Florals");

        var sheetAfterCreate = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        sheetAfterCreate.Succeeded.Should().BeTrue();
        var generated = sheetAfterCreate.Value!.TimelineItems
            .Where(i => i.LinkedVendorEntryId == created.Value.Id && i.Source == TimelineItemSources.VendorTimeGenerated)
            .ToList();
        generated.Should().HaveCount(2);
        generated.Single(i => i.LinkedVendorTimeRole == LinkedVendorTimeRoles.LoadIn)
            .Should().Match<EventSheetTimelineItemDto>(i => i.StartTimeLocal == new TimeOnly(12, 0) && i.DurationMinutes == 90);
        generated.Single(i => i.LinkedVendorTimeRole == LinkedVendorTimeRoles.Teardown)
            .Should().Match<EventSheetTimelineItemDto>(i => i.StartTimeLocal == new TimeOnly(22, 0) && i.DurationMinutes == 60);

        // Update arrival/setup times -> updates in place with zero duplicates
        var updated = await vendorService.UpdateVendorEntryAsync(
            reservationId,
            created.Value.Id,
            new UpdateVendorEntryRequest(
                VendorName: "Bloom Florals",
                Category: VendorCategories.Decorating,
                OfferingName: "Ceremony Arch & Centerpieces",
                DayOfContactName: "Clara Florist",
                DayOfContactPhone: "555-0101",
                ArrivalLocal: new TimeOnly(11, 30),
                SetupReadyLocal: new TimeOnly(13, 0),
                TeardownStartLocal: new TimeOnly(22, 0),
                DepartureLocal: new TimeOnly(23, 0),
                LoadInNotes: "Use garden gate"));

        updated.Succeeded.Should().BeTrue();

        var sheetAfterUpdate = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        var generatedAfterUpdate = sheetAfterUpdate.Value!.TimelineItems
            .Where(i => i.LinkedVendorEntryId == created.Value.Id && i.Source == TimelineItemSources.VendorTimeGenerated)
            .ToList();
        generatedAfterUpdate.Should().HaveCount(2);
        generatedAfterUpdate.Single(i => i.LinkedVendorTimeRole == LinkedVendorTimeRoles.LoadIn)
            .Should().Match<EventSheetTimelineItemDto>(i => i.StartTimeLocal == new TimeOnly(11, 30) && i.DurationMinutes == 90);
    }

    [Fact]
    public async Task ReverseSync_UpdatesAndClearsVendorEntry_WhenLinkedTimelineItemIsEditedOrDeleted()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var (tenantId, reservationId, _) = await SeedSheetAsync(options, now);
        var managerId = Guid.NewGuid();
        var user = CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager");
        var vendorService = CreateVendorService(options, tenantId, user, VenueMembershipRoles.Manager, now);
        var sheetService = CreateEventSheetService(options, tenantId, user, VenueMembershipRoles.Manager, now);

        var created = await vendorService.CreateManualVendorEntryAsync(
            reservationId,
            new CreateManualVendorEntryRequest(
                VendorName: "Pulse DJ",
                Category: VendorCategories.Other,
                ArrivalLocal: new TimeOnly(12, 0),
                SetupReadyLocal: new TimeOnly(13, 0)));
        created.Succeeded.Should().BeTrue();

        var sheetBefore = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        var loadInItem = sheetBefore.Value!.TimelineItems.Single(
            i => i.LinkedVendorEntryId == created.Value!.Id && i.LinkedVendorTimeRole == LinkedVendorTimeRoles.LoadIn);

        var updateItemResult = await sheetService.UpdateTimelineItemAsync(
            reservationId,
            loadInItem.Id,
            new UpsertTimelineItemRequest(
                DayOffset: 0,
                StartTimeLocal: new TimeOnly(13, 0),
                DurationMinutes: 90,
                Title: loadInItem.Title,
                Category: loadInItem.Category,
                OwnerType: loadInItem.OwnerType,
                OwnerVendorEntryId: loadInItem.OwnerVendorEntryId,
                OwnerLabel: loadInItem.OwnerLabel,
                Location: loadInItem.Location,
                Notes: loadInItem.Notes,
                Visibility: loadInItem.Visibility,
                IsExclusive: loadInItem.IsExclusive));
        updateItemResult.Succeeded.Should().BeTrue();

        var sheetAfterEdit = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        var vendorAfterEdit = sheetAfterEdit.Value!.VendorEntries.Single(v => v.Id == created.Value!.Id);
        vendorAfterEdit.ArrivalLocal.Should().Be(new TimeOnly(13, 0));
        vendorAfterEdit.SetupReadyLocal.Should().Be(new TimeOnly(14, 30));

        // Delete the linked timeline item -> clears ArrivalLocal and SetupReadyLocal
        var deleteResult = await sheetService.DeleteTimelineItemAsync(reservationId, loadInItem.Id);
        deleteResult.Succeeded.Should().BeTrue();

        var sheetAfterDelete = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        var vendorAfterDelete = sheetAfterDelete.Value!.VendorEntries.Single(v => v.Id == created.Value!.Id);
        vendorAfterDelete.ArrivalLocal.Should().BeNull();
        vendorAfterDelete.SetupReadyLocal.Should().BeNull();
    }

    [Fact]
    public async Task PerEventContactOverrideAndTiming_FlowToEventDayRosters_WithoutMutatingVendorAccount()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var (tenantId, reservationId, legId, vendorAccountId, venueVendorId, vendorEntryId) =
            await SeedSheetWithMarketplaceLegAsync(options, now, VendorLegStatuses.Confirmed);

        var managerId = Guid.NewGuid();
        var user = CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager");
        var vendorService = CreateVendorService(options, tenantId, user, VenueMembershipRoles.Manager, now);
        var settlementService = CreateSettlementService(options, tenantId, user, now);

        var updated = await vendorService.UpdateVendorEntryAsync(
            reservationId,
            vendorEntryId,
            new UpdateVendorEntryRequest(
                VendorName: "Attempted Rename Ignored",
                Category: VendorCategories.Other,
                OfferingName: "Attempted Offering Rename Ignored",
                DayOfContactName: "Maria On-Site",
                DayOfContactPhone: "555-0199",
                DayOfContactEmail: "maria.onsite@catering.example",
                ContactVisibility: SheetContactVisibilities.AllParticipants,
                ArrivalLocal: new TimeOnly(13, 0),
                SetupReadyLocal: new TimeOnly(14, 30),
                TeardownStartLocal: new TimeOnly(22, 30),
                DepartureLocal: new TimeOnly(23, 30),
                LoadInNotes: "Use south freight elevator"));

        updated.Succeeded.Should().BeTrue();
        // Marketplace leg snapshot name/category preserved
        updated.Value!.VendorNameSnapshot.Should().Be("Sooner Catering");
        updated.Value.CategorySnapshot.Should().Be(VendorCategories.Catering);

        var rosterResult = await settlementService.GetEventDayRostersAsync(reservationId);
        rosterResult.Succeeded.Should().BeTrue();
        rosterResult.Value.Should().HaveCount(1);
        var rosterVendor = rosterResult.Value![0].Vendors.Single(v => v.LegId == legId);
        rosterVendor.ArrivalLocal.Should().Be(new TimeOnly(13, 0));
        rosterVendor.SetupReadyLocal.Should().Be(new TimeOnly(14, 30));
        rosterVendor.TeardownStartLocal.Should().Be(new TimeOnly(22, 30));
        rosterVendor.DepartureLocal.Should().Be(new TimeOnly(23, 30));
        rosterVendor.LoadInNotes.Should().Be("Use south freight elevator");
        rosterVendor.ContactName.Should().Be("Maria On-Site");
        rosterVendor.ContactPhone.Should().Be("555-0199");
        rosterVendor.ContactEmail.Should().Be("maria.onsite@catering.example");

        // Verify VendorAccount and VenueVendor master records were NOT mutated
        await using var verifyDb = new AppDbContext(options, new TenantContext());
        var account = await verifyDb.VendorAccounts.IgnoreQueryFilters().SingleAsync(a => a.Id == vendorAccountId);
        account.ContactName.Should().Be("Chef Original");
        account.Phone.Should().Be("555-0100");
        account.Email.Should().Be("chef@catering.example");

        var venueVendor = await verifyDb.VenueVendors.IgnoreQueryFilters().SingleAsync(v => v.Id == venueVendorId);
        venueVendor.LoadInNotes.Should().Be("Default kitchen dock");
    }

    [Fact]
    public async Task MarketplaceLegDeclineAndSubstitute_MarksOldEntryDepartedRemovesGeneratedItems_AndAddsSubstituteEntry()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var (tenantId, reservationId, legId, vendorAccountId, _, vendorEntryId) =
            await SeedSheetWithMarketplaceLegAsync(options, now, VendorLegStatuses.PendingVendorConfirmation);

        // Seed a second approved vendor + offering for substitute
        Guid substituteOfferingId;
        Guid vendorUserId;
        await using (var db = new AppDbContext(options, new TenantContext()))
        {
            var account = await db.VendorAccounts.IgnoreQueryFilters().SingleAsync(a => a.Id == vendorAccountId);
            vendorUserId = account.UserId!.Value;

            var subUserId = Guid.NewGuid();
            db.Users.Add(new ApplicationUser
            {
                Id = subUserId,
                UserName = "sam@backupbites.example",
                NormalizedUserName = "SAM@BACKUPBITES.EXAMPLE",
                Email = "sam@backupbites.example",
                NormalizedEmail = "SAM@BACKUPBITES.EXAMPLE",
                FullName = "Sam Backup",
                CreatedAtUtc = now
            });

            var subAccount = new VendorAccount
            {
                Id = Guid.NewGuid(),
                UserId = subUserId,
                BusinessName = "Backup Bites Catering",
                ContactName = "Sam Backup",
                Email = "sam@backupbites.example",
                Phone = "555-0222",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            var subVenueVendor = new VenueVendor
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                VendorAccountId = subAccount.Id,
                ApprovalStatus = VenueVendorApprovalStatuses.Approved,
                LoadInNotes = "West loading ramp",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            var subOffering = new VendorOffering
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                VenueVendorId = subVenueVendor.Id,
                Name = "Buffet Package",
                Category = VendorCategories.Catering,
                PricingModel = VendorPricingModels.Flat,
                UnitPriceCents = 150000,
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            substituteOfferingId = subOffering.Id;
            db.VendorAccounts.Add(subAccount);
            db.VenueVendors.Add(subVenueVendor);
            db.VendorOfferings.Add(subOffering);
            await db.SaveChangesAsync();
        }

        // First set arrival/teardown times on the pending leg entry so generated timeline items exist
        var managerId = Guid.NewGuid();
        var managerUser = CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager");
        var vendorService = CreateVendorService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);
        var setTimes = await vendorService.UpdateVendorEntryAsync(
            reservationId,
            vendorEntryId,
            new UpdateVendorEntryRequest(
                ArrivalLocal: new TimeOnly(14, 0),
                SetupReadyLocal: new TimeOnly(15, 0),
                TeardownStartLocal: new TimeOnly(22, 0),
                DepartureLocal: new TimeOnly(23, 0)));
        setTimes.Succeeded.Should().BeTrue();

        // Vendor declines the leg
        var vendorUser = CreateUser(vendorUserId, null, AppRoles.Vendor, "Chef Original");
        var vendorBookingService = CreateVendorBookingRequestService(options, tenantId, vendorUser, now);
        var declineResult = await vendorBookingService.RespondToLegAsVendorAsync(
            legId,
            new VendorLegDecisionRequest(Accept: false, Reason: "Double booked"));
        declineResult.Succeeded.Should().BeTrue();

        var sheetService = CreateEventSheetService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);
        var sheetAfterDecline = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        sheetAfterDecline.Succeeded.Should().BeTrue();
        var declinedEntry = sheetAfterDecline.Value!.VendorEntries.Single(v => v.Id == vendorEntryId);
        declinedEntry.IsDeparted.Should().BeTrue();
        declinedEntry.LegStatusSnapshot.Should().Be(VendorLegStatuses.Declined);
        sheetAfterDecline.Value.TimelineItems
            .Where(i => i.LinkedVendorEntryId == vendorEntryId)
            .Should().BeEmpty("generated timeline items must be soft-deleted when a marketplace vendor departs");

        // Admin creates a substitute leg
        var adminBookingService = CreateVendorBookingRequestService(options, tenantId, managerUser, now);
        var subResult = await adminBookingService.CreateSubstituteLegAsAdminAsync(
            legId,
            new CreateSubstituteLegRequest(substituteOfferingId, Quantity: 1, Reason: "Replacement caterer"));
        subResult.Succeeded.Should().BeTrue();

        var sheetAfterSub = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        sheetAfterSub.Value!.VendorEntries.Should().HaveCount(2);
        sheetAfterSub.Value.VendorEntries.Single(v => v.Id == vendorEntryId).LegStatusSnapshot.Should().Be("Replaced");
        var newEntry = sheetAfterSub.Value.VendorEntries.Single(v => v.ReservationVendorLegId == subResult.Value!.Id);
        newEntry.IsDeparted.Should().BeFalse();
        newEntry.VendorNameSnapshot.Should().Be("Backup Bites Catering");
    }

    [Fact]
    public async Task ReadOnlyStaffCannotMutate_AndLegLinkedEntriesCannotBeHardDeleted_AndManualCanBeDeleted()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var (tenantId, reservationId, _, _, _, legVendorEntryId) =
            await SeedSheetWithMarketplaceLegAsync(options, now, VendorLegStatuses.Confirmed);

        var readOnlyId = Guid.NewGuid();
        var readOnlyService = CreateVendorService(options, tenantId, CreateUser(readOnlyId, tenantId, AppRoles.VenueAdmin, "Viewer Staff"), VenueMembershipRoles.ReadOnly, now);

        var forbiddenCreate = await readOnlyService.CreateManualVendorEntryAsync(
            reservationId,
            new CreateManualVendorEntryRequest("Unauthorized DJ", VendorCategories.Other));
        forbiddenCreate.Succeeded.Should().BeFalse();
        forbiddenCreate.StatusCode.Should().Be(403);

        var forbiddenUpdate = await readOnlyService.UpdateVendorEntryAsync(
            reservationId,
            legVendorEntryId,
            new UpdateVendorEntryRequest(ArrivalLocal: new TimeOnly(15, 0)));
        forbiddenUpdate.Succeeded.Should().BeFalse();
        forbiddenUpdate.StatusCode.Should().Be(403);

        var managerId = Guid.NewGuid();
        var managerUser = CreateUser(managerId, tenantId, AppRoles.VenueAdmin, "Alice Manager");
        var managerService = CreateVendorService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);
        var sheetService = CreateEventSheetService(options, tenantId, managerUser, VenueMembershipRoles.Manager, now);

        var conflictDeleteLeg = await managerService.DeleteManualVendorEntryAsync(reservationId, legVendorEntryId);
        conflictDeleteLeg.Succeeded.Should().BeFalse();
        conflictDeleteLeg.StatusCode.Should().Be(409);

        var manualCreated = await managerService.CreateManualVendorEntryAsync(
            reservationId,
            new CreateManualVendorEntryRequest(
                VendorName: "Temp Photo Booth",
                Category: VendorCategories.Other,
                ArrivalLocal: new TimeOnly(16, 0),
                SetupReadyLocal: new TimeOnly(17, 0)));
        manualCreated.Succeeded.Should().BeTrue();

        var deletedManual = await managerService.DeleteManualVendorEntryAsync(reservationId, manualCreated.Value!.Id);
        deletedManual.Succeeded.Should().BeTrue();

        var sheetAfter = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        sheetAfter.Value!.VendorEntries.Should().NotContain(v => v.Id == manualCreated.Value.Id);
        sheetAfter.Value.TimelineItems.Should().NotContain(i => i.LinkedVendorEntryId == manualCreated.Value.Id);
    }

    [Fact]
    public void VenueAdminEventSheet_RendersActiveAndDepartedVendors_AndSubmitsManualVendorForm()
    {
        using var ctx = new TestContext();
        var reservationId = Guid.NewGuid();
        var activeVendorId = Guid.NewGuid();
        var departedVendorId = Guid.NewGuid();

        var sheetDto = new EventSheetDetailDto(
            Id: Guid.NewGuid(),
            ReservationId: reservationId,
            TenantId: Guid.NewGuid(),
            State: EventSheetStates.Draft,
            EventDate: new DateOnly(2026, 10, 24),
            RentalStartLocal: new TimeOnly(10, 0),
            RentalEndLocal: new TimeOnly(22, 0),
            VenueTimeZoneId: "America/Chicago",
            PackageNameSnapshot: "Grand Ballroom",
            CustomerName: "Maya & Liam",
            BookedGuestCount: 150,
            FinalGuestCount: 150,
            FinalGuestCountUpdatedByLabel: null,
            FinalGuestCountUpdatedAtUtc: null,
            AllDayNotes: null,
            LayoutNotes: null,
            TablesCount: 15,
            TablesType: "60\" Round",
            ChairsCount: 150,
            HeadTableStageNotes: null,
            ChairsBelowFinalGuestCount: false,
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
            VendorEntries:
            [
                new EventSheetVendorEntrySummaryDto(
                    Id: activeVendorId,
                    ReservationVendorLegId: Guid.NewGuid(),
                    VendorNameSnapshot: "Sooner Catering",
                    CategorySnapshot: VendorCategories.Catering,
                    OfferingNameSnapshot: "Plated Dinner",
                    LegStatusSnapshot: VendorLegStatuses.Confirmed,
                    IsDeparted: false,
                    ArrivalLocal: new TimeOnly(13, 0),
                    SetupReadyLocal: new TimeOnly(14, 30),
                    TeardownStartLocal: new TimeOnly(22, 0),
                    DepartureLocal: new TimeOnly(23, 0),
                    LoadInNotes: "Use south freight elevator",
                    DayOfContactName: "Maria On-Site",
                    DayOfContactPhone: "555-0199"),
                new EventSheetVendorEntrySummaryDto(
                    Id: departedVendorId,
                    ReservationVendorLegId: Guid.NewGuid(),
                    VendorNameSnapshot: "Old DJ Co",
                    CategorySnapshot: VendorCategories.Other,
                    OfferingNameSnapshot: "Reception DJ",
                    LegStatusSnapshot: VendorLegStatuses.Declined,
                    IsDeparted: true,
                    ArrivalLocal: null,
                    SetupReadyLocal: null,
                    TeardownStartLocal: null,
                    DepartureLocal: null,
                    LoadInNotes: null)
            ]);

        var sheetService = Substitute.For<IEventSheetService>();
        sheetService.GetVenueSheetByReservationAsync(reservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(sheetDto));

        var vendorService = Substitute.For<IEventSheetVendorService>();
        vendorService.CreateManualVendorEntryAsync(reservationId, Arg.Any<CreateManualVendorEntryRequest>(), Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(
                new EventSheetVendorEntrySummaryDto(
                    Guid.NewGuid(), null, "Bloom Florals", VendorCategories.Decorating, null, null, false, null, null, null, null, null),
                201));

        ctx.Services.AddSingleton(sheetService);
        ctx.Services.AddSingleton(vendorService);

        var cut = ctx.RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, reservationId));

        cut.Markup.Should().Contain("Sooner Catering");
        cut.Markup.Should().Contain("13:00");
        cut.Markup.Should().Contain("Maria On-Site");
        cut.Markup.Should().Contain("Old DJ Co");
        cut.Find($"[data-testid='eventsheet-vendor-departed-{departedVendorId}']").Should().NotBeNull();

        cut.Find("[data-testid='eventsheet-vendor-name-input']").Change("Bloom Florals");
        cut.Find("[data-testid='eventsheet-manual-vendor-form']").Submit();

        vendorService.Received(1).CreateManualVendorEntryAsync(
            reservationId,
            Arg.Is<CreateManualVendorEntryRequest>(r => r.VendorName == "Bloom Florals"),
            Arg.Any<CancellationToken>());
    }

    private static async Task<(Guid TenantId, Guid ReservationId, Guid SheetId)> SeedSheetAsync(
        DbContextOptions<AppDbContext> options,
        DateTimeOffset now)
    {
        var tenantId = Guid.NewGuid();
        var leadId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var sheetId = Guid.NewGuid();

        await using var db = new AppDbContext(options, new TenantContext());
        await db.Database.EnsureCreatedAsync();

        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Slug = $"venue-{tenantId:N}"[..16],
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
            FullName = "Maya & Liam",
            Email = "maya@example.com",
            Status = LeadStatuses.Booked,
            Source = LeadSources.Inquiry,
            CreatedAtUtc = now
        });

        db.EventReservations.Add(new EventReservation
        {
            Id = reservationId,
            TenantId = tenantId,
            LeadId = leadId,
            EventDate = new DateOnly(2026, 10, 24),
            GuestCount = 150,
            PackageName = "Grand Ballroom",
            Status = ReservationStatuses.DateHeld,
            CreatedAtUtc = now
        });

        db.EventSheets.Add(new EventSheet
        {
            Id = sheetId,
            TenantId = tenantId,
            ReservationId = reservationId,
            State = EventSheetStates.Draft,
            EventDate = new DateOnly(2026, 10, 24),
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

    private static async Task<(Guid TenantId, Guid ReservationId, Guid LegId, Guid VendorAccountId, Guid VenueVendorId, Guid VendorEntryId)> SeedSheetWithMarketplaceLegAsync(
        DbContextOptions<AppDbContext> options,
        DateTimeOffset now,
        string legStatus)
    {
        var (tenantId, reservationId, sheetId) = await SeedSheetAsync(options, now);
        var vendorAccountId = Guid.NewGuid();
        var venueVendorId = Guid.NewGuid();
        var offeringId = Guid.NewGuid();
        var legId = Guid.NewGuid();
        var vendorEntryId = Guid.NewGuid();

        var vendorUserId = Guid.NewGuid();
        await using var db = new AppDbContext(options, new TenantContext());
        db.Users.Add(new ApplicationUser
        {
            Id = vendorUserId,
            UserName = "chef@catering.example",
            NormalizedUserName = "CHEF@CATERING.EXAMPLE",
            Email = "chef@catering.example",
            NormalizedEmail = "CHEF@CATERING.EXAMPLE",
            FullName = "Chef Original",
            CreatedAtUtc = now
        });

        db.VendorAccounts.Add(new VendorAccount
        {
            Id = vendorAccountId,
            UserId = vendorUserId,
            BusinessName = "Sooner Catering",
            ContactName = "Chef Original",
            Email = "chef@catering.example",
            Phone = "555-0100",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.VenueVendors.Add(new VenueVendor
        {
            Id = venueVendorId,
            TenantId = tenantId,
            VendorAccountId = vendorAccountId,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            LoadInNotes = "Default kitchen dock",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.VendorOfferings.Add(new VendorOffering
        {
            Id = offeringId,
            TenantId = tenantId,
            VenueVendorId = venueVendorId,
            Name = "Plated Dinner",
            Category = VendorCategories.Catering,
            PricingModel = VendorPricingModels.Flat,
            UnitPriceCents = 200000,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.ReservationVendorLegs.Add(new ReservationVendorLeg
        {
            Id = legId,
            TenantId = tenantId,
            ReservationId = reservationId,
            VenueVendorId = venueVendorId,
            VendorOfferingId = offeringId,
            OfferingNameSnapshot = "Plated Dinner",
            VendorNameSnapshot = "Sooner Catering",
            CategorySnapshot = VendorCategories.Catering,
            PricingModelSnapshot = VendorPricingModels.Flat,
            UnitPriceCentsSnapshot = 200000,
            Quantity = 1,
            SubtotalCents = 200000,
            LegStatus = legStatus,
            HoldExpiresAtUtc = now.AddHours(24),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        db.EventSheetVendorEntries.Add(new EventSheetVendorEntry
        {
            Id = vendorEntryId,
            TenantId = tenantId,
            EventSheetId = sheetId,
            ReservationVendorLegId = legId,
            VendorNameSnapshot = "Sooner Catering",
            CategorySnapshot = VendorCategories.Catering,
            OfferingNameSnapshot = "Plated Dinner",
            LegStatusSnapshot = legStatus,
            IsDeparted = false,
            DayOfContactName = "Chef Original",
            DayOfContactPhone = "555-0100",
            DayOfContactEmail = "chef@catering.example",
            ContactVisibility = SheetContactVisibilities.AllParticipants,
            LoadInNotes = "Default kitchen dock",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        await db.SaveChangesAsync();
        return (tenantId, reservationId, legId, vendorAccountId, venueVendorId, vendorEntryId);
    }

    private static TenantContext CreateTenantContext(Guid tenantId)
    {
        var tc = new TenantContext();
        tc.SetTenant(new ResolvedTenant(
            tenantId,
            "oasis",
            "Oasis Grand Hall",
            "America/Chicago",
            true,
            new TenantThemeSnapshot("Oasis Grand Hall", "Tagline", "#093d2f", "#faf7f2", "#a98754", "#000000", "Cormorant Garamond", "Inter"),
            IsSitePublished: true));
        return tc;
    }

    private static EventSheetVendorService CreateVendorService(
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

        return new EventSheetVendorService(
            new TestDbContextFactory(options, tenantContext),
            tenantContext,
            currentUser,
            membership,
            new FixedTimeProvider(now));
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

    private static VendorSettlementService CreateSettlementService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        DateTimeOffset now)
    {
        var tenantContext = CreateTenantContext(tenantId);

        return new VendorSettlementService(
            new TestDbContextFactory(options, tenantContext),
            tenantContext,
            currentUser,
            Substitute.For<IPaymentProviderFactory>(),
            Substitute.For<IVenueRequirementRuleService>(),
            Substitute.For<INotificationService>(),
            Options.Create(new PaymentOptions()),
            Options.Create(new VendorMarketplacePolicyOptions()),
            new FixedTimeProvider(now),
            NullLogger<VendorSettlementService>.Instance);
    }

    private static VendorBookingRequestService CreateVendorBookingRequestService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        DateTimeOffset now)
    {
        var tenantContext = CreateTenantContext(tenantId);

        var paymentProvider = Substitute.For<IPaymentProvider>();
        paymentProvider.CreateRefundAsync(Arg.Any<ProviderRefundRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ProviderRefundResult(PaymentProviders.Stub, "re_stub_132", 200000, "succeeded"));
        var paymentFactory = Substitute.For<IPaymentProviderFactory>();
        paymentFactory.CreateProvider(Arg.Any<TenantPaymentProviderConfig?>()).Returns(paymentProvider);

        var requirementRuleService = Substitute.For<IVenueRequirementRuleService>();
        requirementRuleService.EvaluateReservationAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Fail<ReservationComplianceReportDto>(404, "Not needed"));

        return new VendorBookingRequestService(
            new TestDbContextFactory(options, tenantContext),
            tenantContext,
            currentUser,
            paymentFactory,
            Substitute.For<INotificationService>(),
            requirementRuleService,
            Substitute.For<IServiceScopeFactory>(),
            Options.Create(new PaymentOptions()),
            Options.Create(new VendorMarketplacePolicyOptions()),
            new FixedTimeProvider(now),
            NullLogger<VendorBookingRequestService>.Instance);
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
