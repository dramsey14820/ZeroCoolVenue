namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public sealed record EventSheetDiagramDto(
    Guid MediaId,
    string PublicUrl,
    string? Caption,
    bool IsPrimary);

public sealed record EventSheetTimelineItemDto(
    Guid Id,
    int DayOffset,
    TimeOnly StartTimeLocal,
    TimeOnly EndTimeLocal,
    int DurationMinutes,
    string Title,
    string? TitleLocalizationKey,
    string Category,
    string OwnerType,
    Guid? OwnerVendorEntryId,
    string? OwnerLabel,
    string? Location,
    string? Notes,
    string Visibility,
    bool IsExclusive,
    int SortOrder,
    string Source,
    Guid? LinkedVendorEntryId,
    string? LinkedVendorTimeRole,
    DateTimeOffset UpdatedAtUtc);

public sealed record EventSheetContactDto(
    Guid Id,
    string OwnerType,
    string RoleLabel,
    string Name,
    string? Phone,
    string? Email,
    string Visibility,
    int SortOrder);

public sealed record EventSheetVendorEntrySummaryDto(
    Guid Id,
    Guid? ReservationVendorLegId,
    string VendorNameSnapshot,
    string CategorySnapshot,
    string? OfferingNameSnapshot,
    string? LegStatusSnapshot,
    bool IsDeparted,
    TimeOnly? ArrivalLocal,
    TimeOnly? SetupReadyLocal,
    TimeOnly? TeardownStartLocal,
    TimeOnly? DepartureLocal,
    string? LoadInNotes,
    string? DayOfContactName = null,
    string? DayOfContactPhone = null,
    string? DayOfContactEmail = null,
    string ContactVisibility = SheetContactVisibilities.AllParticipants,
    int ArrivalDayOffset = 0,
    int SetupReadyDayOffset = 0,
    int TeardownStartDayOffset = 0,
    int DepartureDayOffset = 0);

public sealed record EventSheetDetailDto(
    Guid Id,
    Guid ReservationId,
    Guid TenantId,
    string State,
    DateOnly EventDate,
    TimeOnly RentalStartLocal,
    TimeOnly RentalEndLocal,
    string VenueTimeZoneId,
    string PackageNameSnapshot,
    string CustomerName,
    int? BookedGuestCount,
    int? FinalGuestCount,
    string? FinalGuestCountUpdatedByLabel,
    DateTimeOffset? FinalGuestCountUpdatedAtUtc,
    string? AllDayNotes,
    string? LayoutNotes,
    int? TablesCount,
    string? TablesType,
    int? ChairsCount,
    string? HeadTableStageNotes,
    bool ChairsBelowFinalGuestCount,
    EventSheetDiagramDto? PrimaryDiagram,
    IReadOnlyList<EventSheetDiagramDto> AdditionalDiagrams,
    Guid? AppliedTemplateId,
    string? AppliedTemplateNameSnapshot,
    bool CanEdit,
    DateTimeOffset? FinalizedAtUtc,
    DateTimeOffset? ArchivedAtUtc,
    string? ArchivedReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<EventSheetTimelineItemDto> TimelineItems,
    IReadOnlyList<EventSheetContactDto> Contacts,
    IReadOnlyList<EventSheetVendorEntrySummaryDto> VendorEntries,
    IReadOnlyList<EventSheetConflictWarningDto>? Warnings = null);

public sealed record UpdateEventSheetHeaderRequest(
    TimeOnly RentalStartLocal,
    TimeOnly RentalEndLocal,
    string? AllDayNotes);

public sealed record UpdateEventSheetLayoutRequest(
    string? LayoutNotes,
    int? TablesCount,
    string? TablesType,
    int? ChairsCount,
    string? HeadTableStageNotes,
    string? PrimaryDiagramCaption);

public sealed record UpdateEventSheetFinalGuestCountRequest(
    int FinalGuestCount,
    string? Reason = null);

public sealed record UpsertTimelineItemRequest(
    int DayOffset,
    TimeOnly StartTimeLocal,
    int DurationMinutes,
    string Title,
    string Category,
    string OwnerType,
    Guid? OwnerVendorEntryId,
    string? OwnerLabel,
    string? Location,
    string? Notes,
    string Visibility,
    bool IsExclusive);

public sealed record ReorderTimelineItemRequest(string Direction);

public sealed record UpsertSheetContactRequest(
    string OwnerType,
    string RoleLabel,
    string Name,
    string? Phone,
    string? Email,
    string Visibility,
    int SortOrder);

public sealed record UploadSheetDiagramRequest(
    string FileName,
    string ContentType,
    long FileSizeBytes,
    string? Caption,
    bool IsPrimary = true);

public interface IEventSheetService
{
    Task<EventSheetResult<EventSheetDetailDto>> GetVenueSheetByReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> UpdateHeaderAsync(
        Guid reservationId,
        UpdateEventSheetHeaderRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> UpdateLayoutAsync(
        Guid reservationId,
        UpdateEventSheetLayoutRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> UpdateFinalGuestCountAsync(
        Guid reservationId,
        UpdateEventSheetFinalGuestCountRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTimelineItemDto>> CreateTimelineItemAsync(
        Guid reservationId,
        UpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTimelineItemDto>> UpdateTimelineItemAsync(
        Guid reservationId,
        Guid itemId,
        UpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTimelineItemDto>> DuplicateTimelineItemAsync(
        Guid reservationId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> ReorderTimelineItemAsync(
        Guid reservationId,
        Guid itemId,
        ReorderTimelineItemRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteTimelineItemAsync(
        Guid reservationId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetContactDto>> UpsertContactAsync(
        Guid reservationId,
        Guid? contactId,
        UpsertSheetContactRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteContactAsync(
        Guid reservationId,
        Guid contactId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> UploadDiagramAsync(
        Guid reservationId,
        UploadSheetDiagramRequest request,
        Stream content,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> RemoveDiagramAsync(
        Guid reservationId,
        Guid mediaId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> SetFinalizedStateAsync(
        Guid reservationId,
        bool finalized,
        CancellationToken cancellationToken = default);
}
