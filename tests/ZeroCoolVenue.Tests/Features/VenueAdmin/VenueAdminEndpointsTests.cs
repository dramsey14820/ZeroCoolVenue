using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.VenueAdmin;

public sealed class VenueAdminEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;
    private Guid _oasisAdminId;
    private Guid _grandviewAdminId;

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
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        oasis.MaxAdminSeats = 2;
        await db.SaveChangesAsync();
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
                Tagline: "Historic Charm for Modern Events",
                PrimaryColor: "#2E4A3B",
                SecondaryColor: "#F4F6F4",
                AccentColor: "#D4AF37",
                TextColor: "#1F2421",
                HeadingFont: "'Playfair Display', serif",
                BodyFont: "'Inter', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(75000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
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

        var oasisAdmin = await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "admin@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
        _oasisAdminId = oasisAdmin.Id;

        var grandviewAdmin = await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "admin@grandviewmanor.com",
            password: TestPassword,
            fullName: "Grandview Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _grandviewTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
        _grandviewAdminId = grandviewAdmin.Id;

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "customer@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Customer",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task UpdateSettings_ValidBrandingAndRules_PersistsAndImmediatelyRefreshesStorefrontTheme()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, OasisHost, "admin@oasisgrandhall.com", TestPassword);

        // Warm up host cache
        using var warmRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        warmRequest.Headers.Host = OasisHost;
        var warmResponse = await client.SendAsync(warmRequest);
        warmResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var updatePayload = new UpdateVenueSettingsRequest(
            Name: "Oasis Grand Hall Oklahoma",
            TimeZoneId: "America/Chicago",
            ContactPhone: "(405) 555-0199",
            ContactEmail: "bookings@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            Branding: new VenueBrandingDto(
                Tagline: "Elevated Celebrations in OKC",
                PrimaryColor: "#7A1C2E",
                SecondaryColor: "#F9F6F2",
                AccentColor: "#D4AF37",
                TextColor: "#1D1D1D",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif",
                LogoUrl: "/images/oasis-logo.svg",
                FaviconUrl: "/images/favicon.ico"),
            BookingRules: new VenueBookingRulesDto([1, 2, 3, 4, 5, 6], 10, 18, 60, 24),
            PaymentRules: new VenuePaymentRulesDto(60000, true, 45));

        using var putRequest = new HttpRequestMessage(HttpMethod.Put, "/api/admin/settings")
        {
            Content = JsonContent.Create(updatePayload)
        };
        putRequest.Headers.Host = OasisHost;
        putRequest.Headers.Add("Cookie", adminCookie);

        // Act
        var putResponse = await client.SendAsync(putRequest);
        var updated = await putResponse.Content.ReadFromJsonAsync<VenueSettingsResponse>();

        // Assert
        putResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        updated.Should().NotBeNull();
        updated!.Name.Should().Be("Oasis Grand Hall Oklahoma");
        updated.Branding.PrimaryColor.Should().Be("#7A1C2E");
        updated.Branding.Tagline.Should().Be("Elevated Celebrations in OKC");
        updated.BookingRules.StartHourLocal.Should().Be(10);
        updated.PaymentRules.DepositAmountCents.Should().Be(60000);

        using var storefrontRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        storefrontRequest.Headers.Host = OasisHost;
        var storefrontResponse = await client.SendAsync(storefrontRequest);
        var html = await storefrontResponse.Content.ReadAsStringAsync();

        storefrontResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("--brand-primary: #7A1C2E");
        html.Should().Contain("Elevated Celebrations in OKC");
    }

    [Fact]
    public async Task UpdateSettings_InvalidHexColorOrBookingHours_Returns400AndLeavesSettingsUnchanged()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, OasisHost, "admin@oasisgrandhall.com", TestPassword);

        var invalidColorPayload = new UpdateVenueSettingsRequest(
            Name: "Oasis Grand Hall",
            TimeZoneId: "America/Chicago",
            ContactPhone: "(405) 555-0100",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "6009 Northwest Expy",
            CityStateZip: "Oklahoma City, OK 73132",
            Branding: new VenueBrandingDto(
                Tagline: "Bad Color",
                PrimaryColor: "not-a-hex",
                SecondaryColor: "#F8F5F0",
                AccentColor: "#C5A059",
                TextColor: "#222222",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif"),
            BookingRules: new VenueBookingRulesDto([1, 2, 3], 11, 19, 60, 48),
            PaymentRules: new VenuePaymentRulesDto(50000, true, 30));

        var invalidHoursPayload = invalidColorPayload with
        {
            Branding = invalidColorPayload.Branding with { PrimaryColor = "#1B365D" },
            BookingRules = new VenueBookingRulesDto([1, 2, 3], 19, 11, 60, 48)
        };

        // Act
        using var req1 = new HttpRequestMessage(HttpMethod.Put, "/api/admin/settings")
        {
            Content = JsonContent.Create(invalidColorPayload)
        };
        req1.Headers.Host = OasisHost;
        req1.Headers.Add("Cookie", adminCookie);
        var resp1 = await client.SendAsync(req1);

        using var req2 = new HttpRequestMessage(HttpMethod.Put, "/api/admin/settings")
        {
            Content = JsonContent.Create(invalidHoursPayload)
        };
        req2.Headers.Host = OasisHost;
        req2.Headers.Add("Cookie", adminCookie);
        var resp2 = await client.SendAsync(req2);

        // Assert
        resp1.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        resp2.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/settings");
        getReq.Headers.Host = OasisHost;
        getReq.Headers.Add("Cookie", adminCookie);
        var getResp = await client.SendAsync(getReq);
        var settings = await getResp.Content.ReadFromJsonAsync<VenueSettingsResponse>();
        settings!.Branding.PrimaryColor.Should().Be("#093d2f");
    }

    [Fact]
    public async Task AddTeamMember_EnforcesMaxAdminSeatsQuotaAndReturns409WhenFull()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, OasisHost, "admin@oasisgrandhall.com", TestPassword);

        // Act 1: Add second VenueAdmin (2 / 2 seats)
        using var addSecond = new HttpRequestMessage(HttpMethod.Post, "/api/admin/team")
        {
            Content = JsonContent.Create(new AddVenueAdminRequest("Alex Coordinator", "alex@oasisgrandhall.com", TestPassword))
        };
        addSecond.Headers.Host = OasisHost;
        addSecond.Headers.Add("Cookie", adminCookie);
        var secondResponse = await client.SendAsync(addSecond);
        var secondMember = await secondResponse.Content.ReadFromJsonAsync<VenueTeamMemberResponse>();

        // Act 2: Attempt to add third VenueAdmin (exceeds MaxAdminSeats = 2)
        using var addThird = new HttpRequestMessage(HttpMethod.Post, "/api/admin/team")
        {
            Content = JsonContent.Create(new AddVenueAdminRequest("Morgan Manager", "morgan@oasisgrandhall.com", TestPassword))
        };
        addThird.Headers.Host = OasisHost;
        addThird.Headers.Add("Cookie", adminCookie);
        var thirdResponse = await client.SendAsync(addThird);

        // Assert
        secondResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        secondMember.Should().NotBeNull();
        secondMember!.Email.Should().Be("alex@oasisgrandhall.com");
        secondMember.IsActive.Should().BeTrue();

        thirdResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var teamReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/team");
        teamReq.Headers.Host = OasisHost;
        teamReq.Headers.Add("Cookie", adminCookie);
        var teamResp = await client.SendAsync(teamReq);
        var team = await teamResp.Content.ReadFromJsonAsync<VenueTeamResponse>();
        team!.UsedAdminSeats.Should().Be(2);
        team.MaxAdminSeats.Should().Be(2);
    }

    [Fact]
    public async Task SetTeamMemberStatus_EnforcesSelfLockoutCrossTenantIsolationAndReactivationQuota()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, OasisHost, "admin@oasisgrandhall.com", TestPassword);

        using var addSecond = new HttpRequestMessage(HttpMethod.Post, "/api/admin/team")
        {
            Content = JsonContent.Create(new AddVenueAdminRequest("Second Admin", "second@oasisgrandhall.com", TestPassword))
        };
        addSecond.Headers.Host = OasisHost;
        addSecond.Headers.Add("Cookie", adminCookie);
        var secondResp = await client.SendAsync(addSecond);
        secondResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var secondAdmin = (await secondResp.Content.ReadFromJsonAsync<VenueTeamMemberResponse>())!;

        // Act 1: Self-deactivation returns 400
        using var selfDeactivate = new HttpRequestMessage(HttpMethod.Patch, $"/api/admin/team/{_oasisAdminId}/status")
        {
            Content = JsonContent.Create(new SetVenueAdminStatusRequest(false))
        };
        selfDeactivate.Headers.Host = OasisHost;
        selfDeactivate.Headers.Add("Cookie", adminCookie);
        var selfResp = await client.SendAsync(selfDeactivate);

        // Act 2: Cross-tenant user deactivation returns 404
        using var crossTenantDeactivate = new HttpRequestMessage(HttpMethod.Patch, $"/api/admin/team/{_grandviewAdminId}/status")
        {
            Content = JsonContent.Create(new SetVenueAdminStatusRequest(false))
        };
        crossTenantDeactivate.Headers.Host = OasisHost;
        crossTenantDeactivate.Headers.Add("Cookie", adminCookie);
        var crossTenantResp = await client.SendAsync(crossTenantDeactivate);

        // Act 3: Deactivate secondAdmin, add thirdAdmin (fills 2/2 seats), then try reactivating secondAdmin -> 409
        using var deactivateSecond = new HttpRequestMessage(HttpMethod.Patch, $"/api/admin/team/{secondAdmin.UserId}/status")
        {
            Content = JsonContent.Create(new SetVenueAdminStatusRequest(false))
        };
        deactivateSecond.Headers.Host = OasisHost;
        deactivateSecond.Headers.Add("Cookie", adminCookie);
        var deactivateSecondResp = await client.SendAsync(deactivateSecond);

        using var addThird = new HttpRequestMessage(HttpMethod.Post, "/api/admin/team")
        {
            Content = JsonContent.Create(new AddVenueAdminRequest("Third Admin", "third@oasisgrandhall.com", TestPassword))
        };
        addThird.Headers.Host = OasisHost;
        addThird.Headers.Add("Cookie", adminCookie);
        var addThirdResp = await client.SendAsync(addThird);

        using var reactivateSecond = new HttpRequestMessage(HttpMethod.Patch, $"/api/admin/team/{secondAdmin.UserId}/status")
        {
            Content = JsonContent.Create(new SetVenueAdminStatusRequest(true))
        };
        reactivateSecond.Headers.Host = OasisHost;
        reactivateSecond.Headers.Add("Cookie", adminCookie);
        var reactivateSecondResp = await client.SendAsync(reactivateSecond);

        // Assert
        selfResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        crossTenantResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        deactivateSecondResp.StatusCode.Should().Be(HttpStatusCode.OK);
        addThirdResp.StatusCode.Should().Be(HttpStatusCode.Created);
        reactivateSecondResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task VenueAdminEndpoints_AnonymousCustomerAndCrossTenantAdmin_AreBlockedWith401And403()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var customerCookie = await LoginAsync(client, OasisHost, "customer@oasisgrandhall.com", TestPassword);
        var grandviewAdminCookie = await LoginAsync(client, GrandviewHost, "admin@grandviewmanor.com", TestPassword);

        // Act
        using var anonReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/settings");
        anonReq.Headers.Host = OasisHost;
        var anonResp = await client.SendAsync(anonReq);

        using var customerReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/settings");
        customerReq.Headers.Host = OasisHost;
        customerReq.Headers.Add("Cookie", customerCookie);
        var customerResp = await client.SendAsync(customerReq);

        using var crossTenantReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/settings");
        crossTenantReq.Headers.Host = OasisHost;
        crossTenantReq.Headers.Add("Cookie", grandviewAdminCookie);
        var crossTenantResp = await client.SendAsync(crossTenantReq);

        // Assert
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        customerResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        crossTenantResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static async Task<string> LoginAsync(HttpClient client, string host, string email, string password)
    {
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(email, password))
        };
        loginRequest.Headers.Host = host;

        var response = await client.SendAsync(loginRequest);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookie = ExtractCookieHeader(response);
        cookie.Should().NotBeNullOrWhiteSpace();
        return cookie;
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static string ExtractCookieHeader(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return string.Empty;
        }

        return string.Join("; ", setCookies.Select(c => c.Split(';', 2)[0]));
    }
}
