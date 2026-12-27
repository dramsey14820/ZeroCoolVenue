using System.Net;
using System.Net.Http.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.Storefront;

public sealed class Slice92OwnerLocationsPageUiTests : TestContext
{
    [Fact]
    public void OwnerLocationsPage_RendersOptedInSiblingCards_AndDisabledNoticeWhenOff()
    {
        // Arrange — enabled with 2 locations
        var enabledService = Substitute.For<IOwnerLocationsDirectoryService>();
        enabledService.GetPublicLocationsForCurrentVenueAsync(Arg.Any<CancellationToken>())
            .Returns(new PublicOwnerLocationsDirectoryResponse(
                IsEnabled: true,
                CurrentVenueName: "Oasis Grand Hall",
                Locations:
                [
                    new PublicOwnerLocationCardDto(Guid.NewGuid(), "Oasis Grand Hall", "oasis-grand-hall", "Flagship Ballroom", "100 Main St", "Oklahoma City, OK", "https://oasisgrandhall.com/", true),
                    new PublicOwnerLocationCardDto(Guid.NewGuid(), "Grandview Manor", "grandview-manor", "Estate Gardens", "200 Oak Ave", "Tulsa, OK", "https://grandviewmanor.com/", false)
                ]));
        Services.AddSingleton(enabledService);

        var enabledCut = RenderComponent<OwnerLocationsPage>();
        enabledCut.Find("[data-testid='owner-locations-directory']").TextContent.Should().Contain("Our Locations");
        enabledCut.Find("[data-testid='visit-location-link-oasis-grand-hall']").GetAttribute("href").Should().Be("https://oasisgrandhall.com/");
        enabledCut.Find("[data-testid='visit-location-link-grandview-manor']").GetAttribute("href").Should().Be("https://grandviewmanor.com/");
        enabledCut.Find("[data-testid='current-location-badge']").TextContent.Should().Contain("Current Location");

        // Arrange — disabled
        using var disabledCtx = new TestContext();
        var disabledService = Substitute.For<IOwnerLocationsDirectoryService>();
        disabledService.GetPublicLocationsForCurrentVenueAsync(Arg.Any<CancellationToken>())
            .Returns(new PublicOwnerLocationsDirectoryResponse(false, "Oasis Grand Hall", []));
        disabledCtx.Services.AddSingleton(disabledService);

        var disabledCut = disabledCtx.RenderComponent<OwnerLocationsPage>();
        disabledCut.Find("[data-testid='locations-disabled-state']").Should().NotBeNull();
        disabledCut.FindAll("[data-testid='owner-locations-grid']").Should().BeEmpty();
    }
}

public sealed class Slice92OwnerPublicDirectoryIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandviewmanor.com";
    private const string SunsetHost = "sunsetpavilion.com";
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

        _factory = CreateFactory(enablePublicLanding: true);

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
            ThemeJson = """{"Tagline":"Grandview Estate","PrimaryColor":"#1B365D","SecondaryColor":"#F8F5F0","AccentColor":"#C5A059","TextColor":"#222222","HeadingFont":"serif","BodyFont":"sans-serif","IncludeInOwnerPublicDirectory":false}""",
            BookingRulesJson = """{"AllowedDaysOfWeek":[1,2,3,4,5,6],"StartHourLocal":11,"EndHourLocal":19,"SlotDurationMinutes":60,"MinLeadHours":48}""",
            PaymentRulesJson = """{"DepositAmountCents":50000,"DepositNonRefundable":true,"BalanceDueDaysBeforeEvent":30}""",
            CreatedAtUtc = now
        };
        _grandviewTenantId = grandview.Id;

        // Separate Owner C's Sunset Pavilion — opted IN on its own, MUST NEVER appear in Owner A/B's directory!
        var sunset = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Sunset Pavilion",
            Slug = "sunset-pavilion",
            CityStateZip = "Norman, OK 73069",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            ThemeJson = """{"Tagline":"Sunset Views","PrimaryColor":"#1B365D","SecondaryColor":"#F8F5F0","AccentColor":"#C5A059","TextColor":"#222222","HeadingFont":"serif","BodyFont":"sans-serif","IncludeInOwnerPublicDirectory":true}""",
            CreatedAtUtc = now
        };
        _sunsetTenantId = sunset.Id;

        db.Tenants.AddRange(grandview, sunset);
        db.TenantDomains.AddRange(
            new TenantDomain { Id = Guid.NewGuid(), TenantId = _grandviewTenantId, HostName = GrandviewHost, IsPrimary = true },
            new TenantDomain { Id = Guid.NewGuid(), TenantId = _sunsetTenantId, HostName = SunsetHost, IsPrimary = true });
        await db.SaveChangesAsync();

        var ownerAb = await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner-dir@oasisgrandhall.com", TestPassword, "Dana MultiOwner",
            _oasisTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            ownerAb.Email!, TestPassword, ownerAb.FullName,
            _grandviewTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner-c@sunsetpavilion.com", TestPassword, "Carlos Sunset",
            _sunsetTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task OwnerPublicDirectory_RequiresBothConfigFlagAndPerVenueOptIn_AndNeverLeaksOtherOwners()
    {
        using var client = CreateClient(_factory);

        // 1. Before opting in, GET /api/storefront/owner-locations returns 404 NotFound
        var beforeResp = await SendAsync(client, HttpMethod.Get, "/api/storefront/owner-locations", OasisHost);
        beforeResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 2. Owner opts in BOTH Oasis and Grandview via PUT /api/admin/settings
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner-dir@oasisgrandhall.com", TestPassword);
        await SetPublicDirectoryOptInAsync(client, OasisHost, ownerCookie, "/api/admin/settings", optIn: true);
        await SetPublicDirectoryOptInAsync(client, OasisHost, ownerCookie, $"/api/admin/settings?venue={GrandviewSlug}", optIn: true);

        // 3. Public visitor queries GET /api/storefront/owner-locations -> 200 OK with ONLY Oasis & Grandview (NEVER Sunset!)
        var afterResp = await SendAsync(client, HttpMethod.Get, "/api/storefront/owner-locations", OasisHost);
        afterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var dir = (await afterResp.Content.ReadFromJsonAsync<PublicOwnerLocationsDirectoryResponse>())!;
        dir.IsEnabled.Should().BeTrue();
        dir.Locations.Select(l => l.Slug).Should().BeEquivalentTo(["oasis-grand-hall", GrandviewSlug]);
        dir.Locations.Should().NotContain(l => l.Slug == "sunset-pavilion");
        dir.Locations.Single(l => l.Slug == GrandviewSlug).PrimaryUrl.Should().Be("https://grandviewmanor.com/");

        // 4. SSR /locations page renders both opted-in sibling venues and never Sunset Pavilion
        var ssrResp = await SendAsync(client, HttpMethod.Get, "/locations", OasisHost);
        ssrResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await ssrResp.Content.ReadAsStringAsync();
        html.Should().Contain("Our Locations");
        html.Should().Contain("Grandview Manor");
        html.Should().Contain("https://grandviewmanor.com/");
        html.Should().NotContain("Sunset Pavilion");

        // 5. When MultiVenue:EnableOwnerPublicLanding is false in config, returns 404 even when venues opted in
        await using var disabledFactory = CreateFactory(enablePublicLanding: false);
        using var disabledClient = CreateClient(disabledFactory);
        var disabledResp = await SendAsync(disabledClient, HttpMethod.Get, "/api/storefront/owner-locations", OasisHost);
        disabledResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static async Task SetPublicDirectoryOptInAsync(
        HttpClient client,
        string host,
        string cookie,
        string settingsPath,
        bool optIn)
    {
        var getResp = await SendAsync(client, HttpMethod.Get, settingsPath, host, cookie);
        getResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var current = (await getResp.Content.ReadFromJsonAsync<VenueSettingsResponse>())!;

        var updateResp = await SendAsync(
            client,
            HttpMethod.Put,
            settingsPath,
            host,
            cookie,
            new UpdateVenueSettingsRequest(
                current.Name,
                current.TimeZoneId,
                current.ContactPhone,
                current.ContactEmail,
                current.AddressLine,
                current.CityStateZip,
                current.Branding with { IncludeInOwnerPublicDirectory = optIn },
                current.BookingRules,
                current.PaymentRules));
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private WebApplicationFactory<Program> CreateFactory(bool enablePublicLanding) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MultiVenue:EnableOwnerPublicLanding"] = enablePublicLanding ? "true" : "false"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        var resp = await SendAsync(client, HttpMethod.Post, "/api/auth/login", host, body: new LoginRequest(email, password, false));
        resp.StatusCode.Should().Be(HttpStatusCode.OK, $"login failed for {email}");
        return string.Join("; ", resp.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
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
