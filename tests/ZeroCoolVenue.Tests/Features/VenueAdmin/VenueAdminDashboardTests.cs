using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Tests.Features.VenueAdmin;

public sealed class VenueAdminDashboardTests : TestContext
{
    [Fact]
    public void VenueAdminDashboard_WhenSettingsAndTeamReturned_RendersBrandingSeatQuotaAndMembers()
    {
        // Arrange
        var tenantId = Guid.NewGuid();
        var venueAdminService = Substitute.For<IVenueAdminService>();

        var settings = new VenueSettingsResponse(
            TenantId: tenantId,
            Name: "Oasis Grand Hall",
            Slug: "oasis-grand-hall",
            TimeZoneId: "America/Chicago",
            MaxAdminSeats: 5,
            ContactPhone: "(405) 555-0100",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            Branding: new VenueBrandingDto(
                Tagline: "Timeless Elegance for Unforgettable Celebrations",
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F8F5F0",
                AccentColor: "#C5A059",
                TextColor: "#222222",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif"),
            BookingRules: new VenueBookingRulesDto([1, 2, 3, 4, 5, 6], 11, 19, 60, 48),
            PaymentRules: new VenuePaymentRulesDto(50000, true, 30));

        var team = new VenueTeamResponse(
            TenantId: tenantId,
            MaxAdminSeats: 5,
            UsedAdminSeats: 2,
            Members:
            [
                new VenueTeamMemberResponse(Guid.NewGuid(), "Oasis Owner", "owner@oasisgrandhall.com", true, new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero)),
                new VenueTeamMemberResponse(Guid.NewGuid(), "Event Manager", "manager@oasisgrandhall.com", true, new DateTimeOffset(2026, 1, 12, 12, 0, 0, TimeSpan.Zero)),
                new VenueTeamMemberResponse(Guid.NewGuid(), "Former Staff", "former@oasisgrandhall.com", false, new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero))
            ]);

        venueAdminService.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(settings));
        venueAdminService.GetTeamAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(team));

        Services.AddSingleton(venueAdminService);

        // Act
        var cut = RenderComponent<VenueAdminDashboard>();

        // Assert
        cut.Markup.Should().Contain("Oasis Grand Hall");
        cut.Markup.Should().Contain("#1B365D");
        cut.Markup.Should().Contain("2 / 5");
        cut.Markup.Should().Contain("Oasis Owner");
        cut.Markup.Should().Contain("Former Staff");
        cut.Markup.Should().Contain("Active");
        cut.Markup.Should().Contain("Inactive");
    }
}
