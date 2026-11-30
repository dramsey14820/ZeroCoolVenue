using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ZeroCoolVenue.Shared.UI.Features.Calendar;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;

public sealed class GoogleCalendarProvider : ICalendarProvider
{
    public const string HttpClientName = "GoogleCalendar";

    private readonly HttpClient _httpClient;
    private readonly string _calendarId;
    private readonly string _accessToken;

    public GoogleCalendarProvider(
        HttpClient httpClient,
        string calendarId,
        string accessToken)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(calendarId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        _httpClient = httpClient;
        _calendarId = calendarId.Trim();
        _accessToken = accessToken.Trim();
    }

    public string ProviderName => CalendarProviders.GoogleCalendar;

    public async Task<IReadOnlyList<CalendarBusySlot>> GetBusySlotsAsync(
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "freeBusy");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        request.Content = JsonContent.Create(new
        {
            timeMin = rangeStartUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            timeMax = rangeEndUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            items = new[] { new { id = _calendarId } }
        });

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        var busySlots = new List<CalendarBusySlot>();
        if (doc.RootElement.TryGetProperty("calendars", out var calendarsEl)
            && calendarsEl.TryGetProperty(_calendarId, out var calEl)
            && calEl.TryGetProperty("busy", out var busyEl)
            && busyEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in busyEl.EnumerateArray())
            {
                if (item.TryGetProperty("start", out var startProp)
                    && item.TryGetProperty("end", out var endProp)
                    && DateTimeOffset.TryParse(startProp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var startUtc)
                    && DateTimeOffset.TryParse(endProp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var endUtc))
                {
                    busySlots.Add(new CalendarBusySlot(startUtc.ToUniversalTime(), endUtc.ToUniversalTime(), "Google Calendar Busy"));
                }
            }
        }

        return busySlots;
    }

    public async Task<CalendarSyncEventResponse> CreateEventAsync(
        CalendarEventRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var escapedCalendarId = Uri.EscapeDataString(_calendarId);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"calendars/{escapedCalendarId}/events");
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);

        var attendees = !string.IsNullOrWhiteSpace(request.AttendeeEmail)
            ? new[] { new { email = request.AttendeeEmail.Trim(), displayName = request.AttendeeName } }
            : [];

        httpRequest.Content = JsonContent.Create(new
        {
            summary = request.Title,
            description = request.Description,
            location = request.Location,
            start = new
            {
                dateTime = request.StartUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                timeZone = request.TimeZoneId
            },
            end = new
            {
                dateTime = request.EndUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                timeZone = request.TimeZoneId
            },
            attendees
        });

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return new CalendarSyncEventResponse(
                ProviderName,
                Synced: false,
                ExternalEventId: null,
                ErrorMessage: $"Google Calendar API returned HTTP {(int)response.StatusCode}.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var eventId = doc.RootElement.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;

        return new CalendarSyncEventResponse(ProviderName, Synced: !string.IsNullOrWhiteSpace(eventId), ExternalEventId: eventId);
    }

    public async Task<bool> DeleteEventAsync(
        string externalEventId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(externalEventId))
        {
            return false;
        }

        var escapedCalendarId = Uri.EscapeDataString(_calendarId);
        var escapedEventId = Uri.EscapeDataString(externalEventId.Trim());
        using var httpRequest = new HttpRequestMessage(HttpMethod.Delete, $"calendars/{escapedCalendarId}/events/{escapedEventId}");
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
        return response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.NotFound;
    }
}
