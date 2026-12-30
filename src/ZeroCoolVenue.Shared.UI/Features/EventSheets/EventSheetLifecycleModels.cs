namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public sealed record EventSheetResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static EventSheetResult Ok(int statusCode = 200) => new(true, statusCode, null);

    public static EventSheetResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);

    public static EventSheetResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);

    public static EventSheetResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record EventSheetResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public sealed record EventSheetSummaryDto(
    Guid Id,
    Guid ReservationId,
    Guid TenantId,
    string State,
    DateOnly EventDate,
    TimeOnly RentalStartLocal,
    TimeOnly RentalEndLocal,
    string VenueTimeZoneId,
    string PackageNameSnapshot,
    int? BookedGuestCount,
    int? FinalGuestCount,
    int VendorEntryCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record EventSheetBackfillResult(
    int ReservationsInspected,
    int SheetsCreated,
    int VendorEntriesCreated,
    int SheetsAlreadyExisted);

public interface IEventSheetLifecycleService
{
    Task<EventSheetResult<EventSheetSummaryDto>> EnsureSheetForReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetSummaryDto>> ArchiveSheetForReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetSummaryDto>> SyncReservationDetailsToSheetAsync(
        Guid reservationId,
        DateOnly? previousEventDate = null,
        string? previousPackageName = null,
        int? previousGuestCount = null,
        string? changeSource = null,
        CancellationToken cancellationToken = default);

    Task<EventSheetBackfillResult> BackfillConfirmedReservationsAsync(
        CancellationToken cancellationToken = default);
}
