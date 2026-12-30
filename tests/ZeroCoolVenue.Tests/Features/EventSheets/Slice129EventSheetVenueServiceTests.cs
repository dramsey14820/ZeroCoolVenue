using System.Reflection;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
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

public sealed class Slice129EventSheetVenueServiceTests
{
    [Fact]
    public async Task VenueManager_TimelineCrudReorderDuplicateAndSoftDelete_SortsStablyAndLogsHistory()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 1, 15, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var managerId = Guid.NewGuid();

        await SeedVenueBookingAndSheetAsync(options, venueId, reservationId, new DateOnly(2026, 10, 10), 120, now);

        var (service, _) = CreateService(
            options,
            venueId,
            CreateUser(managerId, venueId, AppRoles.VenueAdmin, "Maria Manager"),
            VenueMembershipRoles.Manager,
            now);

        var first = await service.CreateTimelineItemAsync(
            reservationId,
            new UpsertTimelineItemRequest(
                DayOffset: 0,
                StartTimeLocal: new TimeOnly(16, 0),
                DurationMinutes: 45,
                Title: "Processional",
                Category: TimelineCategories.Ceremony,
                OwnerType: TimelineOwnerTypes.Venue,
                OwnerVendorEntryId: null,
                OwnerLabel: "Lead Coordinator",
                Location: "Main Hall",
                Notes: "Cue doors",
                Visibility: TimelineVisibilities.Shared,
                IsExclusive: true));

        var second = await service.CreateTimelineItemAsync(
            reservationId,
            new UpsertTimelineItemRequest(
                DayOffset: 0,
                StartTimeLocal: new TimeOnly(16, 0),
                DurationMinutes: 30,
                Title: "Sound Check",
                Category: TimelineCategories.Setup,
                OwnerType: TimelineOwnerTypes.Venue,
                OwnerVendorEntryId: null,
                OwnerLabel: "AV Crew",
                Location: "Stage",
                Notes: "Internal check",
                Visibility: TimelineVisibilities.VenueOnly,
                IsExclusive: false));

        var early = await service.CreateTimelineItemAsync(
            reservationId,
            new UpsertTimelineItemRequest(
                DayOffset: 0,
                StartTimeLocal: new TimeOnly(13, 0),
                DurationMinutes: 60,
                Title: "Florist Load-In",
                Category: TimelineCategories.LoadIn,
                OwnerType: TimelineOwnerTypes.Other,
                OwnerVendorEntryId: null,
                OwnerLabel: "Florist",
                Location: "Dock",
                Notes: null,
                Visibility: TimelineVisibilities.Shared,
                IsExclusive: false));

        first.Succeeded.Should().BeTrue();
        second.Succeeded.Should().BeTrue();
        early.Succeeded.Should().BeTrue();
        first.Value!.EndTimeLocal.Should().Be(new TimeOnly(16, 45));

        var reordered = await service.ReorderTimelineItemAsync(
            reservationId,
            second.Value!.Id,
            new ReorderTimelineItemRequest("Up"));
        reordered.Succeeded.Should().BeTrue();
        reordered.Value!.TimelineItems.Select(i => i.Title)
            .Should().ContainInOrder("Florist Load-In", "Sound Check", "Processional");

        var duplicated = await service.DuplicateTimelineItemAsync(reservationId, first.Value.Id);
        duplicated.Succeeded.Should().BeTrue();
        duplicated.Value!.Id.Should().NotBe(first.Value.Id);
        duplicated.Value.Title.Should().Be("Processional");

        var updated = await service.UpdateTimelineItemAsync(
            reservationId,
            duplicated.Value.Id,
            new UpsertTimelineItemRequest(
                DayOffset: 0,
                StartTimeLocal: new TimeOnly(17, 0),
                DurationMinutes: 60,
                Title: "Cocktail Hour",
                Category: TimelineCategories.Reception,
                OwnerType: TimelineOwnerTypes.Venue,
                OwnerVendorEntryId: null,
                OwnerLabel: "Bar Staff",
                Location: "Patio",
                Notes: null,
                Visibility: TimelineVisibilities.Shared,
                IsExclusive: false));
        updated.Succeeded.Should().BeTrue();
        updated.Value!.EndTimeLocal.Should().Be(new TimeOnly(18, 0));

        var deleted = await service.DeleteTimelineItemAsync(reservationId, second.Value.Id);
        deleted.Succeeded.Should().BeTrue();

        var detail = await service.GetVenueSheetByReservationAsync(reservationId);
        detail.Succeeded.Should().BeTrue();
        detail.Value!.TimelineItems.Select(i => i.Title)
            .Should().Equal("Florist Load-In", "Processional", "Cocktail Hour");

        var tenantContext = CreateTenantContext(venueId);
        await using var verifyDb = new AppDbContext(options, tenantContext);
        var deletedRow = await verifyDb.EventSheetTimelineItems.SingleAsync(i => i.Id == second.Value.Id);
        deletedRow.IsDeleted.Should().BeTrue();
        deletedRow.DeletedByUserId.Should().Be(managerId);
        deletedRow.DeletedAtUtc.Should().Be(now);

        var deleteLog = await verifyDb.EventSheetChangeLogs
            .SingleAsync(l => l.EntityId == second.Value.Id && l.ChangeType == EventSheetChangeTypes.TimelineItemDeleted);
        deleteLog.TargetVisibility.Should().Be(TimelineVisibilities.VenueOnly);
    }

    [Fact]
    public async Task UpdateFinalGuestCount_WithActivePerGuestVendorLeg_DelegatesToSettlementServiceAndLogsOldToNew()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 2, 15, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var managerId = Guid.NewGuid();

        await SeedVenueBookingAndSheetAsync(options, venueId, reservationId, new DateOnly(2026, 10, 10), 100, now, withPerGuestLeg: true);

        var settlement = Substitute.For<IVendorSettlementService>();
        settlement.AdjustFinalGuestCountAsAdminAsync(
                reservationId,
                Arg.Any<UpdateFinalGuestCountRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new FinalCountAdjustmentResponse(
                reservationId, 100, 125, 137500, 0, 137500, null, ReservationComplianceStatuses.Compliant, null, [])));

        var (service, _) = CreateService(
            options,
            venueId,
            CreateUser(managerId, venueId, AppRoles.VenueAdmin, "Owner Sam"),
            VenueMembershipRoles.Owner,
            now,
            vendorSettlementService: settlement);

        var result = await service.UpdateFinalGuestCountAsync(
            reservationId,
            new UpdateEventSheetFinalGuestCountRequest(125, "RSVP finalized"));

        result.Succeeded.Should().BeTrue();
        result.Value!.FinalGuestCount.Should().Be(125);
        result.Value.BookedGuestCount.Should().Be(100);
        result.Value.FinalGuestCountUpdatedByLabel.Should().Be("Owner Sam");
        result.Value.FinalGuestCountUpdatedAtUtc.Should().Be(now);

        await settlement.Received(1).AdjustFinalGuestCountAsAdminAsync(
            reservationId,
            Arg.Is<UpdateFinalGuestCountRequest>(r => r.NewGuestCount == 125 && r.Reason == "RSVP finalized"),
            Arg.Any<CancellationToken>());

        await using var verifyDb = new AppDbContext(options, CreateTenantContext(venueId));
        var log = await verifyDb.EventSheetChangeLogs
            .SingleAsync(l => l.ChangeType == EventSheetChangeTypes.FinalGuestCountChanged);
        log.OldValue.Should().Be("100");
        log.NewValue.Should().Be("125");
    }

    [Fact]
    public async Task UpdateLayoutAndUploadDiagrams_WarnsWithoutBlockingOnLowChairsReusesGalleryServiceAndEnforcesMaxLimit()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 3, 15, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var managerId = Guid.NewGuid();

        await SeedVenueBookingAndSheetAsync(options, venueId, reservationId, new DateOnly(2026, 10, 10), 150, now);

        var tenantContext = CreateTenantContext(venueId);
        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.UploadMediaAsync(
                Arg.Any<UploadGalleryMediaRequest>(),
                Arg.Any<Stream>(),
                Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var req = call.Arg<UploadGalleryMediaRequest>();
                var mediaId = Guid.NewGuid();
                var url = $"/uploads/tenants/venue-a/event-sheets/{mediaId:N}.png";
                await using var db = new AppDbContext(options, tenantContext);
                db.GalleryMedia.Add(new GalleryMedia
                {
                    Id = mediaId,
                    TenantId = venueId,
                    Title = req.Title,
                    Category = req.Category,
                    MediaType = MediaTypes.Image,
                    StorageProvider = MediaStorageProviders.LocalDisk,
                    StorageKey = $"tenants/venue-a/event-sheets/{mediaId:N}.png",
                    PublicUrl = url,
                    AltText = req.AltText,
                    SortOrder = 0,
                    IsPublished = req.IsPublished,
                    UsageScope = req.UsageScope,
                    CreatedAtUtc = now
                });
                await db.SaveChangesAsync();

                return GalleryResult.Ok(new GalleryMediaItemResponse(
                    mediaId, req.Title, req.Category, MediaTypes.Image, MediaStorageProviders.LocalDisk,
                    $"tenants/venue-a/event-sheets/{mediaId:N}.png", url, null, req.AltText, 0, req.IsPublished, now, req.UsageScope));
            });
        galleryService.DeleteMediaAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok());

        var (service, _) = CreateService(
            options,
            venueId,
            CreateUser(managerId, venueId, AppRoles.VenueAdmin, "Manager Alex"),
            VenueMembershipRoles.Manager,
            now,
            galleryMediaService: galleryService);

        var layoutResult = await service.UpdateLayoutAsync(
            reservationId,
            new UpdateEventSheetLayoutRequest(
                LayoutNotes: "15 round tables around dance floor",
                TablesCount: 15,
                TablesType: "60-inch round",
                ChairsCount: 120,
                HeadTableStageNotes: "Sweetheart table on west stage",
                PrimaryDiagramCaption: null));

        layoutResult.Succeeded.Should().BeTrue();
        layoutResult.Value!.ChairsCount.Should().Be(120);
        layoutResult.Value.ChairsBelowFinalGuestCount.Should().BeTrue();

        var primaryUpload = await service.UploadDiagramAsync(
            reservationId,
            new UploadSheetDiagramRequest("ballroom.png", "image/png", 1024, "Main floor sketch", IsPrimary: true),
            new MemoryStream([1, 2, 3, 4]));
        primaryUpload.Succeeded.Should().BeTrue();
        primaryUpload.Value!.PrimaryDiagram.Should().NotBeNull();
        primaryUpload.Value.PrimaryDiagram!.Caption.Should().Be("Main floor sketch");

        for (var i = 1; i <= 3; i++)
        {
            var extra = await service.UploadDiagramAsync(
                reservationId,
                new UploadSheetDiagramRequest($"extra-{i}.png", "image/png", 512, $"Extra {i}", IsPrimary: false),
                new MemoryStream([1, 2, 3]));
            extra.Succeeded.Should().BeTrue();
        }

        var fourthExtra = await service.UploadDiagramAsync(
            reservationId,
            new UploadSheetDiagramRequest("extra-4.png", "image/png", 512, "Too many", IsPrimary: false),
            new MemoryStream([1, 2, 3]));
        fourthExtra.Succeeded.Should().BeFalse();
        fourthExtra.StatusCode.Should().Be(400);

        await galleryService.Received(4).UploadMediaAsync(
            Arg.Is<UploadGalleryMediaRequest>(r =>
                r.UsageScope == MediaUsageScopes.EventSheet && !r.IsPublished),
            Arg.Any<Stream>(),
            Arg.Any<CancellationToken>());

        var removeResult = await service.RemoveDiagramAsync(reservationId, primaryUpload.Value.PrimaryDiagram.MediaId);
        removeResult.Succeeded.Should().BeTrue();
        removeResult.Value!.PrimaryDiagram.Should().BeNull();
        removeResult.Value.AdditionalDiagrams.Should().HaveCount(3);
    }

    [Fact]
    public async Task FinalizeTogglesWithoutLockingEdits_WhileArchivedSheetRejectsAllMutationsWith409()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 4, 15, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var managerId = Guid.NewGuid();

        await SeedVenueBookingAndSheetAsync(options, venueId, reservationId, new DateOnly(2026, 10, 10), 100, now);

        var (service, _) = CreateService(
            options,
            venueId,
            CreateUser(managerId, venueId, AppRoles.VenueAdmin, "Manager Alex"),
            VenueMembershipRoles.Manager,
            now);

        var finalized = await service.SetFinalizedStateAsync(reservationId, finalized: true);
        finalized.Succeeded.Should().BeTrue();
        finalized.Value!.State.Should().Be(EventSheetStates.Finalized);
        finalized.Value.CanEdit.Should().BeTrue();

        var headerAfterFinalize = await service.UpdateHeaderAsync(
            reservationId,
            new UpdateEventSheetHeaderRequest(new TimeOnly(9, 0), new TimeOnly(23, 0), "Early setup approved"));
        headerAfterFinalize.Succeeded.Should().BeTrue();
        headerAfterFinalize.Value!.RentalStartLocal.Should().Be(new TimeOnly(9, 0));

        await using (var db = new AppDbContext(options, CreateTenantContext(venueId)))
        {
            var sheet = await db.EventSheets.SingleAsync(s => s.ReservationId == reservationId);
            sheet.State = EventSheetStates.Archived;
            sheet.ArchivedAtUtc = now;
            await db.SaveChangesAsync();
        }

        var archivedHeader = await service.UpdateHeaderAsync(
            reservationId,
            new UpdateEventSheetHeaderRequest(new TimeOnly(10, 0), new TimeOnly(22, 0), "Blocked"));
        archivedHeader.Succeeded.Should().BeFalse();
        archivedHeader.StatusCode.Should().Be(409);

        var archivedFinalize = await service.SetFinalizedStateAsync(reservationId, finalized: false);
        archivedFinalize.Succeeded.Should().BeFalse();
        archivedFinalize.StatusCode.Should().Be(409);
    }

    [Fact]
    public async Task PerVenueAuthorization_AllowsReadOnlyViewDeniesMutationsAndIsolatesCrossVenueAccess()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 5, 15, 0, 0, TimeSpan.Zero);
        var venueAId = Guid.NewGuid();
        var venueBId = Guid.NewGuid();
        var reservationAId = Guid.NewGuid();

        await SeedVenueBookingAndSheetAsync(options, venueAId, reservationAId, new DateOnly(2026, 10, 10), 90, now);
        await using (var setupDb = new AppDbContext(options, new TenantContext()))
        {
            setupDb.Tenants.Add(new Tenant
            {
                Id = venueBId,
                Slug = "venue-b",
                Name = "Venue B",
                IsActive = true,
                IsSitePublished = true,
                TimeZoneId = "America/New_York",
                CreatedAtUtc = now
            });
            await setupDb.SaveChangesAsync();
        }

        // ReadOnly staff at Venue A can view (CanEdit = false) but cannot write (403)
        var (readOnlyService, _) = CreateService(
            options,
            venueAId,
            CreateUser(Guid.NewGuid(), venueAId, AppRoles.VenueAdmin, "Staff Reader"),
            VenueMembershipRoles.ReadOnly,
            now);

        var readRes = await readOnlyService.GetVenueSheetByReservationAsync(reservationAId);
        readRes.Succeeded.Should().BeTrue();
        readRes.Value!.CanEdit.Should().BeFalse();

        var writeRes = await readOnlyService.UpdateHeaderAsync(
            reservationAId,
            new UpdateEventSheetHeaderRequest(new TimeOnly(10, 0), new TimeOnly(21, 0), null));
        writeRes.Succeeded.Should().BeFalse();
        writeRes.StatusCode.Should().Be(403);

        // Vendor and VenueCustomer (no venue membership) receive 403
        var (vendorService, _) = CreateService(
            options,
            venueAId,
            CreateUser(Guid.NewGuid(), null, AppRoles.Vendor, "Vendor User"),
            membershipRole: null,
            now);
        (await vendorService.GetVenueSheetByReservationAsync(reservationAId)).StatusCode.Should().Be(403);

        var (customerService, _) = CreateService(
            options,
            venueAId,
            CreateUser(Guid.NewGuid(), venueAId, AppRoles.VenueCustomer, "Couple User"),
            membershipRole: null,
            now);
        (await customerService.UpdateFinalGuestCountAsync(reservationAId, new UpdateEventSheetFinalGuestCountRequest(95)))
            .StatusCode.Should().Be(403);

        // Venue B Manager operating in Venue B tenant context cannot see Venue A reservation (404)
        var (venueBManagerService, _) = CreateService(
            options,
            venueBId,
            CreateUser(Guid.NewGuid(), venueBId, AppRoles.VenueAdmin, "Venue B Manager"),
            VenueMembershipRoles.Manager,
            now);
        (await venueBManagerService.GetVenueSheetByReservationAsync(reservationAId)).StatusCode.Should().Be(404);
    }

    [Fact]
    public void EventSheetUiStrings_ResolveNonEmptyAcrossAllFourLocalesWithEnglishFallback()
    {
        var eventSheetKeys = typeof(UiStringKeys)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f.IsLiteral && !f.IsInitOnly && f.Name.StartsWith("EventSheet", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        eventSheetKeys.Should().HaveCountGreaterThanOrEqualTo(50);

        foreach (var locale in new[] { "en-US", "es-US", "bn", "ne" })
        {
            foreach (var key in eventSheetKeys)
            {
                var found = UiStringDefaults.TryGetBuiltIn(locale, key, out var value);
                found.Should().BeTrue($"key '{key}' must have a built-in translation for '{locale}'");
                value.Should().NotBeNullOrWhiteSpace();
            }
        }
    }

    private static (EventSheetService Service, TenantContext TenantContext) CreateService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        string? membershipRole,
        DateTimeOffset now,
        IGalleryMediaService? galleryMediaService = null,
        IVendorSettlementService? vendorSettlementService = null)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var factory = new TestDbContextFactory(options, tenantContext);
        var timeProvider = new FixedTimeProvider(now);
        var policy = Options.Create(new EventSheetPolicyOptions());

        var membership = Substitute.For<IVenueMembershipService>();
        membership.GetEffectiveRoleAsync(Arg.Any<Guid>(), tenantId, Arg.Any<CancellationToken>())
            .Returns(membershipRole);

        var lifecycle = new EventSheetLifecycleService(factory, tenantContext, currentUser, policy, timeProvider);
        var gallery = galleryMediaService ?? Substitute.For<IGalleryMediaService>();

        var service = new EventSheetService(
            factory,
            tenantContext,
            currentUser,
            membership,
            lifecycle,
            gallery,
            policy,
            timeProvider,
            vendorSettlementService);

        return (service, tenantContext);
    }

    private static async Task SeedVenueBookingAndSheetAsync(
        DbContextOptions<AppDbContext> options,
        Guid venueId,
        Guid reservationId,
        DateOnly eventDate,
        int guestCount,
        DateTimeOffset now,
        bool withPerGuestLeg = false)
    {
        await using var db = new AppDbContext(options, new TenantContext());
        await db.Database.EnsureCreatedAsync();

        var leadId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = venueId,
            Slug = "venue-a",
            Name = "Venue A",
            IsActive = true,
            IsSitePublished = true,
            TimeZoneId = "America/Chicago",
            ContactPhone = "555-9000",
            ContactEmail = "events@venue-a.test",
            CreatedAtUtc = now
        });

        db.Leads.Add(new Lead
        {
            Id = leadId,
            TenantId = venueId,
            FullName = "Jordan & Taylor",
            Email = "jordan@example.com",
            Phone = "555-0144",
            Source = LeadSources.Inquiry,
            Status = LeadStatuses.Booked,
            CreatedAtUtc = now
        });

        db.EventReservations.Add(new EventReservation
        {
            Id = reservationId,
            TenantId = venueId,
            LeadId = leadId,
            EventDate = eventDate,
            GuestCount = guestCount,
            PackageName = "Grand Ballroom",
            Status = ReservationStatuses.DateHeld,
            TotalContractCents = 800000,
            DepositPaidCents = 100000,
            CreatedAtUtc = now
        });

        db.EventSheets.Add(new EventSheet
        {
            Id = Guid.NewGuid(),
            TenantId = venueId,
            ReservationId = reservationId,
            State = EventSheetStates.Draft,
            EventDate = eventDate,
            RentalStartLocal = new TimeOnly(10, 0),
            RentalEndLocal = new TimeOnly(22, 0),
            VenueTimeZoneId = "America/Chicago",
            PackageNameSnapshot = "Grand Ballroom",
            BookedGuestCount = guestCount,
            FinalGuestCount = guestCount,
            AdditionalDiagramsJson = "[]",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        if (withPerGuestLeg)
        {
            var account = new VendorAccount
            {
                Id = Guid.NewGuid(),
                BusinessName = "Premier Catering",
                ContactName = "Chef Lee",
                Email = "chef@catering.test",
                Phone = "555-0188",
                PrimaryCategory = VendorCategories.Catering,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            var venueVendor = new VenueVendor
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                VendorAccountId = account.Id,
                PrimaryCategory = VendorCategories.Catering,
                ApprovalStatus = VenueVendorApprovalStatuses.Approved,
                IsVisibleOnStorefront = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.VendorAccounts.Add(account);
            db.VenueVendors.Add(venueVendor);
            db.ReservationVendorLegs.Add(new ReservationVendorLeg
            {
                Id = Guid.NewGuid(),
                TenantId = venueId,
                ReservationId = reservationId,
                VenueVendorId = venueVendor.Id,
                OfferingNameSnapshot = "Plated Dinner",
                VendorNameSnapshot = "Premier Catering",
                CategorySnapshot = VendorCategories.Catering,
                PricingModelSnapshot = VendorPricingModels.PerGuest,
                UnitPriceCentsSnapshot = 5500,
                Quantity = 1,
                GuestCountSnapshot = guestCount,
                SubtotalCents = guestCount * 5500,
                LegStatus = VendorLegStatuses.Confirmed,
                HoldExpiresAtUtc = now.AddDays(2),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        }

        await db.SaveChangesAsync();
    }

    private static TenantContext CreateTenantContext(Guid tenantId)
    {
        var tc = new TenantContext();
        tc.SetTenant(new ResolvedTenant(
            tenantId,
            "venue-a",
            "Venue A",
            "America/Chicago",
            true,
            new TenantThemeSnapshot("Venue A", "Tagline", "#093d2f", "#faf7f2", "#a98754", "#000000", "Cormorant Garamond", "Inter"),
            IsSitePublished: true));
        return tc;
    }

    private static ICurrentUserService CreateUser(Guid userId, Guid? tenantId, string role, string fullName)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(userId);
        user.TenantId.Returns(tenantId);
        user.FullName.Returns(fullName);
        user.Email.Returns($"{fullName.ToLowerInvariant().Replace(" ", ".")}@test.local");
        user.Roles.Returns(new[] { role });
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
