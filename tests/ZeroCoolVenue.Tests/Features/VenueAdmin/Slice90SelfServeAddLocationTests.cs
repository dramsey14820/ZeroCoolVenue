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
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.VenueAdmin;

public sealed class Slice90SelfServeAddLocationUiTests : TestContext
{
    [Fact]
    public void VenueAdminAddLocation_RendersBundleQuoteDisclaimerAndSubmitButton()
    {
        // Arrange
        var service = Substitute.For<ISelfServeLocationService>();
        service.IsSelfServeEnabled.Returns(true);
        service.GetAddLocationQuoteAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok(new SelfServeLocationQuoteResponse(
                SelfServeEnabled: true,
                CurrentOwnedVenueCount: 1,
                ProjectedVenueCount: 2,
                Quote: new SaasPricingQuoteDto(
                    BillingMode: SaasBillingModes.PerVenue,
                    PlanCode: "multi-venue-bundle",
                    DisplayName: "Multi-Location Bundle (15% Off)",
                    VenueCount: 2,
                    BaseMonthlyPriceCentsPerVenue: 9900,
                    DiscountPercent: 15,
                    EffectiveMonthlyPriceCentsPerVenue: 8415,
                    Currency: "usd"),
                DisabledReason: null)));

        Services.AddSingleton(service);

        // Act
        var cut = RenderComponent<VenueAdminAddLocation>();

        // Assert
        cut.Find("[data-testid='quote-plan-name']").TextContent.Should().Contain("Multi-Location Bundle");
        cut.Find("[data-testid='quote-discount-badge']").TextContent.Should().Contain("15%");
        cut.Find("[data-testid='quote-effective-price']").TextContent.Should().Contain("$84.15");
        cut.Find("[data-testid='saas-fee-disclaimer']").TextContent.Should().Contain("ZeroCoolVenue collects only its software subscription fee");
        cut.Find("[data-testid='self-serve-add-location-submit']").TextContent.Should().Contain("Start Subscription & Create Location");
    }

    [Fact]
    public void VenueAdminNav_ShowsAddLocationLinkOnlyForOwnerWhenSelfServeEnabled_AndKeeps13NavLinks()
    {
        // Arrange — Owner with self-serve enabled
        var oasis = new UserVenueSummaryDto(Guid.NewGuid(), "oasis-grand-hall", "Oasis Grand Hall", "Oklahoma City, OK", VenueMembershipRoles.Owner, true, true);
        var contextService = Substitute.For<IAdminVenueContextService>();
        contextService.GetAdminVenueContextAsync(Arg.Any<CancellationToken>())
            .Returns(new AdminVenueContextState(oasis, [oasis], IsExplicitVenueSelected: false));
        var selfServe = Substitute.For<ISelfServeLocationService>();
        selfServe.IsSelfServeEnabled.Returns(true);

        Services.AddSingleton(contextService);
        Services.AddSingleton(selfServe);

        // Act
        var ownerCut = RenderComponent<VenueAdminNav>();

        // Assert
        ownerCut.Find("[data-testid='add-location-link']").GetAttribute("href").Should().Be("/admin/locations/add");
        ownerCut.FindAll("[data-testid='venue-admin-nav'] a").Should().HaveCount(13);

        // Arrange — Manager should NOT see Add Location link
        using var managerCtx = new TestContext();
        var mgrVenue = oasis with { Role = VenueMembershipRoles.Manager, IsPrimaryOwner = false };
        var mgrContextService = Substitute.For<IAdminVenueContextService>();
        mgrContextService.GetAdminVenueContextAsync(Arg.Any<CancellationToken>())
            .Returns(new AdminVenueContextState(mgrVenue, [mgrVenue], IsExplicitVenueSelected: false));
        managerCtx.Services.AddSingleton(mgrContextService);
        managerCtx.Services.AddSingleton(selfServe);

        var mgrCut = managerCtx.RenderComponent<VenueAdminNav>();
        mgrCut.FindAll("[data-testid='add-location-link']").Should().BeEmpty();
        mgrCut.FindAll("[data-testid='venue-admin-nav'] a").Should().HaveCount(13);
    }
}

public sealed class Slice90SelfServeAddLocationIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = CreateFactory(allowSelfServe: true);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner-ss@oasisgrandhall.com", TestPassword, "Dana Owner",
            _oasisTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "manager-ss@oasisgrandhall.com", TestPassword, "Morgan Manager",
            _oasisTenantId, VenueMembershipRoles.Manager, isPrimaryOwner: false);

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "readonly-ss@oasisgrandhall.com", TestPassword, "Riley ReadOnly",
            _oasisTenantId, VenueMembershipRoles.ReadOnly, isPrimaryOwner: false);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task SelfServeAddLocation_AppliesBundleTier_EnforcesOwnerRoleAndTerms_AndProvisionsFreshLocation()
    {
        using var client = CreateClient(_factory);
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner-ss@oasisgrandhall.com", TestPassword);
        var managerCookie = await LoginAndGetCookieAsync(client, OasisHost, "manager-ss@oasisgrandhall.com", TestPassword);
        var readOnlyCookie = await LoginAndGetCookieAsync(client, OasisHost, "readonly-ss@oasisgrandhall.com", TestPassword);

        // 1. Manager & ReadOnly cannot access self-serve quote or checkout -> 403 Forbidden
        var mgrQuote = await SendAsync(client, HttpMethod.Get, "/api/admin/locations/quote", OasisHost, managerCookie);
        mgrQuote.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var roCheckout = await SendAsync(
            client, HttpMethod.Post, "/api/admin/locations/checkout", OasisHost, readOnlyCookie,
            new SelfServeAddLocationRequest("Blocked Hall", "blocked-hall", AcceptedSaasTerms: true));
        roCheckout.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Owner sees live 15% multi-venue bundle quote from appsettings.json PricingTiers
        var quoteResp = await SendAsync(client, HttpMethod.Get, "/api/admin/locations/quote", OasisHost, ownerCookie);
        quoteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var quote = (await quoteResp.Content.ReadFromJsonAsync<SelfServeLocationQuoteResponse>())!;
        quote.SelfServeEnabled.Should().BeTrue();
        quote.CurrentOwnedVenueCount.Should().Be(1);
        quote.ProjectedVenueCount.Should().Be(2);
        quote.Quote.PlanCode.Should().Be("multi-venue-bundle");
        quote.Quote.DiscountPercent.Should().Be(15);
        quote.Quote.EffectiveMonthlyPriceCentsPerVenue.Should().Be(8415);

        // 3. Missing SaaS terms acceptance -> 400 BadRequest
        var noTermsResp = await SendAsync(
            client, HttpMethod.Post, "/api/admin/locations/checkout", OasisHost, ownerCookie,
            new SelfServeAddLocationRequest("Riverfront Ballroom", "riverfront-ballroom", AcceptedSaasTerms: false));
        noTermsResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Valid self-serve checkout -> 201 Created with fresh venue + active 8415-cent subscription
        var createResp = await SendAsync(
            client, HttpMethod.Post, "/api/admin/locations/checkout", OasisHost, ownerCookie,
            new SelfServeAddLocationRequest(
                Name: "Riverfront Ballroom",
                Slug: "riverfront-ballroom",
                CityStateZip: "Tulsa, OK 74103",
                AcceptedSaasTerms: true));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<SelfServeAddLocationResponse>())!;
        created.CheckoutSessionId.Should().StartWith("cs_saas_riverfront-ballroom_");
        created.Venue.Slug.Should().Be("riverfront-ballroom");
        created.Subscription.Status.Should().Be(VenueSubscriptionStatuses.Active);
        created.Subscription.PlanCode.Should().Be("multi-venue-bundle");
        created.Subscription.MonthlyPriceCents.Should().Be(8415);

        // 5. Owner immediately switches to the new location without re-logging in
        var venuesResp = await SendAsync(client, HttpMethod.Get, "/api/auth/venues", OasisHost, ownerCookie);
        var venuesState = (await venuesResp.Content.ReadFromJsonAsync<AdminVenueContextState>())!;
        venuesState.HasMultipleVenues.Should().BeTrue();
        venuesState.AccessibleVenues.Select(v => v.Slug).Should().Contain(["oasis-grand-hall", "riverfront-ballroom"]);

        var newSettingsResp = await SendAsync(client, HttpMethod.Get, "/api/admin/settings?venue=riverfront-ballroom", OasisHost, ownerCookie);
        newSettingsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var newSettings = (await newSettingsResp.Content.ReadFromJsonAsync<VenueSettingsResponse>())!;
        newSettings.Name.Should().Be("Riverfront Ballroom");
    }

    [Fact]
    public async Task SelfServeAddLocation_WhenDisabledInConfig_Returns403Forbidden()
    {
        await using var disabledFactory = CreateFactory(allowSelfServe: false);
        using var client = CreateClient(disabledFactory);
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner-ss@oasisgrandhall.com", TestPassword);

        var quoteResp = await SendAsync(client, HttpMethod.Get, "/api/admin/locations/quote", OasisHost, ownerCookie);
        quoteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var quote = (await quoteResp.Content.ReadFromJsonAsync<SelfServeLocationQuoteResponse>())!;
        quote.SelfServeEnabled.Should().BeFalse();

        var checkoutResp = await SendAsync(
            client, HttpMethod.Post, "/api/admin/locations/checkout", OasisHost, ownerCookie,
            new SelfServeAddLocationRequest("Disabled Hall", "disabled-hall", AcceptedSaasTerms: true));
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private WebApplicationFactory<Program> CreateFactory(bool allowSelfServe) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MultiVenue:AllowSelfServeVenueCreation"] = allowSelfServe ? "true" : "false"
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
