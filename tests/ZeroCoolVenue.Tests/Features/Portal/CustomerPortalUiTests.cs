using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Tours;

namespace ZeroCoolVenue.Tests.Features.Portal;

public sealed class CustomerPortalUiTests : TestContext
{
    [Fact]
    public void CustomerPortal_WhenOverviewReturned_RendersRequestsToursReservationsAndPayments()
    {
        // Arrange
        var portalService = Substitute.For<ICustomerPortalService>();
        var now = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

        portalService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(PortalResult.Ok(new CustomerPortalOverviewResponse(
                VenueName: "Oasis Grand Hall",
                CustomerFullName: "Jordan Avery",
                CustomerEmail: "jordan@example.com",
                MinTourNoticeHours: 48,
                Requests:
                [
                    new CustomerLeadDto(Guid.NewGuid(), "Jordan Avery", "jordan@example.com", null, "Wedding", new DateOnly(2027, 6, 19), "150-200", "Garden ceremony", LeadSources.Inquiry, LeadStatuses.Booked, now)
                ],
                Tours:
                [
                    new CustomerTourDto(Guid.NewGuid(), now.AddHours(72), now.AddHours(73), "Friday, December 4, 2026 • 11:00 AM – 12:00 PM (America/Chicago)", TourBookingStatuses.Confirmed, CanCancel: true, now)
                ],
                Reservations:
                [
                    new CustomerReservationDto(Guid.NewGuid(), new DateOnly(2027, 6, 19), [], null, "Signature Grand Package", [], ReservationStatuses.DateHeld, 650000, 50000, 600000, new DateOnly(2027, 5, 20), CanEditOptions: true, now)
                ],
                Payments:
                [
                    new CustomerPaymentDto(Guid.NewGuid(), null, PaymentProviders.Stub, "cs_stub_1", "pi_stub_1", PaymentTypes.Deposit, 50000, "usd", PaymentStatuses.Succeeded, now)
                ],
                AvailableSpaces: [],
                AvailablePackages: [])));

        Services.AddSingleton(portalService);

        // Act
        var cut = RenderComponent<CustomerPortal>();

        // Assert
        cut.Markup.Should().Contain("Jordan Avery");
        cut.Markup.Should().Contain("Oasis Grand Hall");
        cut.Markup.Should().Contain("Friday, December 4, 2026");
        cut.Markup.Should().Contain("Signature Grand Package");
        cut.Markup.Should().Contain("$6,000.00");
        cut.Markup.Should().Contain("pi_stub_1");
    }

    [Fact]
    public void CustomerPortal_WhenOverviewReturned_RendersSummaryStripAndLuxuryCtas()
    {
        // Arrange
        var portalService = Substitute.For<ICustomerPortalService>();
        var now = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

        portalService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(PortalResult.Ok(new CustomerPortalOverviewResponse(
                VenueName: "Oasis Grand Hall",
                CustomerFullName: "Jordan Avery",
                CustomerEmail: "jordan@example.com",
                MinTourNoticeHours: 48,
                Requests:
                [
                    new CustomerLeadDto(Guid.NewGuid(), "Jordan Avery", "jordan@example.com", null, "Wedding", new DateOnly(2027, 6, 19), "150-200", "Garden ceremony", LeadSources.Inquiry, LeadStatuses.Booked, now)
                ],
                Tours:
                [
                    new CustomerTourDto(Guid.NewGuid(), now.AddHours(72), now.AddHours(73), "Friday, December 4, 2026 • 11:00 AM – 12:00 PM (America/Chicago)", TourBookingStatuses.Confirmed, CanCancel: true, now)
                ],
                Reservations:
                [
                    new CustomerReservationDto(Guid.NewGuid(), new DateOnly(2027, 6, 19), [], null, "Signature Grand Package", [], ReservationStatuses.DateHeld, 650000, 50000, 600000, new DateOnly(2027, 5, 20), CanEditOptions: true, now)
                ],
                Payments:
                [
                    new CustomerPaymentDto(Guid.NewGuid(), null, PaymentProviders.Stub, "cs_stub_1", "pi_stub_1", PaymentTypes.Deposit, 50000, "usd", PaymentStatuses.Succeeded, now)
                ],
                AvailableSpaces: [],
                AvailablePackages: [])));

        Services.AddSingleton(portalService);

        // Act
        var cut = RenderComponent<CustomerPortal>();

        // Assert
        cut.Find("[data-testid='portal-summary']").TextContent.Should().Contain("Tours");
        cut.Find("a[href='/book-a-tour']").ClassList.Should().Contain(["btn-luxury", "btn-luxury--outline"]);
        cut.Find("a[href='/availability']").ClassList.Should().Contain(["btn-luxury", "btn-luxury--outline"]);
        cut.Find("button.btn-luxury.btn-luxury--gold").TextContent.Should().Contain("Pay Remaining Balance");
        cut.Find("button.btn-portal-danger").TextContent.Should().Contain("Cancel Tour");
    }

    [Fact]
    public void CustomerPortal_WhenCollectionsEmpty_RendersEmptyStates()
    {
        // Arrange
        var portalService = Substitute.For<ICustomerPortalService>();
        portalService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(PortalResult.Ok(new CustomerPortalOverviewResponse(
                VenueName: "Oasis Grand Hall",
                CustomerFullName: "Morgan Lee",
                CustomerEmail: "morgan@example.com",
                MinTourNoticeHours: 48,
                Requests: [],
                Tours: [],
                Reservations: [],
                Payments: [],
                AvailableSpaces: [],
                AvailablePackages: [])));

        Services.AddSingleton(portalService);

        // Act
        var cut = RenderComponent<CustomerPortal>();

        // Assert
        cut.Markup.Should().Contain("You have no private tours scheduled yet.");
        cut.Markup.Should().Contain("You do not have any event reservations yet.");
        cut.Markup.Should().Contain("No venue requests on file.");
        cut.Markup.Should().Contain("No payments recorded yet.");
    }

    [Fact]
    public void CustomerPortal_WhenOverviewFails_RendersErrorAlert()
    {
        // Arrange
        var portalService = Substitute.For<ICustomerPortalService>();
        portalService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(PortalResult.Fail<CustomerPortalOverviewResponse>(500, "Portal temporarily unavailable."));

        Services.AddSingleton(portalService);

        // Act
        var cut = RenderComponent<CustomerPortal>();

        // Assert
        var alert = cut.Find("[role='alert']");
        alert.TextContent.Should().Contain("Portal temporarily unavailable.");
    }

    [Fact]
    public void CustomerPortal_WhenConfirmedTourWithinNoticeWindow_ShowsRescheduleGuidance()
    {
        // Arrange
        var portalService = Substitute.For<ICustomerPortalService>();
        var now = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

        portalService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(PortalResult.Ok(new CustomerPortalOverviewResponse(
                VenueName: "Oasis Grand Hall",
                CustomerFullName: "Jordan Avery",
                CustomerEmail: "jordan@example.com",
                MinTourNoticeHours: 48,
                Requests: [],
                Tours:
                [
                    new CustomerTourDto(Guid.NewGuid(), now.AddHours(12), now.AddHours(13), "Tuesday, December 2, 2026 • 6:00 AM", TourBookingStatuses.Confirmed, CanCancel: false, now)
                ],
                Reservations: [],
                Payments: [],
                AvailableSpaces: [],
                AvailablePackages: [])));

        Services.AddSingleton(portalService);

        // Act
        var cut = RenderComponent<CustomerPortal>();

        // Assert
        cut.Markup.Should().Contain("Within 48-hour notice window");
        cut.FindAll("button.btn-portal-danger").Should().BeEmpty();
    }
}
