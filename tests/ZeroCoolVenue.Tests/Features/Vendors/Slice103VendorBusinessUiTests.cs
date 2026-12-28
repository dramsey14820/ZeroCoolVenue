using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Platform;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Shared.UI.Layout;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice103VendorBusinessUiTests : TestContext
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 15, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EntryPoints_ExposeJoinAsVendorAndMarketplaceLinks()
    {
        var vendorMgmt = Substitute.For<IVendorManagementService>();
        vendorMgmt.GetVenueVendorsAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VenueVendorSummaryDto>>([]));
        Services.AddSingleton(vendorMgmt);

        var landingCut = RenderComponent<PlatformLanding>();
        var headerCut = RenderComponent<PlatformHeader>(p => p.Add(h => h.CurrentPath, "/"));

        landingCut.Find("[data-testid='platform-register-vendor-cta']").GetAttribute("href")
            .Should().Be("/register-vendor");
        headerCut.Find("[data-testid='platform-header-register-vendor']").GetAttribute("href")
            .Should().Be("/register-vendor");

        var adminVendorsCut = RenderComponent<VenueAdminVendors>();
        adminVendorsCut.Find("[data-testid='browse-vendor-marketplace-link']").GetAttribute("href")
            .Should().Be("/admin/vendors/marketplace");
        adminVendorsCut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(13);
    }

    [Fact]
    public void RegisterVendor_SubmitsFormAndNavigatesToDashboard_AndShowsErrorOnFailure()
    {
        var marketplaceService = Substitute.For<IVendorMarketplaceService>();
        var createdProfile = CreateSampleProfile(approvedVenues: 0, portfolioCount: 0);

        marketplaceService.RegisterVendorAsync(Arg.Any<VendorSelfRegisterRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(createdProfile, 201));
        Services.AddSingleton(marketplaceService);

        var cut = RenderComponent<RegisterVendor>();

        cut.Find("#vendor-business-name").Change("Sol & Maiz Elotes");
        cut.Find("#vendor-category").Change(VendorCategories.Catering);
        cut.Find("#vendor-contact-name").Change("Elena Morales");
        cut.Find("#vendor-email").Change("elena@solmaiz.example");
        cut.Find("#vendor-password").Change("VendorPass123!");
        cut.Find("#vendor-confirm-password").Change("VendorPass123!");
        cut.Find("#vendor-accept-terms").Change(true);
        cut.Find("form.register-vendor__form").Submit();

        marketplaceService.Received(1).RegisterVendorAsync(
            Arg.Is<VendorSelfRegisterRequest>(r =>
                r.BusinessName == "Sol & Maiz Elotes"
                && r.Email == "elena@solmaiz.example"
                && r.PrimaryCategory == VendorCategories.Catering),
            Arg.Any<CancellationToken>());

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.Uri.Should().EndWith("/vendor/dashboard");

        // Failure path displays alert banner
        marketplaceService.RegisterVendorAsync(Arg.Any<VendorSelfRegisterRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Fail<VendorMarketplaceProfileDto>(409, "An account with this email already exists."));

        var failCut = RenderComponent<RegisterVendor>();
        failCut.Find("#vendor-business-name").Change("Sol & Maiz Elotes");
        failCut.Find("#vendor-contact-name").Change("Elena Morales");
        failCut.Find("#vendor-email").Change("elena@solmaiz.example");
        failCut.Find("#vendor-password").Change("VendorPass123!");
        failCut.Find("#vendor-confirm-password").Change("VendorPass123!");
        failCut.Find("#vendor-accept-terms").Change(true);
        failCut.Find("form.register-vendor__form").Submit();

        failCut.Find("[data-testid='register-vendor-error']").TextContent
            .Should().Contain("already exists");
    }

    [Fact]
    public void VendorBusinessDashboard_RendersStatsAndNavigationLinks()
    {
        var marketplaceService = Substitute.For<IVendorMarketplaceService>();
        var connectionService = Substitute.For<IVendorConnectionService>();
        var availabilityService = Substitute.For<IVendorAvailabilityService>();

        var profile = CreateSampleProfile(approvedVenues: 1, portfolioCount: 2);
        marketplaceService.GetMyProfileAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(profile));

        connectionService.GetMyVendorConnectionsAsync(VendorConnectionStatuses.Pending, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorConnectionRequestDto>>(
            [
                new VendorConnectionRequestDto(
                    Id: Guid.NewGuid(),
                    TenantId: Guid.NewGuid(),
                    VenueName: "Grandview Ballroom",
                    VenueSlug: "grandview",
                    VendorAccountId: profile.VendorAccountId,
                    VendorBusinessName: profile.BusinessName,
                    VendorContactName: profile.ContactName,
                    VendorEmail: profile.Email,
                    Direction: VendorConnectionDirections.VenueToVendor,
                    Status: VendorConnectionStatuses.Pending,
                    ProposedCategory: VendorCategories.Catering,
                    Message: "Join us!",
                    ResponseNote: null,
                    ExpiresAtUtc: FixedUtcNow.AddDays(10),
                    RespondedAtUtc: null,
                    CreatedAtUtc: FixedUtcNow)
            ]));

        availabilityService.GetMyCalendarMonthAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorCalendarMonthResponse(profile.VendorAccountId, 2026, 12, [])));

        Services.AddSingleton(marketplaceService);
        Services.AddSingleton(connectionService);
        Services.AddSingleton(availabilityService);
        Services.AddSingleton<TimeProvider>(new FixedTimeProvider(FixedUtcNow));

        var cut = RenderComponent<VendorBusinessDashboard>();

        cut.Find("[data-testid='vendor-dashboard-stat-venues']").TextContent.Trim().Should().Be("1");
        cut.Find("[data-testid='vendor-dashboard-stat-invites']").TextContent.Trim().Should().Be("1");
        cut.Find("[data-testid='vendor-dashboard-stat-portfolio']").TextContent.Trim().Should().Be("2");
        cut.Find("[data-testid='vendor-dashboard-stat-listing']").TextContent.Trim().Should().Be("Listed");

        var navLinks = cut.Find("[data-testid='vendor-business-nav']").QuerySelectorAll("a")
            .Select(a => a.GetAttribute("href")).ToList();
        navLinks.Should().Contain(["/vendor/dashboard", "/vendor/dashboard/profile", "/vendor/dashboard/availability", "/vendor/dashboard/connections"]);
    }

    [Fact]
    public void VendorAvailabilityCalendar_SavesWeeklyScheduleAndDateOverrides()
    {
        var vendorAccountId = Guid.NewGuid();
        var availabilityService = Substitute.For<IVendorAvailabilityService>();

        var weeklyDays = Enumerable.Range(0, 7)
            .Select(dow => new VendorWeeklyAvailabilityDayDto(dow, IsAvailable: true, MaxEventsPerDay: 1))
            .ToList();

        availabilityService.GetMyScheduleAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorAvailabilityScheduleResponse(vendorAccountId, weeklyDays, [])));

        availabilityService.UpdateMyWeeklyScheduleAsync(Arg.Any<UpdateVendorWeeklyAvailabilityRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorAvailabilityScheduleResponse(vendorAccountId, weeklyDays, [])));

        var sampleDays = new List<VendorCalendarDayDto>
        {
            new(new DateOnly(2026, 12, 1), true, VendorAvailabilityReasons.Available, true, null, null, 1, 0, []),
            new(new DateOnly(2026, 12, 2), false, VendorAvailabilityReasons.BlackoutDate, true, VendorAvailabilityOverrideStatuses.Unavailable, "Off", 0, 0, [])
        };

        availabilityService.GetMyCalendarMonthAsync(2026, 12, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorCalendarMonthResponse(vendorAccountId, 2026, 12, sampleDays)));

        availabilityService.UpsertMyOverrideAsync(Arg.Any<UpsertVendorAvailabilityOverrideRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorAvailabilityOverrideDto(
                Guid.NewGuid(), new DateOnly(2026, 12, 1), VendorAvailabilityOverrideStatuses.Unavailable, null, null, FixedUtcNow), 201));

        availabilityService.DeleteMyOverrideAsync(new DateOnly(2026, 12, 2), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok());

        Services.AddSingleton(availabilityService);
        Services.AddSingleton<TimeProvider>(new FixedTimeProvider(FixedUtcNow));

        var cut = RenderComponent<VendorAvailabilityCalendar>();

        // Uncheck Monday (DayOfWeek == 1) and save weekly schedule
        cut.Find("#weekly-available-1").Change(false);
        cut.Find("[data-testid='vendor-weekly-save']").Click();

        availabilityService.Received(1).UpdateMyWeeklyScheduleAsync(
            Arg.Is<UpdateVendorWeeklyAvailabilityRequest>(r =>
                r.Days.Any(d => d.DayOfWeek == 1 && !d.IsAvailable)),
            Arg.Any<CancellationToken>());

        // Calendar days render with data-state attributes
        cut.Find("[data-date='2026-12-01']").GetAttribute("data-state")
            .Should().Be(VendorAvailabilityReasons.Available);
        cut.Find("[data-date='2026-12-02']").GetAttribute("data-state")
            .Should().Be(VendorAvailabilityReasons.BlackoutDate);

        // Save date override on Dec 1
        cut.Find("[data-date='2026-12-01']").Click();
        cut.Find("[data-testid='vendor-override-save']").Click();
        availabilityService.Received(1).UpsertMyOverrideAsync(
            Arg.Is<UpsertVendorAvailabilityOverrideRequest>(r => r.Date == new DateOnly(2026, 12, 1)),
            Arg.Any<CancellationToken>());

        // Remove existing override on Dec 2
        cut.Find("[data-date='2026-12-02']").Click();
        cut.Find("[data-testid='vendor-override-remove']").Click();
        availabilityService.Received(1).DeleteMyOverrideAsync(new DateOnly(2026, 12, 2), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void VendorConnections_AppliesToSelectedVenueAndAcceptsIncomingInvite()
    {
        var oasisId = Guid.NewGuid();
        var inviteId = Guid.NewGuid();
        var vendorAccountId = Guid.NewGuid();

        var marketplaceService = Substitute.For<IVendorMarketplaceService>();
        var connectionService = Substitute.For<IVendorConnectionService>();

        marketplaceService.BrowseActiveVenuesAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<MarketplaceVenueOptionDto>>(
            [
                new MarketplaceVenueOptionDto(oasisId, "Oasis Grand Hall", "oasis", "Oklahoma City, OK", "America/Chicago", "Luxury venue", null)
            ]));

        var incomingInvite = new VendorConnectionRequestDto(
            Id: inviteId,
            TenantId: Guid.NewGuid(),
            VenueName: "Grandview Ballroom",
            VenueSlug: "grandview",
            VendorAccountId: vendorAccountId,
            VendorBusinessName: "Sol & Maiz Elotes",
            VendorContactName: "Elena Morales",
            VendorEmail: "elena@solmaiz.example",
            Direction: VendorConnectionDirections.VenueToVendor,
            Status: VendorConnectionStatuses.Pending,
            ProposedCategory: VendorCategories.Catering,
            Message: "We'd love to host your elotes bar.",
            ResponseNote: null,
            ExpiresAtUtc: FixedUtcNow.AddDays(10),
            RespondedAtUtc: null,
            CreatedAtUtc: FixedUtcNow);

        connectionService.GetMyVendorConnectionsAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorConnectionRequestDto>>([incomingInvite]));

        connectionService.ApplyToVenuesAsync(Arg.Any<ApplyToVenuesRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new ApplyToVenuesResponse(
                [new CreatedVendorConnectionDto(incomingInvite with { Id = Guid.NewGuid(), TenantId = oasisId, Direction = VendorConnectionDirections.VendorToVenue }, true)],
                [],
                []), 201));

        connectionService.RespondAsVendorAsync(inviteId, Arg.Any<RespondToConnectionRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new RespondToConnectionResponse(
                incomingInvite with { Status = VendorConnectionStatuses.Approved },
                Guid.NewGuid(),
                VenueVendorApprovalStatuses.Approved)));

        Services.AddSingleton(marketplaceService);
        Services.AddSingleton(connectionService);

        var cut = RenderComponent<VendorConnections>();

        // Select Oasis and apply
        cut.Find($"#apply-{oasisId}").Change(true);
        cut.Find("[data-testid='vendor-apply-submit']").Click();

        connectionService.Received(1).ApplyToVenuesAsync(
            Arg.Is<ApplyToVenuesRequest>(r => r.VenueTenantIds.Contains(oasisId)),
            Arg.Any<CancellationToken>());

        // Accept incoming invite
        cut.Find("[data-testid='vendor-connection-accept']").Click();
        connectionService.Received(1).RespondAsVendorAsync(
            inviteId,
            Arg.Is<RespondToConnectionRequest>(r => r.Approve),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ConnectionTokenRespond_ApprovesValidToken_AndShowsExpiredMessageOn410()
    {
        var connectionService = Substitute.For<IVendorConnectionService>();
        var requestId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var vendorAccountId = Guid.NewGuid();

        connectionService.PreviewConnectionTokenAsync("valid-tok", Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorConnectionTokenPreviewDto(
                ConnectionRequestId: requestId,
                Direction: VendorConnectionDirections.VendorToVenue,
                Status: VendorConnectionStatuses.Pending,
                TenantId: tenantId,
                VenueName: "Oasis Grand Hall",
                VenueSlug: "oasis",
                VendorAccountId: vendorAccountId,
                VendorBusinessName: "Sol & Maiz Elotes",
                VendorCategory: VendorCategories.Catering,
                VendorCity: "Oklahoma City",
                VendorState: "OK",
                VendorDescription: "Artisan street corn bar.",
                Message: "Excited to partner!",
                ExpiresAtUtc: FixedUtcNow.AddDays(7),
                CreatedAtUtc: FixedUtcNow)));

        connectionService.RespondByTokenAsync(Arg.Any<RespondToConnectionTokenRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new RespondToConnectionResponse(
                new VendorConnectionRequestDto(
                    requestId, tenantId, "Oasis Grand Hall", "oasis", vendorAccountId,
                    "Sol & Maiz Elotes", "Elena", "elena@solmaiz.example",
                    VendorConnectionDirections.VendorToVenue, VendorConnectionStatuses.Approved,
                    VendorCategories.Catering, "Excited to partner!", null,
                    FixedUtcNow.AddDays(7), FixedUtcNow, FixedUtcNow),
                Guid.NewGuid(),
                VenueVendorApprovalStatuses.Approved)));

        Services.AddSingleton(connectionService);
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/admin/vendors/connections/respond?token=valid-tok");

        var cut = RenderComponent<ConnectionTokenRespond>();
        cut.Find("[data-testid='connection-respond-preview']").TextContent.Should().Contain("Sol & Maiz Elotes");
        cut.Find("[data-testid='connection-respond-approve']").Click();

        connectionService.Received(1).RespondByTokenAsync(
            Arg.Is<RespondToConnectionTokenRequest>(r => r.Token == "valid-tok" && r.Approve),
            Arg.Any<CancellationToken>());
        cut.Find("[data-testid='connection-respond-result']").TextContent.Should().Contain("approved");

        // Expired token (410) shows error with no action buttons
        connectionService.PreviewConnectionTokenAsync("expired-tok", Arg.Any<CancellationToken>())
            .Returns(VendorResult.Fail<VendorConnectionTokenPreviewDto>(410, "This connection link has expired."));
        nav.NavigateTo("http://localhost/vendor/connections/respond?token=expired-tok");

        var expiredCut = RenderComponent<ConnectionTokenRespond>();
        expiredCut.Find("[data-testid='marketplace-error']").TextContent.Should().Contain("expired");
        expiredCut.FindAll("[data-testid='connection-respond-approve']").Should().BeEmpty();
    }

    [Fact]
    public void VenueAdminVendorMarketplace_InvitesListedVendorAndApprovesIncomingApplication()
    {
        var vendorId = Guid.NewGuid();
        var appId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();

        var marketplaceService = Substitute.For<IVendorMarketplaceService>();
        var connectionService = Substitute.For<IVendorConnectionService>();

        marketplaceService.BrowseMarketplaceVendorsAsync(
                Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<MarketplaceVendorDirectoryItemDto>>(
            [
                new MarketplaceVendorDirectoryItemDto(
                    VendorAccountId: vendorId,
                    BusinessName: "Boba Royale",
                    ContactName: "Mei Lin",
                    PrimaryCategory: VendorCategories.Bartending,
                    Description: "Craft boba bar for receptions.",
                    ServiceAreaCity: "Oklahoma City",
                    ServiceAreaState: "OK",
                    ServiceRadiusMiles: 50,
                    YearsInBusiness: 4,
                    PriceTier: "$$",
                    CoverImageUrl: "/uploads/vendors/boba.png",
                    PortfolioCount: 1,
                    CurrentVenueRelationshipStatus: null,
                    PortfolioMedia:
                    [
                        new VendorPortfolioMediaDto(Guid.NewGuid(), vendorId, "Boba Setup", null, "Image", "/uploads/vendors/boba.png", "image/png", 1024, 0, true, FixedUtcNow)
                    ])
            ]));

        var pendingApp = new VendorConnectionRequestDto(
            Id: appId,
            TenantId: tenantId,
            VenueName: "Oasis Grand Hall",
            VenueSlug: "oasis",
            VendorAccountId: Guid.NewGuid(),
            VendorBusinessName: "Sol & Maiz Elotes",
            VendorContactName: "Elena Morales",
            VendorEmail: "elena@solmaiz.example",
            Direction: VendorConnectionDirections.VendorToVenue,
            Status: VendorConnectionStatuses.Pending,
            ProposedCategory: VendorCategories.Catering,
            Message: "Would love to serve Oasis!",
            ResponseNote: null,
            ExpiresAtUtc: FixedUtcNow.AddDays(10),
            RespondedAtUtc: null,
            CreatedAtUtc: FixedUtcNow);

        connectionService.GetVenueConnectionsAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<VendorConnectionRequestDto>>([pendingApp]));

        connectionService.InviteMarketplaceVendorAsync(vendorId, Arg.Any<InviteMarketplaceVendorRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new CreatedVendorConnectionDto(
                pendingApp with { Id = Guid.NewGuid(), VendorAccountId = vendorId, VendorBusinessName = "Boba Royale", Direction = VendorConnectionDirections.VenueToVendor },
                NotificationDispatched: true), 201));

        connectionService.RespondAsVenueAdminAsync(appId, Arg.Any<RespondToConnectionRequest>(), Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new RespondToConnectionResponse(
                pendingApp with { Status = VendorConnectionStatuses.Approved },
                Guid.NewGuid(),
                VenueVendorApprovalStatuses.Approved)));

        Services.AddSingleton(marketplaceService);
        Services.AddSingleton(connectionService);

        var cut = RenderComponent<VenueAdminVendorMarketplace>();

        // Invite marketplace vendor
        cut.Find("[data-testid='admin-marketplace-invite-btn']").Click();
        connectionService.Received(1).InviteMarketplaceVendorAsync(
            vendorId,
            Arg.Any<InviteMarketplaceVendorRequest>(),
            Arg.Any<CancellationToken>());

        // Approve pending vendor application
        cut.Find("[data-testid='admin-application-approve']").Click();
        connectionService.Received(1).RespondAsVenueAdminAsync(
            appId,
            Arg.Is<RespondToConnectionRequest>(r => r.Approve),
            Arg.Any<CancellationToken>());
    }

    private static VendorMarketplaceProfileDto CreateSampleProfile(int approvedVenues, int portfolioCount)
    {
        var vendorAccountId = Guid.NewGuid();
        var media = Enumerable.Range(0, portfolioCount)
            .Select(i => new VendorPortfolioMediaDto(
                Guid.NewGuid(), vendorAccountId, $"Photo {i + 1}", null, "Image",
                $"/uploads/vendors/photo-{i + 1}.png", "image/png", 2048, i, i == 0, FixedUtcNow))
            .ToList();

        var venues = Enumerable.Range(0, approvedVenues)
            .Select(i => new VendorVenueRelationshipDto(
                Guid.NewGuid(), Guid.NewGuid(), $"Oasis Grand Hall {i + 1}", $"oasis-{i + 1}",
                VendorCategories.Catering, VenueVendorApprovalStatuses.Approved, true, FixedUtcNow))
            .ToList();

        return new VendorMarketplaceProfileDto(
            VendorAccountId: vendorAccountId,
            UserId: Guid.NewGuid(),
            BusinessName: "Sol & Maiz Elotes",
            ContactName: "Elena Morales",
            Email: "elena@solmaiz.example",
            Phone: "(405) 555-0144",
            WebsiteUrl: "https://solmaiz.example",
            Description: "Gourmet elotes bar.",
            Bio: "Serving OKC events.",
            LogoUrl: null,
            PrimaryCategory: VendorCategories.Catering,
            ServiceAreaCity: "Oklahoma City",
            ServiceAreaState: "OK",
            ServiceAreaZip: "73102",
            ServiceRadiusMiles: 50,
            YearsInBusiness: 7,
            PriceTier: "$$",
            IsListedInMarketplace: true,
            IsSelfRegistered: true,
            PortfolioMedia: media,
            VenueRelationships: venues,
            CreatedAtUtc: FixedUtcNow,
            UpdatedAtUtc: FixedUtcNow);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
