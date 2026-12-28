using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice100OpenVendorMarketplaceTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VendorPass123!";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    // Minimal valid 1x1 PNG file bytes
    private static readonly byte[] ValidPngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE
    ];

    private string _sqliteConnectionString = null!;
    private SqliteConnection _keepAliveConnection = null!;
    private string _tempUploadRoot = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice100_test_{Guid.NewGuid():N}";
        _sqliteConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _keepAliveConnection = new SqliteConnection(_sqliteConnectionString);
        await _keepAliveConnection.OpenAsync();

        _tempUploadRoot = Path.Combine(Path.GetTempPath(), $"zcv_slice100_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempUploadRoot);

        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MediaStorage:DefaultProvider"] = "LocalDisk",
                        ["MediaStorage:LocalRootPath"] = _tempUploadRoot,
                        ["MediaStorage:LocalPublicBaseUrl"] = "/uploads"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(fixedTime);

                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_sqliteConnectionString));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, fixedTime, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);
        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "admin@oasisgrandhall.com",
            TestPassword,
            "Oasis Admin",
            AppRoles.VenueAdmin,
            _oasisTenantId);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            fixedTime,
            "customer@oasisgrandhall.com",
            TestPassword,
            "Oasis Customer",
            AppRoles.VenueCustomer,
            _oasisTenantId);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _keepAliveConnection.DisposeAsync();
        if (Directory.Exists(_tempUploadRoot))
        {
            Directory.Delete(_tempUploadRoot, recursive: true);
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task FreeVendorSelfRegistration_CreatesListedAccountWithZeroVenuesAndAllowsPlatformRootLogin()
    {
        // Arrange
        using var platformClient = CreateClient(PlatformHost);

        // Act 1: Register vendor for free
        var regResp = await platformClient.PostAsJsonAsync(
            "/api/marketplace/register",
            new VendorSelfRegisterRequest(
                BusinessName: "Sol & Maiz Elotes Bar",
                ContactName: "Elena Morales",
                Email: "elena@solmaiz.example",
                Password: TestPassword,
                PrimaryCategory: VendorCategories.Catering,
                Phone: "(405) 555-0144",
                WebsiteUrl: "https://solmaiz.example",
                Description: "Artisan street corn bar for weddings and galas.",
                Bio: "Serving Oklahoma City events since 2019.",
                ServiceAreaCity: "Oklahoma City",
                ServiceAreaState: "OK",
                ServiceAreaZip: "73102",
                ServiceRadiusMiles: 60,
                YearsInBusiness: 7,
                PriceTier: "$$"));

        // Assert 1: 201 Created, listed & self-registered, 0 venue relationships
        regResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var profile = await regResp.Content.ReadFromJsonAsync<VendorMarketplaceProfileDto>();
        profile.Should().NotBeNull();
        profile!.IsListedInMarketplace.Should().BeTrue();
        profile.IsSelfRegistered.Should().BeTrue();
        profile.VenueRelationships.Should().BeEmpty();

        // Act 2: Fresh client logs in on platform root with 0 venues
        using var freshPlatformClient = CreateClient(PlatformHost);
        var loginResp = await freshPlatformClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("elena@solmaiz.example", TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var me = await freshPlatformClient.GetFromJsonAsync<VendorMarketplaceProfileDto>("/api/marketplace/me");
        me.Should().NotBeNull();
        me!.BusinessName.Should().Be("Sol & Maiz Elotes Bar");

        // Act 3: Update profile
        var updateResp = await freshPlatformClient.PutAsJsonAsync(
            "/api/marketplace/me",
            new UpdateVendorMarketplaceProfileRequest(
                BusinessName: "Sol & Maiz Gourmet Elotes",
                ContactName: "Elena Morales",
                PrimaryCategory: VendorCategories.Catering,
                Phone: "(405) 555-0144",
                WebsiteUrl: "https://solmaiz.example",
                Description: "Updated gourmet street corn experience.",
                ServiceAreaCity: "Oklahoma City",
                ServiceAreaState: "OK",
                PriceTier: "$$",
                IsListedInMarketplace: true));
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResp.Content.ReadFromJsonAsync<VendorMarketplaceProfileDto>();
        updated!.BusinessName.Should().Be("Sol & Maiz Gourmet Elotes");
    }

    [Fact]
    public async Task RemovedVendor_RemainsInMarketplaceAndKeepsPlatformRootLoginWhileBlockedOnTenantHost()
    {
        // Arrange: Register vendor, link & approve at Oasis, then remove from Oasis
        using var vendorClient = CreateClient(PlatformHost);
        var regResp = await vendorClient.PostAsJsonAsync(
            "/api/marketplace/register",
            new VendorSelfRegisterRequest(
                BusinessName: "Pearl Boba Lounge",
                ContactName: "Lin Chen",
                Email: "lin@pearlboba.example",
                Password: TestPassword,
                PrimaryCategory: VendorCategories.Bartending,
                ServiceAreaCity: "Edmond",
                ServiceAreaState: "OK"));
        regResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var vendorProfile = (await regResp.Content.ReadFromJsonAsync<VendorMarketplaceProfileDto>())!;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.VenueVendors.Add(new VenueVendor
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                VendorAccountId = vendorProfile.VendorAccountId,
                PrimaryCategory = VendorCategories.Bartending,
                ApprovalStatus = VenueVendorApprovalStatuses.Removed,
                IsVisibleOnStorefront = false,
                SuspendedOrRemovedAtUtc = FixedUtcNow,
                CreatedAtUtc = FixedUtcNow,
                UpdatedAtUtc = FixedUtcNow
            });
            await db.SaveChangesAsync();
        }

        // Act 1: Vendor logs in on platform root -> SUCCEEDS even after removal from Oasis
        using var platformLoginClient = CreateClient(PlatformHost);
        var platformLogin = await platformLoginClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("lin@pearlboba.example", TestPassword));
        platformLogin.StatusCode.Should().Be(HttpStatusCode.OK);

        var me = await platformLoginClient.GetFromJsonAsync<VendorMarketplaceProfileDto>("/api/marketplace/me");
        me.Should().NotBeNull();
        me!.IsListedInMarketplace.Should().BeTrue();
        me.VenueRelationships.Should().ContainSingle(r =>
            r.TenantId == _oasisTenantId && r.ApprovalStatus == VenueVendorApprovalStatuses.Removed);

        // Act 2: Tenant-host login on Oasis (where removed) remains blocked with 401
        using var oasisVendorClient = CreateClient(OasisHost);
        var oasisLogin = await oasisVendorClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("lin@pearlboba.example", TestPassword));
        oasisLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Act 3: Oasis VenueAdmin browsing the marketplace STILL sees Pearl Boba Lounge
        using var oasisAdmin = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com");
        var directory = await oasisAdmin.GetFromJsonAsync<List<MarketplaceVendorDirectoryItemDto>>(
            "/api/marketplace/vendors?category=Bartending");
        directory.Should().ContainSingle(v =>
            v.VendorAccountId == vendorProfile.VendorAccountId
            && v.CurrentVenueRelationshipStatus == VenueVendorApprovalStatuses.Removed);
    }

    [Fact]
    public async Task PortfolioMediaUpload_ValidatesMagicBytesEnforcesVendorOwnershipAndDeletesCleanly()
    {
        // Arrange: Register Vendor A and Vendor B
        using var vendorA = CreateClient(PlatformHost);
        var regA = await vendorA.PostAsJsonAsync(
            "/api/marketplace/register",
            new VendorSelfRegisterRequest("Floral Studio A", "Avery Rose", "a@floral.example", TestPassword, VendorCategories.Decorating));
        regA.StatusCode.Should().Be(HttpStatusCode.Created);
        var profileA = (await regA.Content.ReadFromJsonAsync<VendorMarketplaceProfileDto>())!;

        using var vendorB = CreateClient(PlatformHost);
        var regB = await vendorB.PostAsJsonAsync(
            "/api/marketplace/register",
            new VendorSelfRegisterRequest("Floral Studio B", "Blake Ivy", "b@floral.example", TestPassword, VendorCategories.Decorating));
        regB.StatusCode.Should().Be(HttpStatusCode.Created);

        // Act 1: Vendor A uploads spoofed PNG bytes -> 400 Bad Request
        using var badContent = new MultipartFormDataContent();
        var spoofedFile = new ByteArrayContent("not-a-real-png"u8.ToArray());
        spoofedFile.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        badContent.Add(spoofedFile, "file", "spoofed.png");
        var spoofedResp = await vendorA.PostAsync("/api/marketplace/me/media", badContent);
        spoofedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act 2: Vendor A uploads valid PNG -> 201 Created under vendors/{vendorAccountId:N}/portfolio/
        using var goodContent = new MultipartFormDataContent();
        var validFile = new ByteArrayContent(ValidPngBytes);
        validFile.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        goodContent.Add(validFile, "file", "archway.png");
        goodContent.Add(new StringContent("Ceremony Archway"), "title");
        goodContent.Add(new StringContent("true"), "isCover");

        var uploadResp = await vendorA.PostAsync("/api/marketplace/me/media", goodContent);
        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var uploaded = await uploadResp.Content.ReadFromJsonAsync<VendorPortfolioMediaDto>();
        uploaded.Should().NotBeNull();
        uploaded!.Title.Should().Be("Ceremony Archway");
        uploaded.IsCover.Should().BeTrue();
        uploaded.PublicUrl.Should().Contain($"/vendors/{profileA.VendorAccountId:N}/portfolio/");

        // Act 3: Vendor B attempts to delete Vendor A's photo -> 404 Not Found
        var crossDeleteResp = await vendorB.DeleteAsync($"/api/marketplace/me/media/{uploaded.Id}");
        crossDeleteResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Act 4: Vendor A deletes their own photo -> 204 No Content
        var ownDeleteResp = await vendorA.DeleteAsync($"/api/marketplace/me/media/{uploaded.Id}");
        ownDeleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var refreshedProfile = await vendorA.GetFromJsonAsync<VendorMarketplaceProfileDto>("/api/marketplace/me");
        refreshedProfile!.PortfolioMedia.Should().BeEmpty();
    }

    [Fact]
    public async Task MarketplaceDiscovery_AllowsVendorsToBrowseActiveVenuesAndBlocksUnauthorizedDirectoryAccess()
    {
        // Arrange
        using var anonClient = CreateClient(OasisHost);
        using var customerClient = await CreateSignedInClientAsync(OasisHost, "customer@oasisgrandhall.com");
        using var vendorClient = CreateClient(PlatformHost);

        var regResp = await vendorClient.PostAsJsonAsync(
            "/api/marketplace/register",
            new VendorSelfRegisterRequest("Shield Event Security", "Marcus Cole", "marcus@shieldsec.example", TestPassword, VendorCategories.Security));
        regResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Act
        var anonVendorsResp = await anonClient.GetAsync("/api/marketplace/vendors");
        var customerVendorsResp = await customerClient.GetAsync("/api/marketplace/vendors");
        var venues = await vendorClient.GetFromJsonAsync<List<MarketplaceVenueOptionDto>>(
            "/api/marketplace/venues?search=Oasis");

        // Assert
        anonVendorsResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        customerVendorsResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        venues.Should().ContainSingle(v => v.TenantId == _oasisTenantId && v.VenueName.Contains("Oasis"));
    }

    private HttpClient CreateClient(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private async Task<HttpClient> CreateSignedInClientAsync(string host, string email)
    {
        var client = CreateClient(host);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
