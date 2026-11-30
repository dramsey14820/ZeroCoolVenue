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
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Calendar;

public sealed class CalendarEndpointsTests : IAsyncLifetime, IAsyncDisposable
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
        oasis.ProviderConfigJson = """{"Storage":{"Provider":"LocalDisk"},"Notifications":{"EmailProvider":"Stub","SmsProvider":"Stub"}}""";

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
    public async Task UpdateConfig_EncryptsAccessTokenAndPreservesStorageAndNotificationsSections()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        const string rawToken = "ya29.super-secret-google-oauth-token-12345";

        // Act
        var putResp = await adminClient.PutAsJsonAsync(
            "/api/admin/calendar/config",
            new UpdateCalendarConfigRequest(
                Provider: CalendarProviders.GoogleCalendar,
                CalendarId: "oasis@group.calendar.google.com",
                SyncBusySlots: true,
                SyncConfirmedTours: true,
                AccessToken: rawToken));

        // Assert
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var getResp = await adminClient.GetFromJsonAsync<CalendarConfigResponse>("/api/admin/calendar/config");
        getResp.Should().NotBeNull();
        getResp!.Provider.Should().Be(CalendarProviders.GoogleCalendar);
        getResp.CalendarId.Should().Be("oasis@group.calendar.google.com");
        getResp.HasAccessToken.Should().BeTrue();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _oasisTenantId);
        tenant.ProviderConfigJson.Should().NotContain(rawToken);
        tenant.ProviderConfigJson.Should().Contain("\"Storage\"");
        tenant.ProviderConfigJson.Should().Contain("\"Notifications\"");
        tenant.ProviderConfigJson.Should().Contain("\"Calendar\"");
    }

    [Fact]
    public async Task UpdateConfig_InvalidProviderOrMissingCredentials_Returns400BadRequest()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        // Act
        var missingTokenResp = await adminClient.PutAsJsonAsync(
            "/api/admin/calendar/config",
            new UpdateCalendarConfigRequest(CalendarProviders.MicrosoftGraph, "events@oasisgrandhall.com", true, true, null));

        var invalidProviderResp = await adminClient.PutAsJsonAsync(
            "/api/admin/calendar/config",
            new UpdateCalendarConfigRequest("Yahoo", "primary", true, true, "token"));

        // Assert
        missingTokenResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidProviderResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ExternalBusySlots_BlockTourSlot_AndConfirmedTourSyncsAndDeletesExternalEvent()
    {
        // Arrange: seed an external busy block on StubCalendarStore for Oasis Grand Hall at 11:00 AM CST on 2026-12-04
        var stubStore = _factory.Services.GetRequiredService<StubCalendarStore>();
        var busyStartUtc = new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero); // 11:00 AM CST
        var busyEndUtc = new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);
        stubStore.AddBusySlot(OasisGrandHallSeeder.OasisSlug, new CalendarBusySlot(busyStartUtc, busyEndUtc, "External Maintenance"));

        using var publicClient = CreateClient(OasisHost);

        // Act 1: check slots for 2026-12-04
        var slots = await publicClient.GetFromJsonAsync<TourDaySlotsResponse>("/api/tours/slots?date=2026-12-04");

        // Assert 1: 11:00 AM CST is blocked as ExternalCalendarBusy
        slots.Should().NotBeNull();
        var blockedSlot = slots!.Slots.Single(s => s.StartUtc == busyStartUtc);
        blockedSlot.IsAvailable.Should().BeFalse();
        blockedSlot.UnavailableReason.Should().Be(TourSlotUnavailableReasons.ExternalCalendarBusy);

        // Act 2: book open 12:00 PM CST slot
        var openSlotUtc = new DateTimeOffset(2026, 12, 4, 18, 0, 0, TimeSpan.Zero);
        var bookResp = await publicClient.PostAsJsonAsync(
            "/api/tours/book",
            new BookTourRequest(openSlotUtc, "Casey Monroe", "casey@example.com", null, "Wedding", null, null, null));
        bookResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var booked = await bookResp.Content.ReadFromJsonAsync<TourBookingResponse>();

        // Assert 2: TourBooking persisted ExternalCalendarEventId and stub store contains the event
        string? externalEventId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TourBookings.IgnoreQueryFilters().SingleAsync(b => b.Id == booked!.BookingId);
            externalEventId = entity.ExternalCalendarEventId;
            externalEventId.Should().NotBeNullOrWhiteSpace();
            stubStore.HasEvent(OasisGrandHallSeeder.OasisSlug, externalEventId!).Should().BeTrue();
        }

        // Act 3: VenueAdmin cancels the tour -> external calendar event is removed
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        var cancelResp = await adminClient.PostAsync($"/api/admin/tours/{booked!.BookingId}/cancel", null);
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Assert 3
        stubStore.HasEvent(OasisGrandHallSeeder.OasisSlug, externalEventId!).Should().BeFalse();
    }

    [Fact]
    public async Task CalendarAdminEndpoints_BlockAnonymousAndCrossTenantCallers()
    {
        // Arrange
        using var anonClient = CreateClient(OasisHost);
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        // Act
        var anonResp = await anonClient.GetAsync("/api/admin/calendar/config");

        using var crossTenantReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/calendar/config");
        crossTenantReq.Headers.Host = OasisHost;
        var crossTenantResp = await grandviewAdmin.SendAsync(crossTenantReq);

        // Assert
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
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
