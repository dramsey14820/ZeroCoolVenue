using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Tours;

namespace ZeroCoolVenue.Tests.Features.Tours;

public sealed class BookTourUiTests : TestContext
{
    private static TourDaySlotsResponse CreateMondaySlots() => new(
        Date: new DateOnly(2026, 12, 7),
        TimeZoneId: "America/Chicago",
        SlotDurationMinutes: 60,
        MinLeadHours: 48,
        IsClosedDay: false,
        Slots:
        [
            new TourSlotResponse(
                new DateTimeOffset(2026, 12, 7, 17, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero),
                "11:00 AM",
                "12:00 PM",
                true),
            new TourSlotResponse(
                new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 7, 19, 0, 0, TimeSpan.Zero),
                "12:00 PM",
                "1:00 PM",
                false,
                TourSlotUnavailableReasons.AlreadyBooked),
            new TourSlotResponse(
                new DateTimeOffset(2026, 12, 7, 19, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 7, 20, 0, 0, TimeSpan.Zero),
                "1:00 PM",
                "2:00 PM",
                true)
        ]);

    [Fact]
    public void BookTour_WhenSlotsAvailable_RendersWalkthroughHeadingFriendlyTimeZoneDayOfWeekAndNoCheckSlots()
    {
        // Arrange
        var tourService = Substitute.For<ITourBookingService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();

        tourService.GetAvailableSlotsAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(TourResult.Ok(CreateMondaySlots()));
        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(tourService);
        Services.AddSingleton(storefrontService);
        Services.AddSingleton(TimeProvider.System);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("http://localhost/book-a-tour?date=2026-12-07");

        // Act
        var cut = RenderComponent<BookTour>();

        // Assert
        cut.Find("h1#book-tour-heading").TextContent.Trim()
            .Should().Be("Choose a venue walkthrough that fits your schedule.");
        cut.Markup.Should().Contain("Monday, December 7, 2026");
        cut.Markup.Should().Contain("Central Time");
        cut.Markup.Should().NotContain("America/Chicago");
        cut.Markup.Should().NotContain("Check Slots");
        cut.Markup.Should().Contain("11:00 AM");
        cut.Markup.Should().Contain("12:00 PM");
        cut.Markup.Should().Contain("Booked");
        cut.Markup.Should().Contain("Confirm Private Tour");
    }

    [Fact]
    public void BookTour_WhenUserClicksSlotButtonInCardOne_UpdatesYourVisitSummaryWithoutDropdown()
    {
        // Arrange
        var tourService = Substitute.For<ITourBookingService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();

        tourService.GetAvailableSlotsAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(TourResult.Ok(CreateMondaySlots()));
        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(tourService);
        Services.AddSingleton(storefrontService);
        Services.AddSingleton(TimeProvider.System);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("http://localhost/book-a-tour?date=2026-12-07");

        var cut = RenderComponent<BookTour>();

        // Assert no dropdown
        cut.FindAll("select#tour-slot").Should().BeEmpty();

        // Act - click the 1:00 PM - 2:00 PM slot button
        var availableButtons = cut.FindAll("button.slot-chip--available").ToList();
        availableButtons.Should().HaveCount(2);
        availableButtons[1].Click();

        // Assert Your Visit summary updated
        var summary = cut.Find(".tour-selection-current");
        summary.TextContent.Should().Contain("Your Visit");
        summary.TextContent.Should().Contain("Monday, December 7, 2026");
        summary.TextContent.Should().Contain("1:00 PM");
        summary.TextContent.Should().Contain("2:00 PM");
    }

    [Fact]
    public void BookTourStyles_UseBorderlessHeroRoundedCardsOriginalFormInputsAndButtonSpacing()
    {
        // Arrange
        var cssPath = Path.Combine(FindRepoRoot(), "src", "ZeroCoolVenue.Shared.UI", "Features", "Tours", "BookTour.razor.css");
        File.Exists(cssPath).Should().BeTrue();

        // Act
        var css = File.ReadAllText(cssPath);

        // Assert
        css.Should().MatchRegex(@"\.tour-hero\s*\{[^}]*border:\s*none;");
        css.Should().Contain("border-radius: var(--card-radius, 28px);");
        css.Should().Contain("::deep input");
        css.Should().Contain("border-radius: 18px;");
        css.Should().MatchRegex(@"\.form-field label\s*\{[^}]*text-transform:\s*uppercase;");
        css.Should().Contain(".form-actions");
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "ZeroCoolVenue.sln"))
                || Directory.Exists(Path.Combine(current.FullName, "src", "ZeroCoolVenue.Shared.UI")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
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
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(11);
        cut.Find("a[href='/admin'].btn-luxury.btn-luxury--outline").TextContent.Should().Contain("Back to Admin");
        cut.Find("button.btn-luxury[type='submit']").TextContent.Should().Contain("Cancel Tour");
    }
}
