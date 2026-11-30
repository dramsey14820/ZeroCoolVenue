using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ZeroCoolVenue.Shared.UI.Features.Calendar;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;

public sealed class MicrosoftGraphCalendarProvider : ICalendarProvider
{
    public const string HttpClientName = "MicrosoftGraphCalendar";

    private readonly HttpClient _httpClient;
    private readonly string _calendarId;
    private readonly string _accessToken;

    public MicrosoftGraphCalendarProvider(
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

    public string ProviderName => CalendarProviders.MicrosoftGraph;

    public async Task<IReadOnlyList<CalendarBusySlot>> GetBusySlotsAsync(
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken = default)
    {
        var startIso = Uri.EscapeDataString(rangeStartUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        var endIso = Uri.EscapeDataString(rangeEndUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        var baseSegment = BuildUserCalendarSegment();

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{baseSegment}/calendarView?startDateTime={startIso}&endDateTime={endIso}&$select=subject,start,end,showAs,isCancelled");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        request.Headers.Add("Prefer", "outlook.timezone=\"UTC\"");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        var busySlots = new List<CalendarBusySlot>();
        if (doc.RootElement.TryGetProperty("value", out var valueEl) && valueEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in valueEl.EnumerateArray())
            {
                if (item.TryGetProperty("isCancelled", out var cancelledProp) && cancelledProp.ValueKind == JsonValueKind.True)
                {
                    continue;
                }

                if (item.TryGetProperty("showAs", out var showAsProp)
                    && string.Equals(showAsProp.GetString(), "free", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (TryParseGraphDateTime(item, "start", out var startUtc)
                    && TryParseGraphDateTime(item, "end", out var endUtc))
                {
                    var subject = item.TryGetProperty("subject", out var subjectProp) ? subjectProp.GetString() : "Microsoft 365 Busy";
                    busySlots.Add(new CalendarBusySlot(startUtc, endUtc, subject));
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

        var baseSegment = BuildUserCalendarSegment();
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{baseSegment}/events");
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);

        var attendees = !string.IsNullOrWhiteSpace(request.AttendeeEmail)
            ? new[]
            {
                new
                {
                    emailAddress = new { address = request.AttendeeEmail.Trim(), name = request.AttendeeName ?? request.AttendeeEmail.Trim() },
                    type = "required"
                }
            }
            : [];

        httpRequest.Content = JsonContent.Create(new
        {
            subject = request.Title,
            body = new { contentType = "Text", content = request.Description },
            location = new { displayName = request.Location ?? string.Empty },
            start = new
            {
                dateTime = request.StartUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                timeZone = "UTC"
            },
            end = new
            {
                dateTime = request.EndUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                timeZone = "UTC"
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
                ErrorMessage: $"Microsoft Graph API returned HTTP {(int)response.StatusCode}.");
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

        var baseSegment = BuildUserCalendarSegment();
        var escapedEventId = Uri.EscapeDataString(externalEventId.Trim());
        using var httpRequest = new HttpRequestMessage(HttpMethod.Delete, $"{baseSegment}/events/{escapedEventId}");
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
        return response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.NotFound;
    }

    private string BuildUserCalendarSegment() =>
        string.Equals(_calendarId, "me", StringComparison.OrdinalIgnoreCase)
            ? "me"
            : $"users/{Uri.EscapeDataString(_calendarId)}";

    private static bool TryParseGraphDateTime(JsonElement parent, string propertyName, out DateTimeOffset utc)
    {
        utc = default;
        if (!parent.TryGetProperty(propertyName, out var dtObj)
            || !dtObj.TryGetProperty("dateTime", out var dtProp))
        {
            return false;
        }

        var raw = dtProp.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            utc = parsed.ToUniversalTime();
            return true;
        }

        return false;
    }
}
