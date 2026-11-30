using System.Collections.Concurrent;
using ZeroCoolVenue.Shared.UI.Features.Calendar;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;

public sealed class StubCalendarStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, CalendarBusySlot>> _busyByCalendar =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, CalendarEventRequest>> _eventsByCalendar =
        new(StringComparer.OrdinalIgnoreCase);

    public void AddBusySlot(string calendarId, CalendarBusySlot slot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(calendarId);
        ArgumentNullException.ThrowIfNull(slot);

        var calendarSlots = _busyByCalendar.GetOrAdd(
            calendarId.Trim(),
            _ => new ConcurrentDictionary<string, CalendarBusySlot>(StringComparer.Ordinal));
        calendarSlots[$"busy-{Guid.NewGuid():N}"] = slot;
    }

    public IReadOnlyList<CalendarBusySlot> GetBusySlots(string calendarId, DateTimeOffset rangeStartUtc, DateTimeOffset rangeEndUtc)
    {
        var key = NormalizeCalendarId(calendarId);
        var results = new List<CalendarBusySlot>();

        if (_busyByCalendar.TryGetValue(key, out var manualBusy))
        {
            results.AddRange(manualBusy.Values.Where(s => s.StartUtc < rangeEndUtc && s.EndUtc > rangeStartUtc));
        }

        if (_eventsByCalendar.TryGetValue(key, out var syncedEvents))
        {
            results.AddRange(syncedEvents.Values
                .Where(e => e.StartUtc < rangeEndUtc && e.EndUtc > rangeStartUtc)
                .Select(e => new CalendarBusySlot(e.StartUtc, e.EndUtc, e.Title)));
        }

        return results;
    }

    public string AddEvent(string calendarId, CalendarEventRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var key = NormalizeCalendarId(calendarId);
        var eventId = $"stub-cal-{Guid.NewGuid():N}";
        var events = _eventsByCalendar.GetOrAdd(
            key,
            _ => new ConcurrentDictionary<string, CalendarEventRequest>(StringComparer.Ordinal));
        events[eventId] = request;
        return eventId;
    }

    public bool RemoveEvent(string calendarId, string externalEventId)
    {
        if (string.IsNullOrWhiteSpace(externalEventId))
        {
            return false;
        }

        var key = NormalizeCalendarId(calendarId);
        return _eventsByCalendar.TryGetValue(key, out var events)
               && events.TryRemove(externalEventId.Trim(), out _);
    }

    public bool HasEvent(string calendarId, string externalEventId)
    {
        if (string.IsNullOrWhiteSpace(externalEventId))
        {
            return false;
        }

        var key = NormalizeCalendarId(calendarId);
        return _eventsByCalendar.TryGetValue(key, out var events)
               && events.ContainsKey(externalEventId.Trim());
    }

    private static string NormalizeCalendarId(string? calendarId) =>
        string.IsNullOrWhiteSpace(calendarId) ? "default" : calendarId.Trim();
}

public sealed partial class StubCalendarProvider : ICalendarProvider
{
    private readonly StubCalendarStore _store;
    private readonly string _calendarId;
    private readonly ILogger<StubCalendarProvider> _logger;

    public StubCalendarProvider(
        StubCalendarStore store,
        string? calendarId,
        ILogger<StubCalendarProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);

        _store = store;
        _calendarId = string.IsNullOrWhiteSpace(calendarId) ? "default" : calendarId.Trim();
        _logger = logger;
    }

    public string ProviderName => CalendarProviders.Stub;

    public Task<IReadOnlyList<CalendarBusySlot>> GetBusySlotsAsync(
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var slots = _store.GetBusySlots(_calendarId, rangeStartUtc.ToUniversalTime(), rangeEndUtc.ToUniversalTime());
        return Task.FromResult(slots);
    }

    public Task<CalendarSyncEventResponse> CreateEventAsync(
        CalendarEventRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var externalId = _store.AddEvent(_calendarId, request);
        LogStubEventCreated(_logger, _calendarId, externalId, request.StartUtc);
        return Task.FromResult(new CalendarSyncEventResponse(ProviderName, true, externalId));
    }

    public Task<bool> DeleteEventAsync(
        string externalEventId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var removed = _store.RemoveEvent(_calendarId, externalEventId);
        return Task.FromResult(removed);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "StubCalendarProvider created event {ExternalEventId} on calendar {CalendarId} for {StartUtc}")]
    private static partial void LogStubEventCreated(ILogger logger, string calendarId, string externalEventId, DateTimeOffset startUtc);
}
