using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Calendar;

namespace ZeroCoolVenue.Tests.Features.Calendar;

public sealed class VenueAdminCalendarTests : TestContext
{
    [Fact]
    public void VenueAdminCalendar_WhenConfigured_RendersProviderBadgeSavedIndicatorAndTestButton()
    {
        // Arrange
        var calendarService = Substitute.For<ICalendarSyncService>();
        calendarService.GetConfigAsync(Arg.Any<CancellationToken>())
            .Returns(CalendarResult.Ok(new CalendarConfigResponse(
                Provider: CalendarProviders.GoogleCalendar,
                CalendarId: "oasis@group.calendar.google.com",
                SyncBusySlots: true,
                SyncConfirmedTours: true,
                HasAccessToken: true)));

        Services.AddSingleton(calendarService);

        // Act
        var cut = RenderComponent<VenueAdminCalendar>();

        // Assert
        cut.Markup.Should().Contain(CalendarProviders.GoogleCalendar);
        cut.Markup.Should().Contain("oasis@group.calendar.google.com");
        cut.Markup.Should().Contain("Saved");
        cut.Markup.Should().Contain("Test Calendar Connection");
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-calendar-hero']").Should().NotBeNull();
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(11);
        cut.Find("button.btn-luxury[type='submit']").TextContent.Should().Contain("Save Calendar Settings");
        cut.Find("button.btn-luxury.btn-luxury--outline[type='submit']").TextContent.Should().Contain("Test Calendar Connection");
    }
}
