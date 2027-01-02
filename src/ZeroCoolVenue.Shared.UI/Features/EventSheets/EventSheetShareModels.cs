namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public sealed record ReadOnlyTimelineItemDto(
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
    int SortOrder);

public sealed record ReadOnlyContactDto(
    Guid Id,
    string OwnerType,
    string RoleLabel,
    string Name,
    string? Phone,
    string? Email,
    int SortOrder);

public sealed record ReadOnlyVendorSummaryDto(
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

public sealed record ReadOnlyEventSheetViewDto(
    Guid SheetId,
    string State,
    DateOnly EventDate,
    TimeOnly RentalStartLocal,
    TimeOnly RentalEndLocal,
    string VenueTimeZoneId,
    string PackageNameSnapshot,
    string CustomerName,
    int? FinalGuestCount,
    string? AllDayNotes,
    string? LayoutNotes,
    int? TablesCount,
    string? TablesType,
    int? ChairsCount,
    string? HeadTableStageNotes,
    EventSheetDiagramDto? PrimaryDiagram,
    IReadOnlyList<EventSheetDiagramDto> AdditionalDiagrams,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset LinkExpiresAtUtc,
    IReadOnlyList<ReadOnlyTimelineItemDto> TimelineItems,
    IReadOnlyList<ReadOnlyContactDto> Contacts,
    IReadOnlyList<ReadOnlyVendorSummaryDto> Vendors);

public sealed record ReadOnlyShareLinkSummaryDto(
    Guid Id,
    string? Label,
    string CreatedByRole,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    bool CanRevoke);

public sealed record CreatedReadOnlyShareLinkDto(
    Guid Id,
    string? Label,
    string RawToken,
    string RelativeUrl,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record CreateReadOnlyShareLinkRequest(string? Label = null);

public interface IEventSheetShareService
{
    Task<EventSheetResult<ReadOnlyEventSheetViewDto>> GetReadOnlySheetByTokenAsync(
        string token,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>> GetVenueReadOnlyLinksAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> CreateVenueReadOnlyLinkAsync(
        Guid reservationId,
        CreateReadOnlyShareLinkRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> RevokeVenueReadOnlyLinkAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> RegenerateVenueReadOnlyLinkAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>> GetCoupleReadOnlyLinksAsCustomerAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> CreateCoupleReadOnlyLinkAsCustomerAsync(
        Guid reservationId,
        CreateReadOnlyShareLinkRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> RevokeCoupleReadOnlyLinkAsCustomerAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> RegenerateCoupleReadOnlyLinkAsCustomerAsync(
        Guid reservationId,
        Guid linkId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<IReadOnlyList<ReadOnlyShareLinkSummaryDto>>> GetCoupleReadOnlyLinksByTokenAsync(
        string coupleToken,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> CreateCoupleReadOnlyLinkByTokenAsync(
        string coupleToken,
        CreateReadOnlyShareLinkRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> RevokeCoupleReadOnlyLinkByTokenAsync(
        string coupleToken,
        Guid linkId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<CreatedReadOnlyShareLinkDto>> RegenerateCoupleReadOnlyLinkByTokenAsync(
        string coupleToken,
        Guid linkId,
        CancellationToken cancellationToken = default);
}
