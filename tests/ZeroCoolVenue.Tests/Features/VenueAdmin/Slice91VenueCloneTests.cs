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
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.VenueAdmin;

public sealed class Slice91VenueCloneUiTests : TestContext
{
    [Fact]
    public void VenueCloneFromSiblingPanel_HidesForSingleVenue_AndRendersForMultiVenueOwner()
    {
        // Arrange — single-venue (0 sources)
        var emptyService = Substitute.For<IVenueCloneService>();
        emptyService.GetCloneSourcesAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok<IReadOnlyList<SiblingCloneSourceDto>>([]));
        Services.AddSingleton(emptyService);

        // Act & Assert — renders empty markup for single-venue owner
        var emptyCut = RenderComponent<VenueCloneFromSiblingPanel>();
        emptyCut.FindAll("[data-testid='clone-sibling-panel']").Should().BeEmpty();

        // Arrange — multi-venue
        using var multiCtx = new TestContext();
        var oasisId = Guid.NewGuid();
        var multiService = Substitute.For<IVenueCloneService>();
        multiService.GetCloneSourcesAsync(Arg.Any<CancellationToken>())
            .Returns(VenueAdminResult.Ok<IReadOnlyList<SiblingCloneSourceDto>>(
            [
                new SiblingCloneSourceDto(oasisId, "Oasis Grand Hall", "oasis-grand-hall", "Oklahoma City, OK", VenueMembershipRoles.Owner)
            ]));
        multiCtx.Services.AddSingleton(multiService);

        // Act & Assert
        var cut = multiCtx.RenderComponent<VenueCloneFromSiblingPanel>();
        cut.Find("[data-testid='clone-sibling-panel']").Should().NotBeNull();
        cut.Find("[data-testid='clone-isolation-notice']").TextContent.Should().Contain("Stripe keys");
        cut.Find("[data-testid='clone-source-select']").TextContent.Should().Contain("Oasis Grand Hall");
        cut.Find("[data-testid='clone-submit-btn']").TextContent.Should().Contain("Copy Selected Settings");
    }
}

public sealed class Slice91VenueCloneIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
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

        var now = timeProvider.GetUtcNow();
        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;
        oasis.ThemeJson = """{"Tagline":"Oasis Bespoke Tagline","PrimaryColor":"#123456","SecondaryColor":"#F5F1EA","AccentColor":"#B8924A","TextColor":"#111111","HeadingFont":"'Cormorant Garamond', serif","BodyFont":"'Plus Jakarta Sans', sans-serif"}""";
        oasis.PaymentRulesJson = """{"DepositAmountCents":125000,"DepositNonRefundable":true,"BalanceDueDaysBeforeEvent":45}""";
        oasis.LocalizationConfigJson = """{"EnabledCultureCodes":["en-US","es-US"]}""";
        oasis.ProviderConfigJson = """{"Payments":{"Provider":"StripeConnect","ConnectedAccountId":"acct_oasis_secret_999"}}""";

        var grandview = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Grandview Manor",
            Slug = GrandviewSlug,
            CityStateZip = "Tulsa, OK 74103",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            ThemeJson = """{"Tagline":"Fresh Grandview","PrimaryColor":"#999999","SecondaryColor":"#FFFFFF","AccentColor":"#888888","TextColor":"#000000","HeadingFont":"serif","BodyFont":"sans-serif"}""",
            PaymentRulesJson = """{"DepositAmountCents":50000,"DepositNonRefundable":true,"BalanceDueDaysBeforeEvent":30}""",
            LocalizationConfigJson = """{"EnabledCultureCodes":["en-US"]}""",
            ProviderConfigJson = """{"Payments":{"Provider":"Stub"}}""",
            CreatedAtUtc = now
        };
        _grandviewTenantId = grandview.Id;

        var sunset = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Sunset Pavilion",
            Slug = "sunset-pavilion",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            CreatedAtUtc = now
        };
        _sunsetTenantId = sunset.Id;

        db.Tenants.AddRange(grandview, sunset);
        db.TenantDomains.AddRange(
            new TenantDomain { Id = Guid.NewGuid(), TenantId = _grandviewTenantId, HostName = "grandviewmanor.com", IsPrimary = true },
            new TenantDomain { Id = Guid.NewGuid(), TenantId = _sunsetTenantId, HostName = "sunsetpavilion.com", IsPrimary = true });
        await db.SaveChangesAsync();

        var ownerAb = await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner-clone@oasisgrandhall.com", TestPassword, "Dana MultiOwner",
            _oasisTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            ownerAb.Email!, TestPassword, ownerAb.FullName,
            _grandviewTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "manager-gv@grandviewmanor.com", TestPassword, "Morgan Manager",
            _grandviewTenantId, VenueMembershipRoles.Manager, isPrimaryOwner: false);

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
    public async Task CloneFromSibling_CopiesSelectedSections_ExcludesStripeSecrets_AndBlocksCrossOwnerAndManagers()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner-clone@oasisgrandhall.com", TestPassword);
        var managerCookie = await LoginAndGetCookieAsync(client, "grandviewmanor.com", "manager-gv@grandviewmanor.com", TestPassword);

        // 1. Manager cannot call clone-from-sibling -> 403 Forbidden
        var mgrClone = await SendAsync(
            client, HttpMethod.Post, "/api/admin/settings/clone-from-sibling", "grandviewmanor.com", managerCookie,
            new CloneSettingsFromSiblingRequest(_oasisTenantId, CopyBrandingAndTheme: true));
        mgrClone.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Owner A/B sees Oasis in Grandview's clone sources, NEVER Owner C's Sunset Pavilion
        var sourcesResp = await SendAsync(client, HttpMethod.Get, $"/api/admin/settings/clone-sources?venue={GrandviewSlug}", OasisHost, ownerCookie);
        sourcesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sources = (await sourcesResp.Content.ReadFromJsonAsync<List<SiblingCloneSourceDto>>())!;
        sources.Should().ContainSingle(s => s.TenantId == _oasisTenantId);
        sources.Should().NotContain(s => s.TenantId == _sunsetTenantId);

        // 3. Cross-owner clone attempt targeting Sunset Pavilion -> 403 Forbidden
        var crossOwnerClone = await SendAsync(
            client, HttpMethod.Post, $"/api/admin/settings/clone-from-sibling?venue={GrandviewSlug}", OasisHost, ownerCookie,
            new CloneSettingsFromSiblingRequest(_sunsetTenantId, CopyBrandingAndTheme: true));
        crossOwnerClone.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 4. Valid sibling clone from Oasis -> Grandview
        var cloneResp = await SendAsync(
            client, HttpMethod.Post, $"/api/admin/settings/clone-from-sibling?venue={GrandviewSlug}", OasisHost, ownerCookie,
            new CloneSettingsFromSiblingRequest(
                SourceTenantId: _oasisTenantId,
                CopyBrandingAndTheme: true,
                CopyBookingAndPaymentRules: true,
                CopyEnabledLanguages: true,
                CopyHomepageAndNavigation: false,
                CopySpacesAndPackages: true));
        cloneResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cloned = (await cloneResp.Content.ReadFromJsonAsync<CloneSettingsFromSiblingResponse>())!;
        cloned.SectionsCopied.Should().Contain(["BrandingAndTheme", "BookingAndPaymentRules", "EnabledLanguages", "SpacesAndPackages"]);
        cloned.SpacesCopiedCount.Should().BeGreaterThan(0);
        cloned.PackagesCopiedCount.Should().BeGreaterThan(0);

        // 5. Verify Grandview got branding, payment rules, Spanish language, and catalog — while Name & Stripe config stayed untouched!
        var gvSettingsResp = await SendAsync(client, HttpMethod.Get, $"/api/admin/settings?venue={GrandviewSlug}", OasisHost, ownerCookie);
        var gvSettings = (await gvSettingsResp.Content.ReadFromJsonAsync<VenueSettingsResponse>())!;
        gvSettings.Name.Should().Be("Grandview Manor");
        gvSettings.Branding.PrimaryColor.Should().Be("#123456");
        gvSettings.PaymentRules.DepositAmountCents.Should().Be(125000);

        var gvPayConfigResp = await SendAsync(client, HttpMethod.Get, $"/api/admin/payments/config?venue={GrandviewSlug}", OasisHost, ownerCookie);
        var gvPayConfig = (await gvPayConfigResp.Content.ReadFromJsonAsync<PaymentConfigResponse>())!;
        gvPayConfig.Provider.Should().Be(PaymentProviders.Stub);
        gvPayConfig.ConnectedAccountId.Should().BeNull();

        using (var scope = _factory.Services.CreateScope())
        {
            var locService = scope.ServiceProvider.GetRequiredService<ILocalizationService>();
            var gvLangs = await locService.GetTenantEnabledLanguagesAsync(_grandviewTenantId);
            gvLangs.Value!.Select(l => l.CultureCode).Should().Contain("es-US");

            // Mutate Oasis theme directly and confirm Grandview stays independent
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var oasisRow = await db.Tenants.SingleAsync(t => t.Id == _oasisTenantId);
            oasisRow.ThemeJson = oasisRow.ThemeJson.Replace("#123456", "#654321", StringComparison.Ordinal);
            await db.SaveChangesAsync();

            var gvRow = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _grandviewTenantId);
            gvRow.ThemeJson.Should().Contain("#123456");
            gvRow.ProviderConfigJson.Should().NotContain("acct_oasis_secret_999");
        }
    }

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        var resp = await SendAsync(client, HttpMethod.Post, "/api/auth/login", host, body: new LoginRequest(email, password, false));
        resp.StatusCode.Should().Be(HttpStatusCode.OK, $"login failed for {email} on {host}");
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
