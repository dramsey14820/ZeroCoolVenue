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
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.EventSheets;

public sealed class Slice131EventSheetTemplatesTests
{
    private static readonly Guid SampleTenantId = Guid.Parse("11111111-1111-1111-1111-111111111131");
    private static readonly Guid SampleReservationId = Guid.Parse("22222222-2222-2222-2222-222222222131");

    [Fact]
    public async Task PlatformSeedTemplates_SeedIdempotently_WithLocalizedKeysInAllFourLocales()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(now);
        var seedProvider = new DefaultEventSheetTemplateSeedProvider();

        await using (var db = new AppDbContext(options, new TenantContext()))
        {
            await db.Database.EnsureCreatedAsync();

            var firstRun = await EventSheetTemplateSeeder.SeedPlatformTemplatesAsync(db, timeProvider, seedProvider);
            var secondRun = await EventSheetTemplateSeeder.SeedPlatformTemplatesAsync(db, timeProvider, seedProvider);

            firstRun.Should().Be(5);
            secondRun.Should().Be(0);

            var templates = await db.EventSheetTemplates
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(t => t.Items)
                .OrderBy(t => t.EventType)
                .ToListAsync();

            templates.Should().HaveCount(5);
            templates.Select(t => t.EventType).Should().BeEquivalentTo(
                [EventTemplateTypes.Wedding, EventTemplateTypes.Quinceanera, EventTemplateTypes.Corporate, EventTemplateTypes.Party, EventTemplateTypes.Blank]);
            templates.Should().OnlyContain(t => t.IsPlatformSeed && t.TenantId == null && t.IsActive);

            var blank = templates.Single(t => t.EventType == EventTemplateTypes.Blank);
            blank.Items.Should().BeEmpty();

            var locales = new[] { "en-US", "es-US", "bn", "ne" };
            foreach (var template in templates)
            {
                template.NameLocalizationKey.Should().NotBeNullOrWhiteSpace();
                foreach (var locale in locales)
                {
                    UiStringDefaults.TryGetBuiltIn(locale, template.NameLocalizationKey!, out var localizedName).Should().BeTrue();
                    localizedName.Should().NotBeNullOrWhiteSpace();
                }

                foreach (var item in template.Items)
                {
                    item.TitleLocalizationKey.Should().NotBeNullOrWhiteSpace();
                    foreach (var locale in locales)
                    {
                        UiStringDefaults.TryGetBuiltIn(locale, item.TitleLocalizationKey!, out var localizedTitle).Should().BeTrue();
                        localizedTitle.Should().NotBeNullOrWhiteSpace();
                    }
                }
            }
        }
    }

    [Fact]
    public async Task VenueManager_CopiesPlatformSeedAndEditsVenueCopy_WithoutAlteringSeedOrOtherTenants()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var managerAId = Guid.NewGuid();
        var managerBId = Guid.NewGuid();

        await SeedTenantAsync(options, tenantA, "venue-a", "Venue A", now);
        await SeedTenantAsync(options, tenantB, "venue-b", "Venue B", now);
        await using (var db = new AppDbContext(options, new TenantContext()))
        {
            await EventSheetTemplateSeeder.SeedPlatformTemplatesAsync(db, new FixedTimeProvider(now));
        }

        var serviceA = CreateTemplateService(options, tenantA, CreateUser(managerAId, tenantA, AppRoles.VenueAdmin, "Alice Manager"), VenueMembershipRoles.Manager, now);
        var serviceB = CreateTemplateService(options, tenantB, CreateUser(managerBId, tenantB, AppRoles.VenueAdmin, "Bob Manager"), VenueMembershipRoles.Manager, now);

        var listA = await serviceA.GetTemplatesAsync();
        listA.Succeeded.Should().BeTrue();
        var weddingSeed = listA.Value!.Single(t => t.IsPlatformSeed && t.EventType == EventTemplateTypes.Wedding);
        weddingSeed.CanEdit.Should().BeFalse();

        // Direct update/delete on platform seed must be rejected with 403 Forbidden
        var directUpdate = await serviceA.UpdateVenueTemplateAsync(
            weddingSeed.Id,
            new UpsertEventSheetTemplateRequest("Hacked", EventTemplateTypes.Wedding, null, null, []));
        directUpdate.Succeeded.Should().BeFalse();
        directUpdate.StatusCode.Should().Be(403);

        var directDelete = await serviceA.DeleteVenueTemplateAsync(weddingSeed.Id);
        directDelete.Succeeded.Should().BeFalse();
        directDelete.StatusCode.Should().Be(403);

        // Copy platform seed to Tenant A
        var copied = await serviceA.CopyTemplateToVenueAsync(
            weddingSeed.Id,
            new CopyEventSheetTemplateRequest("Oasis Signature Wedding"));
        copied.Succeeded.Should().BeTrue();
        copied.Value!.IsPlatformSeed.Should().BeFalse();
        copied.Value.CanEdit.Should().BeTrue();
        copied.Value.Name.Should().Be("Oasis Signature Wedding");
        copied.Value.Items.Should().NotBeEmpty();

        // Edit Tenant A's copy
        var updated = await serviceA.UpdateVenueTemplateAsync(
            copied.Value.Id,
            new UpsertEventSheetTemplateRequest(
                Name: "Oasis Ballroom Wedding",
                EventType: EventTemplateTypes.Wedding,
                DefaultPackageId: null,
                DefaultLayoutNotes: "18 round tables + sweetheart table",
                Items:
                [
                    new UpsertEventSheetTemplateItemRequest(
                        AnchorType: TemplateAnchorTypes.EventStart,
                        OffsetMinutes: 0,
                        DurationMinutes: 45,
                        Title: "Custom Grand Entrance",
                        Category: TimelineCategories.Ceremony,
                        DefaultOwnerType: TimelineOwnerTypes.Venue,
                        IsExclusive: true,
                        Visibility: TimelineVisibilities.Shared,
                        SortOrder: 0)
                ]));
        updated.Succeeded.Should().BeTrue();
        updated.Value!.Name.Should().Be("Oasis Ballroom Wedding");
        updated.Value.Items.Should().ContainSingle(i => i.Title == "Custom Grand Entrance");

        // Verify platform seed is unchanged
        var seedAfter = await serviceA.GetTemplateAsync(weddingSeed.Id);
        seedAfter.Succeeded.Should().BeTrue();
        seedAfter.Value!.Name.Should().Be(weddingSeed.Name);
        seedAfter.Value.Items.Count.Should().BeGreaterThan(1);

        // Verify Tenant B cannot see or edit Tenant A's template
        var listB = await serviceB.GetTemplatesAsync();
        listB.Succeeded.Should().BeTrue();
        listB.Value!.Should().NotContain(t => t.Id == copied.Value.Id);

        var crossTenantEdit = await serviceB.UpdateVenueTemplateAsync(
            copied.Value.Id,
            new UpsertEventSheetTemplateRequest("Cross Tenant", EventTemplateTypes.Wedding, null, null, []));
        crossTenantEdit.Succeeded.Should().BeFalse();
        crossTenantEdit.StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task ApplyTemplateToEmptySheet_ComputesAnchorRelativeTimes_AndLogsChange()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var managerId = Guid.NewGuid();

        await SeedVenueBookingAndSheetAsync(options, venueId, reservationId, new DateOnly(2026, 10, 10), 150, now);
        await using (var db = new AppDbContext(options, new TenantContext()))
        {
            await EventSheetTemplateSeeder.SeedPlatformTemplatesAsync(db, new FixedTimeProvider(now));
        }

        var service = CreateTemplateService(options, venueId, CreateUser(managerId, venueId, AppRoles.VenueAdmin, "Maria Manager"), VenueMembershipRoles.Manager, now);
        var templates = await service.GetTemplatesAsync();
        var wedding = templates.Value!.Single(t => t.IsPlatformSeed && t.EventType == EventTemplateTypes.Wedding);

        var applied = await service.ApplyTemplateToSheetAsync(
            reservationId,
            new ApplyEventSheetTemplateRequest(
                TemplateId: wedding.Id,
                EventStartLocal: new TimeOnly(16, 0),
                Mode: EventSheetTemplateApplyModes.Append,
                ConfirmReplaceExistingItems: false));

        applied.Succeeded.Should().BeTrue();
        applied.Value!.AppliedTemplateId.Should().Be(wedding.Id);
        applied.Value.AppliedTemplateNameSnapshot.Should().Be(wedding.Name);
        applied.Value.TimelineItems.Should().NotBeEmpty();
        applied.Value.TimelineItems.Should().OnlyContain(i => i.Source == TimelineItemSources.Template);

        // RentalStart (10:00) + 0 = 10:00; EventStart (16:00) + 0 = 16:00; RentalEnd (22:00) - 60 = 21:00
        applied.Value.TimelineItems.Should().Contain(i => i.StartTimeLocal == new TimeOnly(10, 0) && i.Category == TimelineCategories.LoadIn);
        applied.Value.TimelineItems.Should().Contain(i => i.StartTimeLocal == new TimeOnly(16, 0) && i.Category == TimelineCategories.Ceremony);
        applied.Value.TimelineItems.Should().Contain(i => i.StartTimeLocal == new TimeOnly(21, 0) && i.Category == TimelineCategories.Teardown);

        await using (var verifyDb = new AppDbContext(options, CreateTenantContext(venueId)))
        {
            var logs = await verifyDb.EventSheetChangeLogs.AsNoTracking().ToListAsync();
            logs.Should().Contain(l => l.ChangeType == EventSheetChangeTypes.TemplateApplied);
        }
    }

    [Fact]
    public async Task ApplyTemplateOverExistingItems_NeverSilentlyDeletesManualItems()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var managerId = Guid.NewGuid();

        await SeedVenueBookingAndSheetAsync(options, venueId, reservationId, new DateOnly(2026, 10, 10), 120, now);
        await using (var db = new AppDbContext(options, new TenantContext()))
        {
            await EventSheetTemplateSeeder.SeedPlatformTemplatesAsync(db, new FixedTimeProvider(now));
        }

        var user = CreateUser(managerId, venueId, AppRoles.VenueAdmin, "Maria Manager");
        var sheetService = CreateSheetService(options, venueId, user, VenueMembershipRoles.Manager, now);
        var templateService = CreateTemplateService(options, venueId, user, VenueMembershipRoles.Manager, now);

        var manual = await sheetService.CreateTimelineItemAsync(
            reservationId,
            new UpsertTimelineItemRequest(
                DayOffset: 0,
                StartTimeLocal: new TimeOnly(12, 30),
                DurationMinutes: 30,
                Title: "Hand-Entered Cake Delivery",
                Category: TimelineCategories.LoadIn,
                OwnerType: TimelineOwnerTypes.Couple,
                OwnerVendorEntryId: null,
                OwnerLabel: "Baker",
                Location: "Kitchen",
                Notes: null,
                Visibility: TimelineVisibilities.Shared,
                IsExclusive: false));
        manual.Succeeded.Should().BeTrue();

        var templates = await templateService.GetTemplatesAsync();
        var party = templates.Value!.Single(t => t.IsPlatformSeed && t.EventType == EventTemplateTypes.Party);

        // Replace without explicit confirmation must return 409 Conflict and preserve manual item
        var unconfirmedReplace = await templateService.ApplyTemplateToSheetAsync(
            reservationId,
            new ApplyEventSheetTemplateRequest(
                TemplateId: party.Id,
                EventStartLocal: new TimeOnly(18, 0),
                Mode: EventSheetTemplateApplyModes.Replace,
                ConfirmReplaceExistingItems: false));
        unconfirmedReplace.Succeeded.Should().BeFalse();
        unconfirmedReplace.StatusCode.Should().Be(409);

        var afterBlocked = await sheetService.GetVenueSheetByReservationAsync(reservationId);
        afterBlocked.Value!.TimelineItems.Should().ContainSingle(i => i.Title == "Hand-Entered Cake Delivery");

        // Append keeps manual item + adds template items
        var appended = await templateService.ApplyTemplateToSheetAsync(
            reservationId,
            new ApplyEventSheetTemplateRequest(
                TemplateId: party.Id,
                EventStartLocal: new TimeOnly(18, 0),
                Mode: EventSheetTemplateApplyModes.Append,
                ConfirmReplaceExistingItems: false));
        appended.Succeeded.Should().BeTrue();
        appended.Value!.TimelineItems.Should().Contain(i => i.Title == "Hand-Entered Cake Delivery");
        appended.Value.TimelineItems.Count.Should().BeGreaterThan(1);

        // Confirmed Replace soft-deletes prior items and inserts template items
        var confirmedReplace = await templateService.ApplyTemplateToSheetAsync(
            reservationId,
            new ApplyEventSheetTemplateRequest(
                TemplateId: party.Id,
                EventStartLocal: new TimeOnly(18, 0),
                Mode: EventSheetTemplateApplyModes.Replace,
                ConfirmReplaceExistingItems: true));
        confirmedReplace.Succeeded.Should().BeTrue();
        confirmedReplace.Value!.TimelineItems.Should().NotContain(i => i.Title == "Hand-Entered Cake Delivery");
        confirmedReplace.Value.TimelineItems.Should().OnlyContain(i => i.Source == TimelineItemSources.Template);
    }

    [Fact]
    public async Task ReadOnlyStaff_CanBrowseTemplates_ButCannotMutateOrApplyThem()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var now = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);
        var venueId = Guid.NewGuid();
        var reservationId = Guid.NewGuid();
        var readOnlyId = Guid.NewGuid();

        await SeedVenueBookingAndSheetAsync(options, venueId, reservationId, new DateOnly(2026, 10, 10), 100, now);
        await using (var db = new AppDbContext(options, new TenantContext()))
        {
            await EventSheetTemplateSeeder.SeedPlatformTemplatesAsync(db, new FixedTimeProvider(now));
        }

        var service = CreateTemplateService(options, venueId, CreateUser(readOnlyId, venueId, AppRoles.VenueAdmin, "Sam Reader"), VenueMembershipRoles.ReadOnly, now);

        var list = await service.GetTemplatesAsync();
        list.Succeeded.Should().BeTrue();
        list.Value!.Should().HaveCount(5);
        list.Value.Should().OnlyContain(t => !t.CanEdit);

        var weddingId = list.Value[0].Id;

        var created = await service.CreateVenueTemplateAsync(new UpsertEventSheetTemplateRequest("My Tpl", EventTemplateTypes.Custom, null, null, []));
        created.Succeeded.Should().BeFalse();
        created.StatusCode.Should().Be(403);

        var copied = await service.CopyTemplateToVenueAsync(weddingId, new CopyEventSheetTemplateRequest("Copy"));
        copied.Succeeded.Should().BeFalse();
        copied.StatusCode.Should().Be(403);

        var applied = await service.ApplyTemplateToSheetAsync(reservationId, new ApplyEventSheetTemplateRequest(weddingId));
        applied.Succeeded.Should().BeFalse();
        applied.StatusCode.Should().Be(403);
    }

    [Fact]
    public void VenueAdminEventTemplatesUi_RendersSeedsAndVenueTemplates_AndTriggersCopy()
    {
        using var ctx = new TestContext();
        var seedId = Guid.NewGuid();
        var venueTplId = Guid.NewGuid();

        var templateService = Substitute.For<IEventSheetTemplateService>();
        templateService.GetTemplatesAsync(Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok<IReadOnlyList<EventSheetTemplateSummaryDto>>(
            [
                new EventSheetTemplateSummaryDto(seedId, true, "Wedding", UiStringKeys.EventSheetTemplateNameWedding, EventTemplateTypes.Wedding, null, null, 6, false, DateTimeOffset.UtcNow),
                new EventSheetTemplateSummaryDto(venueTplId, false, "Oasis Gala", null, EventTemplateTypes.Corporate, null, null, 4, true, DateTimeOffset.UtcNow)
            ]));
        templateService.CopyTemplateToVenueAsync(seedId, Arg.Any<CopyEventSheetTemplateRequest?>(), Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(
                new EventSheetTemplateDetailDto(Guid.NewGuid(), false, "Wedding (Copy)", null, EventTemplateTypes.Wedding, null, null, true, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, []),
                201));
        ctx.Services.AddSingleton(templateService);

        var cut = ctx.RenderComponent<VenueAdminEventTemplates>();

        cut.Find("[data-testid='event-templates-seed-list']").TextContent.Should().Contain("Wedding");
        cut.Find("[data-testid='event-templates-venue-list']").TextContent.Should().Contain("Oasis Gala");
        cut.Find($"[data-testid='event-template-copy-btn-{seedId}']").Click();

        templateService.Received(1).CopyTemplateToVenueAsync(seedId, Arg.Any<CopyEventSheetTemplateRequest?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void VenueAdminEventSheetUi_ShowsTemplateConfirmationGate_WhenReplacingExistingItems()
    {
        using var ctx = new TestContext();
        var templateId = Guid.NewGuid();
        var existingItemId = Guid.NewGuid();
        var sheet = new EventSheetDetailDto(
            Id: Guid.NewGuid(),
            ReservationId: SampleReservationId,
            TenantId: SampleTenantId,
            State: EventSheetStates.Draft,
            EventDate: new DateOnly(2026, 10, 10),
            RentalStartLocal: new TimeOnly(10, 0),
            RentalEndLocal: new TimeOnly(22, 0),
            VenueTimeZoneId: "America/Chicago",
            PackageNameSnapshot: "Grand Ballroom",
            CustomerName: "Elena & Marco",
            BookedGuestCount: 150,
            FinalGuestCount: 150,
            FinalGuestCountUpdatedByLabel: null,
            FinalGuestCountUpdatedAtUtc: null,
            AllDayNotes: null,
            LayoutNotes: null,
            TablesCount: 15,
            TablesType: "Round",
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
            TimelineItems:
            [
                new EventSheetTimelineItemDto(
                    existingItemId, 0, new TimeOnly(14, 0), new TimeOnly(15, 0), 60,
                    "Existing Manual Item", null, TimelineCategories.Setup, TimelineOwnerTypes.Venue,
                    null, null, null, null, TimelineVisibilities.Shared, false, 0,
                    TimelineItemSources.Manual, null, null, DateTimeOffset.UtcNow)
            ],
            Contacts: [],
            VendorEntries: []);

        var sheetService = Substitute.For<IEventSheetService>();
        sheetService.GetVenueSheetByReservationAsync(SampleReservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(sheet));

        var templateService = Substitute.For<IEventSheetTemplateService>();
        templateService.GetTemplatesAsync(Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok<IReadOnlyList<EventSheetTemplateSummaryDto>>(
            [
                new EventSheetTemplateSummaryDto(templateId, true, "Wedding", UiStringKeys.EventSheetTemplateNameWedding, EventTemplateTypes.Wedding, null, null, 6, false, DateTimeOffset.UtcNow)
            ]));
        templateService.ApplyTemplateToSheetAsync(SampleReservationId, Arg.Any<ApplyEventSheetTemplateRequest>(), Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(sheet with { AppliedTemplateId = templateId, AppliedTemplateNameSnapshot = "Wedding" }));

        ctx.Services.AddSingleton(sheetService);
        ctx.Services.AddSingleton(templateService);

        var cut = ctx.RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, SampleReservationId));

        cut.Find("[data-testid='eventsheet-template-panel']").Should().NotBeNull();
        cut.Find("[data-testid='eventsheet-template-mode-select']").Change(EventSheetTemplateApplyModes.Replace);

        // Confirmation checkbox must appear when replacing over existing timeline items
        var confirmBox = cut.Find("[data-testid='eventsheet-template-confirm-replace']");
        confirmBox.Should().NotBeNull();
        confirmBox.Change(true);
        cut.Find("[data-testid='eventsheet-template-apply-btn']").Click();

        templateService.Received(1).ApplyTemplateToSheetAsync(
            SampleReservationId,
            Arg.Is<ApplyEventSheetTemplateRequest>(r =>
                r.TemplateId == templateId
                && r.Mode == EventSheetTemplateApplyModes.Replace
                && r.ConfirmReplaceExistingItems),
            Arg.Any<CancellationToken>());
    }

    private static EventSheetTemplateService CreateTemplateService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        string? membershipRole,
        DateTimeOffset now)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var dbFactory = new TestDbContextFactory(options, tenantContext);
        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetEffectiveRoleAsync(Arg.Any<Guid>(), tenantId, Arg.Any<CancellationToken>())
            .Returns(membershipRole);

        var lifecycleService = new EventSheetLifecycleService(
            dbFactory,
            tenantContext,
            currentUser,
            Options.Create(new EventSheetPolicyOptions()),
            new FixedTimeProvider(now));

        var sheetService = new EventSheetService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            lifecycleService,
            Substitute.For<IGalleryMediaService>(),
            Options.Create(new EventSheetPolicyOptions()),
            new FixedTimeProvider(now));

        return new EventSheetTemplateService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            sheetService,
            new FixedTimeProvider(now));
    }

    private static EventSheetService CreateSheetService(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        ICurrentUserService currentUser,
        string? membershipRole,
        DateTimeOffset now)
    {
        var tenantContext = CreateTenantContext(tenantId);
        var dbFactory = new TestDbContextFactory(options, tenantContext);
        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetEffectiveRoleAsync(Arg.Any<Guid>(), tenantId, Arg.Any<CancellationToken>())
            .Returns(membershipRole);

        var lifecycleService = new EventSheetLifecycleService(
            dbFactory,
            tenantContext,
            currentUser,
            Options.Create(new EventSheetPolicyOptions()),
            new FixedTimeProvider(now));

        return new EventSheetService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            lifecycleService,
            Substitute.For<IGalleryMediaService>(),
            Options.Create(new EventSheetPolicyOptions()),
            new FixedTimeProvider(now));
    }

    private static async Task SeedTenantAsync(
        DbContextOptions<AppDbContext> options,
        Guid tenantId,
        string slug,
        string name,
        DateTimeOffset now)
    {
        await using var db = new AppDbContext(options, new TenantContext());
        await db.Database.EnsureCreatedAsync();

        if (!await db.Tenants.AnyAsync(t => t.Id == tenantId))
        {
            db.Tenants.Add(new Tenant
            {
                Id = tenantId,
                Slug = slug,
                Name = name,
                TimeZoneId = "America/Chicago",
                IsActive = true,
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync();
        }
    }

    private static async Task SeedVenueBookingAndSheetAsync(
        DbContextOptions<AppDbContext> options,
        Guid venueId,
        Guid reservationId,
        DateOnly eventDate,
        int guestCount,
        DateTimeOffset now)
    {
        await SeedTenantAsync(options, venueId, $"venue-{venueId:N}"[..16], "Venue A", now);
        await using var db = new AppDbContext(options, CreateTenantContext(venueId));

        var leadId = Guid.NewGuid();
        db.Leads.Add(new Lead
        {
            Id = leadId,
            TenantId = venueId,
            FullName = "Elena & Marco",
            Email = "elena@example.com",
            Phone = "555-0199",
            Status = LeadStatuses.Booked,
            Source = LeadSources.Inquiry,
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
            Status = ReservationStatuses.Contracted,
            BookingLocale = "en-US",
            SelectedSpaceIdsJson = "[]",
            SelectedOptionsJson = "[]",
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
