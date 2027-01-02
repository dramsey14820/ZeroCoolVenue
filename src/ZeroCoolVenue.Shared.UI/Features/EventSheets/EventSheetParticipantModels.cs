namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public static class CoupleAccessModes
{
    public const string AuthenticatedCustomer = "AuthenticatedCustomer";
    public const string CoupleEditLink = "CoupleEditLink";
}

public sealed record CoupleTimelineItemDto(
    Guid Id,
    int DayOffset,
    TimeOnly StartTimeLocal,
    TimeOnly EndTimeLocal,
    int DurationMinutes,
    string Title,
    string? TitleLocalizationKey,
    string Category,
    string OwnerType,
    string? OwnerLabel,
    string? Location,
    string? Notes,
    bool IsExclusive,
    int SortOrder,
    bool CanEdit,
    DateTimeOffset UpdatedAtUtc);

public sealed record CoupleContactDto(
    Guid Id,
    string OwnerType,
    string RoleLabel,
    string Name,
    string? Phone,
    string? Email,
    string Visibility,
    int SortOrder,
    bool CanEdit);

public sealed record CoupleVendorSummaryDto(
    Guid Id,
    string VendorName,
    string Category,
    string? OfferingName,
    int ArrivalDayOffset,
    TimeOnly? ArrivalLocal,
    int SetupReadyDayOffset,
    TimeOnly? SetupReadyLocal,
    int TeardownStartDayOffset,
    TimeOnly? TeardownStartLocal,
    int DepartureDayOffset,
    TimeOnly? DepartureLocal,
    string? LoadInNotes,
    string? DayOfContactName,
    string? DayOfContactPhone,
    string? DayOfContactEmail);

public sealed record CoupleEventSheetViewDto(
    Guid SheetId,
    Guid ReservationId,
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
    EventSheetDiagramDto? PrimaryDiagram,
    IReadOnlyList<EventSheetDiagramDto> AdditionalDiagrams,
    bool CanEdit,
    string? EditLockedReason,
    string AccessMode,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<CoupleTimelineItemDto> TimelineItems,
    IReadOnlyList<CoupleContactDto> Contacts,
    IReadOnlyList<CoupleVendorSummaryDto> Vendors);

public sealed record CoupleUpsertTimelineItemRequest(
    int DayOffset,
    TimeOnly StartTimeLocal,
    int DurationMinutes,
    string Title,
    string Category,
    string? OwnerLabel,
    string? Location,
    string? Notes,
    bool IsExclusive = false);

public sealed record CoupleUpdateLayoutNotesRequest(
    string? LayoutNotes,
    string? HeadTableStageNotes);

public sealed record CoupleUpsertContactRequest(
    string RoleLabel,
    string Name,
    string? Phone,
    string? Email,
    string Visibility = SheetContactVisibilities.VenueAndCouple,
    int SortOrder = 0);

public sealed record CoupleEditLinkSummaryDto(
    Guid Id,
    string? Label,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    bool IsActive,
    DateTimeOffset CreatedAtUtc);

public sealed record CreatedCoupleEditLinkDto(
    Guid Id,
    string? Label,
    string RawToken,
    string RelativeUrl,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record CreateCoupleEditLinkRequest(string? Label = null);

public sealed record VendorTimelineItemDto(
    Guid Id,
    int DayOffset,
    TimeOnly StartTimeLocal,
    TimeOnly EndTimeLocal,
    int DurationMinutes,
    string Title,
    string? TitleLocalizationKey,
    string Category,
    string OwnerType,
    string? OwnerLabel,
    string? Location,
    string? Notes,
    bool IsExclusive,
    int SortOrder,
    bool IsOwnLinkedItem,
    DateTimeOffset UpdatedAtUtc);

public sealed record VendorContactDto(
    Guid Id,
    string OwnerType,
    string RoleLabel,
    string Name,
    string? Phone,
    string? Email,
    string Visibility,
    int SortOrder);

public sealed record VendorOwnEntryDto(
    Guid Id,
    Guid ReservationVendorLegId,
    string VendorName,
    string Category,
    string? OfferingName,
    string? LegStatus,
    int ArrivalDayOffset,
    TimeOnly? ArrivalLocal,
    int SetupReadyDayOffset,
    TimeOnly? SetupReadyLocal,
    int TeardownStartDayOffset,
    TimeOnly? TeardownStartLocal,
    int DepartureDayOffset,
    TimeOnly? DepartureLocal,
    string? LoadInNotes,
    string? DayOfContactName,
    string? DayOfContactPhone,
    string? DayOfContactEmail,
    string ContactVisibility);

public sealed record VendorEventSheetViewDto(
    Guid SheetId,
    Guid ReservationId,
    string State,
    DateOnly EventDate,
    TimeOnly RentalStartLocal,
    TimeOnly RentalEndLocal,
    string VenueTimeZoneId,
    string PackageNameSnapshot,
    int? FinalGuestCount,
    string? AllDayNotes,
    string? LayoutNotes,
    int? TablesCount,
    string? TablesType,
    int? ChairsCount,
    string? HeadTableStageNotes,
    EventSheetDiagramDto? PrimaryDiagram,
    IReadOnlyList<EventSheetDiagramDto> AdditionalDiagrams,
    bool CanEditOwnEntries,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<VendorTimelineItemDto> TimelineItems,
    IReadOnlyList<VendorContactDto> Contacts,
    IReadOnlyList<VendorOwnEntryDto> OwnVendorEntries);

public sealed record VendorUpdateOwnEntryRequest(
    int ArrivalDayOffset = 0,
    TimeOnly? ArrivalLocal = null,
    int SetupReadyDayOffset = 0,
    TimeOnly? SetupReadyLocal = null,
    int TeardownStartDayOffset = 0,
    TimeOnly? TeardownStartLocal = null,
    int DepartureDayOffset = 0,
    TimeOnly? DepartureLocal = null,
    string? LoadInNotes = null,
    string? DayOfContactName = null,
    string? DayOfContactPhone = null,
    string? DayOfContactEmail = null,
    string ContactVisibility = SheetContactVisibilities.AllParticipants);

public interface IEventSheetCoupleService
{
    Task<EventSheetResult<CoupleEventSheetViewDto>> GetAsCustomerAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleTimelineItemDto>> CreateTimelineItemAsCustomerAsync(
        Guid reservationId,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleTimelineItemDto>> UpdateTimelineItemAsCustomerAsync(
        Guid reservationId,
        Guid itemId,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteTimelineItemAsCustomerAsync(
        Guid reservationId,
        Guid itemId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateLayoutNotesAsCustomerAsync(
        Guid reservationId,
        CoupleUpdateLayoutNotesRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateFinalGuestCountAsCustomerAsync(
        Guid reservationId,
        UpdateEventSheetFinalGuestCountRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleContactDto>> UpsertContactAsCustomerAsync(
        Guid reservationId,
        Guid? contactId,
        CoupleUpsertContactRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteContactAsCustomerAsync(
        Guid reservationId,
        Guid contactId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleEventSheetViewDto>> GetByTokenAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleTimelineItemDto>> CreateTimelineItemByTokenAsync(
        string token,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleTimelineItemDto>> UpdateTimelineItemByTokenAsync(
        string token,
        Guid itemId,
        CoupleUpsertTimelineItemRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteTimelineItemByTokenAsync(
        string token,
        Guid itemId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateLayoutNotesByTokenAsync(
        string token,
        CoupleUpdateLayoutNotesRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleEventSheetViewDto>> UpdateFinalGuestCountByTokenAsync(
        string token,
        UpdateEventSheetFinalGuestCountRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CoupleContactDto>> UpsertContactByTokenAsync(
        string token,
        Guid? contactId,
        CoupleUpsertContactRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteContactByTokenAsync(
        string token,
        Guid contactId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<IReadOnlyList<CoupleEditLinkSummaryDto>>> GetCoupleEditLinksAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CreatedCoupleEditLinkDto>> CreateCoupleEditLinkAsync(
        Guid reservationId,
        CreateCoupleEditLinkRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> RevokeCoupleEditLinkAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default);
}

public interface IEventSheetVendorViewService
{
    Task<EventSheetResult<VendorEventSheetViewDto>> GetVendorSheetAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<VendorOwnEntryDto>> UpdateOwnVendorEntryAsync(
        Guid reservationId,
        Guid vendorEntryId,
        VendorUpdateOwnEntryRequest request,
        CancellationToken cancellationToken = default);
}
