using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Tours;

namespace ZeroCoolVenue.Tests.Features.Pipeline;

public sealed class PipelineUiTests : TestContext
{
    [Fact]
    public void Availability_WhenDateUnavailable_RendersNearbyDatesAndInquiryForm()
    {
        // Arrange
        var pipelineService = Substitute.For<IPipelineService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();

        pipelineService.CheckDateAvailabilityAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok(new DateAvailabilityResponse(
                RequestedDate: new DateOnly(2027, 6, 19),
                IsAvailable: false,
                UnavailableReason: DateUnavailableReasons.Reserved,
                NearbyAvailableDates: [new DateOnly(2027, 6, 18), new DateOnly(2027, 6, 20)],
                TimeZoneId: "America/Chicago")));

        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(pipelineService);
        Services.AddSingleton(storefrontService);
        Services.AddSingleton(TimeProvider.System);

        // Act
        var cut = RenderComponent<Availability>();

        // Assert
        cut.Markup.Should().Contain("Unavailable");
        cut.Markup.Should().Contain("Nearby Available Dates");
        cut.Markup.Should().Contain("Jun 18, 2027");
        cut.Markup.Should().Contain("Send Venue Request");
        cut.Find("form.inquiry-form button[type='submit']").ClassList.Should().Contain("btn-luxury");
    }

    [Fact]
    public void Availability_WhenDateAvailable_RendersLuxuryCtas()
    {
        // Arrange
        var pipelineService = Substitute.For<IPipelineService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();

        pipelineService.CheckDateAvailabilityAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok(new DateAvailabilityResponse(
                RequestedDate: new DateOnly(2027, 7, 10),
                IsAvailable: true,
                UnavailableReason: null,
                NearbyAvailableDates: [],
                TimeZoneId: "America/Chicago")));

        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(pipelineService);
        Services.AddSingleton(storefrontService);
        Services.AddSingleton(TimeProvider.System);

        // Act
        var cut = RenderComponent<Availability>();

        // Assert
        cut.Markup.Should().Contain("is Available!");
        var tourLink = cut.Find("a[href='/book-a-tour']");
        tourLink.ClassList.Should().Contain("btn-luxury");

        var registerLink = cut.Find("a[href='/register']");
        registerLink.ClassList.Should().Contain("btn-luxury");
    }

    [Fact]
    public void VenueAdminPipeline_WhenLeadsAndReservationsReturned_RendersCardsAndStatuses()
    {
        // Arrange
        var pipelineService = Substitute.For<IPipelineService>();
        IReadOnlyList<AdminLeadResponse> leads =
        [
            new AdminLeadResponse(
                Id: Guid.NewGuid(),
                CustomerUserId: null,
                FullName: "Riley Parker",
                Email: "riley@example.com",
                Phone: "+14055550177",
                EventType: "Gala",
                PreferredEventDate: new DateOnly(2027, 9, 12),
                GuestCountRange: "250-300",
                Notes: null,
                Source: LeadSources.Inquiry,
                Status: LeadStatuses.New,
                CreatedAtUtc: new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero))
        ];

        IReadOnlyList<AdminReservationResponse> reservations =
        [
            new AdminReservationResponse(
                Id: Guid.NewGuid(),
                LeadId: leads[0].Id,
                CustomerUserId: null,
                GuestFullName: "Riley Parker",
                GuestEmail: "riley@example.com",
                EventDate: new DateOnly(2027, 9, 12),
                SelectedSpaceIds: [],
                PackageId: null,
                PackageName: "Signature Grand Package",
                SelectedOptions: [],
                Status: ReservationStatuses.DateHeld,
                TotalContractCents: 650000,
                DepositPaidCents: 50000,
                BalanceDueDate: new DateOnly(2027, 8, 13),
                CreatedAtUtc: new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero))
        ];

        pipelineService.GetLeadsAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok(leads));
        pipelineService.GetReservationsAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok(reservations));

        Services.AddSingleton(pipelineService);

        // Act
        var cut = RenderComponent<VenueAdminPipeline>();

        // Assert
        cut.Markup.Should().Contain("Riley Parker");
        cut.Markup.Should().Contain(LeadStatuses.New);
        cut.Markup.Should().Contain("Signature Grand Package");
        cut.Markup.Should().Contain(ReservationStatuses.DateHeld);
        cut.Markup.Should().Contain("$6,500");
        cut.Find(".eyebrow").TextContent.Should().Contain("Venue Administration");
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(12);
        cut.Find("a[href='/admin'].btn-luxury.btn-luxury--outline").TextContent.Should().Contain("Back to Admin");
        cut.FindAll("button.btn-luxury").Should().Contain(b => b.TextContent.Contains("Mark Proposal Sent"));
        cut.FindAll("button.btn-luxury.btn-luxury--outline").Should().Contain(b => b.TextContent.Contains("Close"));
    }
}
