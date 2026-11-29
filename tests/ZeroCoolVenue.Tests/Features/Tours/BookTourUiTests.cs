using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Tours;

namespace ZeroCoolVenue.Tests.Features.Tours;

public sealed class BookTourUiTests : TestContext
{
    [Fact]
    public void BookTour_WhenSlotsAvailable_RendersSlotsAndBookingForm()
    {
        // Arrange
        var tourService = Substitute.For<ITourBookingService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();

        var daySlots = new TourDaySlotsResponse(
            Date: new DateOnly(2026, 12, 4),
            TimeZoneId: "America/Chicago",
            SlotDurationMinutes: 60,
            MinLeadHours: 48,
            IsClosedDay: false,
            Slots:
            [
                new TourSlotResponse(
                    new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero),
                    "11:00 AM",
                    "12:00 PM",
                    true),
                new TourSlotResponse(
                    new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 12, 4, 19, 0, 0, TimeSpan.Zero),
                    "12:00 PM",
                    "1:00 PM",
                    false,
                    TourSlotUnavailableReasons.AlreadyBooked)
            ]);

        tourService.GetAvailableSlotsAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(TourResult.Ok(daySlots));
        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(tourService);
        Services.AddSingleton(storefrontService);
        Services.AddSingleton(TimeProvider.System);

        // Act
        var cut = RenderComponent<BookTour>();

        // Assert
        cut.Markup.Should().Contain("Book a Private Tour");
        cut.Markup.Should().Contain("11:00 AM");
        cut.Markup.Should().Contain("12:00 PM");
        cut.Markup.Should().Contain("Booked");
        cut.Markup.Should().Contain("Confirm Private Tour");
    }

    [Fact]
    public void VenueAdminTours_WhenConfirmedBookingReturned_RendersGuestTimeStatusAndCancelButton()
    {
        // Arrange
        var tourService = Substitute.For<ITourBookingService>();
        IReadOnlyList<AdminTourBookingResponse> bookings =
        [
            new AdminTourBookingResponse(
                BookingId: Guid.NewGuid(),
                LeadId: Guid.NewGuid(),
                CustomerUserId: null,
                TourStartUtc: new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero),
                TourEndUtc: new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero),
                LocalTourLabel: "Friday, December 4, 2026 • 11:00 AM – 12:00 PM (America/Chicago)",
                Status: TourBookingStatuses.Confirmed,
                FullName: "Jordan Avery",
                Email: "jordan@example.com",
                Phone: "+14055550142",
                EventType: "Wedding",
                PreferredEventDate: new DateOnly(2027, 6, 19),
                GuestCountRange: "150-200",
                Notes: null,
                CreatedAtUtc: new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero))
        ];

        tourService.GetAdminToursAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(TourResult.Ok(bookings));

        Services.AddSingleton(tourService);

        // Act
        var cut = RenderComponent<VenueAdminTours>();

        // Assert
        cut.Markup.Should().Contain("Jordan Avery");
        cut.Markup.Should().Contain("jordan@example.com");
        cut.Markup.Should().Contain("Friday, December 4, 2026");
        cut.Markup.Should().Contain(TourBookingStatuses.Confirmed);
        cut.Markup.Should().Contain("Cancel Tour");
    }
}
