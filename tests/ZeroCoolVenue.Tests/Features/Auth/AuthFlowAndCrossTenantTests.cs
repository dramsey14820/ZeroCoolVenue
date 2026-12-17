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
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed class AuthFlowAndCrossTenantTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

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

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            MaxAdminSeats = 4,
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

        await IdentitySeeder.EnsureUserAsync(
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

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "inactive@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Inactive Staff",
            role: AppRoles.VenueAdmin,
            tenantId: _oasisTenantId,
            isActive: false,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "owner@zerocoolvenue.com",
            password: TestPassword,
            fullName: "Platform Owner",
            role: AppRoles.Administrator,
            tenantId: null,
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
    public async Task RegisterCustomer_OnResolvedActiveTenant_BindsTenantIdIssuesCookieAndReturnsProfileFromMe()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var requestPayload = new RegisterCustomerRequest("Jordan Bride", "jordan@example.com", TestPassword);
        using var registerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(requestPayload)
        };
        registerRequest.Headers.Host = OasisHost;

        // Act
        var registerResponse = await client.SendAsync(registerRequest);
        var createdUser = await registerResponse.Content.ReadFromJsonAsync<AuthUserResponse>();

        // Assert
        registerResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        createdUser.Should().NotBeNull();
        createdUser!.TenantId.Should().Be(_oasisTenantId);
        createdUser.Roles.Should().Contain(AppRoles.VenueCustomer);

        var cookieHeader = ExtractCookieHeader(registerResponse);
        cookieHeader.Should().NotBeNullOrWhiteSpace();

        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meRequest.Headers.Host = OasisHost;
        meRequest.Headers.Add("Cookie", cookieHeader);

        var meResponse = await client.SendAsync(meRequest);
        var mePayload = await meResponse.Content.ReadFromJsonAsync<AuthUserResponse>();

        meResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        mePayload.Should().NotBeNull();
        mePayload!.TenantId.Should().Be(_oasisTenantId);
        mePayload.Roles.Should().Contain(AppRoles.VenueCustomer);

        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var persistedUser = await userManager.FindByEmailAsync("jordan@example.com");
        persistedUser.Should().NotBeNull();
        persistedUser!.TenantId.Should().Be(_oasisTenantId);
        (await userManager.IsInRoleAsync(persistedUser, AppRoles.VenueCustomer)).Should().BeTrue();
    }

    [Fact]
    public async Task Login_VenueAdminOnDifferentTenantHost_Returns401AndIssuesNoCookie()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("admin@oasisgrandhall.com", TestPassword))
        };
        loginRequest.Headers.Host = GrandviewHost;

        // Act
        var response = await client.SendAsync(loginRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();
    }

    [Fact]
    public async Task GetMe_WithReplayedAuthCookieOnDifferentTenantHost_Returns403Forbidden()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("admin@oasisgrandhall.com", TestPassword))
        };
        loginRequest.Headers.Host = OasisHost;

        var loginResponse = await client.SendAsync(loginRequest);
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookieHeader = ExtractCookieHeader(loginResponse);
        cookieHeader.Should().NotBeNullOrWhiteSpace();

        // Act
        using var crossTenantMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        crossTenantMeRequest.Headers.Host = GrandviewHost;
        crossTenantMeRequest.Headers.Add("Cookie", cookieHeader);

        var response = await client.SendAsync(crossTenantMeRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Administrator_WithNullTenantId_CanLoginAndAccessMeAcrossTenantHosts()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("owner@zerocoolvenue.com", TestPassword))
        };
        loginRequest.Headers.Host = OasisHost;

        // Act
        var loginResponse = await client.SendAsync(loginRequest);
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookieHeader = ExtractCookieHeader(loginResponse);

        using var oasisMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        oasisMeRequest.Headers.Host = OasisHost;
        oasisMeRequest.Headers.Add("Cookie", cookieHeader);
        var oasisMeResponse = await client.SendAsync(oasisMeRequest);
        var oasisUser = await oasisMeResponse.Content.ReadFromJsonAsync<AuthUserResponse>();

        using var grandviewMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        grandviewMeRequest.Headers.Host = GrandviewHost;
        grandviewMeRequest.Headers.Add("Cookie", cookieHeader);
        var grandviewMeResponse = await client.SendAsync(grandviewMeRequest);
        var grandviewUser = await grandviewMeResponse.Content.ReadFromJsonAsync<AuthUserResponse>();

        // Assert
        oasisMeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        oasisUser.Should().NotBeNull();
        oasisUser!.TenantId.Should().BeNull();
        oasisUser.Roles.Should().Contain(AppRoles.Administrator);

        grandviewMeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        grandviewUser.Should().NotBeNull();
        grandviewUser!.TenantId.Should().BeNull();
        grandviewUser.Roles.Should().Contain(AppRoles.Administrator);
    }

    [Fact]
    public async Task Login_InactiveUser_Returns401Unauthorized()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("inactive@oasisgrandhall.com", TestPassword))
        };
        loginRequest.Headers.Host = OasisHost;

        // Act
        var response = await client.SendAsync(loginRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();
    }

    [Fact]
    public async Task AnonymousMeReturns401_LogoutClearsSession_AndAuthPagesRenderWithTenantBranding()
    {
        // Arrange
        using var client = CreateNoRedirectClient();

        // Act 1: Anonymous /api/auth/me must return 401 (not 302 redirect)
        using var anonMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        anonMeRequest.Headers.Host = OasisHost;
        var anonMeResponse = await client.SendAsync(anonMeRequest);

        // Act 2: Login -> Logout -> /api/auth/me returns 401
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("admin@oasisgrandhall.com", TestPassword))
        };
        loginRequest.Headers.Host = OasisHost;
        var loginResponse = await client.SendAsync(loginRequest);
        var cookieHeader = ExtractCookieHeader(loginResponse);

        using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutRequest.Headers.Host = OasisHost;
        logoutRequest.Headers.Add("Cookie", cookieHeader);
        var logoutResponse = await client.SendAsync(logoutRequest);

        using var afterLogoutMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        afterLogoutMeRequest.Headers.Host = OasisHost;
        var afterLogoutMeResponse = await client.SendAsync(afterLogoutMeRequest);

        // Act 3: SSR pages render with tenant branding
        using var loginPageRequest = new HttpRequestMessage(HttpMethod.Get, "/login");
        loginPageRequest.Headers.Host = OasisHost;
        var loginPageResponse = await client.SendAsync(loginPageRequest);
        var loginHtml = await loginPageResponse.Content.ReadAsStringAsync();

        using var registerPageRequest = new HttpRequestMessage(HttpMethod.Get, "/register");
        registerPageRequest.Headers.Host = OasisHost;
        var registerPageResponse = await client.SendAsync(registerPageRequest);
        var registerHtml = await registerPageResponse.Content.ReadAsStringAsync();

        using var accessDeniedPageRequest = new HttpRequestMessage(HttpMethod.Get, "/access-denied");
        accessDeniedPageRequest.Headers.Host = OasisHost;
        var accessDeniedPageResponse = await client.SendAsync(accessDeniedPageRequest);
        var accessDeniedHtml = await accessDeniedPageResponse.Content.ReadAsStringAsync();

        // Assert
        anonMeResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        logoutResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        afterLogoutMeResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        loginPageResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        loginHtml.Should().Contain("Oasis Grand Hall");
        loginHtml.Should().Contain("--brand-primary: #093d2f");

        registerPageResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        registerHtml.Should().Contain("Oasis Grand Hall");

        accessDeniedPageResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        accessDeniedHtml.Should().Contain("Oasis Grand Hall");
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

        return string.Join(
            "; ",
            setCookies.Select(c => c.Split(';', 2)[0]));
    }
}
