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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Gallery;

public sealed class GalleryEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private readonly string _tempUploadsPath = Path.Combine(
        Path.GetTempPath(),
        "ZeroCoolVenueTests",
        $"gallery-{Guid.NewGuid():N}");

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempUploadsPath);

        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MediaStorage:DefaultProvider"] = MediaStorageProviders.LocalDisk,
                        ["MediaStorage:LocalRootPath"] = _tempUploadsPath,
                        ["MediaStorage:LocalPublicBaseUrl"] = "/uploads",
                        ["MediaStorage:MaxImageBytes"] = "4096"
                    });
                });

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
            email: "admin@grandviewmanor.com",
            password: TestPassword,
            fullName: "Grandview Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _grandviewTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "bride@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Customer",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();

        if (Directory.Exists(_tempUploadsPath))
        {
            Directory.Delete(_tempUploadsPath, recursive: true);
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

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
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, TestPassword));
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private static MultipartFormDataContent BuildUploadContent(
        byte[] bytes,
        string fileName,
        string contentType,
        string title,
        string category,
        string altText,
        int sortOrder = 0,
        bool isPublished = true)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        form.Add(new StringContent(title), "title");
        form.Add(new StringContent(category), "category");
        form.Add(new StringContent(altText), "altText");
        form.Add(new StringContent(sortOrder.ToString(System.Globalization.CultureInfo.InvariantCulture)), "sortOrder");
        form.Add(new StringContent(isPublished ? "true" : "false"), "isPublished");
        return form;
    }

    [Fact]
    public async Task UploadMedia_ValidImages_StoresWithTenantPrefixAndPublicGalleryReturnsPublishedOnly()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        using var publishedForm = BuildUploadContent(
            [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10],
            "ballroom.jpg",
            "image/jpeg",
            "Grand Ballroom",
            "Weddings",
            "Chandelier ballroom reception",
            sortOrder: 1,
            isPublished: true);

        using var draftForm = BuildUploadContent(
            [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A],
            "courtyard.png",
            "image/png",
            "Private Courtyard",
            "Ceremony",
            "Outdoor ceremony courtyard",
            sortOrder: 2,
            isPublished: false);

        // Act
        var upload1 = await adminClient.PostAsync("/api/admin/gallery", publishedForm);
        var upload2 = await adminClient.PostAsync("/api/admin/gallery", draftForm);

        // Assert
        upload1.StatusCode.Should().Be(HttpStatusCode.Created);
        upload2.StatusCode.Should().Be(HttpStatusCode.Created);

        var item1 = await upload1.Content.ReadFromJsonAsync<GalleryMediaItemResponse>();
        var item2 = await upload2.Content.ReadFromJsonAsync<GalleryMediaItemResponse>();

        item1.Should().NotBeNull();
        item1!.StorageKey.Should().StartWith("tenants/oasis-grand-hall/gallery/");
        item1.StorageKey.Should().EndWith(".jpg");
        item1.IsPublished.Should().BeTrue();

        item2.Should().NotBeNull();
        item2!.StorageKey.Should().StartWith("tenants/oasis-grand-hall/gallery/");
        item2.StorageKey.Should().EndWith(".png");
        item2.IsPublished.Should().BeFalse();

        var adminList = await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/admin/gallery");
        adminList.Should().NotBeNull();
        adminList!.Should().Contain(i => i.Id == item1.Id);
        adminList.Should().Contain(i => i.Id == item2.Id);

        var publicList = await publicClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/gallery");
        publicList.Should().NotBeNull();
        publicList!.Should().Contain(i => i.Id == item1.Id && i.Title == "Grand Ballroom");
        publicList.Should().NotContain(i => i.Id == item2.Id);
    }

    [Fact]
    public async Task UploadMedia_UnsupportedMimeOrOversizedFile_ReturnsBadRequestWithNoSideEffects()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        using var exeForm = BuildUploadContent(
            [0x4D, 0x5A, 0x90, 0x00],
            "payload.exe",
            "application/octet-stream",
            "Malicious File",
            "Other",
            "Bad file");

        using var oversizedForm = BuildUploadContent(
            new byte[5000],
            "huge.jpg",
            "image/jpeg",
            "Huge Image",
            "Weddings",
            "Too large");

        // Act
        var exeResponse = await adminClient.PostAsync("/api/admin/gallery", exeForm);
        var oversizedResponse = await adminClient.PostAsync("/api/admin/gallery", oversizedForm);

        // Assert
        exeResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        oversizedResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var adminList = await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/admin/gallery");
        adminList.Should().NotBeNull();
        adminList!.Should().NotContain(i => i.Title == "Malicious File" || i.Title == "Huge Image");
    }

    [Fact]
    public async Task UpdateAndDeleteMedia_EnforcesTenantIsolationAndDeletesStoredFile()
    {
        // Arrange
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        using var uploadForm = BuildUploadContent(
            [0xFF, 0xD8, 0xFF, 0xE0],
            "stage.jpg",
            "image/jpeg",
            "Main Stage",
            "Events",
            "Stage lighting");

        var createResponse = await oasisAdmin.PostAsync("/api/admin/gallery", uploadForm);
        createResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await createResponse.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;

        var physicalPath = Path.Combine(_tempUploadsPath, created.StorageKey.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(physicalPath).Should().BeTrue();

        // Act & Assert - Tenant A updates own item
        var updateResponse = await oasisAdmin.PutAsJsonAsync(
            $"/api/admin/gallery/{created.Id}",
            new UpdateGalleryMediaRequest("Updated Stage", "Corporate", "Updated alt", 5, false));
        updateResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResponse.Content.ReadFromJsonAsync<GalleryMediaItemResponse>();
        updated!.Title.Should().Be("Updated Stage");
        updated.SortOrder.Should().Be(5);
        updated.IsPublished.Should().BeFalse();

        // Act & Assert - Tenant B cannot update or delete Tenant A's item
        var crossUpdate = await grandviewAdmin.PutAsJsonAsync(
            $"/api/admin/gallery/{created.Id}",
            new UpdateGalleryMediaRequest("Hijacked", "Other", "Bad", 1, true));
        crossUpdate.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var crossDelete = await grandviewAdmin.DeleteAsync($"/api/admin/gallery/{created.Id}");
        crossDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Act & Assert - Tenant A deletes own item and file is removed
        var deleteResponse = await oasisAdmin.DeleteAsync($"/api/admin/gallery/{created.Id}");
        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);
        File.Exists(physicalPath).Should().BeFalse();

        var remaining = await oasisAdmin.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/admin/gallery");
        remaining!.Should().NotContain(i => i.Id == created.Id);
    }

    [Fact]
    public async Task StorageConfig_UpdateWithCloudflareR2_EncryptsSecretsAndRedactsResponse()
    {
        // Arrange
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        const string secretValue = "super-secret-r2-key-999";

        var updateRequest = new UpdateStorageProviderConfigRequest(
            Provider: MediaStorageProviders.CloudflareR2,
            BucketOrContainerName: "oasis-media-bucket",
            EndpointOrAccountId: "cf-acct-42",
            Region: "auto",
            PublicBaseUrl: "https://media.oasisgrandhall.com",
            AccessKeyOrConnectionString: "r2-access-key-42",
            SecretAccessKey: secretValue);

        // Act
        var putResponse = await oasisAdmin.PutAsJsonAsync("/api/admin/gallery/storage-config", updateRequest);
        var getResponse = await oasisAdmin.GetAsync("/api/admin/gallery/storage-config");

        // Assert
        putResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var config = await getResponse.Content.ReadFromJsonAsync<StorageProviderConfigResponse>();
        config.Should().NotBeNull();
        config!.Provider.Should().Be(MediaStorageProviders.CloudflareR2);
        config.BucketOrContainerName.Should().Be("oasis-media-bucket");
        config.HasCredentials.Should().BeTrue();

        var rawResponseBody = await getResponse.Content.ReadAsStringAsync();
        rawResponseBody.Should().NotContain(secretValue);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _oasisTenantId);
        tenant.ProviderConfigJson.Should().NotContain(secretValue);
        tenant.ProviderConfigJson.Should().Contain("CloudflareR2");
    }

    [Fact]
    public async Task AdminGalleryEndpoints_AnonymousCustomerAndCrossTenantAdmin_AreBlocked()
    {
        // Arrange
        using var anonymousClient = CreateHostClient(OasisHost);
        using var customerClient = await CreateAuthenticatedClientAsync(OasisHost, "bride@oasisgrandhall.com");
        using var crossTenantAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");
        crossTenantAdmin.DefaultRequestHeaders.Host = OasisHost;

        // Act
        var anonResponse = await anonymousClient.GetAsync("/api/admin/gallery");
        var customerResponse = await customerClient.GetAsync("/api/admin/gallery");
        var crossTenantResponse = await crossTenantAdmin.GetAsync("/api/admin/gallery");

        // Assert
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        customerResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        crossTenantResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
