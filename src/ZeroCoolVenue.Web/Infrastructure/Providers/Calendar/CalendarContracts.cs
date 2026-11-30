using ZeroCoolVenue.Shared.UI.Features.Calendar;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;

public sealed record TenantCalendarConfig(
    string Provider,
    string? CalendarId = null,
    bool SyncBusySlots = true,
    bool SyncConfirmedTours = true,
    string? ProtectedAccessToken = null);

public sealed class CalendarOptions
{
    public const string SectionName = "Calendar";

    public string DefaultProvider { get; set; } = CalendarProviders.Stub;
    public string GoogleCalendarBaseUrl { get; set; } = "https://www.googleapis.com/calendar/v3/";
    public string MicrosoftGraphBaseUrl { get; set; } = "https://graph.microsoft.com/v1.0/";
}

public interface ICalendarProvider
{
    string ProviderName { get; }

    Task<IReadOnlyList<CalendarBusySlot>> GetBusySlotsAsync(
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken = default);

    Task<CalendarSyncEventResponse> CreateEventAsync(
        CalendarEventRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteEventAsync(
        string externalEventId,
        CancellationToken cancellationToken = default);
}

public interface ICalendarProviderFactory
{
    ICalendarProvider CreateProvider(TenantCalendarConfig? tenantConfig);
}
