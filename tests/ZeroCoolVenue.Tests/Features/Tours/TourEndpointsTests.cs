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
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Tours;

public sealed class TourEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero); // Tue 12:00 PM CST

    private string _sqliteDbName = null!;
    private string _sqliteConnectionString = null!;
    private SqliteConnection _keepAliveConnection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        _sqliteDbName = $"tours_test_{Guid.NewGuid():N}";
        _sqliteConnectionString = $"Data Source={_sqliteDbName};Mode=Memory;Cache=Shared";
        _keepAliveConnection = new SqliteConnection(_sqliteConnectionString);
        await _keepAliveConnection.OpenAsync();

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
                        ["Notifications:DefaultFromEmail"] = "noreply@zerocoolvenue.local",
                        ["Notifications:DefaultFromName"] = "ZeroCoolVenue",
                        ["Notifications:DefaultFromPhoneNumber"] = "+15550000000"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(fixedTime);

                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_sqliteConnectionString));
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
        await _keepAliveConnection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task BookTour_ValidSlot_CreatesLeadAndBookingAndSendsNotifications()
    {
        // Arrange
        using var client = CreateClient(OasisHost);
        var slotStartUtc = new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero); // Fri 11:00 AM CST

        // Act
        var bookResponse = await client.PostAsJsonAsync(
            "/api/tours/book",
            new BookTourRequest(
                TourStartUtc: slotStartUtc,
                FullName: "Jordan Avery",
                Email: "jordan@example.com",
                Phone: "+14055550142",
                EventType: "Wedding",
                PreferredEventDate: new DateOnly(2027, 6, 19),
                GuestCountRange: "150-200",
                Notes: "Interested in Grand Ballroom and Courtyard."));

        // Assert
        bookResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var booked = await bookResponse.Content.ReadFromJsonAsync<TourBookingResponse>();
        booked.Should().NotBeNull();
        booked!.Status.Should().Be(TourBookingStatuses.Confirmed);
        booked.EmailConfirmationSent.Should().BeTrue();
        booked.SmsConfirmationSent.Should().BeTrue();
        booked.TourStartUtc.Should().Be(slotStartUtc);

        var slotsResponse = await client.GetFromJsonAsync<TourDaySlotsResponse>("/api/tours/slots?date=2026-12-04");
        slotsResponse.Should().NotBeNull();
        var bookedSlot = slotsResponse!.Slots.Single(s => s.StartUtc == slotStartUtc);
        bookedSlot.IsAvailable.Should().BeFalse();
        bookedSlot.UnavailableReason.Should().Be(TourSlotUnavailableReasons.AlreadyBooked);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notificationLogs = await db.NotificationLogs
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == _oasisTenantId && l.TemplateType == NotificationTemplates.TourConfirmation)
            .ToListAsync();
        notificationLogs.Should().HaveCount(2);
        notificationLogs.Select(l => l.Channel).Should().Contain([NotificationChannels.Email, NotificationChannels.Sms]);
    }

    [Fact]
    public async Task BookTour_DoubleBookingSameSlot_Returns409Conflict()
    {
        // Arrange
        var slotStartUtc = new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero); // Fri 12:00 PM CST
        using var client1 = CreateClient(OasisHost);
        using var client2 = CreateClient(OasisHost);

        var req1 = new BookTourRequest(slotStartUtc, "Guest One", "one@example.com", null, "Wedding", null, null, null);
        var req2 = new BookTourRequest(slotStartUtc, "Guest Two", "two@example.com", null, "Wedding", null, null, null);

        // Act: concurrent race requests
        var responses = await Task.WhenAll(
            client1.PostAsJsonAsync("/api/tours/book", req1),
            client2.PostAsJsonAsync("/api/tours/book", req2));

        // Assert: exactly one 201 Created and one 409 Conflict
        responses.Select(r => r.StatusCode)
            .Should()
            .BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);

        // Sequential retry also returns 409 Conflict
        var thirdResponse = await client1.PostAsJsonAsync("/api/tours/book", req2);
        thirdResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var confirmedCount = await db.TourBookings
            .IgnoreQueryFilters()
            .CountAsync(b => b.TenantId == _oasisTenantId
                             && b.Status == TourBookingStatuses.Confirmed
                             && b.TourStartUtc == slotStartUtc);
        confirmedCount.Should().Be(1);
    }

    [Fact]
    public async Task CancelTour_FreesSlotForRebooking_AndEnforcesTenantAndRoleIsolation()
    {
        // Arrange
        var slotStartUtc = new DateTimeOffset(2026, 12, 4, 19, 0, 0, TimeSpan.Zero); // Fri 1:00 PM CST
        using var publicClient = CreateClient(OasisHost);
        var firstBook = await publicClient.PostAsJsonAsync(
            "/api/tours/book",
            new BookTourRequest(slotStartUtc, "Taylor Brooks", "taylor@example.com", null, "Corporate", null, null, null));
        firstBook.StatusCode.Should().Be(HttpStatusCode.Created);
        var booking = await firstBook.Content.ReadFromJsonAsync<TourBookingResponse>();
        booking.Should().NotBeNull();

        // Anonymous admin check -> 401
        var anonAdminResp = await publicClient.GetAsync("/api/admin/tours");
        anonAdminResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Cross-tenant VenueAdmin (Grandview Manor on Oasis host) -> 403
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");
        using var crossTenantRequest = new HttpRequestMessage(HttpMethod.Get, "/api/admin/tours");
        crossTenantRequest.Headers.Host = OasisHost;
        var crossTenantResp = await grandviewAdmin.SendAsync(crossTenantRequest);
        crossTenantResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Act: Oasis VenueAdmin cancels the booking
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        var cancelResp = await oasisAdmin.PostAsync($"/api/admin/tours/{booking!.BookingId}/cancel", content: null);

        // Assert
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = await cancelResp.Content.ReadFromJsonAsync<AdminTourBookingResponse>();
        cancelled.Should().NotBeNull();
        cancelled!.Status.Should().Be(TourBookingStatuses.Cancelled);

        // Re-booking the exact same slot now succeeds with 201 Created
        var rebookResp = await publicClient.PostAsJsonAsync(
            "/api/tours/book",
            new BookTourRequest(slotStartUtc, "Morgan Ellis", "morgan@example.com", null, "Wedding", null, null, null));
        rebookResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task BookTour_InvalidInputsOrRulesViolation_Returns400BadRequest()
    {
        // Arrange
        using var client = CreateClient(OasisHost);
        var sundayUtc = new DateTimeOffset(2026, 12, 6, 17, 0, 0, TimeSpan.Zero); // Sunday (closed)
        var within48hUtc = new DateTimeOffset(2026, 12, 2, 17, 0, 0, TimeSpan.Zero); // < 48h notice
        var offHourUtc = new DateTimeOffset(2026, 12, 4, 15, 0, 0, TimeSpan.Zero); // 9:00 AM CST (before 11 AM)
        var validUtc = new DateTimeOffset(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);

        // Act
        var sundayResp = await client.PostAsJsonAsync("/api/tours/book", new BookTourRequest(sundayUtc, "Guest", "g@example.com", null, null, null, null, null));
        var noticeResp = await client.PostAsJsonAsync("/api/tours/book", new BookTourRequest(within48hUtc, "Guest", "g@example.com", null, null, null, null, null));
        var offHourResp = await client.PostAsJsonAsync("/api/tours/book", new BookTourRequest(offHourUtc, "Guest", "g@example.com", null, null, null, null, null));
        var badEmailResp = await client.PostAsJsonAsync("/api/tours/book", new BookTourRequest(validUtc, "Guest", "not-an-email", null, null, null, null, null));

        // Assert
        sundayResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        noticeResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        offHourResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badEmailResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var bookingCount = await db.TourBookings.IgnoreQueryFilters().CountAsync();
        bookingCount.Should().Be(0);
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
