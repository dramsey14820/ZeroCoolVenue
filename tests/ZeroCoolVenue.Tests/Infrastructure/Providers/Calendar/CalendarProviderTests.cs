using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;

namespace ZeroCoolVenue.Tests.Infrastructure.Providers.Calendar;

public sealed class CalendarProviderTests
{
    [Fact]
    public async Task GoogleCalendarProvider_ParsesFreeBusyCreatesAndDeletesEvents()
    {
        // Arrange
        var requests = new List<HttpRequestMessage>();
        using var handler = new DelegateHttpMessageHandler(req =>
        {
            requests.Add(req);
            if (req.Method == HttpMethod.Post && req.RequestUri!.PathAndQuery.EndsWith("/freeBusy", StringComparison.Ordinal))
            {
                return JsonResponse("""
                {
                  "calendars": {
                    "oasis@group.calendar.google.com": {
                      "busy": [
                        { "start": "2026-12-04T17:00:00Z", "end": "2026-12-04T18:00:00Z" }
                      ]
                    }
                  }
                }
                """);
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.PathAndQuery.Contains("/events", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "id": "gcal-evt-9001" }""");
            }

            if (req.Method == HttpMethod.Delete && req.RequestUri!.PathAndQuery.EndsWith("/gcal-evt-9001", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://www.googleapis.com/calendar/v3/")
        };

        var provider = new GoogleCalendarProvider(httpClient, "oasis@group.calendar.google.com", "google-secret-token");

        // Act
        var busy = await provider.GetBusySlotsAsync(
            new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));

        var created = await provider.CreateEventAsync(new CalendarEventRequest(
            Title: "Private Tour: Alex",
            Description: "Ballroom walkthrough",
            StartUtc: new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero),
            EndUtc: new DateTimeOffset(2026, 12, 4, 19, 0, 0, TimeSpan.Zero),
            TimeZoneId: "America/Chicago",
            Location: "6009 Northwest Expy",
            AttendeeEmail: "alex@example.com",
            AttendeeName: "Alex"));

        var deleted = await provider.DeleteEventAsync("gcal-evt-9001");

        // Assert
        busy.Should().HaveCount(1);
        busy[0].StartUtc.Should().Be(new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero));
        busy[0].EndUtc.Should().Be(new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero));
        created.Synced.Should().BeTrue();
        created.ExternalEventId.Should().Be("gcal-evt-9001");
        deleted.Should().BeTrue();
        requests.Should().OnlyContain(r => r.Headers.Authorization != null
                                           && r.Headers.Authorization.Scheme == "Bearer"
                                           && r.Headers.Authorization.Parameter == "google-secret-token");
    }

    [Fact]
    public async Task MicrosoftGraphCalendarProvider_ParsesCalendarViewCreatesAndDeletesEvents()
    {
        // Arrange
        var requests = new List<HttpRequestMessage>();
        using var handler = new DelegateHttpMessageHandler(req =>
        {
            requests.Add(req);
            if (req.Method == HttpMethod.Get && req.RequestUri!.PathAndQuery.Contains("/calendarView?", StringComparison.Ordinal))
            {
                return JsonResponse("""
                {
                  "value": [
                    {
                      "subject": "Booked Wedding",
                      "showAs": "busy",
                      "isCancelled": false,
                      "start": { "dateTime": "2026-12-04T17:00:00.0000000", "timeZone": "UTC" },
                      "end": { "dateTime": "2026-12-04T18:30:00.0000000", "timeZone": "UTC" }
                    },
                    {
                      "subject": "Free Reminder",
                      "showAs": "free",
                      "isCancelled": false,
                      "start": { "dateTime": "2026-12-04T19:00:00.0000000", "timeZone": "UTC" },
                      "end": { "dateTime": "2026-12-04T20:00:00.0000000", "timeZone": "UTC" }
                    }
                  ]
                }
                """);
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.PathAndQuery.EndsWith("/events", StringComparison.Ordinal))
            {
                return JsonResponse("""{ "id": "msgraph-evt-42" }""");
            }

            if (req.Method == HttpMethod.Delete && req.RequestUri!.PathAndQuery.EndsWith("/msgraph-evt-42", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://graph.microsoft.com/v1.0/")
        };

        var provider = new MicrosoftGraphCalendarProvider(httpClient, "events@oasisgrandhall.com", "graph-secret-token");

        // Act
        var busy = await provider.GetBusySlotsAsync(
            new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));

        var created = await provider.CreateEventAsync(new CalendarEventRequest(
            Title: "Private Tour: Sam",
            Description: "Courtyard walkthrough",
            StartUtc: new DateTimeOffset(2026, 12, 4, 19, 0, 0, TimeSpan.Zero),
            EndUtc: new DateTimeOffset(2026, 12, 4, 20, 0, 0, TimeSpan.Zero),
            TimeZoneId: "America/Chicago"));

        var deleted = await provider.DeleteEventAsync("msgraph-evt-42");

        // Assert
        busy.Should().HaveCount(1);
        busy[0].Summary.Should().Be("Booked Wedding");
        busy[0].StartUtc.Should().Be(new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero));
        created.Synced.Should().BeTrue();
        created.ExternalEventId.Should().Be("msgraph-evt-42");
        deleted.Should().BeTrue();
        requests.Should().OnlyContain(r => r.Headers.Authorization != null
                                           && r.Headers.Authorization.Scheme == "Bearer"
                                           && r.Headers.Authorization.Parameter == "graph-secret-token");
    }

    [Fact]
    public void CalendarProviderFactory_ResolvesProvidersAndThrowsWhenExternalCredentialsMissing()
    {
        // Arrange
        var httpClientFactory = Substitute.For<IHttpClientFactory>();
        using var googleClient = new HttpClient { BaseAddress = new Uri("https://www.googleapis.com/calendar/v3/") };
        using var graphClient = new HttpClient { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") };
        httpClientFactory.CreateClient(GoogleCalendarProvider.HttpClientName).Returns(googleClient);
        httpClientFactory.CreateClient(MicrosoftGraphCalendarProvider.HttpClientName).Returns(graphClient);

        var dpProvider = new EphemeralDataProtectionProvider();
        var protector = dpProvider.CreateProtector(CalendarProviderFactory.SecretProtectorPurpose);
        var protectedToken = protector.Protect("valid-oauth-token");

        var factory = new CalendarProviderFactory(
            httpClientFactory,
            new StubCalendarStore(),
            Options.Create(new CalendarOptions()),
            dpProvider,
            NullLoggerFactory.Instance);

        // Act & Assert
        factory.CreateProvider(null).Should().BeOfType<StubCalendarProvider>();
        factory.CreateProvider(new TenantCalendarConfig(CalendarProviders.GoogleCalendar, "primary", true, true, protectedToken))
            .Should().BeOfType<GoogleCalendarProvider>();
        factory.CreateProvider(new TenantCalendarConfig(CalendarProviders.MicrosoftGraph, "events@venue.com", true, true, protectedToken))
            .Should().BeOfType<MicrosoftGraphCalendarProvider>();

        var missingTokenAction = () => factory.CreateProvider(new TenantCalendarConfig(CalendarProviders.GoogleCalendar, "primary", true, true, null));
        missingTokenAction.Should().Throw<InvalidOperationException>();
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
