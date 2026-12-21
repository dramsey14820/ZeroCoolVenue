using System.Net;
using System.Net.Http.Headers;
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
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class SuperAdminHomepageEndpointsTests : IAsyncLifetime, IAsyncDisposable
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
        _tempUploadRoot = Path.Combine(Path.GetTempPath(), $"zcv-slice19-{Guid.NewGuid():N}");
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
    public async Task UpdateTenantHomePage_AsAdministrator_UpdatesTargetTenantAndEvictsCacheWithoutAffectingOasis()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(PlatformHost, "superadmin@zerocoolvenue.com");
        using var grandviewAnon = CreateHostClient(GrandviewHost);
        using var oasisAnon = CreateHostClient(OasisHost);

        // Prime target tenant cache before update
        var initialGrandview = await grandviewAnon.GetFromJsonAsync<HomePageResponse>("/api/storefront/homepage");
        initialGrandview.Should().NotBeNull();
        initialGrandview!.Style.VenueTitle.Should().Be("Grandview Manor");

        var current = await adminClient.GetFromJsonAsync<HomePageResponse>($"/api/superadmin/tenants/{_grandviewTenantId}/homepage");
        current.Should().NotBeNull();

        var updateRequest = new UpdateHomePageRequest(
            Style: current!.Style with
            {
                VenueTitle = "Grandview Manor Estate",
                AccentColor = "#b5945b",
                ButtonShape = ButtonShapes.Rounded
            },
            Content: current.Content with
            {
                Hero = current.Content.Hero with { Headline = "Grandview Reimagined" }
            });

        // Act
        var putResponse = await adminClient.PutAsJsonAsync(
            $"/api/superadmin/tenants/{_grandviewTenantId}/homepage",
            updateRequest);

        // Assert
        putResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var updatedGrandview = await grandviewAnon.GetFromJsonAsync<HomePageResponse>("/api/storefront/homepage");
        updatedGrandview.Should().NotBeNull();
        updatedGrandview!.Style.VenueTitle.Should().Be("Grandview Manor Estate");
        updatedGrandview.Style.AccentColor.Should().Be("#b5945b");
        updatedGrandview.Content.Hero.Headline.Should().Be("Grandview Reimagined");

        var oasisAfter = await oasisAnon.GetFromJsonAsync<HomePageResponse>("/api/storefront/homepage");
        oasisAfter.Should().NotBeNull();
        oasisAfter!.Style.VenueTitle.Should().Be("Oasis Grand Hall");
    }

    [Fact]
    public async Task UploadTenantMedia_AsAdministrator_StoresStrictlyUnderTargetTenantPrefixAndIsolatesLists()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(PlatformHost, "superadmin@zerocoolvenue.com");

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Grandview Ballroom Hero"), "title");
        form.Add(new StringContent("Homepage"), "category");
        form.Add(new StringContent("Grandview ballroom lit for evening"), "altText");

        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var fileContent = new ByteArrayContent(pngBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "file", "grandview-hero.png");

        // Act
        var uploadResponse = await adminClient.PostAsync(
            $"/api/superadmin/tenants/{_grandviewTenantId}/media",
            form);

        // Assert
        uploadResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var uploaded = await uploadResponse.Content.ReadFromJsonAsync<GalleryMediaItemResponse>();
        uploaded.Should().NotBeNull();
        uploaded!.StorageKey.Should().StartWith("tenants/grandview-manor/homepage/");

        var grandviewMedia = await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>(
            $"/api/superadmin/tenants/{_grandviewTenantId}/media");
        grandviewMedia.Should().NotBeNull();
        grandviewMedia!.Should().Contain(m => m.Id == uploaded.Id);

        var oasisMedia = await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>(
            $"/api/superadmin/tenants/{_oasisTenantId}/media");
        oasisMedia.Should().NotBeNull();
        oasisMedia!.Should().NotContain(m => m.Id == uploaded.Id);
    }

    [Fact]
    public async Task SuperAdminHomepageAndMediaEndpoints_BlockAnonymousAndVenueAdmin()
    {
        // Arrange
        using var anonClient = CreateHostClient(PlatformHost);
        using var venueAdminClient = await CreateAuthenticatedClientAsync(OasisHost, "venueadmin@oasisgrandhall.com");
        venueAdminClient.DefaultRequestHeaders.Host = PlatformHost;

        // Act
        var anonHome = await anonClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/homepage");
        var anonMedia = await anonClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/media");
        var venueHome = await venueAdminClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/homepage");
        var venueMedia = await venueAdminClient.GetAsync($"/api/superadmin/tenants/{_grandviewTenantId}/media");

        // Assert
        anonHome.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        anonMedia.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        venueHome.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        venueMedia.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SuperAdminHomepageAndMediaEndpoints_WhenTenantMissing_Return404()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(PlatformHost, "superadmin@zerocoolvenue.com");
        var unknownId = Guid.NewGuid();

        // Act
        var homeResp = await adminClient.GetAsync($"/api/superadmin/tenants/{unknownId}/homepage");
        var mediaResp = await adminClient.GetAsync($"/api/superadmin/tenants/{unknownId}/media");

        // Assert
        homeResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        mediaResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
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
