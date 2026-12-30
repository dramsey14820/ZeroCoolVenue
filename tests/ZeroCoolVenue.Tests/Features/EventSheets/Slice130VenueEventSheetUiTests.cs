using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;

namespace ZeroCoolVenue.Tests.Features.EventSheets;

public sealed class Slice130VenueEventSheetUiTests : TestContext
{
    private static readonly Guid SampleTenantId = Guid.Parse("11111111-1111-1111-1111-111111111130");
    private static readonly Guid SampleReservationId = Guid.Parse("22222222-2222-2222-2222-222222222130");

    [Fact]
    public void LoadedSheet_DisplaysTimezoneLabelStateBadgeTimelineItemsAndSoftChairsWarning()
    {
        var item1Id = Guid.NewGuid();
        var item2Id = Guid.NewGuid();
        var detail = CreateDetail(
            state: EventSheetStates.Draft,
            canEdit: true,
            chairsCount: 120,
            finalGuestCount: 150,
            chairsBelow: true,
            items:
            [
                CreateItem(item1Id, new TimeOnly(15, 0), 60, "Guest Arrival", TimelineCategories.Setup, 0),
                CreateItem(item2Id, new TimeOnly(16, 0), 45, "Ceremony", TimelineCategories.Ceremony, 0)
            ]);

        var service = Substitute.For<IEventSheetService>();
        service.GetVenueSheetByReservationAsync(SampleReservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(detail));
        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, SampleReservationId));

        cut.Find("[data-testid='eventsheet-timezone-badge']").TextContent.Should().Contain("America/Chicago");
        cut.Find("[data-testid='eventsheet-state-badge']").TextContent.Should().Contain("Draft");
        cut.Find($"[data-testid='eventsheet-timeline-item-{item1Id}']").TextContent.Should().Contain("15:00");
        cut.Find($"[data-testid='eventsheet-timeline-item-{item1Id}']").TextContent.Should().Contain("Guest Arrival");
        cut.Find($"[data-testid='eventsheet-timeline-item-{item2Id}']").TextContent.Should().Contain("Ceremony");
        cut.Find("[data-testid='eventsheet-chairs-warning']").TextContent.Should().Contain("120");
    }

    [Fact]
    public void AddingTimelineItemAndTogglingFinalize_InvokesServiceAndUpdatesStateBadge()
    {
        var draft = CreateDetail(EventSheetStates.Draft, canEdit: true);
        var finalized = draft with { State = EventSheetStates.Finalized };

        var service = Substitute.For<IEventSheetService>();
        service.GetVenueSheetByReservationAsync(SampleReservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(draft));
        service.CreateTimelineItemAsync(SampleReservationId, Arg.Any<UpsertTimelineItemRequest>(), Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(CreateItem(Guid.NewGuid(), new TimeOnly(18, 0), 60, "Dinner", TimelineCategories.MealService, 0), 201));
        service.SetFinalizedStateAsync(SampleReservationId, true, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(finalized));
        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, SampleReservationId));

        cut.Find("#es-item-title").Change("Dinner");
        cut.Find("[data-testid='eventsheet-timeline-form']").Submit();
        cut.Find("[data-testid='eventsheet-finalize-btn']").Click();

        service.Received(1).CreateTimelineItemAsync(
            SampleReservationId,
            Arg.Is<UpsertTimelineItemRequest>(r => r.Title == "Dinner"),
            Arg.Any<CancellationToken>());
        service.Received(1).SetFinalizedStateAsync(SampleReservationId, true, Arg.Any<CancellationToken>());

        cut.Find("[data-testid='eventsheet-state-badge']").TextContent.Should().Contain("Finalized");
        cut.Find("[data-testid='eventsheet-status-banner']").Should().NotBeNull();
    }

    [Fact]
    public void ReadOnlyAndArchivedSheets_HideEditControlsAndRenderRespectiveNotices()
    {
        var readOnlyService = Substitute.For<IEventSheetService>();
        readOnlyService.GetVenueSheetByReservationAsync(SampleReservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(CreateDetail(EventSheetStates.Draft, canEdit: false)));
        Services.AddSingleton(readOnlyService);

        var readOnlyCut = RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, SampleReservationId));
        readOnlyCut.Find("[data-testid='eventsheet-readonly-notice']").Should().NotBeNull();
        readOnlyCut.FindAll("[data-testid='eventsheet-finalize-btn']").Should().BeEmpty();
        readOnlyCut.FindAll("[data-testid='eventsheet-timeline-form']").Should().BeEmpty();

        using var archivedCtx = new TestContext();
        var archivedService = Substitute.For<IEventSheetService>();
        archivedService.GetVenueSheetByReservationAsync(SampleReservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Ok(CreateDetail(EventSheetStates.Archived, canEdit: false)));
        archivedCtx.Services.AddSingleton(archivedService);

        var archivedCut = archivedCtx.RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, SampleReservationId));
        archivedCut.Find("[data-testid='eventsheet-archived-notice']").Should().NotBeNull();
        archivedCut.FindAll("[data-testid='eventsheet-finalize-btn']").Should().BeEmpty();
        archivedCut.FindAll("[data-testid='eventsheet-timeline-form']").Should().BeEmpty();
    }

    [Fact]
    public void ServiceFailureOnLoad_RendersErrorAlertWithoutThrowing()
    {
        var service = Substitute.For<IEventSheetService>();
        service.GetVenueSheetByReservationAsync(SampleReservationId, Arg.Any<CancellationToken>())
            .Returns(EventSheetResult.Fail<EventSheetDetailDto>(403, "Forbidden venue access."));
        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminEventSheet>(p => p.Add(c => c.ReservationId, SampleReservationId));

        var alert = cut.Find("[data-testid='eventsheet-error-banner']");
        alert.GetAttribute("role").Should().Be("alert");
        alert.TextContent.Should().Contain("Forbidden venue access.");
    }

    [Fact]
    public void VenueAdminPipeline_RendersEventSheetLinkForConfirmedBookingsAndHidesForPendingDeposit()
    {
        var heldId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);

        var pipelineService = Substitute.For<IPipelineService>();
        pipelineService.GetLeadsAsync(null, Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok<IReadOnlyList<AdminLeadResponse>>([]));
        pipelineService.GetReservationsAsync(null, Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok<IReadOnlyList<AdminReservationResponse>>(
            [
                new AdminReservationResponse(heldId, Guid.NewGuid(), null, "Couple A", "a@test.local", new DateOnly(2026, 10, 10), [], null, "Gold", [], ReservationStatuses.DateHeld, 500000, 100000, null, now),
                new AdminReservationResponse(pendingId, Guid.NewGuid(), null, "Couple B", "b@test.local", new DateOnly(2026, 10, 17), [], null, "Silver", [], ReservationStatuses.PendingDeposit, 400000, 0, null, now)
            ]));
        Services.AddSingleton(pipelineService);

        var cut = RenderComponent<VenueAdminPipeline>();

        var heldLink = cut.Find($"[data-testid='booking-event-sheet-link-{heldId}']");
        heldLink.GetAttribute("href").Should().Be($"/admin/bookings/{heldId}/event-sheet");
        cut.FindAll($"[data-testid='booking-event-sheet-link-{pendingId}']").Should().BeEmpty();
    }

    private static EventSheetDetailDto CreateDetail(
        string state,
        bool canEdit,
        int? chairsCount = 150,
        int? finalGuestCount = 150,
        bool chairsBelow = false,
        IReadOnlyList<EventSheetTimelineItemDto>? items = null) =>
        new(
            Id: Guid.NewGuid(),
            ReservationId: SampleReservationId,
            TenantId: SampleTenantId,
            State: state,
            EventDate: new DateOnly(2026, 10, 10),
            RentalStartLocal: new TimeOnly(10, 0),
            RentalEndLocal: new TimeOnly(22, 0),
            VenueTimeZoneId: "America/Chicago",
            PackageNameSnapshot: "Grand Ballroom",
            CustomerName: "Elena & Marco",
            BookedGuestCount: 140,
            FinalGuestCount: finalGuestCount,
            FinalGuestCountUpdatedByLabel: "Venue Manager",
            FinalGuestCountUpdatedAtUtc: new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            AllDayNotes: null,
            LayoutNotes: null,
            TablesCount: 15,
            TablesType: "60-inch round",
            ChairsCount: chairsCount,
            HeadTableStageNotes: null,
            ChairsBelowFinalGuestCount: chairsBelow,
            PrimaryDiagram: null,
            AdditionalDiagrams: [],
            AppliedTemplateId: null,
            AppliedTemplateNameSnapshot: null,
            CanEdit: canEdit,
            FinalizedAtUtc: null,
            ArchivedAtUtc: string.Equals(state, EventSheetStates.Archived, StringComparison.Ordinal) ? new DateTimeOffset(2026, 9, 2, 12, 0, 0, TimeSpan.Zero) : null,
            ArchivedReason: string.Equals(state, EventSheetStates.Archived, StringComparison.Ordinal) ? "Booking cancelled" : null,
            CreatedAtUtc: new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            UpdatedAtUtc: new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero),
            TimelineItems: items ?? [],
            Contacts: [],
            VendorEntries: []);

    private static EventSheetTimelineItemDto CreateItem(
        Guid id,
        TimeOnly start,
        int durationMinutes,
        string title,
        string category,
        int sortOrder) =>
        new(
            Id: id,
            DayOffset: 0,
            StartTimeLocal: start,
            EndTimeLocal: start.AddMinutes(durationMinutes),
            DurationMinutes: durationMinutes,
            Title: title,
            TitleLocalizationKey: null,
            Category: category,
            OwnerType: TimelineOwnerTypes.Venue,
            OwnerVendorEntryId: null,
            OwnerLabel: null,
            Location: "Main Hall",
            Notes: null,
            Visibility: TimelineVisibilities.Shared,
            IsExclusive: false,
            SortOrder: sortOrder,
            Source: TimelineItemSources.Manual,
            LinkedVendorEntryId: null,
            LinkedVendorTimeRole: null,
            UpdatedAtUtc: new DateTimeOffset(2026, 9, 1, 12, 0, 0, TimeSpan.Zero));
}
