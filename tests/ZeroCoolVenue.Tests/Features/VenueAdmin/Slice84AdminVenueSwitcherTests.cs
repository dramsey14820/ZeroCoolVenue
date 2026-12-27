using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.VenueAdmin;

public sealed class Slice84AdminVenueUrlAndCircuitUnitTests
{
    [Theory]
    [InlineData("https://oasisgrandhall.com/admin/pipeline?venue=grandview-manor", true, "grandview-manor")]
    [InlineData("/admin?venue=GRANDVIEW-MANOR", true, "grandview-manor")]
    [InlineData("/admin?foo=1&venue=sister-hall#top", true, "sister-hall")]
    [InlineData("/admin/pipeline", false, "")]
    [InlineData("/admin?venue=../evil", false, "")]
    [InlineData("/admin?venue=a", false, "")]
    public void TryGetRequestedVenueSlug_ParsesAndValidatesSlugs(string uri, bool expectedFound, string expectedSlug)
    {
        var found = AdminVenueUrlHelper.TryGetRequestedVenueSlug(uri, out var slug);
        found.Should().Be(expectedFound);
        slug.Should().Be(expectedSlug);
    }

    [Theory]
    [InlineData("https://oasisgrandhall.com/admin/pipeline?venue=oasis-grand-hall", "/admin/pipeline")]
    [InlineData("https://oasisgrandhall.com/admin/pages/11111111-1111-1111-1111-111111111111?venue=oasis-grand-hall", "/admin/pages")]
    [InlineData("https://oasisgrandhall.com/admin", "/admin")]
    [InlineData("https://oasisgrandhall.com/gallery", "/admin")]
    public void BuildSwitchFormAction_NormalizesEntityGuidSubpaths(string currentUri, string expectedAction)
    {
        AdminVenueUrlHelper.BuildSwitchFormAction(currentUri).Should().Be(expectedAction);
    }

    [Fact]
    public async Task TenantCircuitHandler_AppliesAuthorizedVenueOverride_AndClearsTenantWhenUnauthorized()
    {
        // Arrange
        var oasisId = Guid.NewGuid();
        var grandviewId = Guid.NewGuid();
        var sunsetId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var resolvedOasis = CreateResolvedTenant(oasisId, "oasis-grand-hall", "Oasis Grand Hall");
        var resolvedGrandview = CreateResolvedTenant(grandviewId, "grandview-manor", "Grandview Manor");
        var resolvedSunset = CreateResolvedTenant(sunsetId, "sunset-pavilion", "Sunset Pavilion");

        var tenantResolver = Substitute.For<ITenantResolver>();
        tenantResolver.ResolveByHostAsync("oasisgrandhall.com", Arg.Any<CancellationToken>()).Returns(resolvedOasis);
        tenantResolver.ResolveBySlugAsync("grandview-manor", Arg.Any<CancellationToken>()).Returns(resolvedGrandview);
        tenantResolver.ResolveBySlugAsync("sunset-pavilion", Arg.Any<CancellationToken>()).Returns(resolvedSunset);

        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.HasAccessAsync(userId, grandviewId, VenueMembershipRoles.ReadOnly, Arg.Any<CancellationToken>()).Returns(true);
        membershipService.HasAccessAsync(userId, sunsetId, VenueMembershipRoles.ReadOnly, Arg.Any<CancellationToken>()).Returns(false);

        var hostResolver = new TenantHostResolver(tenantResolver, Options.Create(new TenancyOptions()));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Role, AppRoles.VenueAdmin)
        ], "TestAuth"));
        var authStateProvider = new StaticAuthStateProvider(principal);
        var httpAccessor = Substitute.For<IHttpContextAccessor>();
        httpAccessor.HttpContext.Returns((HttpContext?)null);

        // Act 1: Authorized override to grandview-manor
        var authorizedContext = new TenantContext();
        var authorizedHandler = new TenantCircuitHandler(
            authorizedContext,
            hostResolver,
            new StubNavigationManager("https://oasisgrandhall.com/", "https://oasisgrandhall.com/admin/pages?venue=grandview-manor"),
            httpAccessor,
            authStateProvider,
            new CircuitUserAccessor(),
            tenantResolver: tenantResolver,
            membershipService: membershipService);

        await authorizedHandler.OnCircuitOpenedAsync(null!, CancellationToken.None);

        // Assert 1
        authorizedContext.IsResolved.Should().BeTrue();
        authorizedContext.TenantId.Should().Be(grandviewId);
        authorizedContext.Slug.Should().Be("grandview-manor");

        // Act 2: Unauthorized override to sunset-pavilion
        var deniedContext = new TenantContext();
        var deniedHandler = new TenantCircuitHandler(
            deniedContext,
            hostResolver,
            new StubNavigationManager("https://oasisgrandhall.com/", "https://oasisgrandhall.com/admin/pages?venue=sunset-pavilion"),
            httpAccessor,
            authStateProvider,
            new CircuitUserAccessor(),
            tenantResolver: tenantResolver,
            membershipService: membershipService);

        await deniedHandler.OnCircuitOpenedAsync(null!, CancellationToken.None);

        // Assert 2: Tenant context is cleared (never silently left on Oasis)
        deniedContext.IsResolved.Should().BeFalse();
        deniedContext.TenantId.Should().BeNull();
    }

    private static ResolvedTenant CreateResolvedTenant(Guid id, string slug, string name) =>
        new(
            id,
            slug,
            name,
            "America/Chicago",
            true,
            new TenantThemeSnapshot(name, "Tagline", "#093d2f", "#faf7f2", "#a98754", "#000000", "serif", "sans-serif"));

    private sealed class StubNavigationManager : NavigationManager
    {
        public StubNavigationManager(string baseUri, string uri) => Initialize(baseUri, uri);

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private sealed class StaticAuthStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }
}

public sealed class Slice84AdminVenueSwitcherUiTests : TestContext
{
    [Fact]
    public void VenueAdminNav_SingleVenueOwner_ShowsStaticIndicatorNoSwitcherAndBareUrls()
    {
        // Arrange
        var oasis = new UserVenueSummaryDto(
            Guid.NewGuid(),
            "oasis-grand-hall",
            "Oasis Grand Hall",
            "Oklahoma City, OK 73132",
            VenueMembershipRoles.Owner,
            IsPrimaryOwner: true,
            TenantIsActive: true);

        var contextService = Substitute.For<IAdminVenueContextService>();
        contextService.GetAdminVenueContextAsync(Arg.Any<CancellationToken>())
            .Returns(new AdminVenueContextState(oasis, [oasis], IsExplicitVenueSelected: false));
        Services.AddSingleton(contextService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("/admin");

        // Act
        var cut = RenderComponent<VenueAdminNav>();

        // Assert
        var indicator = cut.Find("[data-testid='active-venue-indicator']");
        indicator.TextContent.Should().Contain("Oasis Grand Hall");
        indicator.TextContent.Should().Contain("Oklahoma City, OK 73132");
        cut.FindAll("[data-testid='venue-switcher']").Should().BeEmpty();

        var nav = cut.Find("[data-testid='venue-admin-nav']");
        nav.QuerySelectorAll("a").Should().HaveCount(13);
        nav.QuerySelector("a[href='/admin/pipeline']").Should().NotBeNull();
    }

    [Fact]
    public void VenueAdminNav_MultiVenueOwner_RendersSwitcherWithCityLabelsAndPreservesVenueQueryInNavLinks()
    {
        // Arrange
        var oasis = new UserVenueSummaryDto(
            Guid.NewGuid(),
            "oasis-grand-hall",
            "Oasis Grand Hall",
            "Oklahoma City, OK 73132",
            VenueMembershipRoles.Owner,
            IsPrimaryOwner: true,
            TenantIsActive: true);
        var grandview = new UserVenueSummaryDto(
            Guid.NewGuid(),
            "grandview-manor",
            "Grandview Manor",
            "Tulsa, OK 74103",
            VenueMembershipRoles.Manager,
            IsPrimaryOwner: false,
            TenantIsActive: true);

        var contextService = Substitute.For<IAdminVenueContextService>();
        contextService.GetAdminVenueContextAsync(Arg.Any<CancellationToken>())
            .Returns(new AdminVenueContextState(grandview, [oasis, grandview], IsExplicitVenueSelected: true));
        Services.AddSingleton(contextService);

        var navManager = Services.GetRequiredService<NavigationManager>();
        navManager.NavigateTo("/admin/pipeline?venue=grandview-manor");

        // Act
        var cut = RenderComponent<VenueAdminNav>();

        // Assert
        var indicator = cut.Find("[data-testid='active-venue-indicator']");
        indicator.TextContent.Should().Contain("Grandview Manor");
        indicator.TextContent.Should().Contain("Tulsa, OK 74103");
        cut.Find("[data-testid='active-venue-role']").TextContent.Should().Contain("Manager");

        var switcher = cut.Find("[data-testid='venue-switcher']");
        switcher.QuerySelectorAll("option").Should().HaveCount(2);
        switcher.TextContent.Should().Contain("Oasis Grand Hall — Oklahoma City, OK 73132");
        switcher.TextContent.Should().Contain("Grandview Manor — Tulsa, OK 74103");

        var form = cut.Find("[data-testid='venue-switcher-form']");
        form.GetAttribute("action").Should().Be("/admin/pipeline");

        var nav = cut.Find("[data-testid='venue-admin-nav']");
        nav.QuerySelectorAll("a").Should().HaveCount(13);
        nav.QuerySelector("a[href='/admin?venue=grandview-manor']").Should().NotBeNull();
        nav.QuerySelector("a[href='/admin/pipeline?venue=grandview-manor']").Should().NotBeNull();
        nav.QuerySelector("a[href='/admin/vendors?venue=grandview-manor']").Should().NotBeNull();
    }
}

public sealed class Slice84AdminVenueSwitcherIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string HostA = "oasisgrandhall.com";
    private const string HostB = "grandview.zerocoolvenue.com";
    private const string HostC = "sunset.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _tenantCId;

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
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _tenantAId = oasis.Id;

        _tenantBId = CreateAdditionalTenant(db, timeProvider, "Grandview Manor", "grandview-manor", HostB, "Tulsa, OK 74103");
        _tenantCId = CreateAdditionalTenant(db, timeProvider, "Sunset Pavilion", "sunset-pavilion", HostC, "Norman, OK 73069");
        await db.SaveChangesAsync();

        // Owner belongs to Venue A (Oasis) and Venue B (Grandview), NOT Venue C (Sunset)
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "multi-owner@venues.example", TestPassword, "Dana Owner",
            _tenantAId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "multi-owner@venues.example", TestPassword, "Dana Owner",
            _tenantBId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task MultiVenueOwner_LogsInOnce_SwitchesViaQueryOrHeader_WhilePublicStorefrontIgnoresOverride()
    {
        // Arrange: single login on HostA
        using var client = CreateNoRedirectClient();
        var cookie = await LoginAndGetCookieAsync(client, HostA, "multi-owner@venues.example", TestPassword);

        // Act 1: GET /api/auth/venues lists both venues
        using var venuesReq = CreateRequest(HttpMethod.Get, "/api/auth/venues", HostA, cookie);
        var venuesResp = await client.SendAsync(venuesReq);
        venuesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var venuesState = await venuesResp.Content.ReadFromJsonAsync<AdminVenueContextState>();
        venuesState.Should().NotBeNull();
        venuesState!.HasMultipleVenues.Should().BeTrue();
        venuesState.AccessibleVenues.Select(v => v.Slug).Should().BeEquivalentTo(["oasis-grand-hall", "grandview-manor"]);

        // Act 2: Bare /api/admin/settings returns Oasis Grand Hall
        using var bareReq = CreateRequest(HttpMethod.Get, "/api/admin/settings", HostA, cookie);
        var bareResp = await client.SendAsync(bareReq);
        bareResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var bareSettings = await bareResp.Content.ReadFromJsonAsync<VenueSettingsResponse>();
        bareSettings!.TenantId.Should().Be(_tenantAId);
        bareSettings.Name.Should().Be("Oasis Grand Hall");

        // Act 3: ?venue=grandview-manor on HostA switches context to Grandview Manor without re-logging in
        using var queryReq = CreateRequest(HttpMethod.Get, "/api/admin/settings?venue=grandview-manor", HostA, cookie);
        var queryResp = await client.SendAsync(queryReq);
        queryResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var querySettings = await queryResp.Content.ReadFromJsonAsync<VenueSettingsResponse>();
        querySettings!.TenantId.Should().Be(_tenantBId);
        querySettings.Name.Should().Be("Grandview Manor");

        // Act 4: X-Venue-Slug header on HostA also switches context to Grandview Manor
        using var headerReq = CreateRequest(HttpMethod.Get, "/api/admin/settings", HostA, cookie);
        headerReq.Headers.Add(AdminVenueUrlHelper.VenueHeaderName, "grandview-manor");
        var headerResp = await client.SendAsync(headerReq);
        headerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var headerSettings = await headerResp.Content.ReadFromJsonAsync<VenueSettingsResponse>();
        headerSettings!.TenantId.Should().Be(_tenantBId);

        // Act 5: Public storefront endpoint ignores ?venue= override and remains strictly Host-scoped
        using var publicReq = CreateRequest(HttpMethod.Get, "/api/storefront/snapshot?venue=grandview-manor", HostA, cookie);
        var publicResp = await client.SendAsync(publicReq);
        publicResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var snapshot = await publicResp.Content.ReadFromJsonAsync<StorefrontSnapshotResponse>();
        snapshot!.Profile.Slug.Should().Be("oasis-grand-hall");
    }

    [Fact]
    public async Task UnauthorizedOrUnknownVenueSlug_Returns403Denied_NeverSilentlyRedirectsOrLeaksTargetMetadata()
    {
        // Arrange: logged in on HostA (member of Oasis + Grandview, NOT Sunset)
        using var client = CreateNoRedirectClient();
        var cookie = await LoginAndGetCookieAsync(client, HostA, "multi-owner@venues.example", TestPassword);

        // Act & Assert 1: API with unauthorized existing venue slug -> 403 Forbidden (not 200, not 302)
        using var unauthApiReq = CreateRequest(HttpMethod.Get, "/api/admin/settings?venue=sunset-pavilion", HostA, cookie);
        var unauthApiResp = await client.SendAsync(unauthApiReq);
        unauthApiResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Act & Assert 2: API with nonexistent slug -> 403 Forbidden
        using var unknownApiReq = CreateRequest(HttpMethod.Get, "/api/admin/settings?venue=does-not-exist", HostA, cookie);
        var unknownApiResp = await client.SendAsync(unknownApiReq);
        unknownApiResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Act & Assert 3: API with malformed slug -> 403 Forbidden
        using var badApiReq = CreateRequest(HttpMethod.Get, "/api/admin/settings?venue=../evil", HostA, cookie);
        var badApiResp = await client.SendAsync(badApiReq);
        badApiResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Act & Assert 4: SSR /admin?venue=sunset-pavilion -> challenges to /access-denied (never redirects to another venue, never leaks "Sunset Pavilion")
        using var unauthPageReq = CreateRequest(HttpMethod.Get, "/admin?venue=sunset-pavilion", HostA, cookie);
        var unauthPageResp = await client.SendAsync(unauthPageReq);
        unauthPageResp.StatusCode.Should().Be(HttpStatusCode.Found);
        var denyLocation = unauthPageResp.Headers.Location?.ToString() ?? string.Empty;
        denyLocation.Should().Contain("/access-denied");
        denyLocation.Should().NotContain("grandview-manor");

        using var deniedPageReq = CreateRequest(HttpMethod.Get, denyLocation, HostA, cookie);
        var deniedPageResp = await client.SendAsync(deniedPageReq);
        var html = await deniedPageResp.Content.ReadAsStringAsync();
        html.Should().Contain("Access Denied");
        html.Should().NotContain("Sunset Pavilion");

        // Act & Assert 5: SSR /admin?venue=grandview-manor (authorized) -> 200 OK with Grandview Manor switcher & content
        using var authPageReq = CreateRequest(HttpMethod.Get, "/admin?venue=grandview-manor", HostA, cookie);
        var authPageResp = await client.SendAsync(authPageReq);
        authPageResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var authHtml = await authPageResp.Content.ReadAsStringAsync();
        authHtml.Should().Contain("Grandview Manor");
        authHtml.Should().Contain("venue-switcher");
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static HttpRequestMessage CreateRequest(HttpMethod method, string path, string host, string? cookie = null)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.Host = host;
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            req.Headers.Add("Cookie", cookie);
        }

        return req;
    }

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(email, password, RememberMe: false))
        };
        req.Headers.Host = host;
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        resp.Headers.TryGetValues("Set-Cookie", out var setCookies).Should().BeTrue();
        return string.Join("; ", setCookies!.Select(c => c.Split(';', 2)[0].Trim()));
    }

    private static Guid CreateAdditionalTenant(
        AppDbContext db,
        TimeProvider timeProvider,
        string name,
        string slug,
        string host,
        string cityStateZip)
    {
        var tenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = name,
            Slug = slug,
            IsActive = true,
            MaxAdminSeats = 5,
            TimeZoneId = "America/Chicago",
            ContactEmail = $"events@{slug}.example",
            CityStateZip = cityStateZip,
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: $"Welcome to {name}",
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F8F5F0",
                AccentColor: "#C5A059",
                TextColor: "#222222",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(50000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    HostName = host,
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });
        return tenantId;
    }
}
