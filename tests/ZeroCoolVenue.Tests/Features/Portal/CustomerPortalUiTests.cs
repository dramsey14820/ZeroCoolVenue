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
}
