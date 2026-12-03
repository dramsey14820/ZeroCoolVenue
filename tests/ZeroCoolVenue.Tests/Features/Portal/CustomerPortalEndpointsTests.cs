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
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Portal;

public sealed class CustomerPortalEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;
    private Guid _customerAId;
    private Guid _customerBId;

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
                        ["Calendar:DefaultProvider"] = CalendarProviders.Stub,
                        ["Payments:DefaultProvider"] = PaymentProviders.Stub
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

        var custA = await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, fixedTime,
            "customera@example.com", TestPassword, "Customer A", AppRoles.VenueCustomer, _oasisTenantId);
        _customerAId = custA.Id;

        var custB = await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, fixedTime,
            "customerb@example.com", TestPassword, "Customer B", AppRoles.VenueCustomer, _oasisTenantId);
        _customerBId = custB.Id;

        await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, fixedTime,
            "admin@oasisgrandhall.com", TestPassword, "Oasis Admin", AppRoles.VenueAdmin, _oasisTenantId);

        await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, fixedTime,
            "grandviewcust@example.com", TestPassword, "Grandview Customer", AppRoles.VenueCustomer, _grandviewTenantId);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task PortalOverviewAndRequestUpdate_EnforcesStrictPerCustomerOwnership()
    {
        // Arrange: Customer A and Customer B each submit an inquiry on Oasis Grand Hall
        using var clientA = await CreateAuthenticatedClientAsync(OasisHost, "customera@example.com");
        using var clientB = await CreateAuthenticatedClientAsync(OasisHost, "customerb@example.com");

        var inqA = await (await clientA.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest("Customer A", "customera@example.com", null, "Wedding", new DateOnly(2027, 5, 15), "150", "Initial notes")))
            .Content.ReadFromJsonAsync<InquiryResponse>();

        var inqB = await (await clientB.PostAsJsonAsync(
            "/api/inquiries",
            new SubmitInquiryRequest("Customer B", "customerb@example.com", null, "Gala", new DateOnly(2027, 6, 20), "200", "Private B notes")))
            .Content.ReadFromJsonAsync<InquiryResponse>();

        // Act
        var overviewA = await clientA.GetFromJsonAsync<CustomerPortalOverviewResponse>("/api/portal/overview");
        var updateOwnResp = await clientA.PutAsJsonAsync(
            $"/api/portal/requests/{inqA!.LeadId}",
            new UpdateCustomerRequestInput("Luxury Wedding", new DateOnly(2027, 5, 22), "180-200", "Updated notes"));
        var updateOtherResp = await clientA.PutAsJsonAsync(
            $"/api/portal/requests/{inqB!.LeadId}",
            new UpdateCustomerRequestInput("Tampered", null, null, "Hacked"));

        // Assert
        overviewA.Should().NotBeNull();
        overviewA!.Requests.Should().ContainSingle(r => r.Id == inqA.LeadId);
        overviewA.Requests.Should().NotContain(r => r.Id == inqB.LeadId);

        updateOwnResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedOwn = await updateOwnResp.Content.ReadFromJsonAsync<CustomerLeadDto>();
        updatedOwn!.EventType.Should().Be("Luxury Wedding");
        updatedOwn.Notes.Should().Be("Updated notes");

        updateOtherResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CancelTour_EnforcesMinLeadHoursNoticeRule()
    {
        // Arrange: seed 1 near tour (12h away) and 1 far tour (72h away) for Customer A
        var nearTourId = Guid.NewGuid();
        var farTourId = Guid.NewGuid();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var lead = new Lead
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                CustomerUserId = _customerAId,
                FullName = "Customer A",
                Email = "customera@example.com",
                Source = LeadSources.TourBooking,
                Status = LeadStatuses.TourScheduled,
                CreatedAtUtc = FixedUtcNow
            };
            db.Leads.Add(lead);
            db.TourBookings.AddRange(
                new TourBooking
                {
                    Id = nearTourId,
                    TenantId = _oasisTenantId,
                    LeadId = lead.Id,
                    CustomerUserId = _customerAId,
                    TourStartUtc = FixedUtcNow.AddHours(12),
                    TourEndUtc = FixedUtcNow.AddHours(13),
                    Status = TourBookingStatuses.Confirmed,
                    CreatedAtUtc = FixedUtcNow
                },
                new TourBooking
                {
                    Id = farTourId,
                    TenantId = _oasisTenantId,
                    LeadId = lead.Id,
                    CustomerUserId = _customerAId,
                    TourStartUtc = FixedUtcNow.AddHours(72),
                    TourEndUtc = FixedUtcNow.AddHours(73),
                    Status = TourBookingStatuses.Confirmed,
                    CreatedAtUtc = FixedUtcNow
                });
            await db.SaveChangesAsync();
        }

        using var clientA = await CreateAuthenticatedClientAsync(OasisHost, "customera@example.com");

        // Act
        var nearCancel = await clientA.PostAsync($"/api/portal/tours/{nearTourId}/cancel", null);
        var farCancel = await clientA.PostAsync($"/api/portal/tours/{farTourId}/cancel", null);

        // Assert
        nearCancel.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        farCancel.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = await farCancel.Content.ReadFromJsonAsync<CustomerTourDto>();
        cancelled!.Status.Should().Be(TourBookingStatuses.Cancelled);
    }

    [Fact]
    public async Task ReservationOptionsAndBalancePayment_EnforcesContractLockAndInitiatesCheckout()
    {
        // Arrange: create a DateHeld reservation for Customer A on Oasis Grand Hall
        Guid reservationId;
        Guid spaceId;
        Guid packageId;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            spaceId = await db.VenueSpaces.IgnoreQueryFilters()
                .Where(s => s.TenantId == _oasisTenantId)
                .Select(s => s.Id)
                .FirstAsync();

            var pkg = new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                Slug = "test-priced-package",
                Name = "Test Priced Package",
                GuestTierLabel = "Up to 250 Guests",
                IncludedSpacesJson = "[]",
                FeaturesJson = "[]",
                PriceDisplay = "$6,500",
                PriceCents = 650000,
                SortOrder = 99,
                IsActive = true
            };
            db.EventPackages.Add(pkg);
            packageId = pkg.Id;

            var lead = new Lead
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                CustomerUserId = _customerAId,
                FullName = "Customer A",
                Email = "customera@example.com",
                Source = LeadSources.Inquiry,
                Status = LeadStatuses.Booked,
                CreatedAtUtc = FixedUtcNow
            };
            var res = new EventReservation
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                LeadId = lead.Id,
                CustomerUserId = _customerAId,
                EventDate = new DateOnly(2027, 10, 9),
                SelectedSpaceIdsJson = "[]",
                PackageName = "Event Date Hold",
                SelectedOptionsJson = "[]",
                Status = ReservationStatuses.DateHeld,
                TotalContractCents = 350000,
                DepositPaidCents = 50000,
                BalanceDueDate = new DateOnly(2027, 9, 9),
                CreatedAtUtc = FixedUtcNow
            };
            reservationId = res.Id;
            db.Leads.Add(lead);
            db.EventReservations.Add(res);
            await db.SaveChangesAsync();
        }

        using var clientA = await CreateAuthenticatedClientAsync(OasisHost, "customera@example.com");

        // Act 1: Update spaces/package while DateHeld -> 200 OK
        var updateOptsResp = await clientA.PutAsJsonAsync(
            $"/api/portal/reservations/{reservationId}/options",
            new UpdateReservationOptionsRequest([spaceId], packageId, ["LED Uplighting"]));

        // Act 2: Pay remaining balance ($6,000 = 600000 cents) -> 201 Created
        var payResp = await clientA.PostAsJsonAsync(
            $"/api/portal/reservations/{reservationId}/pay",
            new CustomerInitiatePaymentRequest(PaymentTypes.Balance, AcceptedNonRefundableTerms: true));

        // Act 3: Contract the reservation -> subsequent option edit returns 409 Conflict
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var res = await db.EventReservations.IgnoreQueryFilters().SingleAsync(r => r.Id == reservationId);
            res.Status = ReservationStatuses.Contracted;
            await db.SaveChangesAsync();
        }

        var lockedEditResp = await clientA.PutAsJsonAsync(
            $"/api/portal/reservations/{reservationId}/options",
            new UpdateReservationOptionsRequest([spaceId], packageId, ["Extra Hour"]));

        // Assert
        updateOptsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateOptsResp.Content.ReadFromJsonAsync<CustomerReservationDto>();
        updated!.PackageId.Should().Be(packageId);
        updated.TotalContractCents.Should().Be(650000);
        updated.RemainingBalanceCents.Should().Be(600000);

        payResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var checkout = await payResp.Content.ReadFromJsonAsync<CheckoutSessionResponse>();
        checkout!.AmountCents.Should().Be(600000);
        checkout.PaymentType.Should().Be(PaymentTypes.Balance);

        lockedEditResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task PortalEndpoints_BlockAnonymousVenueAdminAndCrossTenantCustomer()
    {
        // Arrange
        using var anonClient = CreateClient(OasisHost);
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewCust = await CreateAuthenticatedClientAsync(GrandviewHost, "grandviewcust@example.com");

        // Act
        var anonResp = await anonClient.GetAsync("/api/portal/overview");
        var adminResp = await oasisAdmin.GetAsync("/api/portal/overview");

        using var crossTenantReq = new HttpRequestMessage(HttpMethod.Get, "/api/portal/overview");
        crossTenantReq.Headers.Host = OasisHost;
        var crossTenantResp = await grandviewCust.SendAsync(crossTenantReq);

        // Assert
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        adminResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        crossTenantResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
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
