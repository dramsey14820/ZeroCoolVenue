using System.Net;
using System.Net.Http.Json;
using Bunit;
using FluentAssertions;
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
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.PlatformAdmin;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class Slice86SaasPricingSeamUnitTests
{
    [Fact]
    public void QuoteForVenue_ResolvesStandardPerVenueByDefault_AndSupportsMultiVenueBundleViaConfigWithoutCodeChanges()
    {
        // Arrange
        var options = Options.Create(new SaasBillingOptions
        {
            BillingMode = SaasBillingModes.PerVenue,
            DefaultPlanCode = "standard-venue",
            Currency = "usd",
            PricingTiers =
            [
                new SaasPlanTierOptions
                {
                    PlanCode = "standard-venue",
                    DisplayName = "Standard Venue Plan",
                    MinVenueCount = 1,
                    MaxVenueCount = 1,
                    MonthlyPriceCentsPerVenue = 9900,
                    DiscountPercent = 0
                },
                new SaasPlanTierOptions
                {
                    PlanCode = "multi-venue-bundle",
                    DisplayName = "Multi-Location Bundle",
                    MinVenueCount = 2,
                    MaxVenueCount = null,
                    MonthlyPriceCentsPerVenue = 9900,
                    DiscountPercent = 20
                }
            ]
        });

        var dbFactory = Substitute.For<IDbContextFactory<AppDbContext>>();
        var resolver = Substitute.For<ITenantResolver>();
        var service = new SaasBillingService(dbFactory, resolver, options, TimeProvider.System);

        // Act
        var quote1 = service.QuoteForVenue(ownerVenueCount: 1);
        var quote2 = service.QuoteForVenue(ownerVenueCount: 2);

        // Assert
        quote1.PlanCode.Should().Be("standard-venue");
        quote1.DiscountPercent.Should().Be(0);
        quote1.EffectiveMonthlyPriceCentsPerVenue.Should().Be(9900);

        quote2.PlanCode.Should().Be("multi-venue-bundle");
        quote2.DiscountPercent.Should().Be(20);
        quote2.EffectiveMonthlyPriceCentsPerVenue.Should().Be(7920);
    }
}

public sealed class Slice86SuperAdminUiTests : TestContext
{
    [Fact]
    public void SuperAdminAddVenuePanel_AndTenantBillingOwnersPanel_RenderControlsCleanly()
    {
        // Arrange
        var tenantId = Guid.NewGuid();
        var multiVenueService = Substitute.For<IPlatformMultiVenueService>();
        var billingService = Substitute.For<ISaasBillingService>();

        multiVenueService.GetOwnerAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<PlatformOwnerSummaryDto>>(
                [new PlatformOwnerSummaryDto(Guid.NewGuid(), "Dana Owner", "owner@oasis.example", 1)]));

        multiVenueService.GetTenantMembershipsAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<VenueMembershipDto>>(
                [new VenueMembershipDto(Guid.NewGuid(), Guid.NewGuid(), "Dana Owner", "owner@oasis.example", tenantId, "Oasis Grand Hall", "oasis-grand-hall", VenueMembershipRoles.Owner, true, true, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)]));

        billingService.GetVenueSubscriptionAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(new VenueSubscriptionDto(
                Guid.NewGuid(), tenantId, Guid.NewGuid(), SaasBillingModes.PerVenue, "standard-venue",
                VenueSubscriptionStatuses.Active, 9900, "usd", "Stub", "sub_test_123",
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMonths(1), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)));

        Services.AddSingleton(multiVenueService);
        Services.AddSingleton(billingService);

        // Act
        var addCut = RenderComponent<SuperAdminAddVenuePanel>();
        var detailCut = RenderComponent<SuperAdminTenantBillingAndOwnersPanel>(p => p.Add(c => c.TenantId, tenantId));

        // Assert
        addCut.Find("[data-testid='superadmin-add-venue-panel']").Should().NotBeNull();
        addCut.Find("[data-testid='add-venue-submit']").TextContent.Should().Contain("Create & Link Venue");
        addCut.Markup.Should().Contain("owner@oasis.example");

        detailCut.Find("[data-testid='subscription-status-badge']").TextContent.Should().Contain("Active");
        detailCut.Markup.Should().Contain("$99.00");
        detailCut.Markup.Should().Contain("Dana Owner");
        detailCut.Find("[data-testid='link-owner-submit']").Should().NotBeNull();
    }
}

public sealed class Slice86AddVenueAndBillingIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "www.zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _ownerUserId;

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
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "superadmin@zerocoolvenue.com", TestPassword, "Platform Admin",
            AppRoles.Administrator, tenantId: null, isActive: true);

        var owner = await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner@oasisgrandhall.com", TestPassword, "Oasis Owner",
            _oasisTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
        _ownerUserId = owner.Id;

        var billingService = scope.ServiceProvider.GetRequiredService<ISaasBillingService>();
        await billingService.StartVenueSubscriptionAsync(_oasisTenantId, _ownerUserId);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task PlatformAdmin_AddsSecondFreshVenueToExistingOwner_AndLapsingVenueBLeavesVenueAUntouched()
    {
        using var client = CreateNoRedirectClient();
        var superAdminCookie = await LoginAndGetCookieAsync(client, PlatformHost, "superadmin@zerocoolvenue.com", TestPassword);
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner@oasisgrandhall.com", TestPassword);

        // Act 1: SuperAdmin creates a fresh second location for the existing owner
        var addResp = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/superadmin/owners/venues",
            PlatformHost,
            superAdminCookie,
            body: new AddVenueForOwnerRequest(
                OwnerEmail: "owner@oasisgrandhall.com",
                Name: "Sister Hall",
                Slug: "sister-hall",
                CityStateZip: "Tulsa, OK 74103"));

        addResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdVenue = await addResp.Content.ReadFromJsonAsync<TenantDetailResponse>();
        createdVenue.Should().NotBeNull();
        createdVenue!.Slug.Should().Be("sister-hall");
        createdVenue.Domains.Should().Contain(d => d.HostName == "sister-hall.zerocoolvenue.com");

        // Verify fresh venue has its own active SaaS subscription behind pricing seam
        var subResp = await SendAsync(client, HttpMethod.Get, $"/api/superadmin/tenants/{createdVenue.Id}/subscription", PlatformHost, superAdminCookie);
        subResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sub = await subResp.Content.ReadFromJsonAsync<VenueSubscriptionDto>();
        sub!.Status.Should().Be(VenueSubscriptionStatuses.Active);
        sub.BillingMode.Should().Be(SaasBillingModes.PerVenue);

        // Verify fresh venue has English-only localization & fresh payment provider defaults
        using (var scope = _factory.Services.CreateScope())
        {
            var locService = scope.ServiceProvider.GetRequiredService<ILocalizationService>();
            var enabledLangs = await locService.GetTenantEnabledLanguagesAsync(createdVenue.Id);
            enabledLangs.Succeeded.Should().BeTrue();
            enabledLangs.Value.Should().ContainSingle(l => l.CultureCode == LocalizationDefaults.DefaultCultureCode);
        }

        // Verify existing owner immediately sees BOTH venues and can switch without re-logging in
        var venuesResp = await SendAsync(client, HttpMethod.Get, "/api/auth/venues", OasisHost, ownerCookie);
        venuesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var venuesState = await venuesResp.Content.ReadFromJsonAsync<AdminVenueContextState>();
        venuesState!.HasMultipleVenues.Should().BeTrue();
        venuesState.AccessibleVenues.Select(v => v.Slug).Should().BeEquivalentTo(["oasis-grand-hall", "sister-hall"]);

        var sisterSettingsResp = await SendAsync(client, HttpMethod.Get, "/api/admin/settings?venue=sister-hall", OasisHost, ownerCookie);
        sisterSettingsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sisterSettings = await sisterSettingsResp.Content.ReadFromJsonAsync<VenueSettingsResponse>();
        sisterSettings!.Name.Should().Be("Sister Hall");

        // Sister Hall's public site works independently on its own subdomain
        var sisterPublicResp = await SendAsync(client, HttpMethod.Get, "/api/payments/policy", "sister-hall.zerocoolvenue.com");
        sisterPublicResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sisterPolicy = await sisterPublicResp.Content.ReadFromJsonAsync<PublicPaymentPolicyResponse>();
        sisterPolicy!.VenueName.Should().Be("Sister Hall");

        // Act 2: Lapse Sister Hall's SaaS subscription -> ONLY Sister Hall suspends; Oasis Grand Hall stays 100% active!
        var lapseResp = await SendAsync(
            client,
            HttpMethod.Patch,
            $"/api/superadmin/tenants/{createdVenue.Id}/subscription",
            PlatformHost,
            superAdminCookie,
            body: new UpdateVenueSubscriptionStatusRequest(VenueSubscriptionStatuses.Lapsed));

        lapseResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var lapsedSub = await lapseResp.Content.ReadFromJsonAsync<VenueSubscriptionDto>();
        lapsedSub!.Status.Should().Be(VenueSubscriptionStatuses.Lapsed);
        lapsedSub.LapsedAtUtc.Should().NotBeNull();

        // Sister Hall public site & admin switch are now blocked
        var sisterPublicAfterLapse = await SendAsync(client, HttpMethod.Get, "/api/payments/policy", "sister-hall.zerocoolvenue.com");
        var sisterAdminAfterLapse = await SendAsync(client, HttpMethod.Get, "/api/admin/settings?venue=sister-hall", OasisHost, ownerCookie);
        sisterPublicAfterLapse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        sisterAdminAfterLapse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Oasis Grand Hall public site & admin remain 100% UP
        var oasisPublicAfterLapse = await SendAsync(client, HttpMethod.Get, "/api/payments/policy", OasisHost);
        var oasisAdminAfterLapse = await SendAsync(client, HttpMethod.Get, "/api/admin/settings", OasisHost, ownerCookie);
        oasisPublicAfterLapse.StatusCode.Should().Be(HttpStatusCode.OK);
        oasisAdminAfterLapse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PlatformAdmin_CanLinkExistingUserToVenue_AndViewMemberships()
    {
        using var client = CreateNoRedirectClient();
        var superAdminCookie = await LoginAndGetCookieAsync(client, PlatformHost, "superadmin@zerocoolvenue.com", TestPassword);

        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            await IdentitySeeder.EnsureUserAsync(
                userManager, roleManager, timeProvider,
                "co-manager@oasis.example", TestPassword, "Co Manager",
                AppRoles.VenueAdmin, _oasisTenantId, isActive: true);
        }

        // Link co-manager explicitly as Manager
        var linkResp = await SendAsync(
            client,
            HttpMethod.Post,
            $"/api/superadmin/tenants/{_oasisTenantId}/memberships",
            PlatformHost,
            superAdminCookie,
            body: new LinkVenueOwnerRequest("co-manager@oasis.example", VenueMembershipRoles.Manager, IsPrimaryOwner: false));

        linkResp.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);

        var listResp = await SendAsync(
            client,
            HttpMethod.Get,
            $"/api/superadmin/tenants/{_oasisTenantId}/memberships",
            PlatformHost,
            superAdminCookie);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var memberships = await listResp.Content.ReadFromJsonAsync<List<VenueMembershipDto>>();
        memberships.Should().Contain(m => m.Email == "co-manager@oasis.example" && m.Role == VenueMembershipRoles.Manager);
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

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
            req.Headers.Add("Cookie", cookie);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(req);
    }

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        var resp = await SendAsync(client, HttpMethod.Post, "/api/auth/login", host, body: new LoginRequest(email, password));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Headers.TryGetValues("Set-Cookie", out var setCookies).Should().BeTrue();
        return string.Join("; ", setCookies!.Select(c => c.Split(';', 2)[0].Trim()));
    }
}
