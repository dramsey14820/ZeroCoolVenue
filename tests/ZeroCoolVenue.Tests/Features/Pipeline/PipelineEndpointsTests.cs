using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Pipeline;

public sealed class PipelineEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Calendar:DefaultProvider"] = CalendarProviders.Stub
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(fixedTime);

                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, fixedTime, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            MaxAdminSeats = 3,
            TimeZoneId = "America/Chicago",
            ContactEmail = "events@grandviewmanor.com",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Historic Charm",
                PrimaryColor: "#2E4A3B",
                SecondaryColor: "#F4F6F4",
                AccentColor: "#D4AF37",
                TextColor: "#1F2421",
                HeadingFont: "'Playfair Display', serif",
                BodyFont: "'Inter', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(75000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = fixedTime.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = _grandviewTenantId,
                    HostName = GrandviewHost,
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });
        await db.SaveChangesAsync();

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);
        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "admin@oasisgrandhall.com",
            TestPassword,
            "Oasis Admin",
            AppRoles.VenueAdmin,
            _oasisTenantId);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "admin@grandviewmanor.com",
            TestPassword,
            "Grandview Admin",
            AppRoles.VenueAdmin,
            _grandviewTenantId);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task CheckDateAvailability_ReflectsReservedAndExternalBusyDatesWithNearbyAlternatives()
    {
        // Arrange: create a lead + DateHeld reservation on 2027-06-19, and external calendar busy on 2027-06-20
        using var publicClient = CreateClient(OasisHost);
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        var inquiryResp = await publicClient.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest("Avery Quinn", "avery@example.com", null, "Wedding", new DateOnly(2027, 6, 19), "200", null));
        inquiryResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var inquiry = await inquiryResp.Content.ReadFromJsonAsync<InquiryResponse>();

        var holdResp = await adminClient.PostAsJsonAsync(
            "/api/admin/pipeline/reservations",
            new CreateReservationRequest(
                LeadId: inquiry!.LeadId,
                EventDate: new DateOnly(2027, 6, 19),
                SelectedSpaceIds: null,
                PackageId: null,
                PackageName: "Signature Grand Package",
                SelectedOptions: ["Uplighting"],
                Status: ReservationStatuses.DateHeld,
                TotalContractCents: 650000,
                DepositPaidCents: 50000));
        holdResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var stubStore = _factory.Services.GetRequiredService<StubCalendarStore>();
        stubStore.AddBusySlot(
            OasisGrandHallSeeder.OasisSlug,
            new CalendarBusySlot(
                new DateTimeOffset(2027, 6, 20, 18, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2027, 6, 20, 23, 0, 0, TimeSpan.Zero),
                "External Corporate Gala"));

        // Act
        var openAvail = await publicClient.GetFromJsonAsync<DateAvailabilityResponse>("/api/availability?date=2027-06-18");
        var reservedAvail = await publicClient.GetFromJsonAsync<DateAvailabilityResponse>("/api/availability?date=2027-06-19");
        var externalBusyAvail = await publicClient.GetFromJsonAsync<DateAvailabilityResponse>("/api/availability?date=2027-06-20");

        // Assert
        openAvail.Should().NotBeNull();
        openAvail!.IsAvailable.Should().BeTrue();
        openAvail.UnavailableReason.Should().BeNull();

        reservedAvail.Should().NotBeNull();
        reservedAvail!.IsAvailable.Should().BeFalse();
        reservedAvail.UnavailableReason.Should().Be(DateUnavailableReasons.Reserved);
        reservedAvail.NearbyAvailableDates.Should().NotBeEmpty();
        reservedAvail.NearbyAvailableDates.Should().NotContain(new DateOnly(2027, 6, 19));
        reservedAvail.NearbyAvailableDates.Should().NotContain(new DateOnly(2027, 6, 20));

        externalBusyAvail.Should().NotBeNull();
        externalBusyAvail!.IsAvailable.Should().BeFalse();
        externalBusyAvail.UnavailableReason.Should().Be(DateUnavailableReasons.ExternalCalendarBusy);
    }

    [Fact]
    public async Task SubmitInquiry_CreatesTenantScopedLeadVisibleOnlyToTargetTenant()
    {
        // Arrange
        using var publicClient = CreateClient(OasisHost);
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        // Act
        var submitResp = await publicClient.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest(
                FullName: "Riley Parker",
                Email: "riley@example.com",
                Phone: "+14055550177",
                EventType: "Gala",
                PreferredEventDate: new DateOnly(2027, 9, 12),
                GuestCountRange: "250-300",
                Notes: "Annual charity gala."));

        // Assert
        submitResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var inquiry = await submitResp.Content.ReadFromJsonAsync<InquiryResponse>();
        inquiry.Should().NotBeNull();
        inquiry!.Source.Should().Be(LeadSources.Inquiry);
        inquiry.Status.Should().Be(LeadStatuses.New);

        var oasisLeads = await oasisAdmin.GetFromJsonAsync<List<AdminLeadResponse>>("/api/admin/pipeline/leads");
        oasisLeads.Should().ContainSingle(l => l.Id == inquiry.LeadId && l.Email == "riley@example.com");

        var grandviewLeads = await grandviewAdmin.GetFromJsonAsync<List<AdminLeadResponse>>("/api/admin/pipeline/leads");
        grandviewLeads.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateReservation_CalculatesBalanceDueDateAndRejectsDoubleHoldWith409Conflict()
    {
        // Arrange
        using var publicClient = CreateClient(OasisHost);
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        var lead1Resp = await publicClient.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest("Lead One", "lead1@example.com", null, "Wedding", new DateOnly(2027, 7, 10), "150", null));
        var lead1 = await lead1Resp.Content.ReadFromJsonAsync<InquiryResponse>();

        var lead2Resp = await publicClient.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest("Lead Two", "lead2@example.com", null, "Wedding", new DateOnly(2027, 7, 10), "180", null));
        var lead2 = await lead2Resp.Content.ReadFromJsonAsync<InquiryResponse>();

        // Act 1: Hold 2027-07-10
        var firstHold = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/pipeline/reservations",
            new CreateReservationRequest(
                lead1!.LeadId,
                new DateOnly(2027, 7, 10),
                null,
                null,
                "All-Inclusive Estate Experience",
                null,
                ReservationStatuses.DateHeld,
                950000,
                50000));

        // Act 2: Attempt second DateHeld on the exact same date
        var duplicateHold = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/pipeline/reservations",
            new CreateReservationRequest(
                lead2!.LeadId,
                new DateOnly(2027, 7, 10),
                null,
                null,
                "Signature Grand Package",
                null,
                ReservationStatuses.DateHeld,
                650000,
                50000));

        // Assert
        firstHold.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await firstHold.Content.ReadFromJsonAsync<AdminReservationResponse>();
        created.Should().NotBeNull();
        created!.BalanceDueDate.Should().Be(new DateOnly(2027, 6, 10)); // 30 days before 2027-07-10

        var leads = await oasisAdmin.GetFromJsonAsync<List<AdminLeadResponse>>("/api/admin/pipeline/leads");
        leads!.Single(l => l.Id == lead1.LeadId).Status.Should().Be(LeadStatuses.Booked);

        duplicateHold.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task UpdateLeadStatus_AndAdminAuthGuards_EnforceValidationAndTenantIsolation()
    {
        // Arrange
        using var publicClient = CreateClient(OasisHost);
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        var leadResp = await publicClient.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest("Devon Clark", "devon@example.com", null, "Reception", null, null, null));
        var lead = await leadResp.Content.ReadFromJsonAsync<InquiryResponse>();

        // Act
        var validUpdate = await oasisAdmin.PutAsJsonAsync(
            $"/api/admin/pipeline/leads/{lead!.LeadId}/status",
            new UpdateLeadStatusRequest(LeadStatuses.ProposalSent));

        var invalidUpdate = await oasisAdmin.PutAsJsonAsync(
            $"/api/admin/pipeline/leads/{lead.LeadId}/status",
            new UpdateLeadStatusRequest("UnknownStatus"));

        var anonAdminResp = await publicClient.GetAsync("/api/admin/pipeline/leads");

        using var crossTenantReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/pipeline/leads");
        crossTenantReq.Headers.Host = OasisHost;
        var crossTenantResp = await grandviewAdmin.SendAsync(crossTenantReq);

        // Assert
        validUpdate.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await validUpdate.Content.ReadFromJsonAsync<AdminLeadResponse>();
        updated!.Status.Should().Be(LeadStatuses.ProposalSent);

        invalidUpdate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        anonAdminResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        crossTenantResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task MonthAvailability_ReturnsTenantScopedReservedDatesOnly()
    {
        // Arrange
        using var oasisPublic = CreateClient(OasisHost);
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewPublic = CreateClient(GrandviewHost);
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        var oasisLeadResp = await oasisPublic.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest("June Couple", "june@example.com", null, "Wedding", new DateOnly(2027, 6, 14), "200", null));
        var oasisLead = await oasisLeadResp.Content.ReadFromJsonAsync<InquiryResponse>();

        var grandviewLeadResp = await grandviewPublic.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest("Other Tenant", "other@example.com", null, "Gala", new DateOnly(2027, 6, 15), "150", null));
        var grandviewLead = await grandviewLeadResp.Content.ReadFromJsonAsync<InquiryResponse>();

        await oasisAdmin.PostAsJsonAsync(
            "/api/admin/pipeline/reservations",
            new CreateReservationRequest(oasisLead!.LeadId, new DateOnly(2027, 6, 14), null, null, "Gold", null, ReservationStatuses.DateHeld, 500000, 50000));

        await oasisAdmin.PostAsJsonAsync(
            "/api/admin/pipeline/reservations",
            new CreateReservationRequest(oasisLead.LeadId, new DateOnly(2027, 6, 20), null, null, "Silver", null, ReservationStatuses.Cancelled, 300000, 0));

        await grandviewAdmin.PostAsJsonAsync(
            "/api/admin/pipeline/reservations",
            new CreateReservationRequest(grandviewLead!.LeadId, new DateOnly(2027, 6, 15), null, null, "Grandview", null, ReservationStatuses.Contracted, 600000, 50000));

        // Act
        var response = await oasisPublic.GetAsync("/api/availability/month?year=2027&month=6");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await response.Content.ReadFromJsonAsync<MonthAvailabilityResponse>();
        payload.Should().NotBeNull();
        payload!.Year.Should().Be(2027);
        payload.Month.Should().Be(6);
        payload.ReservedDates.Should().Contain(new DateOnly(2027, 6, 14));
        payload.ReservedDates.Should().NotContain(new DateOnly(2027, 6, 20));
        payload.ReservedDates.Should().NotContain(new DateOnly(2027, 6, 15));
    }

    [Fact]
    public async Task MonthAvailability_WhenYearOrMonthOutOfRange_ReturnsBadRequest()
    {
        using var oasisPublic = CreateClient(OasisHost);

        var badMonth = await oasisPublic.GetAsync("/api/availability/month?year=2027&month=13");
        var badYear = await oasisPublic.GetAsync("/api/availability/month?year=1999&month=6");

        badMonth.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badYear.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private HttpClient CreateClient(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string host, string email)
    {
        var client = CreateClient(host);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
