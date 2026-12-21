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
using ZeroCoolVenue.Web.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Infrastructure.Tenancy;

public sealed class PlatformRootAndSubdomainTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "www.zerocoolvenue.com";
    private const string OasisCustomHost = "oasisgrandhall.com";
    private const string GrandviewSubdomain = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;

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

        // Tenant with NO explicit TenantDomain row — resolved automatically via {slug}.zerocoolvenue.com
        var starlightId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = starlightId,
            Name = "Starlight Pavilion",
            Slug = "starlight-pavilion",
            IsActive = true,
            MaxAdminSeats = 4,
            TimeZoneId = "America/Chicago",
            ContactEmail = "events@starlightpavilion.com",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Celestial Gatherings",
                PrimaryColor: "#1D3557",
                SecondaryColor: "#F8F9FA",
                AccentColor: "#D4AF37",
                TextColor: "#111111",
                HeadingFont: "\"Playfair Display\", serif",
                BodyFont: "\"Inter\", sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(50000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow()
        });

        // Tenant with ONLY a platform subdomain (no verified custom domain)
        var grandviewId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = grandviewId,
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
                HeadingFont: "\"Playfair Display\", serif",
                BodyFont: "\"Inter\", sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(75000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = grandviewId,
                    HostName = GrandviewSubdomain,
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
    public async Task WildcardSubdomain_ResolvesActiveTenantBySlugWithoutExplicitTenantDomainRow()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = "starlight-pavilion.zerocoolvenue.com";

        // Act
        var response = await client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Starlight Pavilion");
        html.Should().NotContain("Oasis Grand Hall");
    }

    [Fact]
    public async Task PlatformSubdomain_WithVerifiedPrimaryCustomDomain_Redirects301ToCustomDomain()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/weddings-events?ref=hero");
        request.Headers.Host = "oasis-grand-hall.zerocoolvenue.com";

        // Act
        var response = await client.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.MovedPermanently);
        response.Headers.Location.Should().NotBeNull();
        response.Headers.Location!.ToString().Should().Be("https://oasisgrandhall.com/weddings-events?ref=hero");
    }

    [Fact]
    public async Task PlatformSubdomain_WithoutVerifiedCustomDomain_Serves200WithoutRedirecting()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = GrandviewSubdomain;

        // Act
        var response = await client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Grandview Manor");
        html.Should().NotContain("Oasis Grand Hall");
    }

    [Theory]
    [InlineData("/weddings-events")]
    [InlineData("/api/storefront")]
    [InlineData("/admin")]
    public async Task PlatformRootHost_BlocksTenantRoutesWith404_AndUsesZeroCoolPlatformTheme(string tenantPath)
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, tenantPath);
        request.Headers.Host = PlatformHost;

        var tenantContext = new TenantContext();
        tenantContext.SetPlatformRoot();
        var themeService = new TenantContextThemeService(tenantContext);

        // Act
        var response = await client.SendAsync(request);
        var platformTheme = await themeService.GetCurrentThemeAsync(CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        tenantContext.IsPlatformRoot.Should().BeTrue();
        tenantContext.IsResolved.Should().BeFalse();
        platformTheme.VenueName.Should().Be("ZeroCoolVenue");
        platformTheme.VenueName.Should().NotBe("Oasis Grand Hall");
    }

    [Theory]
    [InlineData(OasisCustomHost)]
    [InlineData(GrandviewSubdomain)]
    public async Task SuperAdminRoutes_Return404OnTenantHosts_And200OnPlatformRoot(string tenantHost)
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);

        using var tenantPageReq = new HttpRequestMessage(HttpMethod.Get, "/superadmin");
        tenantPageReq.Headers.Host = tenantHost;
        tenantPageReq.Headers.Add("Cookie", adminCookie);

        using var tenantApiReq = new HttpRequestMessage(HttpMethod.Get, "/api/superadmin/overview");
        tenantApiReq.Headers.Host = tenantHost;
        tenantApiReq.Headers.Add("Cookie", adminCookie);

        using var platformApiReq = new HttpRequestMessage(HttpMethod.Get, "/api/superadmin/overview");
        platformApiReq.Headers.Host = PlatformHost;
        platformApiReq.Headers.Add("Cookie", adminCookie);

        // Act
        var tenantPageResp = await client.SendAsync(tenantPageReq);
        var tenantApiResp = await client.SendAsync(tenantApiReq);
        var platformApiResp = await client.SendAsync(platformApiReq);

        // Assert
        tenantPageResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        tenantApiResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        platformApiResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ForwardedHeaders_FromAzureReverseProxy_ResolveTenantHostCorrectly()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = "internal-app.azurewebsites.net";
        request.Headers.Add("X-Forwarded-Host", OasisCustomHost);
        request.Headers.Add("X-Forwarded-Proto", "https");

        // Act
        var response = await client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("Oasis Grand Hall");
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static async Task<string> LoginAsync(HttpClient client, string host, string email, string password)
    {
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(email, password))
        };
        loginRequest.Headers.Host = host;

        var response = await client.SendAsync(loginRequest);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var setCookie = response.Headers.GetValues("Set-Cookie").First();
        return setCookie.Split(';', 2)[0];
    }
}
