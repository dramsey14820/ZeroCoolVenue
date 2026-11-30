namespace ZeroCoolVenue.Shared.UI.Features.Calendar;

public static class CalendarProviders
{
    public const string Stub = "Stub";
    public const string GoogleCalendar = "GoogleCalendar";
    public const string MicrosoftGraph = "MicrosoftGraph";
}

public sealed record CalendarBusySlot(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string? Summary = null);

public sealed record CalendarEventRequest(
    string Title,
    string Description,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string TimeZoneId,
    string? Location = null,
    string? AttendeeEmail = null,
    string? AttendeeName = null);

public sealed record CalendarConfigResponse(
    string Provider,
    string? CalendarId,
    bool SyncBusySlots,
    bool SyncConfirmedTours,
    bool HasAccessToken);

public sealed record UpdateCalendarConfigRequest(
    string Provider,
    string? CalendarId,
    bool SyncBusySlots,
    bool SyncConfirmedTours,
    string? AccessToken);

public sealed record CalendarSyncEventResponse(
    string Provider,
    bool Synced,
    string? ExternalEventId = null,
    string? ErrorMessage = null);

public sealed record CalendarTestConnectionResponse(
    string Provider,
    bool Succeeded,
    int BusySlotCount,
    string? ErrorMessage,
    DateTimeOffset TestedAtUtc);

public sealed record CalendarResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static CalendarResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static CalendarResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static CalendarResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static CalendarResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record CalendarResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ICalendarSyncService
{
    Task<CalendarResult<CalendarConfigResponse>> GetConfigAsync(CancellationToken cancellationToken = default);
    Task<CalendarResult<CalendarConfigResponse>> UpdateConfigAsync(UpdateCalendarConfigRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CalendarBusySlot>> GetBusySlotsAsync(DateTimeOffset rangeStartUtc, DateTimeOffset rangeEndUtc, CancellationToken cancellationToken = default);
    Task<CalendarSyncEventResponse> SyncTourBookedAsync(CalendarEventRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteSyncedEventAsync(string externalEventId, CancellationToken cancellationToken = default);
    Task<CalendarResult<CalendarTestConnectionResponse>> TestConnectionAsync(CancellationToken cancellationToken = default);
}
