using System.Globalization;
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
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Gallery;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Gallery;

public sealed class MediaLibraryTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private static readonly byte[] ValidJpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
    private static readonly byte[] ValidPngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] ValidMp4Bytes =
    [
        0x00, 0x00, 0x00, 0x18,
        0x66, 0x74, 0x79, 0x70, // "ftyp"
        0x6D, 0x70, 0x34, 0x32, // "mp42"
        0x00, 0x00, 0x00, 0x00
    ];
    private static readonly byte[] ValidWebmBytes =
    [
        0x1A, 0x45, 0xDF, 0xA3, // EBML header
        0x9F, 0x42, 0x86, 0x81, 0x01
    ];

    private readonly string _tempUploadsPath = Path.Combine(
        Path.GetTempPath(),
        "ZeroCoolVenueTests",
        $"media-library-{Guid.NewGuid():N}");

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
                        ["MediaStorage:MaxImageBytes"] = "4096",
                        ["MediaStorage:MaxVideoBytes"] = "16384"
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
        string? usageScope = null,
        string? thumbnailUrl = null,
        (byte[] Bytes, string FileName, string ContentType)? poster = null,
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
        form.Add(new StringContent(sortOrder.ToString(CultureInfo.InvariantCulture)), "sortOrder");
        form.Add(new StringContent(isPublished ? "true" : "false"), "isPublished");

        if (usageScope is not null)
        {
            form.Add(new StringContent(usageScope), "usageScope");
        }

        if (thumbnailUrl is not null)
        {
            form.Add(new StringContent(thumbnailUrl), "thumbnailUrl");
        }

        if (poster.HasValue)
        {
            var posterContent = new ByteArrayContent(poster.Value.Bytes);
            posterContent.Headers.ContentType = new MediaTypeHeaderValue(poster.Value.ContentType);
            form.Add(posterContent, "poster", poster.Value.FileName);
        }

        return form;
    }

    [Fact]
    public async Task UsageScopeSeparation_KeepsCmsAssetOutOfPublicGalleryAndFiltersAdminLibrary()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        using var galleryForm = BuildUploadContent(
            ValidJpegBytes, "gallery-only.jpg", "image/jpeg",
            "Gallery Only Shot", "Weddings", "Ballroom toast", usageScope: MediaUsageScopes.Gallery);
        using var cmsForm = BuildUploadContent(
            ValidPngBytes, "cms-only.png", "image/png",
            "CMS Only Banner", "Pages", "About page hero", usageScope: MediaUsageScopes.CmsAsset);
        using var bothForm = BuildUploadContent(
            ValidJpegBytes, "shared-both.jpg", "image/jpeg",
            "Shared Both Shot", "Ceremony", "Grand aisle", usageScope: MediaUsageScopes.Both);

        // Act
        var galleryRes = await adminClient.PostAsync("/api/admin/gallery", galleryForm);
        var cmsRes = await adminClient.PostAsync("/api/admin/gallery", cmsForm);
        var bothRes = await adminClient.PostAsync("/api/admin/gallery", bothForm);

        // Assert
        galleryRes.StatusCode.Should().Be(HttpStatusCode.Created);
        cmsRes.StatusCode.Should().Be(HttpStatusCode.Created);
        bothRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var galleryItem = (await galleryRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;
        var cmsItem = (await cmsRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;
        var bothItem = (await bothRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;

        galleryItem.UsageScope.Should().Be(MediaUsageScopes.Gallery);
        cmsItem.UsageScope.Should().Be(MediaUsageScopes.CmsAsset);
        cmsItem.StorageKey.Should().StartWith("tenants/oasis-grand-hall/cms/");
        bothItem.UsageScope.Should().Be(MediaUsageScopes.Both);

        var publicItems = (await publicClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/gallery"))!;
        publicItems.Should().Contain(i => i.Id == galleryItem.Id);
        publicItems.Should().Contain(i => i.Id == bothItem.Id);
        publicItems.Should().NotContain(i => i.Id == cmsItem.Id);

        var snapshot = (await publicClient.GetFromJsonAsync<StorefrontSnapshotResponse>("/api/storefront/snapshot"))!;
        snapshot.FeaturedGallery.Should().NotContain(i => i.Id == cmsItem.Id);

        var cmsAdminItems = (await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/admin/gallery?usageScope=CmsAsset"))!;
        cmsAdminItems.Should().Contain(i => i.Id == cmsItem.Id);
        cmsAdminItems.Should().Contain(i => i.Id == bothItem.Id);
        cmsAdminItems.Should().NotContain(i => i.Id == galleryItem.Id);

        var galleryAdminItems = (await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/admin/gallery?usageScope=Gallery"))!;
        galleryAdminItems.Should().Contain(i => i.Id == galleryItem.Id);
        galleryAdminItems.Should().Contain(i => i.Id == bothItem.Id);
        galleryAdminItems.Should().NotContain(i => i.Id == cmsItem.Id);

        var invalidScopeRes = await adminClient.GetAsync("/api/admin/gallery?usageScope=InvalidScope");
        invalidScopeRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DirectVideoUploads_ValidMp4AndWebmWithInlineAndReplacedPoster_StoresAndDeletesBothFiles()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        using var mp4Form = BuildUploadContent(
            ValidMp4Bytes, "venue-tour.mp4", "video/mp4",
            "Venue Walkthrough Film", "Films", "Walkthrough of the ballroom",
            usageScope: MediaUsageScopes.Both,
            poster: (ValidPngBytes, "tour-poster.png", "image/png"));

        using var webmForm = BuildUploadContent(
            ValidWebmBytes, "ceremony-clip.webm", "video/webm",
            "Ceremony Reel", "Pages", "Ambient ceremony clip",
            usageScope: MediaUsageScopes.CmsAsset);

        // Act
        var mp4Res = await adminClient.PostAsync("/api/admin/gallery", mp4Form);
        var webmRes = await adminClient.PostAsync("/api/admin/gallery", webmForm);

        // Assert - MP4 with inline poster
        mp4Res.StatusCode.Should().Be(HttpStatusCode.Created);
        var mp4Item = (await mp4Res.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;
        mp4Item.MediaType.Should().Be(MediaTypes.Video);
        mp4Item.VideoProvider.Should().Be(VideoProviders.Uploaded);
        mp4Item.UsageScope.Should().Be(MediaUsageScopes.Both);
        mp4Item.StorageKey.Should().StartWith("tenants/oasis-grand-hall/videos/");
        mp4Item.ThumbnailUrl.Should().NotBeNullOrWhiteSpace();
        mp4Item.ThumbnailUrl.Should().Contain("/tenants/oasis-grand-hall/posters/");

        var mp4DiskPath = Path.Combine(_tempUploadsPath, mp4Item.StorageKey.Replace('/', Path.DirectorySeparatorChar));
        var mp4PosterKey = mp4Item.ThumbnailUrl!.TrimStart('/').Replace("uploads/", string.Empty, StringComparison.Ordinal);
        var mp4PosterDiskPath = Path.Combine(_tempUploadsPath, mp4PosterKey.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(mp4DiskPath).Should().BeTrue();
        File.Exists(mp4PosterDiskPath).Should().BeTrue();

        // Assert - WebM under cms folder + poster replacement
        webmRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var webmItem = (await webmRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;
        webmItem.MediaType.Should().Be(MediaTypes.Video);
        webmItem.VideoProvider.Should().Be(VideoProviders.Uploaded);
        webmItem.StorageKey.Should().StartWith("tenants/oasis-grand-hall/cms/");
        webmItem.ThumbnailUrl.Should().BeNull();

        using var posterUpload = new MultipartFormDataContent();
        var posterFile = new ByteArrayContent(ValidJpegBytes);
        posterFile.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        posterUpload.Add(posterFile, "file", "ceremony-poster.jpg");

        var posterRes = await adminClient.PutAsync($"/api/admin/gallery/{webmItem.Id}/poster", posterUpload);
        posterRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var webmWithPoster = (await posterRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;
        webmWithPoster.ThumbnailUrl.Should().Contain("/tenants/oasis-grand-hall/posters/");

        // Delete MP4 removes both video and poster from disk
        var deleteRes = await adminClient.DeleteAsync($"/api/admin/gallery/{mp4Item.Id}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.NoContent);
        File.Exists(mp4DiskPath).Should().BeFalse();
        File.Exists(mp4PosterDiskPath).Should().BeFalse();
    }

    [Fact]
    public async Task SpoofedVideoSignatureAndInvalidPoster_RejectedAtomicallyWithNoOrphanFiles()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        using var spoofedMp4Form = BuildUploadContent(
            [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00],
            "fake.mp4", "video/mp4",
            "Fake Video", "Films", "Spoofed executable");

        using var badPosterForm = BuildUploadContent(
            ValidMp4Bytes, "good.mp4", "video/mp4",
            "Video With Bad Poster", "Films", "Valid video but spoofed poster",
            poster: ([0x4D, 0x5A, 0x90, 0x00], "bad.jpg", "image/jpeg"));

        var filesBefore = Directory.GetFiles(_tempUploadsPath, "*", SearchOption.AllDirectories).Length;

        // Act
        var spoofedRes = await adminClient.PostAsync("/api/admin/gallery", spoofedMp4Form);
        var badPosterRes = await adminClient.PostAsync("/api/admin/gallery", badPosterForm);

        // Assert
        spoofedRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badPosterRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var filesAfter = Directory.GetFiles(_tempUploadsPath, "*", SearchOption.AllDirectories).Length;
        filesAfter.Should().Be(filesBefore);

        var adminList = (await adminClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/admin/gallery"))!;
        adminList.Should().NotContain(i => i.Title == "Fake Video" || i.Title == "Video With Bad Poster");
    }

    [Fact]
    public async Task VideoEmbeds_ValidYouTubeAndVimeo_NormalizedStoredAndCustomPosterCleanedOnDelete()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        var ytReq = new CreateVideoEmbedRequest(
            Title: "Oasis Highlight Film",
            Category: "Films",
            AltText: "Wedding highlight reel",
            VideoUrl: "https://youtu.be/dQw4w9WgXcQ?t=12",
            UsageScope: MediaUsageScopes.CmsAsset,
            IsPublished: true);

        var vimeoReq = new CreateVideoEmbedRequest(
            Title: "Grand Reception Showcase",
            Category: "Weddings",
            AltText: "Reception recap",
            VideoUrl: "https://vimeo.com/123456789/abcdef0123",
            UsageScope: MediaUsageScopes.Gallery,
            IsPublished: true);

        // Act
        var ytRes = await adminClient.PostAsJsonAsync("/api/admin/gallery/embeds", ytReq);
        var vimeoRes = await adminClient.PostAsJsonAsync("/api/admin/gallery/embeds", vimeoReq);

        // Assert
        ytRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var ytItem = (await ytRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;
        ytItem.MediaType.Should().Be(MediaTypes.Video);
        ytItem.VideoProvider.Should().Be(VideoProviders.YouTube);
        ytItem.StorageProvider.Should().Be(MediaStorageProviders.ExternalEmbed);
        ytItem.EmbedUrl.Should().Be("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ");
        ytItem.PublicUrl.Should().Be("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
        ytItem.ThumbnailUrl.Should().Be("https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg");
        ytItem.UsageScope.Should().Be(MediaUsageScopes.CmsAsset);

        vimeoRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var vimeoItem = (await vimeoRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;
        vimeoItem.MediaType.Should().Be(MediaTypes.Video);
        vimeoItem.VideoProvider.Should().Be(VideoProviders.Vimeo);
        vimeoItem.StorageProvider.Should().Be(MediaStorageProviders.ExternalEmbed);
        vimeoItem.EmbedUrl.Should().Be("https://player.vimeo.com/video/123456789?h=abcdef0123");
        vimeoItem.PublicUrl.Should().Be("https://vimeo.com/123456789/abcdef0123");

        var publicItems = (await publicClient.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/gallery"))!;
        publicItems.Should().Contain(i => i.Id == vimeoItem.Id);
        publicItems.Should().NotContain(i => i.Id == ytItem.Id);

        // Upload custom poster onto Vimeo embed and verify DELETE cleans it up
        using var posterUpload = new MultipartFormDataContent();
        var posterFile = new ByteArrayContent(ValidPngBytes);
        posterFile.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        posterUpload.Add(posterFile, "poster", "vimeo-poster.png");

        var posterRes = await adminClient.PutAsync($"/api/admin/gallery/{vimeoItem.Id}/poster", posterUpload);
        posterRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedVimeo = (await posterRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;
        var posterKey = updatedVimeo.ThumbnailUrl!.TrimStart('/').Replace("uploads/", string.Empty, StringComparison.Ordinal);
        var posterDiskPath = Path.Combine(_tempUploadsPath, posterKey.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(posterDiskPath).Should().BeTrue();

        var deleteRes = await adminClient.DeleteAsync($"/api/admin/gallery/{vimeoItem.Id}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.NoContent);
        File.Exists(posterDiskPath).Should().BeFalse();
    }

    [Theory]
    [InlineData("http://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://evil.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com.evil.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://vimeo.com/not-numeric")]
    [InlineData("https://user:pass@www.youtube.com/watch?v=dQw4w9WgXcQ")]
    public async Task VideoEmbeds_UnsafeOrUnsupportedUrls_ReturnBadRequest(string badUrl)
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        var req = new CreateVideoEmbedRequest(
            Title: "Invalid Embed",
            Category: "Films",
            AltText: "Invalid",
            VideoUrl: badUrl);

        // Act
        var res = await adminClient.PostAsJsonAsync("/api/admin/gallery/embeds", req);

        // Assert
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task MultiTenantIsolationAndScopeUpdate_EnforcesTenantBoundariesAndUpdatesVisibility()
    {
        // Arrange
        using var oasisAdmin = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewAdmin = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");
        using var oasisPublic = CreateHostClient(OasisHost);

        var embedRes = await oasisAdmin.PostAsJsonAsync(
            "/api/admin/gallery/embeds",
            new CreateVideoEmbedRequest(
                Title: "Oasis Private Tour Video",
                Category: "Tours",
                AltText: "Private tour preview",
                VideoUrl: "https://www.youtube.com/watch?v=abcdefghijk",
                UsageScope: MediaUsageScopes.CmsAsset,
                IsPublished: true));
        embedRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await embedRes.Content.ReadFromJsonAsync<GalleryMediaItemResponse>())!;

        // Initially excluded from Oasis public gallery
        var publicBefore = (await oasisPublic.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/gallery"))!;
        publicBefore.Should().NotContain(i => i.Id == created.Id);

        // Act - Update scope to Gallery
        var updateRes = await oasisAdmin.PutAsJsonAsync(
            $"/api/admin/gallery/{created.Id}",
            new UpdateGalleryMediaRequest(
                Title: created.Title,
                Category: created.Category,
                AltText: created.AltText,
                SortOrder: 3,
                IsPublished: true,
                UsageScope: MediaUsageScopes.Gallery));
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var publicAfter = (await oasisPublic.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/gallery"))!;
        publicAfter.Should().Contain(i => i.Id == created.Id && i.UsageScope == MediaUsageScopes.Gallery);

        // Tenant B cannot upload poster, delete, or view Tenant A's videos
        using var posterUpload = new MultipartFormDataContent();
        var posterFile = new ByteArrayContent(ValidPngBytes);
        posterFile.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        posterUpload.Add(posterFile, "file", "hijack.png");

        var crossPoster = await grandviewAdmin.PutAsync($"/api/admin/gallery/{created.Id}/poster", posterUpload);
        crossPoster.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var crossDelete = await grandviewAdmin.DeleteAsync($"/api/admin/gallery/{created.Id}");
        crossDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var grandviewVideos = (await grandviewAdmin.GetFromJsonAsync<List<GalleryMediaItemResponse>>("/api/admin/gallery?mediaType=Video"))!;
        grandviewVideos.Should().NotContain(i => i.Id == created.Id);
    }

    [Fact]
    public void NpgsqlMediaLibraryColumnStatements_BuildCleanlyWithoutFormatException()
    {
        // Arrange
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        using var dbContext = new AppDbContext(options, new TenantContext());
        var rawSqlBuilder = dbContext.GetService<IRawSqlCommandBuilder>();

        // Act & Assert
        DatabaseInitializer.NpgsqlMediaLibraryColumnStatements.Should().HaveCount(5);
        foreach (var statement in DatabaseInitializer.NpgsqlMediaLibraryColumnStatements)
        {
            var act = () => rawSqlBuilder.Build(statement, Array.Empty<object>(), dbContext.Model);
            act.Should().NotThrow();
        }
    }

    [Fact]
    public void VideoEmbedUrlParser_ValidAndInvalidInputs_ReturnsExpectedCanonicalResult()
    {
        // Act & Assert
        VideoEmbedUrlParser.TryParse("https://www.youtube.com/shorts/dQw4w9WgXcQ", out var ytShorts, out var ytErr)
            .Should().BeTrue();
        ytErr.Should().BeNull();
        ytShorts!.VideoProvider.Should().Be(VideoProviders.YouTube);
        ytShorts.EmbedUrl.Should().Be("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ");

        VideoEmbedUrlParser.TryParse("https://player.vimeo.com/video/987654321?h=deadbeef", out var vimeoPlayer, out var vimeoErr)
            .Should().BeTrue();
        vimeoErr.Should().BeNull();
        vimeoPlayer!.VideoProvider.Should().Be(VideoProviders.Vimeo);
        vimeoPlayer.EmbedUrl.Should().Be("https://player.vimeo.com/video/987654321?h=deadbeef");

        VideoEmbedUrlParser.TryParse("https://www.youtube.com/watch?v=short", out var bad, out var badErr)
            .Should().BeFalse();
        bad.Should().BeNull();
        badErr.Should().NotBeNullOrWhiteSpace();
    }
}
