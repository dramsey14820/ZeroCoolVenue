using System.Net;
using System.Net.Http.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.VenueAdmin;

public sealed class Slice88VenueReportingCalculatorUnitTests
{
    [Fact]
    public void ComputeRow_ExcludesCancelledAndOutOfRangeBookings_AndCountsSucceededPaymentsOnly()
    {
        // Arrange
        var resInRange = Guid.NewGuid();
        var resCancelled = Guid.NewGuid();
        var resOutOfRange = Guid.NewGuid();

        VenueBookingMetricInput[] reservations =
        [
            new(resInRange, new DateOnly(2027, 5, 10), ReservationStatuses.Contracted, 450000),
            new(resCancelled, new DateOnly(2027, 5, 20), ReservationStatuses.Cancelled, 300000),
            new(resOutOfRange, new DateOnly(2027, 11, 5), ReservationStatuses.DateHeld, 600000)
        ];

        VenuePaymentMetricInput[] payments =
        [
            new(resInRange, PaymentStatuses.Succeeded, 150000, new DateTimeOffset(2027, 4, 1, 12, 0, 0, TimeSpan.Zero)),
            new(resInRange, PaymentStatuses.Failed, 50000, new DateTimeOffset(2027, 4, 2, 12, 0, 0, TimeSpan.Zero)),
            new(resInRange, PaymentStatuses.Refunded, 25000, new DateTimeOffset(2027, 4, 3, 12, 0, 0, TimeSpan.Zero)),
            new(resOutOfRange, PaymentStatuses.Succeeded, 200000, new DateTimeOffset(2027, 5, 1, 12, 0, 0, TimeSpan.Zero))
        ];

        // Act
        var row = VenueReportingMetricsCalculator.ComputeRow(
            Guid.NewGuid(),
            "Oasis Grand Hall",
            "oasis-grand-hall",
            "Oklahoma City, OK 73102",
            VenueMembershipRoles.Owner,
            reservations,
            payments,
            new DateOnly(2027, 4, 1),
            new DateOnly(2027, 6, 30));

        // Assert
        row.BookingCount.Should().Be(1);
        row.ContractValueCents.Should().Be(450000);
        row.CollectedRevenueCents.Should().Be(150000);
    }

    [Fact]
    public void ResolveDateRange_RejectsFromAfterTo()
    {
        var (_, _, error) = VenueReportingMetricsCalculator.ResolveDateRange(
            new DateOnly(2027, 7, 1),
            new DateOnly(2027, 6, 30),
            new DateOnly(2027, 6, 15));

        error.Should().NotBeNullOrWhiteSpace();
    }
}

public sealed class Slice88OwnerRollupUiTests : TestContext
{
    [Fact]
    public void VenueAdminNav_HidesRollupLinkForSingleVenue_AndShowsItForMultiVenueWithoutChanging13NavLinks()
    {
        // Arrange — single-venue user
        var singleVenueContext = Substitute.For<IAdminVenueContextService>();
        var oasis = new UserVenueSummaryDto(Guid.NewGuid(), "Oasis Grand Hall", "oasis-grand-hall", "Oklahoma City, OK", VenueMembershipRoles.Owner, true, true);
        singleVenueContext.GetAdminVenueContextAsync(Arg.Any<CancellationToken>())
            .Returns(new AdminVenueContextState(oasis, [oasis], IsExplicitVenueSelected: false));
        Services.AddSingleton(singleVenueContext);

        // Act & Assert — single-venue user sees NO rollup link and exact 13 nav links
        var singleCut = RenderComponent<VenueAdminNav>();
        singleCut.FindAll("[data-testid='owner-rollup-link']").Should().BeEmpty();
        singleCut.FindAll("[data-testid='venue-admin-nav'] a").Should().HaveCount(13);

        // Arrange — multi-venue user
        using var multiCtx = new TestContext();
        var grandview = new UserVenueSummaryDto(Guid.NewGuid(), "Grandview Manor", "grandview-manor", "Tulsa, OK", VenueMembershipRoles.Owner, true, true);
        var multiVenueContext = Substitute.For<IAdminVenueContextService>();
        multiVenueContext.GetAdminVenueContextAsync(Arg.Any<CancellationToken>())
            .Returns(new AdminVenueContextState(oasis, [oasis, grandview], IsExplicitVenueSelected: false));
        multiCtx.Services.AddSingleton(multiVenueContext);

        // Act & Assert — multi-venue user sees rollup link AND exact 13 nav links
        var multiCut = multiCtx.RenderComponent<VenueAdminNav>();
        multiCut.Find("[data-testid='owner-rollup-link']").GetAttribute("href").Should().Be("/admin/rollup");
        multiCut.FindAll("[data-testid='venue-admin-nav'] a").Should().HaveCount(13);
    }

    [Fact]
    public void VenueAdminRollup_RendersReadOnlySummaryAndExplicitVenueContextLinks()
    {
        // Arrange
        var rollupService = Substitute.For<IOwnerRollupService>();
        rollupService.GetOwnerRollupAsync(Arg.Any<DateOnly?>(), Arg.Any<DateOnly?>(), Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(new OwnerRollupReportDto(
                FromDate: new DateOnly(2027, 4, 1),
                ToDate: new DateOnly(2027, 6, 30),
                HasMultipleVenues: true,
                CombinedBookingCount: 3,
                CombinedContractValueCents: 1100000,
                CombinedCollectedRevenueCents: 450000,
                Currency: "usd",
                Venues:
                [
                    new VenueRollupRowDto(Guid.NewGuid(), "Oasis Grand Hall", "oasis-grand-hall", "Oklahoma City, OK", VenueMembershipRoles.Owner, 2, 700000, 300000, "usd"),
                    new VenueRollupRowDto(Guid.NewGuid(), "Grandview Manor", "grandview-manor", "Tulsa, OK", VenueMembershipRoles.Owner, 1, 400000, 150000, "usd")
                ])));

        Services.AddSingleton(rollupService);

        // Act
        var cut = RenderComponent<VenueAdminRollup>();

        // Assert
        cut.Find("[data-testid='rollup-readonly-notice']").TextContent.Should().Contain("Read-only");
        cut.Find("[data-testid='combined-booking-count']").TextContent.Should().Be("3");
        cut.Find("[data-testid='combined-contract-value']").TextContent.Should().Be("$11,000.00");
        cut.Find("[data-testid='combined-collected-revenue']").TextContent.Should().Be("$4,500.00");
        cut.Find("[data-testid='rollup-open-bookings-oasis-grand-hall']").GetAttribute("href").Should().Be("/admin/pipeline?venue=oasis-grand-hall");
        cut.Find("[data-testid='rollup-open-bookings-grandview-manor']").GetAttribute("href").Should().Be("/admin/pipeline?venue=grandview-manor");
        cut.Find("[data-testid='rollup-open-admin-grandview-manor']").GetAttribute("href").Should().Be("/admin?venue=grandview-manor");
        cut.FindAll("form[method='post']").Should().BeEmpty();
    }
}

public sealed class Slice88OwnerRollupIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewSlug = "grandview-manor";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;
    private Guid _sunsetTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        var now = timeProvider.GetUtcNow();
        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        var grandview = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Grandview Manor",
            Slug = GrandviewSlug,
            CityStateZip = "Tulsa, OK 74103",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            CreatedAtUtc = now
        };
        _grandviewTenantId = grandview.Id;

        var sunset = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Sunset Pavilion",
            Slug = "sunset-pavilion",
            CityStateZip = "Norman, OK 73069",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            CreatedAtUtc = now
        };
        _sunsetTenantId = sunset.Id;

        db.Tenants.AddRange(grandview, sunset);
        db.TenantDomains.AddRange(
            new TenantDomain { Id = Guid.NewGuid(), TenantId = _grandviewTenantId, HostName = "grandviewmanor.com", IsPrimary = true },
            new TenantDomain { Id = Guid.NewGuid(), TenantId = _sunsetTenantId, HostName = "sunsetpavilion.com", IsPrimary = true });
        await db.SaveChangesAsync();

        // Multi-venue Owner A/B owns Oasis + Grandview (NOT Sunset)
        var ownerAb = await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner-rollup@oasisgrandhall.com", TestPassword, "Dana MultiOwner",
            _oasisTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            ownerAb.Email!, TestPassword, ownerAb.FullName,
            _grandviewTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        // Staff member with ReadOnly membership at Oasis ONLY
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "staff-a@oasisgrandhall.com", TestPassword, "Sam Readonly",
            _oasisTenantId, VenueMembershipRoles.ReadOnly, isPrimaryOwner: false);

        // Separate Owner C owns Sunset Pavilion
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner-c@sunsetpavilion.com", TestPassword, "Carlos Sunset",
            _sunsetTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        // Seed leads, reservations & payments across all 3 venues
        var leadOasis = new Lead { Id = Guid.NewGuid(), TenantId = _oasisTenantId, FullName = "Oasis Client", Email = "o@example.com", Source = "Web", Status = "Booked", CreatedAtUtc = now };
        var leadGrandview = new Lead { Id = Guid.NewGuid(), TenantId = _grandviewTenantId, FullName = "Grandview Client", Email = "g@example.com", Source = "Web", Status = "Booked", CreatedAtUtc = now };
        var leadSunset = new Lead { Id = Guid.NewGuid(), TenantId = _sunsetTenantId, FullName = "Sunset Client", Email = "s@example.com", Source = "Web", Status = "Booked", CreatedAtUtc = now };
        db.Leads.AddRange(leadOasis, leadGrandview, leadSunset);

        // Oasis: 2 active Q2 bookings ($5,000 + $3,000 = $8,000 contract), 1 cancelled Q2 booking (excluded), 1 Q4 booking ($4,000)
        var oasisQ2A = new EventReservation { Id = Guid.NewGuid(), TenantId = _oasisTenantId, LeadId = leadOasis.Id, EventDate = new DateOnly(2027, 4, 18), PackageName = "Grand Gala", Status = ReservationStatuses.Contracted, TotalContractCents = 500000, DepositPaidCents = 150000, CreatedAtUtc = now };
        var oasisQ2B = new EventReservation { Id = Guid.NewGuid(), TenantId = _oasisTenantId, LeadId = leadOasis.Id, EventDate = new DateOnly(2027, 6, 12), PackageName = "Signature Reception", Status = ReservationStatuses.DateHeld, TotalContractCents = 300000, DepositPaidCents = 100000, CreatedAtUtc = now };
        var oasisCancelled = new EventReservation { Id = Guid.NewGuid(), TenantId = _oasisTenantId, LeadId = leadOasis.Id, EventDate = new DateOnly(2027, 5, 1), PackageName = "Cancelled Event", Status = ReservationStatuses.Cancelled, TotalContractCents = 250000, DepositPaidCents = 0, CreatedAtUtc = now };
        var oasisQ4 = new EventReservation { Id = Guid.NewGuid(), TenantId = _oasisTenantId, LeadId = leadOasis.Id, EventDate = new DateOnly(2027, 11, 20), PackageName = "Autumn Soiree", Status = ReservationStatuses.Contracted, TotalContractCents = 400000, DepositPaidCents = 120000, CreatedAtUtc = now };

        // Grandview: 1 active Q2 booking ($4,500 contract)
        var grandviewQ2 = new EventReservation { Id = Guid.NewGuid(), TenantId = _grandviewTenantId, LeadId = leadGrandview.Id, EventDate = new DateOnly(2027, 5, 22), PackageName = "Manor Estate", Status = ReservationStatuses.Contracted, TotalContractCents = 450000, DepositPaidCents = 200000, CreatedAtUtc = now };

        // Sunset (Owner C): 1 active Q2 booking ($9,000 contract) — MUST NEVER leak into Owner A/B or Staff A rollup
        var sunsetQ2 = new EventReservation { Id = Guid.NewGuid(), TenantId = _sunsetTenantId, LeadId = leadSunset.Id, EventDate = new DateOnly(2027, 5, 15), PackageName = "Sunset Gala", Status = ReservationStatuses.Contracted, TotalContractCents = 900000, DepositPaidCents = 300000, CreatedAtUtc = now };

        db.EventReservations.AddRange(oasisQ2A, oasisQ2B, oasisCancelled, oasisQ4, grandviewQ2, sunsetQ2);

        db.Payments.AddRange(
            // Oasis Q2 succeeded payments ($1,500 + $1,000 = $2,500) + 1 refunded (excluded)
            new Payment { Id = Guid.NewGuid(), TenantId = _oasisTenantId, ReservationId = oasisQ2A.Id, Provider = PaymentProviders.Stub, ExternalCheckoutId = "cs_o1", PaymentType = "Deposit", AmountCents = 150000, Currency = "usd", Status = PaymentStatuses.Succeeded, TermsAcceptedAtUtc = now, CreatedAtUtc = now },
            new Payment { Id = Guid.NewGuid(), TenantId = _oasisTenantId, ReservationId = oasisQ2B.Id, Provider = PaymentProviders.Stub, ExternalCheckoutId = "cs_o2", PaymentType = "Deposit", AmountCents = 100000, Currency = "usd", Status = PaymentStatuses.Succeeded, TermsAcceptedAtUtc = now, CreatedAtUtc = now },
            new Payment { Id = Guid.NewGuid(), TenantId = _oasisTenantId, ReservationId = oasisQ2B.Id, Provider = PaymentProviders.Stub, ExternalCheckoutId = "cs_o_ref", PaymentType = "Balance", AmountCents = 50000, Currency = "usd", Status = PaymentStatuses.Refunded, TermsAcceptedAtUtc = now, CreatedAtUtc = now },
            // Oasis Q4 succeeded payment ($1,200)
            new Payment { Id = Guid.NewGuid(), TenantId = _oasisTenantId, ReservationId = oasisQ4.Id, Provider = PaymentProviders.Stub, ExternalCheckoutId = "cs_o_q4", PaymentType = "Deposit", AmountCents = 120000, Currency = "usd", Status = PaymentStatuses.Succeeded, TermsAcceptedAtUtc = now, CreatedAtUtc = now },
            // Grandview Q2 succeeded payment ($2,000)
            new Payment { Id = Guid.NewGuid(), TenantId = _grandviewTenantId, ReservationId = grandviewQ2.Id, Provider = PaymentProviders.Stub, ExternalCheckoutId = "cs_g1", PaymentType = "Deposit", AmountCents = 200000, Currency = "usd", Status = PaymentStatuses.Succeeded, TermsAcceptedAtUtc = now, CreatedAtUtc = now },
            // Sunset Q2 succeeded payment ($3,000) — unrelated owner
            new Payment { Id = Guid.NewGuid(), TenantId = _sunsetTenantId, ReservationId = sunsetQ2.Id, Provider = PaymentProviders.Stub, ExternalCheckoutId = "cs_s1", PaymentType = "Deposit", AmountCents = 300000, Currency = "usd", Status = PaymentStatuses.Succeeded, TermsAcceptedAtUtc = now, CreatedAtUtc = now });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task OwnerRollup_MatchesPerVenueSummariesExactly_RespectsDateRange_AndScopesStaffToMemberVenuesOnly()
    {
        using var client = CreateNoRedirectClient();
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner-rollup@oasisgrandhall.com", TestPassword);
        var staffCookie = await LoginAndGetCookieAsync(client, OasisHost, "staff-a@oasisgrandhall.com", TestPassword);

        // 1. Owner calls owner-rollup for Q2 2027
        var rollupResp = await SendAsync(client, HttpMethod.Get, "/api/admin/reports/owner-rollup?from=2027-04-01&to=2027-06-30", OasisHost, ownerCookie);
        rollupResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rollup = (await rollupResp.Content.ReadFromJsonAsync<OwnerRollupReportDto>())!;

        rollup.HasMultipleVenues.Should().BeTrue();
        rollup.Venues.Select(v => v.Slug).Should().BeEquivalentTo(["oasis-grand-hall", GrandviewSlug]);
        rollup.Venues.Should().NotContain(v => v.Slug == "sunset-pavilion");

        // 2. Compare each rollup row against each venue's own venue-summary endpoint (single definition of revenue)
        var oasisSummaryResp = await SendAsync(client, HttpMethod.Get, "/api/admin/reports/venue-summary?from=2027-04-01&to=2027-06-30", OasisHost, ownerCookie);
        oasisSummaryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var oasisSummary = (await oasisSummaryResp.Content.ReadFromJsonAsync<VenueRollupRowDto>())!;

        var grandviewSummaryResp = await SendAsync(client, HttpMethod.Get, $"/api/admin/reports/venue-summary?venue={GrandviewSlug}&from=2027-04-01&to=2027-06-30", OasisHost, ownerCookie);
        grandviewSummaryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var grandviewSummary = (await grandviewSummaryResp.Content.ReadFromJsonAsync<VenueRollupRowDto>())!;

        var rollupOasis = rollup.Venues.Single(v => v.Slug == "oasis-grand-hall");
        var rollupGrandview = rollup.Venues.Single(v => v.Slug == GrandviewSlug);

        rollupOasis.Should().Be(oasisSummary);
        rollupGrandview.Should().Be(grandviewSummary);

        rollupOasis.BookingCount.Should().Be(2);
        rollupOasis.ContractValueCents.Should().Be(800000);
        rollupOasis.CollectedRevenueCents.Should().Be(250000);

        rollupGrandview.BookingCount.Should().Be(1);
        rollupGrandview.ContractValueCents.Should().Be(450000);
        rollupGrandview.CollectedRevenueCents.Should().Be(200000);

        rollup.CombinedBookingCount.Should().Be(oasisSummary.BookingCount + grandviewSummary.BookingCount);
        rollup.CombinedContractValueCents.Should().Be(oasisSummary.ContractValueCents + grandviewSummary.ContractValueCents);
        rollup.CombinedCollectedRevenueCents.Should().Be(oasisSummary.CollectedRevenueCents + grandviewSummary.CollectedRevenueCents);

        // 3. Date range switch to Q4 2027 picks up only Oasis Q4 booking ($4,000 contract, $1,200 collected)
        var q4Resp = await SendAsync(client, HttpMethod.Get, "/api/admin/reports/owner-rollup?from=2027-10-01&to=2027-12-31", OasisHost, ownerCookie);
        q4Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var q4Rollup = (await q4Resp.Content.ReadFromJsonAsync<OwnerRollupReportDto>())!;
        q4Rollup.CombinedBookingCount.Should().Be(1);
        q4Rollup.CombinedContractValueCents.Should().Be(400000);
        q4Rollup.CombinedCollectedRevenueCents.Should().Be(120000);

        // 4. Invalid date range returns 400 BadRequest
        var badRangeResp = await SendAsync(client, HttpMethod.Get, "/api/admin/reports/owner-rollup?from=2027-07-01&to=2027-06-01", OasisHost, ownerCookie);
        badRangeResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Staff user (ReadOnly at Oasis ONLY) sees ONLY Oasis — never Grandview or Sunset
        var staffRollupResp = await SendAsync(client, HttpMethod.Get, "/api/admin/reports/owner-rollup?from=2027-04-01&to=2027-06-30", OasisHost, staffCookie);
        staffRollupResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var staffRollup = (await staffRollupResp.Content.ReadFromJsonAsync<OwnerRollupReportDto>())!;
        staffRollup.HasMultipleVenues.Should().BeFalse();
        staffRollup.Venues.Should().ContainSingle(v => v.Slug == "oasis-grand-hall");
        staffRollup.CombinedBookingCount.Should().Be(2);
        staffRollup.CombinedCollectedRevenueCents.Should().Be(250000);

        // 6. SSR /admin/rollup page renders read-only figures & explicit venue switch links
        var pageResp = await SendAsync(client, HttpMethod.Get, "/admin/rollup?from=2027-04-01&to=2027-06-30", OasisHost, ownerCookie);
        pageResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await pageResp.Content.ReadAsStringAsync();
        html.Should().Contain("All Locations Rollup");
        html.Should().Contain("/admin/pipeline?venue=grandview-manor");
        html.Should().Contain("/admin/pipeline?venue=oasis-grand-hall");
        html.Should().Contain("$4,500.00");
        html.Should().NotContain("Sunset Pavilion");
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        var resp = await SendAsync(client, HttpMethod.Post, "/api/auth/login", host, body: new LoginRequest(email, password, false));
        resp.StatusCode.Should().Be(HttpStatusCode.OK, $"login failed for {email} on {host}");
        var setCookies = resp.Headers.GetValues("Set-Cookie");
        return string.Join("; ", setCookies.Select(c => c.Split(';')[0]));
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string host,
        string? cookie = null,
        object? body = null)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Host = host;
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            req.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(req);
    }
}
