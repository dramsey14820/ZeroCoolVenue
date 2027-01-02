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
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.EventSheets;

public sealed class Slice134CoupleAndVendorViewsTests
{
    [Fact]
    public async Task AuthenticatedCustomer_ReadsRoleShapedSheetWithoutVenueOnlyLeaks_AndEditsOnlyCoupleOwnedData()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var seed = await SeedScenarioAsync(options, now);
        var customerUser = CreateUser(seed.CustomerAUserId, seed.TenantAId, AppRoles.VenueCustomer, "Taylor Host");

        var settlement = Substitute.For<IVendorSettlementService>();
        settlement.AdjustFinalGuestCountAsCustomerAsync(
                seed.Reservation1Id,
                Arg.Is<UpdateFinalGuestCountRequest>(r => r.NewGuestCount == 135),
                Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new FinalCountAdjustmentResponse(
                seed.Reservation1Id, 120, 135, 0, 0, 0, null, "Compliant", null, [])));

        var service = CreateCoupleService(options, seed.TenantAId, customerUser, VenueMembershipRoles.ReadOnly, now, settlementService: settlement);

        // Read projection — zero VenueOnly leaks, zero departed vendors
        var getResult = await service.GetAsCustomerAsync(seed.Reservation1Id);
        getResult.Succeeded.Should().BeTrue();
        var dto = getResult.Value!;
        dto.AccessMode.Should().Be(CoupleAccessModes.AuthenticatedCustomer);
        dto.CanEdit.Should().BeTrue();
        dto.TimelineItems.Select(i => i.Id).Should().Contain(seed.SharedVenueItemId);
        dto.TimelineItems.Select(i => i.Id).Should().NotContain(seed.VenueOnlyItemId);
        dto.TimelineItems.Single(i => i.Id == seed.SharedVenueItemId).CanEdit.Should().BeFalse();

        dto.Contacts.Select(c => c.Id).Should().Contain(seed.VenueAndCoupleContactId);
        dto.Contacts.Select(c => c.Id).Should().Contain(seed.AllParticipantsContactId);
        dto.Contacts.Select(c => c.Id).Should().NotContain(seed.VenueOnlyContactId);
        dto.Contacts.Single(c => c.Id == seed.VenueAndCoupleContactId).CanEdit.Should().BeFalse();

        dto.Vendors.Select(v => v.Id).Should().Contain(seed.VendorAEntryId);
        dto.Vendors.Select(v => v.Id).Should().NotContain(seed.DepartedVendorCEntryId);

        // Create, update, and soft-delete a Couple timeline item
        var created = await service.CreateTimelineItemAsCustomerAsync(
            seed.Reservation1Id,
            new CoupleUpsertTimelineItemRequest(0, new TimeOnly(17, 15), 30, "First Look Photos", TimelineCategories.Other, "Taylor", "Garden", "Bring bouquet"));
        created.Succeeded.Should().BeTrue();
        created.StatusCode.Should().Be(201);
        created.Value!.OwnerType.Should().Be(TimelineOwnerTypes.Couple);
        created.Value.CanEdit.Should().BeTrue();

        var updated = await service.UpdateTimelineItemAsCustomerAsync(
            seed.Reservation1Id,
            created.Value.Id,
            new CoupleUpsertTimelineItemRequest(0, new TimeOnly(17, 30), 45, "First Look & Portraits", TimelineCategories.Other, "Taylor", "Courtyard", "Updated note"));
        updated.Succeeded.Should().BeTrue();
        updated.Value!.Title.Should().Be("First Look & Portraits");

        // Cannot edit or delete Venue-owned item (403) or VenueOnly item (404 no existence leak)
        var editVenueItem = await service.UpdateTimelineItemAsCustomerAsync(
            seed.Reservation1Id,
            seed.SharedVenueItemId,
            new CoupleUpsertTimelineItemRequest(0, new TimeOnly(15, 0), 60, "Hacked Ceremony", TimelineCategories.Ceremony, null, null, null));
        editVenueItem.Succeeded.Should().BeFalse();
        editVenueItem.StatusCode.Should().Be(403);

        var deleteVenueOnlyItem = await service.DeleteTimelineItemAsCustomerAsync(seed.Reservation1Id, seed.VenueOnlyItemId);
        deleteVenueOnlyItem.Succeeded.Should().BeFalse();
        deleteVenueOnlyItem.StatusCode.Should().Be(404);

        var deleteOwnItem = await service.DeleteTimelineItemAsCustomerAsync(seed.Reservation1Id, created.Value.Id);
        deleteOwnItem.Succeeded.Should().BeTrue();

        // Update layout wishes (venue seating counts remain untouched)
        var layoutResult = await service.UpdateLayoutNotesAsCustomerAsync(
            seed.Reservation1Id,
            new CoupleUpdateLayoutNotesRequest("Sweetheart table facing east windows", "Two cordless mics on stage"));
        layoutResult.Succeeded.Should().BeTrue();
        layoutResult.Value!.LayoutNotes.Should().Be("Sweetheart table facing east windows");
        layoutResult.Value.TablesCount.Should().Be(15);
        layoutResult.Value.ChairsCount.Should().Be(150);

        // Couple contacts: cannot use VenueOnly, cannot delete venue contact, can add & remove own contact
        var badVisContact = await service.UpsertContactAsCustomerAsync(
            seed.Reservation1Id,
            null,
            new CoupleUpsertContactRequest("Day-of Coordinator", "Sam Planner", "555-0101", null, SheetContactVisibilities.VenueOnly));
        badVisContact.Succeeded.Should().BeFalse();
        badVisContact.StatusCode.Should().Be(400);

        var ownContact = await service.UpsertContactAsCustomerAsync(
            seed.Reservation1Id,
            null,
            new CoupleUpsertContactRequest("Best Man", "Alex Friend", "555-0102", null, SheetContactVisibilities.AllParticipants));
        ownContact.Succeeded.Should().BeTrue();
        ownContact.Value!.CanEdit.Should().BeTrue();

        var deleteVenueContact = await service.DeleteContactAsCustomerAsync(seed.Reservation1Id, seed.VenueAndCoupleContactId);
        deleteVenueContact.Succeeded.Should().BeFalse();
        deleteVenueContact.StatusCode.Should().Be(403);

        var deleteVenueOnlyContact = await service.DeleteContactAsCustomerAsync(seed.Reservation1Id, seed.VenueOnlyContactId);
        deleteVenueOnlyContact.Succeeded.Should().BeFalse();
        deleteVenueOnlyContact.StatusCode.Should().Be(404);

        var deleteOwnContact = await service.DeleteContactAsCustomerAsync(seed.Reservation1Id, ownContact.Value.Id);
        deleteOwnContact.Succeeded.Should().BeTrue();

        // Final guest count delegates to IVendorSettlementService for per-guest legs
        var guestCountResult = await service.UpdateFinalGuestCountAsCustomerAsync(
            seed.Reservation1Id,
            new UpdateEventSheetFinalGuestCountRequest(135));
        guestCountResult.Succeeded.Should().BeTrue();
        guestCountResult.Value!.FinalGuestCount.Should().Be(135);
        await settlement.Received(1).AdjustFinalGuestCountAsCustomerAsync(
            seed.Reservation1Id,
            Arg.Is<UpdateFinalGuestCountRequest>(r => r.NewGuestCount == 135),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SignedCoupleEditLink_GrantsScopedEditing_AndRejectsReadOnlyRevokedExpiredAndCrossTenantTokens()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var seed = await SeedScenarioAsync(options, now);
        var managerUser = CreateUser(Guid.NewGuid(), seed.TenantAId, AppRoles.VenueAdmin, "Venue Manager");
        var readOnlyUser = CreateUser(Guid.NewGuid(), seed.TenantAId, AppRoles.VenueAdmin, "ReadOnly Staff");
        var anonymousUser = Substitute.For<ICurrentUserService>();
        anonymousUser.IsAuthenticated.Returns(false);
        anonymousUser.Roles.Returns([]);

        // ReadOnly staff cannot create CoupleEdit links
        var readOnlyService = CreateCoupleService(options, seed.TenantAId, readOnlyUser, VenueMembershipRoles.ReadOnly, now);
        var forbiddenCreate = await readOnlyService.CreateCoupleEditLinkAsync(seed.Reservation1Id, new CreateCoupleEditLinkRequest("Couple"));
        forbiddenCreate.Succeeded.Should().BeFalse();
        forbiddenCreate.StatusCode.Should().Be(403);

        // Manager creates CoupleEdit link — stored strictly as SHA-256 hash, expires 30d after event
        var managerService = CreateCoupleService(options, seed.TenantAId, managerUser, VenueMembershipRoles.Manager, now);
        var createdLink = await managerService.CreateCoupleEditLinkAsync(seed.Reservation1Id, new CreateCoupleEditLinkRequest("Guest Checkout Couple"));
        createdLink.Succeeded.Should().BeTrue();
        createdLink.StatusCode.Should().Be(201);
        var rawToken = createdLink.Value!.RawToken;
        createdLink.Value.RelativeUrl.Should().Be($"/event-sheet/couple/{rawToken}");
        createdLink.Value.ExpiresAtUtc.Should().BeAfter(new DateTimeOffset(2026, 11, 15, 0, 0, 0, TimeSpan.Zero));

        await using (var verifyDb = new AppDbContext(options, CreateTenantContext(seed.TenantAId)))
        {
            var stored = await verifyDb.EventSheetShareLinks.AsNoTracking().SingleAsync(l => l.Id == createdLink.Value.Id);
            stored.TokenHash.Should().NotBe(rawToken);
            stored.TokenHash.Should().HaveLength(64);
            stored.Scope.Should().Be(SheetShareLinkScopes.CoupleEdit);

            // Seed a separate ReadOnly link and an expired CoupleEdit link on the same sheet
            verifyDb.EventSheetShareLinks.Add(new EventSheetShareLink
            {
                Id = Guid.NewGuid(),
                TenantId = seed.TenantAId,
                EventSheetId = seed.Sheet1Id,
                TokenHash = EventSheetTokenUtility.HashToken("readonly-token-value"),
                Scope = SheetShareLinkScopes.ReadOnly,
                ExpiresAtUtc = now.AddDays(45),
                CreatedByRole = EventSheetActorRoles.VenueManager,
                CreatedAtUtc = now
            });
            verifyDb.EventSheetShareLinks.Add(new EventSheetShareLink
            {
                Id = Guid.NewGuid(),
                TenantId = seed.TenantAId,
                EventSheetId = seed.Sheet1Id,
                TokenHash = EventSheetTokenUtility.HashToken("expired-couple-token"),
                Scope = SheetShareLinkScopes.CoupleEdit,
                ExpiresAtUtc = now.AddMinutes(-5),
                CreatedByRole = EventSheetActorRoles.VenueManager,
                CreatedAtUtc = now.AddDays(-10)
            });
            await verifyDb.SaveChangesAsync();
        }

        // Anonymous guest uses CoupleEdit link to view, add couple item, and adjust final guest count (within deadline)
        var settlement = Substitute.For<IVendorSettlementService>();
        settlement.AdjustFinalGuestCountAsAdminAsync(
                seed.Reservation1Id,
                Arg.Is<UpdateFinalGuestCountRequest>(r => r.NewGuestCount == 140),
                Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new FinalCountAdjustmentResponse(
                seed.Reservation1Id, 120, 140, 0, 0, 0, null, "Compliant", null, [])));

        var guestService = CreateCoupleService(options, seed.TenantAId, anonymousUser, VenueMembershipRoles.ReadOnly, now, settlementService: settlement);

        var tokenView = await guestService.GetByTokenAsync(rawToken);
        tokenView.Succeeded.Should().BeTrue();
        tokenView.Value!.AccessMode.Should().Be(CoupleAccessModes.CoupleEditLink);
        tokenView.Value.TimelineItems.Select(i => i.Id).Should().NotContain(seed.VenueOnlyItemId);

        var tokenAdd = await guestService.CreateTimelineItemByTokenAsync(
            rawToken,
            new CoupleUpsertTimelineItemRequest(0, new TimeOnly(19, 30), 20, "Cake Cutting", TimelineCategories.Reception, "Couple", "Ballroom", null));
        tokenAdd.Succeeded.Should().BeTrue();

        var tokenGuestUpdate = await guestService.UpdateFinalGuestCountByTokenAsync(
            rawToken,
            new UpdateEventSheetFinalGuestCountRequest(140));
        tokenGuestUpdate.Succeeded.Should().BeTrue();
        tokenGuestUpdate.Value!.FinalGuestCount.Should().Be(140);

        // CoupleEdit link enforces per-guest leg final-count deadline (after Oct 15 deadline -> 409)
        var pastDeadlineService = CreateCoupleService(
            options,
            seed.TenantAId,
            anonymousUser,
            VenueMembershipRoles.ReadOnly,
            new DateTimeOffset(2026, 10, 16, 15, 0, 0, TimeSpan.Zero),
            settlementService: settlement);
        var pastDeadlineResult = await pastDeadlineService.UpdateFinalGuestCountByTokenAsync(
            rawToken,
            new UpdateEventSheetFinalGuestCountRequest(145));
        pastDeadlineResult.Succeeded.Should().BeFalse();
        pastDeadlineResult.StatusCode.Should().Be(409);

        // ReadOnly token, expired token, unknown token, and cross-tenant token all return uniform 404
        (await guestService.GetByTokenAsync("readonly-token-value")).StatusCode.Should().Be(404);
        (await guestService.GetByTokenAsync("expired-couple-token")).StatusCode.Should().Be(404);
        (await guestService.GetByTokenAsync("does-not-exist")).StatusCode.Should().Be(404);

        var tenantBService = CreateCoupleService(options, seed.TenantBId, anonymousUser, VenueMembershipRoles.ReadOnly, now);
        (await tenantBService.GetByTokenAsync(rawToken)).StatusCode.Should().Be(404);

        // Revoking the CoupleEdit link immediately invalidates it
        var revoke = await managerService.RevokeCoupleEditLinkAsync(seed.Reservation1Id, createdLink.Value.Id);
        revoke.Succeeded.Should().BeTrue();
        (await guestService.GetByTokenAsync(rawToken)).StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task VendorView_ExcludesVenueOnlyAndCouplePrivateContactsAndOtherVendors_AndEditsStrictlyOwnEntry()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var seed = await SeedScenarioAsync(options, now);
        var vendorAUser = CreateUser(seed.VendorAUserId, tenantId: null, AppRoles.Vendor, "Chef Elena");
        var service = CreateVendorViewService(options, seed.TenantAId, vendorAUser, now);

        // Read projection — strictly Shared timeline, AllParticipants/Shareable contacts, and ONLY Vendor A's entry
        var getResult = await service.GetVendorSheetAsync(seed.Reservation1Id);
        getResult.Succeeded.Should().BeTrue();
        var dto = getResult.Value!;
        dto.CanEditOwnEntries.Should().BeTrue();
        dto.TimelineItems.Select(i => i.Id).Should().Contain(seed.SharedVenueItemId);
        dto.TimelineItems.Select(i => i.Id).Should().NotContain(seed.VenueOnlyItemId);

        dto.Contacts.Select(c => c.Id).Should().Contain(seed.AllParticipantsContactId);
        dto.Contacts.Select(c => c.Id).Should().NotContain(seed.VenueOnlyContactId);
        dto.Contacts.Select(c => c.Id).Should().NotContain(seed.VenueAndCoupleContactId);

        dto.OwnVendorEntries.Should().ContainSingle();
        dto.OwnVendorEntries[0].Id.Should().Be(seed.VendorAEntryId);

        // Update own vendor entry timings, notes, and per-event day-of contact override
        var updateResult = await service.UpdateOwnVendorEntryAsync(
            seed.Reservation1Id,
            seed.VendorAEntryId,
            new VendorUpdateOwnEntryRequest(
                ArrivalDayOffset: 0,
                ArrivalLocal: new TimeOnly(13, 0),
                SetupReadyDayOffset: 0,
                SetupReadyLocal: new TimeOnly(14, 30),
                TeardownStartDayOffset: 0,
                TeardownStartLocal: new TimeOnly(21, 30),
                DepartureDayOffset: 0,
                DepartureLocal: new TimeOnly(22, 30),
                LoadInNotes: "Use south service dock",
                DayOfContactName: "Carlos Lead Chef",
                DayOfContactPhone: "555-0199",
                DayOfContactEmail: "carlos@caterer.test",
                ContactVisibility: SheetContactVisibilities.AllParticipants));

        updateResult.Succeeded.Should().BeTrue();
        updateResult.Value!.ArrivalLocal.Should().Be(new TimeOnly(13, 0));
        updateResult.Value.DayOfContactName.Should().Be("Carlos Lead Chef");

        // Verify synced timeline items exist and master VendorAccount/VenueVendor were NOT mutated
        await using (var verifyDb = new AppDbContext(options, CreateTenantContext(seed.TenantAId)))
        {
            var generated = await verifyDb.EventSheetTimelineItems
                .AsNoTracking()
                .Where(i => i.EventSheetId == seed.Sheet1Id
                            && i.LinkedVendorEntryId == seed.VendorAEntryId
                            && i.Source == TimelineItemSources.VendorTimeGenerated
                            && !i.IsDeleted)
                .ToListAsync();
            generated.Should().HaveCount(2);
            generated.Should().Contain(i => i.LinkedVendorTimeRole == LinkedVendorTimeRoles.LoadIn && i.StartTimeLocal == new TimeOnly(13, 0));
            generated.Should().Contain(i => i.LinkedVendorTimeRole == LinkedVendorTimeRoles.Teardown && i.StartTimeLocal == new TimeOnly(21, 30));

            var account = await verifyDb.VendorAccounts.AsNoTracking().SingleAsync(a => a.UserId == seed.VendorAUserId);
            account.ContactName.Should().Be("Master Chef Owner");
            account.Phone.Should().Be("555-0001");

            var venueVendor = await verifyDb.VenueVendors.AsNoTracking().SingleAsync(v => v.VendorAccountId == account.Id);
            venueVendor.LoadInNotes.Should().Be("Master load-in default");
        }

        // Vendor A cannot edit Vendor B's entry (403) and cannot set VenueOnly visibility (400)
        var editOtherVendor = await service.UpdateOwnVendorEntryAsync(
            seed.Reservation1Id,
            seed.VendorBEntryId,
            new VendorUpdateOwnEntryRequest(ArrivalLocal: new TimeOnly(14, 0)));
        editOtherVendor.Succeeded.Should().BeFalse();
        editOtherVendor.StatusCode.Should().Be(403);

        var badVisibility = await service.UpdateOwnVendorEntryAsync(
            seed.Reservation1Id,
            seed.VendorAEntryId,
            new VendorUpdateOwnEntryRequest(ContactVisibility: SheetContactVisibilities.VenueOnly));
        badVisibility.Succeeded.Should().BeFalse();
        badVisibility.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task CrossBookingCrossVenueDepartedVendorAndFreezeWindow_AreStrictlyEnforced()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var seed = await SeedScenarioAsync(options, now);

        // Customer B (different booking on same venue) cannot view Booking 1
        var customerB = CreateUser(seed.CustomerBUserId, seed.TenantAId, AppRoles.VenueCustomer, "Other Host");
        var customerBService = CreateCoupleService(options, seed.TenantAId, customerB, VenueMembershipRoles.ReadOnly, now);
        (await customerBService.GetAsCustomerAsync(seed.Reservation1Id)).StatusCode.Should().Be(403);

        // Customer A (Tenant A) cannot access Tenant B's booking on Tenant B context (403) or Tenant A context (404)
        var customerA = CreateUser(seed.CustomerAUserId, seed.TenantAId, AppRoles.VenueCustomer, "Taylor Host");
        var customerAOnTenantB = CreateCoupleService(options, seed.TenantBId, customerA, VenueMembershipRoles.ReadOnly, now);
        (await customerAOnTenantB.GetAsCustomerAsync(seed.Reservation3TenantBId)).StatusCode.Should().Be(403);
        var customerAOnTenantA = CreateCoupleService(options, seed.TenantAId, customerA, VenueMembershipRoles.ReadOnly, now);
        (await customerAOnTenantA.GetAsCustomerAsync(seed.Reservation3TenantBId)).StatusCode.Should().Be(404);

        // Departed Vendor C (Declined leg) and Unassigned Vendor D cannot access Booking 1
        var vendorC = CreateUser(seed.VendorCUserId, tenantId: null, AppRoles.Vendor, "Departed Florist");
        var vendorCService = CreateVendorViewService(options, seed.TenantAId, vendorC, now);
        (await vendorCService.GetVendorSheetAsync(seed.Reservation1Id)).StatusCode.Should().Be(403);

        var vendorD = CreateUser(seed.VendorDUserId, tenantId: null, AppRoles.Vendor, "Unassigned DJ");
        var vendorDService = CreateVendorViewService(options, seed.TenantAId, vendorD, now);
        (await vendorDService.GetVendorSheetAsync(seed.Reservation1Id)).StatusCode.Should().Be(403);

        // CoupleEditFreezeHoursBeforeEvent = 24 with clock 12 hours before event start (Oct 18 10:00 CDT = 15:00 UTC -> Oct 18 03:00 UTC)
        var frozenNow = new DateTimeOffset(2026, 10, 18, 3, 0, 0, TimeSpan.Zero);
        var frozenPolicy = new EventSheetPolicyOptions { CoupleEditFreezeHoursBeforeEvent = 24 };
        var frozenService = CreateCoupleService(options, seed.TenantAId, customerA, VenueMembershipRoles.ReadOnly, frozenNow, policyOptions: frozenPolicy);

        var frozenGet = await frozenService.GetAsCustomerAsync(seed.Reservation1Id);
        frozenGet.Succeeded.Should().BeTrue();
        frozenGet.Value!.CanEdit.Should().BeFalse();
        frozenGet.Value.EditLockedReason.Should().NotBeNullOrWhiteSpace();

        var frozenWrite = await frozenService.CreateTimelineItemAsCustomerAsync(
            seed.Reservation1Id,
            new CoupleUpsertTimelineItemRequest(0, new TimeOnly(18, 0), 30, "Late Addition", TimelineCategories.Other, null, null, null));
        frozenWrite.Succeeded.Should().BeFalse();
        frozenWrite.StatusCode.Should().Be(409);

        var frozenLayout = await frozenService.UpdateLayoutNotesAsCustomerAsync(
            seed.Reservation1Id,
            new CoupleUpdateLayoutNotesRequest("Late note", null));
        frozenLayout.Succeeded.Should().BeFalse();
        frozenLayout.StatusCode.Should().Be(409);
    }

    [Fact]
    public void SharedRclUi_CoupleVendorPortalAndRequestsRenderAndWireActionsCleanly()
    {
        var reservationId = Guid.NewGuid();
        var pendingResId = Guid.NewGuid();
        var venueItemId = Guid.NewGuid();
        var coupleItemId = Guid.NewGuid();
        var vendorEntryId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        // 1) CoupleEventSheetView in CoupleEditLink mode
        using (var ctx = new TestContext())
        {
            var coupleService = Substitute.For<IEventSheetCoupleService>();
            var dto = new CoupleEventSheetViewDto(
                SheetId: Guid.NewGuid(),
                ReservationId: reservationId,
                State: EventSheetStates.Draft,
                EventDate: new DateOnly(2026, 10, 18),
                RentalStartLocal: new TimeOnly(10, 0),
                RentalEndLocal: new TimeOnly(22, 0),
                VenueTimeZoneId: "America/Chicago",
                PackageNameSnapshot: "Grand Ballroom",
                CustomerName: "Taylor Host",
                BookedGuestCount: 120,
                FinalGuestCount: 125,
                FinalGuestCountUpdatedByLabel: "Taylor Host",
                FinalGuestCountUpdatedAtUtc: now,
                AllDayNotes: "Valet at north entrance",
                LayoutNotes: "Round tables",
                TablesCount: 15,
                TablesType: "60-inch round",
                ChairsCount: 150,
                HeadTableStageNotes: null,
                PrimaryDiagram: null,
                AdditionalDiagrams: [],
                CanEdit: true,
                EditLockedReason: null,
                AccessMode: CoupleAccessModes.CoupleEditLink,
                UpdatedAtUtc: now,
                TimelineItems:
                [
                    new CoupleTimelineItemDto(venueItemId, 0, new TimeOnly(16, 0), new TimeOnly(17, 0), 60, "Ceremony", null, TimelineCategories.Ceremony, TimelineOwnerTypes.Venue, "Venue", "Main Hall", null, true, 0, CanEdit: false, now),
                    new CoupleTimelineItemDto(coupleItemId, 0, new TimeOnly(17, 30), new TimeOnly(18, 0), 30, "Couple Speeches", null, TimelineCategories.Reception, TimelineOwnerTypes.Couple, "Taylor", "Main Hall", null, false, 0, CanEdit: true, now)
                ],
                Contacts: [],
                Vendors: []);

            coupleService.GetByTokenAsync("tok-couple", Arg.Any<CancellationToken>())
                .Returns(EventSheetResult.Ok(dto));
            coupleService.CreateTimelineItemByTokenAsync("tok-couple", Arg.Any<CoupleUpsertTimelineItemRequest>(), Arg.Any<CancellationToken>())
                .Returns(EventSheetResult.Ok(dto.TimelineItems[1], 201));

            ctx.Services.AddSingleton(coupleService);
            var cut = ctx.RenderComponent<CoupleEventSheetView>(p => p.Add(x => x.CoupleToken, "tok-couple"));

            cut.Find("[data-testid='couple-edit-link-banner']").Should().NotBeNull();
            cut.FindAll($"[data-testid='couple-timeline-edit-btn-{venueItemId}']").Should().BeEmpty();
            cut.Find($"[data-testid='couple-timeline-edit-btn-{coupleItemId}']").Should().NotBeNull();

            cut.Find("#ces-item-title").Change("Bouquet Toss");
            cut.Find("[data-testid='couple-timeline-form']").Submit();

            coupleService.Received(1).CreateTimelineItemByTokenAsync(
                "tok-couple",
                Arg.Is<CoupleUpsertTimelineItemRequest>(r => r.Title == "Bouquet Toss"),
                Arg.Any<CancellationToken>());
        }

        // 2) VendorEventSheet edits own vendor entry
        using (var ctx = new TestContext())
        {
            var vendorService = Substitute.For<IEventSheetVendorViewService>();
            var ownEntry = new VendorOwnEntryDto(
                vendorEntryId, Guid.NewGuid(), "Prime Catering", VendorCategories.Catering, "Plated Dinner",
                VendorLegStatuses.Confirmed, 0, new TimeOnly(13, 0), 0, new TimeOnly(14, 30), 0, new TimeOnly(21, 30),
                0, new TimeOnly(22, 30), "South dock", "Chef", "555-0199", null, SheetContactVisibilities.AllParticipants);
            var vendorDto = new VendorEventSheetViewDto(
                Guid.NewGuid(), reservationId, EventSheetStates.Draft, new DateOnly(2026, 10, 18),
                new TimeOnly(10, 0), new TimeOnly(22, 0), "America/Chicago", "Grand Ballroom", 125,
                null, null, 15, "Round", 150, null, null, [], true, now, [], [], [ownEntry]);

            vendorService.GetVendorSheetAsync(reservationId, Arg.Any<CancellationToken>())
                .Returns(EventSheetResult.Ok(vendorDto));
            vendorService.UpdateOwnVendorEntryAsync(reservationId, vendorEntryId, Arg.Any<VendorUpdateOwnEntryRequest>(), Arg.Any<CancellationToken>())
                .Returns(EventSheetResult.Ok(ownEntry));

            ctx.Services.AddSingleton(vendorService);
            var cut = ctx.RenderComponent<VendorEventSheet>(p => p.Add(x => x.ReservationId, reservationId));

            cut.Find($"[data-testid='vendor-own-entry-{vendorEntryId}']").Should().NotBeNull();
            cut.Find($"[data-testid='vendor-own-entry-form-{vendorEntryId}']").Submit();

            vendorService.Received(1).UpdateOwnVendorEntryAsync(
                reservationId,
                vendorEntryId,
                Arg.Any<VendorUpdateOwnEntryRequest>(),
                Arg.Any<CancellationToken>());
        }

        // 3) CustomerPortal links confirmed bookings to /portal/bookings/{id}/event-sheet
        using (var ctx = new TestContext())
        {
            var portalService = Substitute.For<ICustomerPortalService>();
            portalService.GetOverviewAsync(Arg.Any<CancellationToken>())
                .Returns(PortalResult.Ok(new CustomerPortalOverviewResponse(
                    "Oasis Grand Hall",
                    "Taylor Host",
                    "taylor@example.com",
                    24,
                    [],
                    [],
                    [
                        new CustomerReservationDto(reservationId, new DateOnly(2026, 10, 18), [], null, "Grand Ballroom", [], ReservationStatuses.DateHeld, 500000, 50000, 450000, new DateOnly(2026, 9, 18), true, now),
                        new CustomerReservationDto(pendingResId, new DateOnly(2026, 11, 20), [], null, "Grand Ballroom", [], ReservationStatuses.PendingDeposit, 500000, 0, 500000, null, false, now)
                    ],
                    [],
                    [],
                    [])));

            ctx.Services.AddSingleton(portalService);
            var cut = ctx.RenderComponent<CustomerPortal>();

            var link = cut.Find($"[data-testid='portal-event-sheet-link-{reservationId}']");
            link.GetAttribute("href").Should().Be($"/portal/bookings/{reservationId}/event-sheet");
            cut.FindAll($"[data-testid='portal-event-sheet-link-{pendingResId}']").Should().BeEmpty();
        }

        // 4) VendorRequestsPortal links active legs to /vendor/events/{reservationId}/event-sheet
        using (var ctx = new TestContext())
        {
            var catalogService = Substitute.For<IVendorCatalogService>();
            var requestService = Substitute.For<IVendorBookingRequestService>();
            var declinedResId = Guid.NewGuid();
            catalogService.GetMyVendorBookingLegsAsync(Arg.Any<CancellationToken>())
                .Returns(VendorResult.Ok<IReadOnlyList<VendorBookingLegDto>>(
                [
                    new VendorBookingLegDto(Guid.NewGuid(), reservationId, new DateOnly(2026, 10, 18), "Grand Ballroom", 120, 6m, "Plated Dinner", VendorCategories.Catering, VendorPricingModels.PerGuest, 5000, 1, 600000, 0, VendorLegStatuses.Confirmed, null, now.AddHours(48), now, new DateOnly(2026, 10, 10), "Taylor Host", null, null, now),
                    new VendorBookingLegDto(Guid.NewGuid(), declinedResId, new DateOnly(2026, 11, 1), "Grand Ballroom", 100, 6m, "Bar Package", VendorCategories.Bartending, VendorPricingModels.Flat, 100000, 1, 100000, 0, VendorLegStatuses.Declined, "Unavailable", now.AddHours(48), now, null, null, null, null, now)
                ]));

            ctx.Services.AddSingleton(catalogService);
            ctx.Services.AddSingleton(requestService);
            var cut = ctx.RenderComponent<VendorRequestsPortal>();

            var link = cut.Find($"[data-testid='vendor-event-sheet-link-{reservationId}']");
            link.GetAttribute("href").Should().Be($"/vendor/events/{reservationId}/event-sheet");
            cut.FindAll($"[data-testid='vendor-event-sheet-link-{declinedResId}']").Should().BeEmpty();
        }

        // 5) All new Slice 134 localization keys resolve in en-US, es-US, bn, and ne
        var newKeys = new[]
        {
            UiStringKeys.EventSheetCoupleHeading,
            UiStringKeys.EventSheetCouplePortalBadge,
            UiStringKeys.EventSheetCoupleEditLinkBadge,
            UiStringKeys.EventSheetCoupleEditLinkNotice,
            UiStringKeys.EventSheetCoupleScopeHint,
            UiStringKeys.EventSheetCoupleLayoutWishesHeading,
            UiStringKeys.EventSheetCoupleLinksHeading,
            UiStringKeys.EventSheetCoupleLinksDisclaimer,
            UiStringKeys.EventSheetCoupleLinksCreateBtn,
            UiStringKeys.EventSheetCoupleLinksRevokeBtn,
            UiStringKeys.EventSheetCoupleLinksEmpty,
            UiStringKeys.EventSheetCoupleLinksLabelField,
            UiStringKeys.EventSheetVendorHeading,
            UiStringKeys.EventSheetVendorOwnEntryHeading,
            UiStringKeys.EventSheetVendorProfileNote,
            UiStringKeys.EventSheetBackToPortal,
            UiStringKeys.EventSheetBackToVendorRequests
        };

        foreach (var culture in new[] { "en-US", "es-US", "bn", "ne" })
        {
            foreach (var key in newKeys)
            {
                UiStringDefaults.TryGetBuiltIn(culture, key, out var value).Should().BeTrue($"{culture} should define {key}");
                value.Should().NotBeNullOrWhiteSpace();
            }
        }
    }

    // -------------------------------------------------------------------------
    // Seed & test infrastructure helpers
    // -------------------------------------------------------------------------

    private sealed record SeedData(
        Guid TenantAId,
        Guid TenantBId,
        Guid CustomerAUserId,
        Guid CustomerBUserId,
        Guid VendorAUserId,
        Guid VendorBUserId,
        Guid VendorCUserId,
        Guid VendorDUserId,
        Guid Reservation1Id,
        Guid Reservation2Id,
        Guid Reservation3TenantBId,
        Guid Sheet1Id,
        Guid SharedVenueItemId,
        Guid VenueOnlyItemId,
        Guid VenueOnlyContactId,
        Guid VenueAndCoupleContactId,
        Guid AllParticipantsContactId,
        Guid VendorAEntryId,
        Guid VendorBEntryId,
        Guid DepartedVendorCEntryId);

    private static async Task<SeedData> SeedScenarioAsync(DbContextOptions<AppDbContext> options, DateTimeOffset now)
    {
        var tenantAId = Guid.NewGuid();
        var tenantBId = Guid.NewGuid();
        var customerAUserId = Guid.NewGuid();
        var customerBUserId = Guid.NewGuid();
        var vendorAUserId = Guid.NewGuid();
        var vendorBUserId = Guid.NewGuid();
        var vendorCUserId = Guid.NewGuid();
        var vendorDUserId = Guid.NewGuid();
        var reservation1Id = Guid.NewGuid();
        var reservation2Id = Guid.NewGuid();
        var reservation3TenantBId = Guid.NewGuid();
        var sheet1Id = Guid.NewGuid();
        var sheet3Id = Guid.NewGuid();
        var sharedVenueItemId = Guid.NewGuid();
        var venueOnlyItemId = Guid.NewGuid();
        var venueOnlyContactId = Guid.NewGuid();
        var venueAndCoupleContactId = Guid.NewGuid();
        var allParticipantsContactId = Guid.NewGuid();
        var vendorAEntryId = Guid.NewGuid();
        var vendorBEntryId = Guid.NewGuid();
        var departedVendorCEntryId = Guid.NewGuid();

        await using (var db = new AppDbContext(options, CreateTenantContext(tenantAId)))
        {
            await db.Database.EnsureCreatedAsync();

            db.Tenants.AddRange(
                new Tenant { Id = tenantAId, Name = "Oasis Grand Hall", Slug = "oasis-a", TimeZoneId = "America/Chicago", IsActive = true, CreatedAtUtc = now },
                new Tenant { Id = tenantBId, Name = "Summit Hall", Slug = "summit-b", TimeZoneId = "America/Chicago", IsActive = true, CreatedAtUtc = now });

            db.Users.AddRange(
                new ApplicationUser { Id = customerAUserId, UserName = "custA@test.com", NormalizedUserName = "CUSTA@TEST.COM", Email = "custA@test.com", NormalizedEmail = "CUSTA@TEST.COM", FullName = "Taylor Host", TenantId = tenantAId, CreatedAtUtc = now },
                new ApplicationUser { Id = customerBUserId, UserName = "custB@test.com", NormalizedUserName = "CUSTB@TEST.COM", Email = "custB@test.com", NormalizedEmail = "CUSTB@TEST.COM", FullName = "Other Host", TenantId = tenantAId, CreatedAtUtc = now },
                new ApplicationUser { Id = vendorAUserId, UserName = "vendA@test.com", NormalizedUserName = "VENDA@TEST.COM", Email = "vendA@test.com", NormalizedEmail = "VENDA@TEST.COM", FullName = "Chef Elena", TenantId = null, CreatedAtUtc = now },
                new ApplicationUser { Id = vendorBUserId, UserName = "vendB@test.com", NormalizedUserName = "VENDB@TEST.COM", Email = "vendB@test.com", NormalizedEmail = "VENDB@TEST.COM", FullName = "DJ Pulse", TenantId = null, CreatedAtUtc = now },
                new ApplicationUser { Id = vendorCUserId, UserName = "vendC@test.com", NormalizedUserName = "VENDC@TEST.COM", Email = "vendC@test.com", NormalizedEmail = "VENDC@TEST.COM", FullName = "Departed Florist", TenantId = null, CreatedAtUtc = now },
                new ApplicationUser { Id = vendorDUserId, UserName = "vendD@test.com", NormalizedUserName = "VENDD@TEST.COM", Email = "vendD@test.com", NormalizedEmail = "VENDD@TEST.COM", FullName = "Unassigned DJ", TenantId = null, CreatedAtUtc = now });

            var vaAccId = Guid.NewGuid();
            var vbAccId = Guid.NewGuid();
            var vcAccId = Guid.NewGuid();
            var vdAccId = Guid.NewGuid();

            db.VendorAccounts.AddRange(
                new VendorAccount { Id = vaAccId, UserId = vendorAUserId, BusinessName = "Prime Catering", ContactName = "Master Chef Owner", Email = "master@caterer.test", Phone = "555-0001", PrimaryCategory = VendorCategories.Catering, CreatedAtUtc = now, UpdatedAtUtc = now },
                new VendorAccount { Id = vbAccId, UserId = vendorBUserId, BusinessName = "Pulse DJ", ContactName = "DJ Owner", Email = "dj@pulse.test", Phone = "555-0002", PrimaryCategory = VendorCategories.Other, CreatedAtUtc = now, UpdatedAtUtc = now },
                new VendorAccount { Id = vcAccId, UserId = vendorCUserId, BusinessName = "Petal Florals", ContactName = "Flora Owner", Email = "flora@petal.test", Phone = "555-0003", PrimaryCategory = VendorCategories.Decorating, CreatedAtUtc = now, UpdatedAtUtc = now },
                new VendorAccount { Id = vdAccId, UserId = vendorDUserId, BusinessName = "Spare Sound", ContactName = "Spare Owner", Email = "spare@sound.test", Phone = "555-0004", PrimaryCategory = VendorCategories.Other, CreatedAtUtc = now, UpdatedAtUtc = now });

            var vvAId = Guid.NewGuid();
            var vvBId = Guid.NewGuid();
            var vvCId = Guid.NewGuid();
            var vvDId = Guid.NewGuid();

            db.VenueVendors.AddRange(
                new VenueVendor { Id = vvAId, TenantId = tenantAId, VendorAccountId = vaAccId, ApprovalStatus = VenueVendorApprovalStatuses.Approved, LoadInNotes = "Master load-in default", CreatedAtUtc = now, UpdatedAtUtc = now },
                new VenueVendor { Id = vvBId, TenantId = tenantAId, VendorAccountId = vbAccId, ApprovalStatus = VenueVendorApprovalStatuses.Approved, CreatedAtUtc = now, UpdatedAtUtc = now },
                new VenueVendor { Id = vvCId, TenantId = tenantAId, VendorAccountId = vcAccId, ApprovalStatus = VenueVendorApprovalStatuses.Approved, CreatedAtUtc = now, UpdatedAtUtc = now },
                new VenueVendor { Id = vvDId, TenantId = tenantAId, VendorAccountId = vdAccId, ApprovalStatus = VenueVendorApprovalStatuses.Approved, CreatedAtUtc = now, UpdatedAtUtc = now });

            var lead1Id = Guid.NewGuid();
            var lead2Id = Guid.NewGuid();
            db.Leads.AddRange(
                new Lead { Id = lead1Id, TenantId = tenantAId, FullName = "Taylor Host", Email = "custA@test.com", Phone = "555-9999", EventType = "Wedding", Status = LeadStatuses.Booked, CreatedAtUtc = now },
                new Lead { Id = lead2Id, TenantId = tenantAId, FullName = "Other Host", Email = "custB@test.com", Phone = "555-8888", EventType = "Wedding", Status = LeadStatuses.Booked, CreatedAtUtc = now });

            db.EventReservations.AddRange(
                new EventReservation { Id = reservation1Id, TenantId = tenantAId, LeadId = lead1Id, CustomerUserId = customerAUserId, EventDate = new DateOnly(2026, 10, 18), PackageName = "Grand Ballroom", GuestCount = 120, Status = ReservationStatuses.DateHeld, CreatedAtUtc = now },
                new EventReservation { Id = reservation2Id, TenantId = tenantAId, LeadId = lead2Id, CustomerUserId = customerBUserId, EventDate = new DateOnly(2026, 11, 5), PackageName = "Grand Ballroom", GuestCount = 90, Status = ReservationStatuses.DateHeld, CreatedAtUtc = now });

            var legAId = Guid.NewGuid();
            var legBId = Guid.NewGuid();
            var legCId = Guid.NewGuid();

            db.ReservationVendorLegs.AddRange(
                new ReservationVendorLeg
                {
                    Id = legAId,
                    TenantId = tenantAId,
                    ReservationId = reservation1Id,
                    VenueVendorId = vvAId,
                    VendorNameSnapshot = "Prime Catering",
                    OfferingNameSnapshot = "Plated Dinner",
                    CategorySnapshot = VendorCategories.Catering,
                    PricingModelSnapshot = VendorPricingModels.PerGuest,
                    UnitPriceCentsSnapshot = 5000,
                    Quantity = 1,
                    GuestCountSnapshot = 120,
                    SubtotalCents = 600000,
                    LegStatus = VendorLegStatuses.Confirmed,
                    FinalCountDeadlineDate = new DateOnly(2026, 10, 15),
                    HoldExpiresAtUtc = now.AddHours(48),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                },
                new ReservationVendorLeg
                {
                    Id = legBId,
                    TenantId = tenantAId,
                    ReservationId = reservation1Id,
                    VenueVendorId = vvBId,
                    VendorNameSnapshot = "Pulse DJ",
                    OfferingNameSnapshot = "Reception DJ",
                    CategorySnapshot = VendorCategories.Other,
                    PricingModelSnapshot = VendorPricingModels.Flat,
                    UnitPriceCentsSnapshot = 150000,
                    Quantity = 1,
                    SubtotalCents = 150000,
                    LegStatus = VendorLegStatuses.Confirmed,
                    HoldExpiresAtUtc = now.AddHours(48),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                },
                new ReservationVendorLeg
                {
                    Id = legCId,
                    TenantId = tenantAId,
                    ReservationId = reservation1Id,
                    VenueVendorId = vvCId,
                    VendorNameSnapshot = "Petal Florals",
                    OfferingNameSnapshot = "Centerpieces",
                    CategorySnapshot = VendorCategories.Decorating,
                    PricingModelSnapshot = VendorPricingModels.Flat,
                    UnitPriceCentsSnapshot = 100000,
                    Quantity = 1,
                    SubtotalCents = 100000,
                    LegStatus = VendorLegStatuses.Declined,
                    HoldExpiresAtUtc = now.AddHours(48),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });

            db.EventSheets.Add(new EventSheet
            {
                Id = sheet1Id,
                TenantId = tenantAId,
                ReservationId = reservation1Id,
                State = EventSheetStates.Draft,
                EventDate = new DateOnly(2026, 10, 18),
                RentalStartLocal = new TimeOnly(10, 0),
                RentalEndLocal = new TimeOnly(22, 0),
                VenueTimeZoneId = "America/Chicago",
                PackageNameSnapshot = "Grand Ballroom",
                BookedGuestCount = 120,
                FinalGuestCount = 120,
                TablesCount = 15,
                ChairsCount = 150,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            db.EventSheetTimelineItems.AddRange(
                new EventSheetTimelineItem { Id = sharedVenueItemId, TenantId = tenantAId, EventSheetId = sheet1Id, DayOffset = 0, StartTimeLocal = new TimeOnly(16, 0), DurationMinutes = 60, Title = "Ceremony", Category = TimelineCategories.Ceremony, OwnerType = TimelineOwnerTypes.Venue, Visibility = TimelineVisibilities.Shared, IsExclusive = true, Source = TimelineItemSources.Manual, CreatedAtUtc = now, UpdatedAtUtc = now },
                new EventSheetTimelineItem { Id = venueOnlyItemId, TenantId = tenantAId, EventSheetId = sheet1Id, DayOffset = 0, StartTimeLocal = new TimeOnly(9, 30), DurationMinutes = 30, Title = "Internal Security Key Check", Category = TimelineCategories.Setup, OwnerType = TimelineOwnerTypes.Venue, Visibility = TimelineVisibilities.VenueOnly, IsExclusive = false, Source = TimelineItemSources.Manual, CreatedAtUtc = now, UpdatedAtUtc = now });

            db.EventSheetContacts.AddRange(
                new EventSheetContact { Id = venueOnlyContactId, TenantId = tenantAId, EventSheetId = sheet1Id, OwnerType = TimelineOwnerTypes.Venue, RoleLabel = "Backhouse Security", Name = "Private Guard", Phone = "555-7001", Visibility = SheetContactVisibilities.VenueOnly, SortOrder = 0, CreatedAtUtc = now, UpdatedAtUtc = now },
                new EventSheetContact { Id = venueAndCoupleContactId, TenantId = tenantAId, EventSheetId = sheet1Id, OwnerType = TimelineOwnerTypes.Venue, RoleLabel = "Bride Personal Cell", Name = "Taylor Private", Phone = "555-7002", Visibility = SheetContactVisibilities.VenueAndCouple, SortOrder = 1, CreatedAtUtc = now, UpdatedAtUtc = now },
                new EventSheetContact { Id = allParticipantsContactId, TenantId = tenantAId, EventSheetId = sheet1Id, OwnerType = TimelineOwnerTypes.Venue, RoleLabel = "Venue Day-of Manager", Name = "Jordan Venue", Phone = "555-7003", Visibility = SheetContactVisibilities.AllParticipants, SortOrder = 2, CreatedAtUtc = now, UpdatedAtUtc = now });

            db.EventSheetVendorEntries.AddRange(
                new EventSheetVendorEntry { Id = vendorAEntryId, TenantId = tenantAId, EventSheetId = sheet1Id, ReservationVendorLegId = legAId, VendorNameSnapshot = "Prime Catering", CategorySnapshot = VendorCategories.Catering, OfferingNameSnapshot = "Plated Dinner", LegStatusSnapshot = VendorLegStatuses.Confirmed, IsDeparted = false, ContactVisibility = SheetContactVisibilities.AllParticipants, CreatedAtUtc = now, UpdatedAtUtc = now },
                new EventSheetVendorEntry { Id = vendorBEntryId, TenantId = tenantAId, EventSheetId = sheet1Id, ReservationVendorLegId = legBId, VendorNameSnapshot = "Pulse DJ", CategorySnapshot = VendorCategories.Other, OfferingNameSnapshot = "Reception DJ", LegStatusSnapshot = VendorLegStatuses.Confirmed, IsDeparted = false, ContactVisibility = SheetContactVisibilities.AllParticipants, CreatedAtUtc = now, UpdatedAtUtc = now },
                new EventSheetVendorEntry { Id = departedVendorCEntryId, TenantId = tenantAId, EventSheetId = sheet1Id, ReservationVendorLegId = legCId, VendorNameSnapshot = "Petal Florals", CategorySnapshot = VendorCategories.Decorating, OfferingNameSnapshot = "Centerpieces", LegStatusSnapshot = VendorLegStatuses.Declined, IsDeparted = true, ContactVisibility = SheetContactVisibilities.AllParticipants, CreatedAtUtc = now, UpdatedAtUtc = now });

            await db.SaveChangesAsync();
        }

        // Seed Tenant B reservation & sheet
        await using (var dbB = new AppDbContext(options, CreateTenantContext(tenantBId)))
        {
            var lead3Id = Guid.NewGuid();
            dbB.Leads.Add(new Lead { Id = lead3Id, TenantId = tenantBId, FullName = "Tenant B Host", Email = "hostB@test.com", EventType = "Gala", Status = LeadStatuses.Booked, CreatedAtUtc = now });
            dbB.EventReservations.Add(new EventReservation { Id = reservation3TenantBId, TenantId = tenantBId, LeadId = lead3Id, CustomerUserId = null, EventDate = new DateOnly(2026, 12, 1), PackageName = "Summit Gala", GuestCount = 200, Status = ReservationStatuses.DateHeld, CreatedAtUtc = now });
            dbB.EventSheets.Add(new EventSheet { Id = sheet3Id, TenantId = tenantBId, ReservationId = reservation3TenantBId, State = EventSheetStates.Draft, EventDate = new DateOnly(2026, 12, 1), RentalStartLocal = new TimeOnly(10, 0), RentalEndLocal = new TimeOnly(22, 0), VenueTimeZoneId = "America/Chicago", PackageNameSnapshot = "Summit Gala", CreatedAtUtc = now, UpdatedAtUtc = now });
            await dbB.SaveChangesAsync();
        }

        return new SeedData(
            tenantAId, tenantBId, customerAUserId, customerBUserId,
            vendorAUserId, vendorBUserId, vendorCUserId, vendorDUserId,
            reservation1Id, reservation2Id, reservation3TenantBId,
            sheet1Id, sharedVenueItemId, venueOnlyItemId,
            venueOnlyContactId, venueAndCoupleContactId, allParticipantsContactId,
            vendorAEntryId, vendorBEntryId, departedVendorCEntryId);
    }

    private static TenantContext CreateTenantContext(Guid tenantId)
    {
        var tc = new TenantContext();
        tc.SetTenant(new ResolvedTenant(
            tenantId,
            $"venue-{tenantId:N}"[..16],
            "Oasis Grand Hall",
            "America/Chicago",
            true,
            new TenantThemeSnapshot("Oasis Grand Hall", "Tagline", "#1b3a2d", "#f8f5ef", "#b9935a", "#000000", "Playfair Display", "Inter"),
            IsSitePublished: true));
        return tc;
    }

    private static EventSheetCoupleService CreateCoupleService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        string membershipRole,
        DateTimeOffset now,
        EventSheetPolicyOptions? policyOptions = null,
        IVendorSettlementService? settlementService = null)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var membership = Substitute.For<IVenueMembershipService>();
        membership.GetEffectiveRoleAsync(Arg.Any<Guid>(), tenantId, Arg.Any<CancellationToken>())
            .Returns(membershipRole);
        var policy = Options.Create(policyOptions ?? new EventSheetPolicyOptions());
        var vendorPolicy = Options.Create(new VendorMarketplacePolicyOptions());
        var factory = new TestDbContextFactory(options, tenantContext);
        var timeProvider = new FixedTimeProvider(now);
        var lifecycle = new EventSheetLifecycleService(factory, tenantContext, currentUser, policy, timeProvider);

        return new EventSheetCoupleService(
            factory,
            tenantContext,
            currentUser,
            membership,
            lifecycle,
            policy,
            vendorPolicy,
            timeProvider,
            settlementService);
    }

    private static EventSheetVendorViewService CreateVendorViewService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        DateTimeOffset now)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var policy = Options.Create(new EventSheetPolicyOptions());
        var factory = new TestDbContextFactory(options, tenantContext);
        var timeProvider = new FixedTimeProvider(now);
        var lifecycle = new EventSheetLifecycleService(factory, tenantContext, currentUser, policy, timeProvider);

        return new EventSheetVendorViewService(
            factory,
            tenantContext,
            currentUser,
            lifecycle,
            timeProvider);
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
