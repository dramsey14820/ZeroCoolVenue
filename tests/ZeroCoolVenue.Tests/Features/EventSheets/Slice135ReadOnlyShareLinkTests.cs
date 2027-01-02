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
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.EventSheets;

public sealed class Slice135ReadOnlyShareLinkTests
{
    [Fact]
    public async Task PublicReadOnlyToken_ReturnsStrictlySharedTimeline_ShareableContactsOnly_AndActiveVendorsWithoutLeaks()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var seed = await SeedScenarioAsync(options, now);
        var manager = CreateUser(seed.VenueManagerUserId, seed.TenantAId, AppRoles.VenueAdmin, "Jordan Manager");
        var venueService = CreateShareService(options, seed.TenantAId, manager, VenueMembershipRoles.Manager, now);

        var created = await venueService.CreateVenueReadOnlyLinkAsync(
            seed.Reservation1Id,
            new CreateReadOnlyShareLinkRequest("Family & Wedding Party"));

        created.Succeeded.Should().BeTrue();
        created.StatusCode.Should().Be(201);
        created.Value!.RelativeUrl.Should().Be($"/event-sheet/share/{created.Value.RawToken}");
        created.Value.Label.Should().Be("Family & Wedding Party");

        var expectedExpiry = EventSheetTokenUtility.ComputeEndOfDayUtc(seed.EventDate, 7, "America/Chicago");
        created.Value.ExpiresAtUtc.Should().Be(expectedExpiry);

        // Verify SHA-256 hash stored only (never raw token) and change log recorded
        await using (var verifyDb = CreateDbContext(options, seed.TenantAId))
        {
            var stored = await verifyDb.EventSheetShareLinks.AsNoTracking().SingleAsync(l => l.Id == created.Value.Id);
            stored.Scope.Should().Be(SheetShareLinkScopes.ReadOnly);
            stored.TokenHash.Should().Be(EventSheetTokenUtility.HashToken(created.Value.RawToken));
            stored.TokenHash.Should().NotBe(created.Value.RawToken);
            stored.TokenHash.Length.Should().Be(64);

            var log = await verifyDb.EventSheetChangeLogs.AsNoTracking()
                .SingleAsync(c => c.ChangeType == EventSheetChangeTypes.ReadOnlyLinkCreated && c.EntityId == stored.Id);
            log.Summary.Should().Contain("Family & Wedding Party");
        }

        // Anonymous public viewer reads via token
        var anonService = CreateShareService(options, seed.TenantAId, CreateAnonymousUser(), null, now);
        var readResult = await anonService.GetReadOnlySheetByTokenAsync(created.Value.RawToken);

        readResult.Succeeded.Should().BeTrue();
        var dto = readResult.Value!;
        dto.SheetId.Should().Be(seed.Sheet1Id);
        dto.CustomerName.Should().Be("Taylor & Alex");
        dto.FinalGuestCount.Should().Be(120);
        dto.LinkExpiresAtUtc.Should().Be(expectedExpiry);
        dto.PrimaryDiagram.Should().NotBeNull();
        dto.PrimaryDiagram!.PublicUrl.Should().Be("/uploads/tenants/oasis/diagram-1.png");

        // Strictly Shared non-deleted timeline items only — zero VenueOnly, zero soft-deleted
        dto.TimelineItems.Select(i => i.Id).Should().Equal(seed.SharedItemId);

        // Strictly Shareable contacts ONLY — zero VenueOnly, VenueAndCouple, or AllParticipants
        dto.Contacts.Select(c => c.Id).Should().Equal(seed.ShareableContactId);
        dto.Contacts.Single().Name.Should().Be("Day-of Coordinator");

        // Strictly active non-departed vendors; day-of contact populated ONLY for Shareable visibility
        dto.Vendors.Select(v => v.Id).Should().BeEquivalentTo([seed.ActiveVendorAllParticipantsId, seed.ActiveVendorShareableId]);
        dto.Vendors.Select(v => v.Id).Should().NotContain(seed.DepartedVendorId);

        var vendorAllParticipants = dto.Vendors.Single(v => v.Id == seed.ActiveVendorAllParticipantsId);
        vendorAllParticipants.DayOfContactName.Should().BeNull();
        vendorAllParticipants.DayOfContactPhone.Should().BeNull();
        vendorAllParticipants.DayOfContactEmail.Should().BeNull();

        var vendorShareable = dto.Vendors.Single(v => v.Id == seed.ActiveVendorShareableId);
        vendorShareable.DayOfContactName.Should().Be("Maya Florals");
        vendorShareable.DayOfContactPhone.Should().Be("555-0199");
        vendorShareable.DayOfContactEmail.Should().Be("maya@florals.example");
    }

    [Fact]
    public async Task InvalidExpiredRevokedCrossTenantAndCoupleEditTokens_ReturnUniform404NotFound()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var seed = await SeedScenarioAsync(options, now);
        var managerA = CreateUser(seed.VenueManagerUserId, seed.TenantAId, AppRoles.VenueAdmin, "Jordan Manager");
        var venueShareA = CreateShareService(options, seed.TenantAId, managerA, VenueMembershipRoles.Manager, now);
        var venueCoupleA = CreateCoupleService(options, seed.TenantAId, managerA, VenueMembershipRoles.Manager, now);

        var coupleEditLink = await venueCoupleA.CreateCoupleEditLinkAsync(seed.Reservation1Id, new CreateCoupleEditLinkRequest("Couple Private"));
        coupleEditLink.Succeeded.Should().BeTrue();

        var revokedLink = await venueShareA.CreateVenueReadOnlyLinkAsync(seed.Reservation1Id, new CreateReadOnlyShareLinkRequest("Revoked"));
        revokedLink.Succeeded.Should().BeTrue();
        (await venueShareA.RevokeVenueReadOnlyLinkAsync(seed.Reservation1Id, revokedLink.Value!.Id)).Succeeded.Should().BeTrue();

        var expiredRawToken = EventSheetTokenUtility.GenerateSecureToken();
        var tenantBRawToken = EventSheetTokenUtility.GenerateSecureToken();
        await using (var db = CreateDbContext(options, seed.TenantAId))
        {
            db.EventSheetShareLinks.Add(new EventSheetShareLink
            {
                Id = Guid.NewGuid(),
                TenantId = seed.TenantAId,
                EventSheetId = seed.Sheet1Id,
                TokenHash = EventSheetTokenUtility.HashToken(expiredRawToken),
                Scope = SheetShareLinkScopes.ReadOnly,
                Label = "Expired",
                ExpiresAtUtc = now.AddMinutes(-1),
                CreatedByUserId = seed.VenueManagerUserId,
                CreatedByRole = EventSheetActorRoles.VenueManager,
                CreatedAtUtc = now.AddDays(-10)
            });
            await db.SaveChangesAsync();
        }

        await using (var dbB = CreateDbContext(options, seed.TenantBId))
        {
            dbB.EventSheetShareLinks.Add(new EventSheetShareLink
            {
                Id = Guid.NewGuid(),
                TenantId = seed.TenantBId,
                EventSheetId = seed.SheetTenantBId,
                TokenHash = EventSheetTokenUtility.HashToken(tenantBRawToken),
                Scope = SheetShareLinkScopes.ReadOnly,
                Label = "Tenant B Share",
                ExpiresAtUtc = now.AddDays(10),
                CreatedByUserId = Guid.NewGuid(),
                CreatedByRole = EventSheetActorRoles.VenueOwner,
                CreatedAtUtc = now
            });
            await dbB.SaveChangesAsync();
        }

        var anonServiceA = CreateShareService(options, seed.TenantAId, CreateAnonymousUser(), null, now);
        var badTokens = new[]
        {
            string.Empty,
            "   ",
            new string('a', 300),
            "unknown-nonexistent-token-12345",
            coupleEditLink.Value!.RawToken,
            revokedLink.Value!.RawToken,
            expiredRawToken,
            tenantBRawToken
        };

        foreach (var badToken in badTokens)
        {
            var res = await anonServiceA.GetReadOnlySheetByTokenAsync(badToken);
            res.Succeeded.Should().BeFalse();
            res.StatusCode.Should().Be(404);
            res.ErrorMessage.Should().Be(EventSheetShareService.InvalidReadOnlyTokenMessage);
        }
    }

    [Fact]
    public async Task Venue_RegeneratesAndRevokesReadOnlyLinks_EnforcesReadOnlyStaffRestrictionsAndScopeIsolation()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var seed = await SeedScenarioAsync(options, now);
        var manager = CreateUser(seed.VenueManagerUserId, seed.TenantAId, AppRoles.VenueAdmin, "Jordan Manager");
        var readOnlyStaff = CreateUser(Guid.NewGuid(), seed.TenantAId, AppRoles.VenueAdmin, "Viewer Staff");

        var managerShare = CreateShareService(options, seed.TenantAId, manager, VenueMembershipRoles.Manager, now);
        var managerCouple = CreateCoupleService(options, seed.TenantAId, manager, VenueMembershipRoles.Manager, now);
        var readOnlyShare = CreateShareService(options, seed.TenantAId, readOnlyStaff, VenueMembershipRoles.ReadOnly, now);
        var anonShare = CreateShareService(options, seed.TenantAId, CreateAnonymousUser(), null, now);

        var created = await managerShare.CreateVenueReadOnlyLinkAsync(seed.Reservation1Id, new CreateReadOnlyShareLinkRequest("Wedding Party"));
        created.Succeeded.Should().BeTrue();

        var coupleEdit = await managerCouple.CreateCoupleEditLinkAsync(seed.Reservation1Id, new CreateCoupleEditLinkRequest("Couple Link"));
        coupleEdit.Succeeded.Should().BeTrue();

        // VenueReadOnly staff can list with CanRevoke=false, but gets 403 on write operations
        var staffList = await readOnlyShare.GetVenueReadOnlyLinksAsync(seed.Reservation1Id);
        staffList.Succeeded.Should().BeTrue();
        staffList.Value!.Should().ContainSingle(l => l.Id == created.Value!.Id && !l.CanRevoke);

        (await readOnlyShare.CreateVenueReadOnlyLinkAsync(seed.Reservation1Id, new CreateReadOnlyShareLinkRequest("Blocked"))).StatusCode.Should().Be(403);
        (await readOnlyShare.RevokeVenueReadOnlyLinkAsync(seed.Reservation1Id, created.Value!.Id)).StatusCode.Should().Be(403);
        (await readOnlyShare.RegenerateVenueReadOnlyLinkAsync(seed.Reservation1Id, created.Value.Id)).StatusCode.Should().Be(403);

        // Scope isolation: cannot revoke or regenerate a CoupleEdit link ID through ReadOnly endpoints
        (await managerShare.RevokeVenueReadOnlyLinkAsync(seed.Reservation1Id, coupleEdit.Value!.Id)).StatusCode.Should().Be(404);
        (await managerShare.RegenerateVenueReadOnlyLinkAsync(seed.Reservation1Id, coupleEdit.Value.Id)).StatusCode.Should().Be(404);

        // Regenerate revokes old token and issues a fresh active token preserving the label
        var regenerated = await managerShare.RegenerateVenueReadOnlyLinkAsync(seed.Reservation1Id, created.Value.Id);
        regenerated.Succeeded.Should().BeTrue();
        regenerated.StatusCode.Should().Be(201);
        regenerated.Value!.Label.Should().Be("Wedding Party");
        regenerated.Value.RawToken.Should().NotBe(created.Value.RawToken);

        (await anonShare.GetReadOnlySheetByTokenAsync(created.Value.RawToken)).StatusCode.Should().Be(404);
        (await anonShare.GetReadOnlySheetByTokenAsync(regenerated.Value.RawToken)).Succeeded.Should().BeTrue();

        // Archived sheet rejects create/regenerate (409) but still allows revoking an existing active link
        await using (var db = CreateDbContext(options, seed.TenantAId))
        {
            var sheet = await db.EventSheets.SingleAsync(s => s.Id == seed.Sheet1Id);
            sheet.State = EventSheetStates.Archived;
            await db.SaveChangesAsync();
        }

        (await managerShare.CreateVenueReadOnlyLinkAsync(seed.Reservation1Id, new CreateReadOnlyShareLinkRequest("After Archive"))).StatusCode.Should().Be(409);
        (await managerShare.RegenerateVenueReadOnlyLinkAsync(seed.Reservation1Id, regenerated.Value.Id)).StatusCode.Should().Be(409);
        (await managerShare.RevokeVenueReadOnlyLinkAsync(seed.Reservation1Id, regenerated.Value.Id)).Succeeded.Should().BeTrue();
        (await anonShare.GetReadOnlySheetByTokenAsync(regenerated.Value.RawToken)).StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task Couple_GeneratesRevokesAndRegeneratesOnlyOwnReadOnlyLinks_ForCustomerAndCoupleEditToken()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);

        var seed = await SeedScenarioAsync(options, now);
        var manager = CreateUser(seed.VenueManagerUserId, seed.TenantAId, AppRoles.VenueAdmin, "Jordan Manager");
        var customerA = CreateUser(seed.CustomerAUserId, seed.TenantAId, AppRoles.VenueCustomer, "Taylor Host");
        var customerB = CreateUser(Guid.NewGuid(), seed.TenantAId, AppRoles.VenueCustomer, "Other Customer");

        var managerShare = CreateShareService(options, seed.TenantAId, manager, VenueMembershipRoles.Manager, now);
        var managerCouple = CreateCoupleService(options, seed.TenantAId, manager, VenueMembershipRoles.Manager, now);
        var customerAShare = CreateShareService(options, seed.TenantAId, customerA, null, now);
        var customerBShare = CreateShareService(options, seed.TenantAId, customerB, null, now);
        var anonShare = CreateShareService(options, seed.TenantAId, CreateAnonymousUser(), null, now);

        var venueLink = await managerShare.CreateVenueReadOnlyLinkAsync(seed.Reservation1Id, new CreateReadOnlyShareLinkRequest("Venue Share"));
        venueLink.Succeeded.Should().BeTrue();

        var coupleEditLink = await managerCouple.CreateCoupleEditLinkAsync(seed.Reservation1Id, new CreateCoupleEditLinkRequest("Couple Private"));
        coupleEditLink.Succeeded.Should().BeTrue();

        // 1. Authenticated VenueCustomer creates, lists, regenerates, and revokes strictly own links
        var customerLink = await customerAShare.CreateCoupleReadOnlyLinkAsCustomerAsync(
            seed.Reservation1Id,
            new CreateReadOnlyShareLinkRequest("Family Schedule"));
        customerLink.Succeeded.Should().BeTrue();
        customerLink.StatusCode.Should().Be(201);

        var customerList = await customerAShare.GetCoupleReadOnlyLinksAsCustomerAsync(seed.Reservation1Id);
        customerList.Succeeded.Should().BeTrue();
        customerList.Value!.Select(l => l.Id).Should().Equal(customerLink.Value!.Id);

        // Customer cannot revoke or regenerate venue-created link (403) or CoupleEdit link ID (404)
        (await customerAShare.RevokeCoupleReadOnlyLinkAsCustomerAsync(seed.Reservation1Id, venueLink.Value!.Id)).StatusCode.Should().Be(403);
        (await customerAShare.RegenerateCoupleReadOnlyLinkAsCustomerAsync(seed.Reservation1Id, venueLink.Value.Id)).StatusCode.Should().Be(403);
        (await customerAShare.RevokeCoupleReadOnlyLinkAsCustomerAsync(seed.Reservation1Id, coupleEditLink.Value!.Id)).StatusCode.Should().Be(404);

        // Customer B denied (403) on Customer A's booking
        (await customerBShare.GetCoupleReadOnlyLinksAsCustomerAsync(seed.Reservation1Id)).StatusCode.Should().Be(403);
        (await customerBShare.CreateCoupleReadOnlyLinkAsCustomerAsync(seed.Reservation1Id, new CreateReadOnlyShareLinkRequest("Spoof"))).StatusCode.Should().Be(403);

        // Customer A regenerates & revokes own link
        var customerRegen = await customerAShare.RegenerateCoupleReadOnlyLinkAsCustomerAsync(seed.Reservation1Id, customerLink.Value.Id);
        customerRegen.Succeeded.Should().BeTrue();
        (await anonShare.GetReadOnlySheetByTokenAsync(customerLink.Value.RawToken)).StatusCode.Should().Be(404);
        (await anonShare.GetReadOnlySheetByTokenAsync(customerRegen.Value!.RawToken)).Succeeded.Should().BeTrue();
        (await customerAShare.RevokeCoupleReadOnlyLinkAsCustomerAsync(seed.Reservation1Id, customerRegen.Value.Id)).Succeeded.Should().BeTrue();
        (await anonShare.GetReadOnlySheetByTokenAsync(customerRegen.Value.RawToken)).StatusCode.Should().Be(404);

        // 2. Signed CoupleEdit token holder creates, lists, regenerates, and revokes strictly own links
        var tokenLink = await anonShare.CreateCoupleReadOnlyLinkByTokenAsync(
            coupleEditLink.Value.RawToken,
            new CreateReadOnlyShareLinkRequest("Bridal Party"));
        tokenLink.Succeeded.Should().BeTrue();

        var tokenList = await anonShare.GetCoupleReadOnlyLinksByTokenAsync(coupleEditLink.Value.RawToken);
        tokenList.Succeeded.Should().BeTrue();
        tokenList.Value!.Select(l => l.Id).Should().Equal(tokenLink.Value!.Id);

        // CoupleEdit token holder cannot touch venue-created link (403)
        (await anonShare.RevokeCoupleReadOnlyLinkByTokenAsync(coupleEditLink.Value.RawToken, venueLink.Value.Id)).StatusCode.Should().Be(403);
        (await anonShare.RegenerateCoupleReadOnlyLinkByTokenAsync(coupleEditLink.Value.RawToken, venueLink.Value.Id)).StatusCode.Should().Be(403);

        // Regenerate and revoke own link via CoupleEdit token
        var tokenRegen = await anonShare.RegenerateCoupleReadOnlyLinkByTokenAsync(coupleEditLink.Value.RawToken, tokenLink.Value.Id);
        tokenRegen.Succeeded.Should().BeTrue();
        (await anonShare.GetReadOnlySheetByTokenAsync(tokenLink.Value.RawToken)).StatusCode.Should().Be(404);
        (await anonShare.GetReadOnlySheetByTokenAsync(tokenRegen.Value!.RawToken)).Succeeded.Should().BeTrue();
        (await anonShare.RevokeCoupleReadOnlyLinkByTokenAsync(coupleEditLink.Value.RawToken, tokenRegen.Value.Id)).Succeeded.Should().BeTrue();

        // Venue can still see all ReadOnly links on the sheet (both venue-created and couple-created)
        var venueList = await managerShare.GetVenueReadOnlyLinksAsync(seed.Reservation1Id);
        venueList.Succeeded.Should().BeTrue();
        venueList.Value!.Select(l => l.Id).Should().Contain(venueLink.Value.Id);
        venueList.Value!.Select(l => l.Id).Should().Contain(tokenLink.Value.Id);

        // Once CoupleEdit link is revoked, using it to manage share links returns 404
        (await managerCouple.RevokeCoupleEditLinkAsync(seed.Reservation1Id, coupleEditLink.Value.Id)).Succeeded.Should().BeTrue();
        (await anonShare.GetCoupleReadOnlyLinksByTokenAsync(coupleEditLink.Value.RawToken)).StatusCode.Should().Be(404);
    }

    [Fact]
    public void SharedEventSheet_VenueAdminEventSheet_CoupleEventSheetView_RenderDistinctReadOnlyUi_AndFourLocaleStrings()
    {
        var now = new DateTimeOffset(2026, 9, 10, 14, 0, 0, TimeSpan.Zero);
        var shareService = Substitute.For<IEventSheetShareService>();

        var validDto = new ReadOnlyEventSheetViewDto(
            SheetId: Guid.NewGuid(),
            State: EventSheetStates.Finalized,
            EventDate: new DateOnly(2026, 9, 20),
            RentalStartLocal: new TimeOnly(10, 0),
            RentalEndLocal: new TimeOnly(22, 0),
            VenueTimeZoneId: "America/Chicago",
            PackageNameSnapshot: "Grand Ballroom",
            CustomerName: "Taylor & Alex",
            FinalGuestCount: 120,
            AllDayNotes: "Valet opens at 3:30 PM",
            LayoutNotes: "12 round tables",
            TablesCount: 12,
            TablesType: "60\" Rounds",
            ChairsCount: 120,
            HeadTableStageNotes: "Center stage",
            PrimaryDiagram: null,
            AdditionalDiagrams: [],
            UpdatedAtUtc: now,
            LinkExpiresAtUtc: now.AddDays(17),
            TimelineItems:
            [
                new ReadOnlyTimelineItemDto(
                    Guid.NewGuid(), 0, new TimeOnly(16, 0), new TimeOnly(17, 0), 60,
                    "Ceremony", null, TimelineCategories.Ceremony, TimelineOwnerTypes.Venue,
                    "Venue", "Main Hall", "Acoustic trio", true, 0)
            ],
            Contacts:
            [
                new ReadOnlyContactDto(Guid.NewGuid(), TimelineOwnerTypes.Couple, "Coordinator", "Sam DayOf", "555-0100", "sam@example.com", 0)
            ],
            Vendors:
            [
                new ReadOnlyVendorSummaryDto(
                    Guid.NewGuid(), "Bloom Studio", VendorCategories.Decorating, "Arch",
                    0, new TimeOnly(12, 0), 0, new TimeOnly(14, 0), 0, new TimeOnly(21, 0), 0, new TimeOnly(22, 0),
                    "North loading dock", "Maya Florals", "555-0199", null)
            ]);

        shareService.GetReadOnlySheetByTokenAsync("valid-ro-token", Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(validDto));
        shareService.GetReadOnlySheetByTokenAsync("bad-ro-token", Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Fail<ReadOnlyEventSheetViewDto>(404, EventSheetShareService.InvalidReadOnlyTokenMessage));

        using var ctx = new TestContext();
        ctx.Services.AddSingleton(shareService);

        // 1. SharedEventSheet valid token — strictly read-only (zero forms/inputs/buttons)
        var sharedCut = ctx.RenderComponent<SharedEventSheet>(p => p.Add(c => c.Token, "valid-ro-token"));
        sharedCut.Find("[data-testid='shared-eventsheet-readonly-badge']").TextContent.Should().Contain("Read-Only");
        sharedCut.Find("[data-testid='shared-eventsheet-readonly-notice']").TextContent.Should().Contain("read-only");
        sharedCut.Find("[data-testid='shared-timeline-list']").TextContent.Should().Contain("Ceremony");
        sharedCut.Find("[data-testid='shared-contacts-list']").TextContent.Should().Contain("Sam DayOf");
        sharedCut.FindAll("form").Should().BeEmpty();
        sharedCut.FindAll("input").Should().BeEmpty();
        sharedCut.FindAll("button").Should().BeEmpty();

        // 2. SharedEventSheet invalid token — displays uniform error, no sheet sections
        var invalidCut = ctx.RenderComponent<SharedEventSheet>(p => p.Add(c => c.Token, "bad-ro-token"));
        invalidCut.Find("[data-testid='shared-eventsheet-error']").TextContent.Should().Contain("invalid, expired, or has been revoked");
        invalidCut.FindAll("[data-testid='shared-timeline-list']").Should().BeEmpty();

        // 3. VenueAdminEventSheet renders BOTH distinct Couple Edit Links and Read-Only Share Links panels
        var reservationId = Guid.NewGuid();
        var existingRoLinkId = Guid.NewGuid();
        var eventSheetService = Substitute.For<IEventSheetService>();
        eventSheetService.GetVenueSheetByReservationAsync(reservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(new EventSheetDetailDto(
                Id: Guid.NewGuid(),
                ReservationId: reservationId,
                TenantId: Guid.NewGuid(),
                State: EventSheetStates.Draft,
                EventDate: new DateOnly(2026, 9, 20),
                RentalStartLocal: new TimeOnly(10, 0),
                RentalEndLocal: new TimeOnly(22, 0),
                VenueTimeZoneId: "America/Chicago",
                PackageNameSnapshot: "Grand Ballroom",
                CustomerName: "Taylor & Alex",
                BookedGuestCount: 120,
                FinalGuestCount: 120,
                FinalGuestCountUpdatedByLabel: null,
                FinalGuestCountUpdatedAtUtc: null,
                AllDayNotes: null,
                LayoutNotes: null,
                TablesCount: 12,
                TablesType: "Rounds",
                ChairsCount: 120,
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
                CreatedAtUtc: now,
                UpdatedAtUtc: now,
                TimelineItems: [],
                Contacts: [],
                VendorEntries: [],
                Warnings: [])));

        var templateService = Substitute.For<IEventSheetTemplateService>();
        templateService.GetTemplatesAsync(Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok<IReadOnlyList<EventSheetTemplateSummaryDto>>([]));

        var coupleService = Substitute.For<IEventSheetCoupleService>();
        coupleService.GetCoupleEditLinksAsync(reservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok<IReadOnlyList<CoupleEditLinkSummaryDto>>([]));

        shareService.GetVenueReadOnlyLinksAsync(reservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>(
                [new ReadOnlyShareLinkSummaryDto(existingRoLinkId, "Wedding Party", EventSheetActorRoles.VenueManager, now.AddDays(17), null, true, now, true)]));
        shareService.CreateVenueReadOnlyLinkAsync(reservationId, Arg.Any<CreateReadOnlyShareLinkRequest>(), Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(new CreatedReadOnlyShareLinkDto(Guid.NewGuid(), "VIPs", "new-tok", "/event-sheet/share/new-tok", now.AddDays(17), now), 201));

        using var adminCtx = new TestContext();
        adminCtx.Services.AddSingleton(eventSheetService);
        adminCtx.Services.AddSingleton(templateService);
        adminCtx.Services.AddSingleton(coupleService);
        adminCtx.Services.AddSingleton(shareService);

        var adminCut = adminCtx.RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, reservationId));
        adminCut.Find("[data-testid='eventsheet-couple-links-panel']").TextContent.Should().Contain("Couple Edit Links");
        adminCut.Find("[data-testid='eventsheet-readonly-links-panel']").TextContent.Should().Contain("Read-Only Share Links");
        adminCut.Find("[data-testid='eventsheet-readonly-link-form']").Submit();
        adminCut.Find("[data-testid='eventsheet-readonly-link-created']").TextContent.Should().Contain("/event-sheet/share/new-tok");

        // 4. CoupleEventSheetView renders Read-Only Share Links panel distinctly from Couple Edit Link banner
        var coupleDto = new CoupleEventSheetViewDto(
            Guid.NewGuid(), reservationId, EventSheetStates.Draft, new DateOnly(2026, 9, 20),
            new TimeOnly(10, 0), new TimeOnly(22, 0), "America/Chicago", "Grand Ballroom", "Taylor & Alex",
            120, 120, null, null, null, null, 12, "Rounds", 120, null, null, [],
            true, null, CoupleAccessModes.CoupleEditLink, now, [], [], []);
        coupleService.GetByTokenAsync("couple-tok-1", Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(coupleDto));
        shareService.GetCoupleReadOnlyLinksByTokenAsync("couple-tok-1", Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>([]));
        shareService.CreateCoupleReadOnlyLinkByTokenAsync("couple-tok-1", Arg.Any<CreateReadOnlyShareLinkRequest>(), Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(new CreatedReadOnlyShareLinkDto(Guid.NewGuid(), "Parents", "parents-tok", "/event-sheet/share/parents-tok", now.AddDays(17), now), 201));

        using var coupleCtx = new TestContext();
        coupleCtx.Services.AddSingleton(coupleService);
        coupleCtx.Services.AddSingleton(shareService);

        var coupleCut = coupleCtx.RenderComponent<CoupleEventSheetView>(p => p.Add(c => c.CoupleToken, "couple-tok-1"));
        coupleCut.Find("[data-testid='couple-edit-link-banner']").TextContent.Should().Contain("Couple Edit Link");
        coupleCut.Find("[data-testid='couple-readonly-links-panel']").TextContent.Should().Contain("Read-Only Share Links");
        coupleCut.Find("[data-testid='couple-readonly-link-form']").Submit();
        coupleCut.Find("[data-testid='couple-readonly-link-created']").TextContent.Should().Contain("/event-sheet/share/parents-tok");

        // 5. All 11 new ReadOnly UI keys exist across en-US, es-US, bn, and ne
        var newKeys = new[]
        {
            UiStringKeys.EventSheetReadOnlyHeading,
            UiStringKeys.EventSheetReadOnlyBadge,
            UiStringKeys.EventSheetShareLinkNotice,
            UiStringKeys.EventSheetReadOnlyLinksHeading,
            UiStringKeys.EventSheetReadOnlyLinksDisclaimer,
            UiStringKeys.EventSheetReadOnlyLinksCreateBtn,
            UiStringKeys.EventSheetReadOnlyLinksRegenerateBtn,
            UiStringKeys.EventSheetReadOnlyLinksEmpty,
            UiStringKeys.EventSheetReadOnlyLinksCreatedHint,
            UiStringKeys.EventSheetReadOnlyContactsEmpty,
            UiStringKeys.EventSheetReadOnlyExpiresFormat
        };

        foreach (var culture in new[] { "en-US", "es-US", "bn", "ne" })
        {
            foreach (var key in newKeys)
            {
                UiStringDefaults.TryGetBuiltIn(culture, key, out var value).Should().BeTrue($"key '{key}' must exist for '{culture}'");
                value.Should().NotBeNullOrWhiteSpace();
            }
        }
    }

    // -------------------------------------------------------------------------
    // Test helpers
    // -------------------------------------------------------------------------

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

    private static AppDbContext CreateDbContext(DbContextOptions<AppDbContext> options, Guid tenantId) =>
        new(options, CreateTenantContext(tenantId));

    private static EventSheetShareService CreateShareService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        string? membershipRole,
        DateTimeOffset now)
    {
        var tenant = CreateTenantContext(tenantId);

        var dbFactory = new TestDbContextFactory(options, tenant);
        var membership = Substitute.For<IVenueMembershipService>();
        membership.GetEffectiveRoleAsync(Arg.Any<Guid>(), tenantId, Arg.Any<CancellationToken>())
            .Returns(membershipRole);

        var lifecycle = Substitute.For<IEventSheetLifecycleService>();
        var policy = Options.Create(new EventSheetPolicyOptions());
        var timeProvider = new FixedTimeProvider(now);

        return new EventSheetShareService(
            dbFactory,
            tenant,
            currentUser,
            membership,
            lifecycle,
            policy,
            timeProvider);
    }

    private static EventSheetCoupleService CreateCoupleService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        string? membershipRole,
        DateTimeOffset now)
    {
        var tenant = CreateTenantContext(tenantId);

        var dbFactory = new TestDbContextFactory(options, tenant);
        var membership = Substitute.For<IVenueMembershipService>();
        membership.GetEffectiveRoleAsync(Arg.Any<Guid>(), tenantId, Arg.Any<CancellationToken>())
            .Returns(membershipRole);

        var lifecycle = Substitute.For<IEventSheetLifecycleService>();
        var policy = Options.Create(new EventSheetPolicyOptions());
        var vendorPolicy = Options.Create(new VendorMarketplacePolicyOptions());
        var timeProvider = new FixedTimeProvider(now);

        return new EventSheetCoupleService(
            dbFactory,
            tenant,
            currentUser,
            membership,
            lifecycle,
            policy,
            vendorPolicy,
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
        return user;
    }

    private static ICurrentUserService CreateAnonymousUser()
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(false);
        user.UserId.Returns((Guid?)null);
        user.TenantId.Returns((Guid?)null);
        user.Roles.Returns([]);
        return user;
    }

    private static async Task<SeedData> SeedScenarioAsync(DbContextOptions<AppDbContext> options, DateTimeOffset now)
    {
        var tenantAId = Guid.NewGuid();
        var tenantBId = Guid.NewGuid();
        var managerUserId = Guid.NewGuid();
        var customerAUserId = Guid.NewGuid();
        var lead1Id = Guid.NewGuid();
        var leadBId = Guid.NewGuid();
        var reservation1Id = Guid.NewGuid();
        var reservationBId = Guid.NewGuid();
        var sheet1Id = Guid.NewGuid();
        var sheetBId = Guid.NewGuid();
        var diagramId = Guid.NewGuid();
        var sharedItemId = Guid.NewGuid();
        var venueOnlyItemId = Guid.NewGuid();
        var shareableContactId = Guid.NewGuid();
        var activeVendorAllParticipantsId = Guid.NewGuid();
        var activeVendorShareableId = Guid.NewGuid();
        var departedVendorId = Guid.NewGuid();
        var eventDate = new DateOnly(2026, 9, 20);

        await using var initDb = CreateDbContext(options, tenantAId);
        await initDb.Database.EnsureCreatedAsync();

        initDb.Tenants.AddRange(
            new Tenant { Id = tenantAId, Name = "Oasis Grand Hall", Slug = "oasis", TimeZoneId = "America/Chicago", IsActive = true },
            new Tenant { Id = tenantBId, Name = "Other Venue", Slug = "other", TimeZoneId = "America/Chicago", IsActive = true });

        initDb.Users.Add(new ApplicationUser
        {
            Id = customerAUserId,
            UserName = "taylor@example.com",
            NormalizedUserName = "TAYLOR@EXAMPLE.COM",
            Email = "taylor@example.com",
            NormalizedEmail = "TAYLOR@EXAMPLE.COM",
            FullName = "Taylor Host",
            TenantId = tenantAId,
            CreatedAtUtc = now
        });

        initDb.Leads.AddRange(
            new Lead { Id = lead1Id, TenantId = tenantAId, FullName = "Taylor & Alex", Email = "taylor@example.com", Status = LeadStatuses.Booked, CreatedAtUtc = now },
            new Lead { Id = leadBId, TenantId = tenantBId, FullName = "Tenant B Host", Email = "b@example.com", Status = LeadStatuses.Booked, CreatedAtUtc = now });

        initDb.EventReservations.AddRange(
            new EventReservation
            {
                Id = reservation1Id,
                TenantId = tenantAId,
                LeadId = lead1Id,
                CustomerUserId = customerAUserId,
                EventDate = eventDate,
                GuestCount = 120,
                PackageName = "Grand Ballroom",
                Status = ReservationStatuses.Contracted,
                CreatedAtUtc = now
            },
            new EventReservation
            {
                Id = reservationBId,
                TenantId = tenantBId,
                LeadId = leadBId,
                EventDate = eventDate,
                GuestCount = 80,
                PackageName = "Terrace",
                Status = ReservationStatuses.Contracted,
                CreatedAtUtc = now
            });

        initDb.GalleryMedia.Add(new GalleryMedia
        {
            Id = diagramId,
            TenantId = tenantAId,
            Title = "Main Hall Floor Plan",
            Category = "Diagram",
            MediaType = "Image",
            StorageProvider = "LocalDisk",
            StorageKey = "tenants/oasis/diagram-1.png",
            PublicUrl = "/uploads/tenants/oasis/diagram-1.png",
            AltText = "Main Hall Floor Plan",
            UsageScope = "EventSheetDiagram",
            IsPublished = false,
            CreatedAtUtc = now
        });

        initDb.EventSheets.AddRange(
            new EventSheet
            {
                Id = sheet1Id,
                TenantId = tenantAId,
                ReservationId = reservation1Id,
                State = EventSheetStates.Finalized,
                EventDate = eventDate,
                RentalStartLocal = new TimeOnly(10, 0),
                RentalEndLocal = new TimeOnly(22, 0),
                VenueTimeZoneId = "America/Chicago",
                PackageNameSnapshot = "Grand Ballroom",
                BookedGuestCount = 110,
                FinalGuestCount = 120,
                AllDayNotes = "Valet starts at 3:30 PM",
                LayoutNotes = "12 rounds + sweetheart table",
                TablesCount = 12,
                TablesType = "60\" Rounds",
                ChairsCount = 120,
                DiagramMediaId = diagramId,
                DiagramCaption = "Main Hall Floor Plan",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new EventSheet
            {
                Id = sheetBId,
                TenantId = tenantBId,
                ReservationId = reservationBId,
                State = EventSheetStates.Draft,
                EventDate = eventDate,
                RentalStartLocal = new TimeOnly(10, 0),
                RentalEndLocal = new TimeOnly(22, 0),
                VenueTimeZoneId = "America/Chicago",
                PackageNameSnapshot = "Terrace",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

        initDb.EventSheetTimelineItems.AddRange(
            new EventSheetTimelineItem
            {
                Id = sharedItemId,
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                DayOffset = 0,
                StartTimeLocal = new TimeOnly(16, 0),
                DurationMinutes = 60,
                Title = "Ceremony",
                Category = TimelineCategories.Ceremony,
                OwnerType = TimelineOwnerTypes.Venue,
                Visibility = TimelineVisibilities.Shared,
                Source = TimelineItemSources.Manual,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new EventSheetTimelineItem
            {
                Id = venueOnlyItemId,
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                DayOffset = 0,
                StartTimeLocal = new TimeOnly(9, 0),
                DurationMinutes = 30,
                Title = "Internal Security Key Handover",
                Category = TimelineCategories.Setup,
                OwnerType = TimelineOwnerTypes.Venue,
                Visibility = TimelineVisibilities.VenueOnly,
                Source = TimelineItemSources.Manual,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new EventSheetTimelineItem
            {
                Id = Guid.NewGuid(),
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                DayOffset = 0,
                StartTimeLocal = new TimeOnly(15, 0),
                DurationMinutes = 30,
                Title = "Deleted Rehearsal Item",
                Category = TimelineCategories.Other,
                OwnerType = TimelineOwnerTypes.Couple,
                Visibility = TimelineVisibilities.Shared,
                IsDeleted = true,
                DeletedAtUtc = now,
                Source = TimelineItemSources.Manual,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

        initDb.EventSheetContacts.AddRange(
            new EventSheetContact
            {
                Id = Guid.NewGuid(),
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                OwnerType = TimelineOwnerTypes.Venue,
                RoleLabel = "Night Guard",
                Name = "Internal Guard",
                Phone = "555-9991",
                Visibility = SheetContactVisibilities.VenueOnly,
                SortOrder = 0,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new EventSheetContact
            {
                Id = Guid.NewGuid(),
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                OwnerType = TimelineOwnerTypes.Couple,
                RoleLabel = "Bride Private Cell",
                Name = "Taylor Private",
                Phone = "555-9992",
                Visibility = SheetContactVisibilities.VenueAndCouple,
                SortOrder = 1,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new EventSheetContact
            {
                Id = Guid.NewGuid(),
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                OwnerType = TimelineOwnerTypes.Venue,
                RoleLabel = "Loading Dock Lead",
                Name = "Dock Manager",
                Phone = "555-9993",
                Visibility = SheetContactVisibilities.AllParticipants,
                SortOrder = 2,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new EventSheetContact
            {
                Id = shareableContactId,
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                OwnerType = TimelineOwnerTypes.Couple,
                RoleLabel = "Coordinator",
                Name = "Day-of Coordinator",
                Phone = "555-0100",
                Email = "coord@example.com",
                Visibility = SheetContactVisibilities.Shareable,
                SortOrder = 3,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

        initDb.EventSheetVendorEntries.AddRange(
            new EventSheetVendorEntry
            {
                Id = activeVendorAllParticipantsId,
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                VendorNameSnapshot = "Prime Catering",
                CategorySnapshot = VendorCategories.Catering,
                OfferingNameSnapshot = "Plated Dinner",
                ArrivalLocal = new TimeOnly(14, 0),
                SetupReadyLocal = new TimeOnly(16, 30),
                DayOfContactName = "Chef Private",
                DayOfContactPhone = "555-7777",
                DayOfContactEmail = "chef@private.example",
                ContactVisibility = SheetContactVisibilities.AllParticipants,
                IsDeparted = false,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new EventSheetVendorEntry
            {
                Id = activeVendorShareableId,
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                VendorNameSnapshot = "Bloom Studio",
                CategorySnapshot = VendorCategories.Decorating,
                OfferingNameSnapshot = "Ceremony Arch",
                ArrivalLocal = new TimeOnly(12, 0),
                SetupReadyLocal = new TimeOnly(14, 30),
                DayOfContactName = "Maya Florals",
                DayOfContactPhone = "555-0199",
                DayOfContactEmail = "maya@florals.example",
                ContactVisibility = SheetContactVisibilities.Shareable,
                IsDeparted = false,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            },
            new EventSheetVendorEntry
            {
                Id = departedVendorId,
                TenantId = tenantAId,
                EventSheetId = sheet1Id,
                VendorNameSnapshot = "Cancelled DJ",
                CategorySnapshot = VendorCategories.Other,
                DayOfContactName = "Old DJ",
                ContactVisibility = SheetContactVisibilities.Shareable,
                IsDeparted = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

        await initDb.SaveChangesAsync();

        return new SeedData(
            tenantAId,
            tenantBId,
            managerUserId,
            customerAUserId,
            reservation1Id,
            sheet1Id,
            sheetBId,
            eventDate,
            sharedItemId,
            venueOnlyItemId,
            shareableContactId,
            activeVendorAllParticipantsId,
            activeVendorShareableId,
            departedVendorId);
    }

    private sealed record SeedData(
        Guid TenantAId,
        Guid TenantBId,
        Guid VenueManagerUserId,
        Guid CustomerAUserId,
        Guid Reservation1Id,
        Guid Sheet1Id,
        Guid SheetTenantBId,
        DateOnly EventDate,
        Guid SharedItemId,
        Guid VenueOnlyItemId,
        Guid ShareableContactId,
        Guid ActiveVendorAllParticipantsId,
        Guid ActiveVendorShareableId,
        Guid DepartedVendorId);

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
