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
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class SuperAdminCmsEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "www.zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private string _tempUploadRoot = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        _tempUploadRoot = Path.Combine(Path.GetTempPath(), $"zcv-slice66-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempUploadRoot);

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
                    services.Configure<MediaStorageOptions>(opts =>
                    {
                        opts.LocalRootPath = _tempUploadRoot;
                        opts.LocalPublicBaseUrl = "/uploads";
                    });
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
            ContactPhone = "(405) 555-0199",
            ContactEmail = "events@grandviewmanor.com",
            AddressLine = "100 Grandview Blvd",
            CityStateZip = "Edmond, OK 73034",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Historic Charm for Modern Events",
                PrimaryColor: "#2E4A3B",
                SecondaryColor: "#F4F6F4",
                AccentColor: "#D4AF37",
                TextColor: "#1F2421",
                HeadingFont: "\"Playfair Display\", Georgia, serif",
                BodyFont: "\"Inter\", \"Segoe UI\", sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(75000, true, 30)),
            ProviderConfigJson = "{}",
            HomePageConfigJson = "{}",
            SiteNavigationJson = "{}",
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
            email: "superadmin@zerocoolvenue.com",
            password: TestPassword,
            fullName: "Platform Owner",
            role: AppRoles.Administrator,
            tenantId: null,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "venueadmin@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_tempUploadRoot))
        {
            Directory.Delete(_tempUploadRoot, recursive: true);
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task SuperAdminDesignEndpoints_AsAdministrator_UpdatesTargetTenantThemeWithoutAffectingHomepageOrOasis()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(PlatformHost, "superadmin@zerocoolvenue.com");
        using var grandviewAnon = CreateHostClient(GrandviewHost);
        using var oasisAnon = CreateHostClient(OasisHost);

        var grandviewHomeBefore = await grandviewAnon.GetFromJsonAsync<HomePageResponse>("/api/storefront/homepage");
        grandviewHomeBefore.Should().NotBeNull();

        var currentStyle = await adminClient.GetFromJsonAsync<HomePageStyleDto>(
            $"/api/superadmin/tenants/{_grandviewTenantId}/design");
        currentStyle.Should().NotBeNull();

        var updatedStyle = currentStyle! with
        {
            PrimaryColor = "#1b365d",
            ButtonShape = ButtonShapes.Rounded,
            HeaderVariant = HeaderVariants.Solid,
            FooterVariant = FooterVariants.Centered,
            EnableAnimations = false,
            LogoUrl = "/uploads/tenants/grandview-manor/cms/logo.png",
            FaviconUrl = "/uploads/tenants/grandview-manor/cms/favicon.png"
        };

        // Act
        var putResp = await adminClient.PutAsJsonAsync(
            $"/api/superadmin/tenants/{_grandviewTenantId}/design",
            updatedStyle);

        // Assert
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var grandviewHomeAfter = await grandviewAnon.GetFromJsonAsync<HomePageResponse>("/api/storefront/homepage");
        grandviewHomeAfter.Should().NotBeNull();
        grandviewHomeAfter!.Style.PrimaryColor.Should().Be("#1b365d");
        grandviewHomeAfter.Style.ButtonShape.Should().Be(ButtonShapes.Rounded);
        grandviewHomeAfter.Style.HeaderVariant.Should().Be(HeaderVariants.Solid);
        grandviewHomeAfter.Style.FooterVariant.Should().Be(FooterVariants.Centered);
        grandviewHomeAfter.Style.EnableAnimations.Should().BeFalse();
        grandviewHomeAfter.Style.LogoUrl.Should().Be("/uploads/tenants/grandview-manor/cms/logo.png");
        grandviewHomeAfter.Content.Hero.Headline.Should().Be(grandviewHomeBefore!.Content.Hero.Headline);

        var oasisAfter = await oasisAnon.GetFromJsonAsync<HomePageResponse>("/api/storefront/homepage");
        oasisAfter.Should().NotBeNull();
        oasisAfter!.Style.PrimaryColor.Should().Be("#093d2f");
        oasisAfter.Style.HeaderVariant.Should().Be(HeaderVariants.Floating);
        oasisAfter.Style.FooterVariant.Should().Be(FooterVariants.Classic);
    }

    [Fact]
    public async Task VenueAdminDesignEndpoints_ValidatesVariantsAndPreservesStudioTokensAcrossSettingsUpdates()
    {
        // Arrange
        using var venueAdminClient = await CreateAuthenticatedClientAsync(OasisHost, "venueadmin@oasisgrandhall.com");

        var currentStyle = await venueAdminClient.GetFromJsonAsync<HomePageStyleDto>("/api/admin/design");
        currentStyle.Should().NotBeNull();

        // Act 1: invalid variant and unsafe LogoUrl return 400
        var invalidResp = await venueAdminClient.PutAsJsonAsync(
            "/api/admin/design",
            currentStyle! with { HeaderVariant = "not-a-variant" });
        invalidResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var unsafeUrlResp = await venueAdminClient.PutAsJsonAsync(
            "/api/admin/design",
            currentStyle with { LogoUrl = "/\\evil.example/logo.png" });
        unsafeUrlResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act 2: valid design update
        var validResp = await venueAdminClient.PutAsJsonAsync(
            "/api/admin/design",
            currentStyle with
            {
                HeaderVariant = HeaderVariants.Centered,
                FooterVariant = FooterVariants.Compact,
                ButtonShape = ButtonShapes.Rounded
            });
        validResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Act 3: updating core VenueAdmin settings preserves HeaderVariant, FooterVariant, ButtonShape
        var settings = await venueAdminClient.GetFromJsonAsync<VenueSettingsResponse>("/api/admin/settings");
        settings.Should().NotBeNull();

        var settingsUpdateResp = await venueAdminClient.PutAsJsonAsync(
            "/api/admin/settings",
            new UpdateVenueSettingsRequest(
                Name: settings!.Name,
                TimeZoneId: settings.TimeZoneId,
                ContactPhone: "(405) 555-7777",
                ContactEmail: settings.ContactEmail,
                AddressLine: settings.AddressLine,
                CityStateZip: settings.CityStateZip,
                Branding: settings.Branding,
                BookingRules: settings.BookingRules,
                PaymentRules: settings.PaymentRules));
        settingsUpdateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Assert studio fields survived settings save
        var styleAfterSettings = await venueAdminClient.GetFromJsonAsync<HomePageStyleDto>("/api/admin/design");
        styleAfterSettings.Should().NotBeNull();
        styleAfterSettings!.HeaderVariant.Should().Be(HeaderVariants.Centered);
        styleAfterSettings.FooterVariant.Should().Be(FooterVariants.Compact);
        styleAfterSettings.ButtonShape.Should().Be(ButtonShapes.Rounded);
    }

    [Fact]
    public async Task SuperAdminCmsPagesNavigationAndMediaEndpoints_ManagesTargetTenantWithStrictIdorIsolation()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(PlatformHost, "superadmin@zerocoolvenue.com");
        using var grandviewAnon = CreateHostClient(GrandviewHost);
        using var oasisAnon = CreateHostClient(OasisHost);

        var oasisPages = await adminClient.GetFromJsonAsync<List<CmsPageSummaryResponse>>(
            $"/api/superadmin/tenants/{_oasisTenantId}/cms/pages");
        oasisPages.Should().NotBeNullOrEmpty();
        var oasisAboutPageId = oasisPages!.First(p => p.Slug == "about").Id;

        // Act 1: Create, Edit, Publish, Unpublish, and Delete a Grandview CMS page
        var createResp = await adminClient.PostAsJsonAsync(
            $"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages",
            new CreateCmsPageRequest(
                Slug: "galas",
                Title: "Charity Galas",
                MetaDescription: "Black-tie charity galas at Grandview.",
                Blocks:
                [
                    new CmsBlockDto("hero-1", CmsBlockTypes.PageHero, 0, Heading: "Charity Galas")
                ]));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdPage = await createResp.Content.ReadFromJsonAsync<CmsPageDetailResponse>();
        createdPage.Should().NotBeNull();

        var publishResp = await adminClient.PostAsync(
            $"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages/{createdPage!.Id}/publish",
            content: null);
        publishResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var publicGrandviewPage = await grandviewAnon.GetAsync("/api/storefront/cms/pages/galas");
        publicGrandviewPage.StatusCode.Should().Be(HttpStatusCode.OK);

        var publicOasisPage = await oasisAnon.GetAsync("/api/storefront/cms/pages/galas");
        publicOasisPage.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Act 2: Cross-tenant IDOR protection — Oasis page ID under Grandview route MUST 404
        (await adminClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages/{oasisAboutPageId}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await adminClient.PutAsJsonAsync(
            $"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages/{oasisAboutPageId}",
            new SaveCmsPageDraftRequest("about", "Hijacked")))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await adminClient.PostAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages/{oasisAboutPageId}/publish", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await adminClient.PostAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages/{oasisAboutPageId}/unpublish", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await adminClient.DeleteAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages/{oasisAboutPageId}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Act 3: Unpublish & Delete Grandview page
        (await adminClient.PostAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages/{createdPage.Id}/unpublish", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminClient.DeleteAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages/{createdPage.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Act 4: SuperAdmin Tenant Navigation save + publish
        var navUpdate = new UpdateSiteNavigationRequest(
            HeaderLinks:
            [
                new SiteNavLinkDto("Home", "/", true, 0),
                new SiteNavLinkDto("Estate Galas", "/galas", true, 1)
            ],
            PrimaryCta: new SiteNavLinkDto("Schedule Estate Tour", "/book-a-tour", true, 0),
            UtilityLinks: [new SiteNavLinkDto("Client Portal", "/portal", true, 0)],
            FooterColumns:
            [
                new SiteFooterColumnDto("Explore", [new SiteNavLinkDto("About", "/about", true, 0)], 0)
            ]);
        (await adminClient.PutAsJsonAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/navigation", navUpdate))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminClient.PostAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/navigation/publish", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var grandviewPublicNav = await grandviewAnon.GetFromJsonAsync<SiteNavigationConfigDto>("/api/storefront/cms/navigation");
        grandviewPublicNav!.HeaderLinks.Select(l => l.Label).Should().Equal("Home", "Estate Galas");
        grandviewPublicNav.PrimaryCta.Label.Should().Be("Schedule Estate Tour");

        var oasisPublicNav = await oasisAnon.GetFromJsonAsync<SiteNavigationConfigDto>("/api/storefront/cms/navigation");
        oasisPublicNav!.PrimaryCta.Label.Should().Be("Book a Tour");

        // Act 5: SuperAdmin Tenant Media Embed + Scoped Query
        var embedResp = await adminClient.PostAsJsonAsync(
            $"/api/superadmin/tenants/{_grandviewTenantId}/media/embed",
            new CreateVideoEmbedRequest(
                Title: "Grandview Drone Film",
                Category: "CMS",
                AltText: "Aerial tour of Grandview Manor",
                VideoUrl: "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
                UsageScope: MediaUsageScopes.CmsAsset));
        embedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var embedItem = await embedResp.Content.ReadFromJsonAsync<GalleryMediaItemResponse>();
        embedItem!.StorageKey.Should().StartWith("tenants/grandview-manor/embeds/");

        var grandviewCmsMedia = await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>(
            $"/api/superadmin/tenants/{_grandviewTenantId}/media?usageScope=CmsAsset&mediaType=Video");
        grandviewCmsMedia.Should().Contain(m => m.Id == embedItem.Id);

        var oasisCmsMedia = await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>(
            $"/api/superadmin/tenants/{_oasisTenantId}/media?usageScope=CmsAsset&mediaType=Video");
        oasisCmsMedia.Should().NotContain(m => m.Id == embedItem.Id);
    }

    [Fact]
    public async Task SuperAdminCmsAndDesignEndpoints_EnforceAdministratorAuthRootDomainLockdownAndUnknownTenant404()
    {
        // Arrange
        using var anonClient = CreateHostClient(PlatformHost);
        using var venueAdminPlatformClient = await CreateAuthenticatedClientAsync(OasisHost, "venueadmin@oasisgrandhall.com");
        venueAdminPlatformClient.DefaultRequestHeaders.Host = PlatformHost;
        using var adminTenantHostClient = await CreateAuthenticatedClientAsync(PlatformHost, "superadmin@zerocoolvenue.com");
        adminTenantHostClient.DefaultRequestHeaders.Host = OasisHost;
        using var adminPlatformClient = await CreateAuthenticatedClientAsync(PlatformHost, "superadmin@zerocoolvenue.com");

        // Assert 401 Anonymous on Platform Host
        (await anonClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/design")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/navigation")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Assert 403 VenueAdmin on Platform Host
        (await venueAdminPlatformClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/design")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await venueAdminPlatformClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await venueAdminPlatformClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/navigation")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Assert 404 SuperAdmin routes blocked on Tenant Host
        (await adminTenantHostClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/cms/pages")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await adminTenantHostClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/design")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Assert 404 Unknown TenantId
        var unknownId = Guid.NewGuid();
        (await adminPlatformClient.GetAsync($"/api/superadmin/tenants/{unknownId}/design")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await adminPlatformClient.GetAsync($"/api/superadmin/tenants/{unknownId}/cms/pages")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await adminPlatformClient.GetAsync($"/api/superadmin/tenants/{unknownId}/cms/navigation")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private HttpClient CreateHostClient(string host)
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
        var client = CreateHostClient(host);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }
}
