using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class SuperAdminDashboardTests : TestContext
{
    [Fact]
    public void SuperAdminDashboard_WhenOverviewReturned_RendersMetricsTenantsSeatUsageAndStatusBadges()
    {
        // Arrange
        var platformAdminService = Substitute.For<IPlatformAdminService>();
        var overview = new PlatformOverviewResponse(
            TotalTenants: 2,
            ActiveTenants: 1,
            SuspendedTenants: 1,
            TotalVenueAdmins: 4,
            TotalVenueCustomers: 18,
            Tenants:
            [
                new TenantSummaryResponse(
                    Id: Guid.NewGuid(),
                    Name: "Oasis Grand Hall",
                    Slug: "oasis-grand-hall",
                    IsActive: true,
                    TimeZoneId: "America/Chicago",
                    MaxAdminSeats: 5,
                    UsedAdminSeats: 2,
                    PrimaryHostName: "oasisgrandhall.com",
                    CreatedAtUtc: new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero)),
                new TenantSummaryResponse(
                    Id: Guid.NewGuid(),
                    Name: "Grandview Manor",
                    Slug: "grandview-manor",
                    IsActive: false,
                    TimeZoneId: "America/Chicago",
                    MaxAdminSeats: 4,
                    UsedAdminSeats: 2,
                    PrimaryHostName: "grandview.zerocoolvenue.com",
                    CreatedAtUtc: new DateTimeOffset(2026, 2, 5, 12, 0, 0, TimeSpan.Zero))
            ]);

        platformAdminService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(overview);

        Services.AddSingleton(platformAdminService);

        // Act
        var cut = RenderComponent<SuperAdminDashboard>();

        // Assert
        cut.Markup.Should().Contain("Oasis Grand Hall");
        cut.Markup.Should().Contain("Grandview Manor");
        cut.Markup.Should().Contain("2 / 5");
        cut.Markup.Should().Contain("2 / 4");
        cut.Markup.Should().Contain("Active");
        cut.Markup.Should().Contain("Suspended");
        cut.Markup.Should().Contain("18");
        cut.Find("[data-testid='superadmin-dashboard-hero']").Should().NotBeNull();
        cut.Find(".eyebrow").TextContent.Should().Contain("Platform Administration");
        cut.FindAll("a.btn-luxury.btn-luxury--outline").Should().HaveCount(2);
        cut.Find("button.btn-luxury[type='submit']").TextContent.Should().Contain("Provision Tenant");
    }
}
