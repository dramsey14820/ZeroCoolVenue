using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Homepage;

public sealed class HomePageEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandviewmanor.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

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
                HeadingFont: "'Playfair Display', serif",
                BodyFont: "'Inter', sans-serif")),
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

    [Fact]
    public async Task OasisSeed_WhenExecutedTwice_SeedsAuthenticStyleContentAnd11TenantScopedImages()
    {
        // Arrange
        using var publicClient = CreateHostClient(OasisHost);

        // Act
        var response = await publicClient.GetAsync("/api/storefront/homepage");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await response.Content.ReadFromJsonAsync<HomePageResponse>();
        payload.Should().NotBeNull();
        payload!.TenantSlug.Should().Be(OasisGrandHallSeeder.OasisSlug);
        payload.Style.VenueTitle.Should().Be("Oasis Grand Hall");
        payload.Style.HeaderByline.Should().Be("Luxury Wedding and Event Venue");
        payload.Style.PrimaryColor.Should().Be("#093d2f");
        payload.Style.AccentColor.Should().Be("#a98754");
        payload.Style.ButtonShape.Should().Be(ButtonShapes.Pill);

        payload.Content.Hero.Headline.Should().Be("Oasis Grand Hall");
        payload.Content.VenueFilm.Enabled.Should().BeTrue();
        payload.Content.VenueFilm.VideoUrlEn.Should().Be("/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4");
        payload.Content.About.Eyebrow.Should().Be("About Us");
        payload.Content.Experiences.Cards.Should().HaveCount(7);
        payload.Content.GalleryPreview.Slots.Should().HaveCount(6);
        payload.Content.TourBanner.Eyebrow.Should().Be("Tour");
        payload.Content.Footer.LegacyName.Should().Contain("Northwest Event Center");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var media = await db.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.TenantId == _oasisTenantId && m.Category == "Homepage")
            .ToListAsync();

        media.Should().HaveCount(11);
        media.Should().OnlyContain(m => m.StorageKey.StartsWith("tenants/oasis-grand-hall/homepage/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpdateHomePage_AsVenueAdmin_PersistsChangesAndEvictsTenantResolverCache()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        var initialResponse = await adminClient.GetAsync("/api/admin/homepage");
        initialResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var current = await initialResponse.Content.ReadFromJsonAsync<HomePageResponse>();
        current.Should().NotBeNull();

        // Prime ITenantResolver cache before updating
        using (var primeScope = _factory.Services.CreateScope())
        {
            var resolver = primeScope.ServiceProvider.GetRequiredService<ITenantResolver>();
            var primed = await resolver.ResolveByHostAsync(OasisHost, CancellationToken.None);
            primed.Should().NotBeNull();
            primed!.Theme.ButtonShape.Should().Be(ButtonShapes.Pill);
        }

        var updatedStyle = current!.Style with
        {
            VenueTitle = "Oasis Grand Estate",
            HeaderByline = "Premier Luxury Celebrations",
            ButtonShape = ButtonShapes.Rounded,
            ExperiencesSectionBg = "#123456"
        };
        var updatedContent = current.Content with
        {
            Hero = current.Content.Hero with
            {
                BackgroundImageUrl = "/uploads/tenants/oasis-grand-hall/homepage/custom.png"
            }
        };

        // Act
        var updateResponse = await adminClient.PutAsJsonAsync(
            "/api/admin/homepage",
            new UpdateHomePageRequest(updatedStyle, updatedContent));

        // Assert
        updateResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var refreshedResponse = await publicClient.GetAsync("/api/storefront/homepage");
        refreshedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshed = await refreshedResponse.Content.ReadFromJsonAsync<HomePageResponse>();
        refreshed.Should().NotBeNull();
        refreshed!.Style.VenueTitle.Should().Be("Oasis Grand Estate");
        refreshed.Style.HeaderByline.Should().Be("Premier Luxury Celebrations");
        refreshed.Style.ButtonShape.Should().Be(ButtonShapes.Rounded);
        refreshed.Style.ExperiencesSectionBg.Should().Be("#123456");
        refreshed.Content.Hero.BackgroundImageUrl.Should().Be("/uploads/tenants/oasis-grand-hall/homepage/custom.png");

        using var verifyScope = _factory.Services.CreateScope();
        var verifyResolver = verifyScope.ServiceProvider.GetRequiredService<ITenantResolver>();
        var resolved = await verifyResolver.ResolveByHostAsync(OasisHost, CancellationToken.None);
        resolved.Should().NotBeNull();
        resolved!.Theme.VenueName.Should().Be("Oasis Grand Estate");
        resolved.Theme.HeaderByline.Should().Be("Premier Luxury Celebrations");
        resolved.Theme.ButtonShape.Should().Be(ButtonShapes.Rounded);
        resolved.Theme.ExperiencesSectionBg.Should().Be("#123456");
    }

    [Theory]
    [InlineData("not-a-color", ButtonShapes.Pill, 0.45, "/uploads/tenants/oasis-grand-hall/homepage/home-hero-reception.png")]
    [InlineData("#093d2f", "hexagon", 0.45, "/uploads/tenants/oasis-grand-hall/homepage/home-hero-reception.png")]
    [InlineData("#093d2f", ButtonShapes.Pill, 1.25, "/uploads/tenants/oasis-grand-hall/homepage/home-hero-reception.png")]
    [InlineData("#093d2f", ButtonShapes.Pill, 0.45, "javascript:alert(1)")]
    public async Task UpdateHomePage_WithInvalidStyleOrUnsafeUrl_Returns400AndDoesNotPersist(
        string primaryColor,
        string buttonShape,
        double heroOpacity,
        string heroImageUrl)
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        var current = await adminClient.GetFromJsonAsync<HomePageResponse>("/api/admin/homepage");
        current.Should().NotBeNull();

        var invalidRequest = new UpdateHomePageRequest(
            current!.Style with
            {
                PrimaryColor = primaryColor,
                ButtonShape = buttonShape,
                HeroOverlayOpacity = heroOpacity
            },
            current.Content with
            {
                Hero = current.Content.Hero with { BackgroundImageUrl = heroImageUrl }
            });

        // Act
        var response = await adminClient.PutAsJsonAsync("/api/admin/homepage", invalidRequest);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var after = await adminClient.GetFromJsonAsync<HomePageResponse>("/api/admin/homepage");
        after!.Style.PrimaryColor.Should().Be("#093d2f");
        after.Style.ButtonShape.Should().Be(ButtonShapes.Pill);
    }

    [Fact]
    public async Task UpdateHomePage_WhenAnonymousOrCrossTenantAdmin_Returns401And403Respectively()
    {
        // Arrange
        using var anonymousClient = CreateHostClient(OasisHost);
        using var oasisAdminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var grandviewAdminClient = await CreateAuthenticatedClientAsync(GrandviewHost, "admin@grandviewmanor.com");

        var current = await oasisAdminClient.GetFromJsonAsync<HomePageResponse>("/api/admin/homepage");
        current.Should().NotBeNull();
        var request = new UpdateHomePageRequest(
            current!.Style with { VenueTitle = "Hijacked Venue" },
            current.Content);

        // Act - Anonymous
        var anonResponse = await anonymousClient.PutAsJsonAsync("/api/admin/homepage", request);

        // Act - Cross-tenant VenueAdmin hitting Oasis host
        grandviewAdminClient.DefaultRequestHeaders.Host = OasisHost;
        var crossTenantResponse = await grandviewAdminClient.PutAsJsonAsync("/api/admin/homepage", request);

        // Assert
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        crossTenantResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var verify = await oasisAdminClient.GetFromJsonAsync<HomePageResponse>("/api/admin/homepage");
        verify!.Style.VenueTitle.Should().Be("Oasis Grand Hall");
    }

    [Fact]
    public async Task OasisSeedAssetBootstrapper_WhenExecutedTwice_CopiesTenantSeedFilesIdempotently()
    {
        // Arrange
        var tempRoot = Path.Combine(Path.GetTempPath(), $"zcv-seed-assets-{Guid.NewGuid():N}");
        var sourceDir = Path.Combine(tempRoot, "assets", OasisGrandHallSeeder.OasisSlug);
        var localStorageRoot = Path.Combine(tempRoot, "uploads");
        Directory.CreateDirectory(sourceDir);
        await File.WriteAllBytesAsync(Path.Combine(sourceDir, "home-hero-reception.png"), [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(Path.Combine(sourceDir, "tour-banner.jpg"), [5, 6, 7, 8]);

        try
        {
            // Act
            await OasisSeedAssetBootstrapper.EnsureSeedAssetsAsync(
                sourceDir,
                localStorageRoot,
                OasisGrandHallSeeder.OasisSlug,
                CancellationToken.None);
            await OasisSeedAssetBootstrapper.EnsureSeedAssetsAsync(
                sourceDir,
                localStorageRoot,
                OasisGrandHallSeeder.OasisSlug,
                CancellationToken.None);

            // Assert
            var expectedHero = Path.Combine(localStorageRoot, "tenants", OasisGrandHallSeeder.OasisSlug, "homepage", "home-hero-reception.png");
            var expectedBanner = Path.Combine(localStorageRoot, "tenants", OasisGrandHallSeeder.OasisSlug, "homepage", "tour-banner.jpg");
            File.Exists(expectedHero).Should().BeTrue();
            File.Exists(expectedBanner).Should().BeTrue();
            (await File.ReadAllBytesAsync(expectedHero)).Should().Equal([1, 2, 3, 4]);
            (await File.ReadAllBytesAsync(expectedBanner)).Should().Equal([5, 6, 7, 8]);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task OasisGrandHallSeeder_WhenExistingTenantHasNullVideoUrl_BackfillsReferenceVideoWithoutClobberingCustomUrl()
    {
        // Arrange — simulate an existing pre-Slice-21 Oasis tenant whose VideoUrlEn was null
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();
            var tenant = await db.Tenants.SingleAsync(t => t.Id == _oasisTenantId);
            var existingContent = JsonSerializer.Deserialize<HomePageContentDto>(tenant.HomePageConfigJson)!;
            var legacyContent = existingContent with
            {
                VenueFilm = existingContent.VenueFilm with { Enabled = true, VideoUrlEn = null }
            };
            tenant.HomePageConfigJson = JsonSerializer.Serialize(legacyContent);
            await db.SaveChangesAsync();

            // Act 1 — re-run seeder to backfill missing VideoUrlEn
            await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

            // Assert 1 — backfilled to reference tenant-scoped MP4
            var afterBackfill = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _oasisTenantId);
            var backfilledContent = JsonSerializer.Deserialize<HomePageContentDto>(afterBackfill.HomePageConfigJson)!;
            backfilledContent.VenueFilm.VideoUrlEn.Should().Be("/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4");

            // Arrange 2 — admin customizes VideoUrlEn
            var trackedAgain = await db.Tenants.SingleAsync(t => t.Id == _oasisTenantId);
            var customContent = backfilledContent with
            {
                VenueFilm = backfilledContent.VenueFilm with
                {
                    VideoUrlEn = "/uploads/tenants/oasis-grand-hall/homepage/custom-film.mp4"
                }
            };
            trackedAgain.HomePageConfigJson = JsonSerializer.Serialize(customContent);
            await db.SaveChangesAsync();

            // Act 2 — re-run seeder again
            await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

            // Assert 2 — custom admin URL is preserved
            var afterSecondSeed = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == _oasisTenantId);
            var finalContent = JsonSerializer.Deserialize<HomePageContentDto>(afterSecondSeed.HomePageConfigJson)!;
            finalContent.VenueFilm.VideoUrlEn.Should().Be("/uploads/tenants/oasis-grand-hall/homepage/custom-film.mp4");
        }
    }

    [Fact]
    public async Task StorefrontHomePage_ServesFingerprintedScopedCss_WithVerticalStackedFilmLayout()
    {
        // Arrange
        using var client = CreateHostClient(OasisHost);

        // Act
        var homeResponse = await client.GetAsync("/");
        homeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await homeResponse.Content.ReadAsStringAsync();

        // Extract stylesheet href matching ZeroCoolVenue.Web*.styles.css
        var stylesTokenIndex = html.IndexOf(".styles.css", StringComparison.Ordinal);
        stylesTokenIndex.Should().BeGreaterThan(0, "App.razor must render the scoped stylesheet link");
        var hrefStart = html.LastIndexOf("href=\"", stylesTokenIndex, StringComparison.Ordinal) + "href=\"".Length;
        var hrefEnd = html.IndexOf('"', stylesTokenIndex);
        var stylesHref = html[hrefStart..hrefEnd];

        // Assert — fingerprinted URL prevents stale browser CSS caching after layout changes
        stylesHref.Should().StartWith("ZeroCoolVenue.Web.");
        stylesHref.Should().EndWith(".styles.css");
        stylesHref.Should().NotBe("ZeroCoolVenue.Web.styles.css");

        var stylesResponse = await client.GetAsync("/" + stylesHref.TrimStart('/'));
        stylesResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var stylesCss = await stylesResponse.Content.ReadAsStringAsync();

        // Extract @import '_content/ZeroCoolVenue.Shared.UI/...bundle.scp.css';
        var importStart = stylesCss.IndexOf('\'') + 1;
        var importEnd = stylesCss.IndexOf('\'', importStart);
        importStart.Should().BeGreaterThan(0);
        importEnd.Should().BeGreaterThan(importStart);
        var sharedBundlePath = stylesCss[importStart..importEnd];

        var bundleResponse = await client.GetAsync("/" + sharedBundlePath.TrimStart('/'));
        bundleResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var bundleCss = await bundleResponse.Content.ReadAsStringAsync();

        // Assert — Band 2 Venue Film uses vertical stacked flex-direction: column (video on top, copy below)
        var filmInnerIndex = bundleCss.IndexOf(".home-film__inner[", StringComparison.Ordinal);
        filmInnerIndex.Should().BeGreaterThanOrEqualTo(0);
        var filmInnerBlockEnd = bundleCss.IndexOf('}', filmInnerIndex);
        var filmInnerBlock = bundleCss[filmInnerIndex..filmInnerBlockEnd];
        filmInnerBlock.Should().Contain("display: flex;");
        filmInnerBlock.Should().Contain("flex-direction: column;");
        filmInnerBlock.Should().NotContain("grid-template-columns");
    }

    [Fact]
    public async Task HomeEffectsJs_TracksActivePlaybackRecoversUnloadedMediaAndObservesMediaContainer()
    {
        // Arrange
        using var client = CreateHostClient(OasisHost);

        // Act
        var homeResponse = await client.GetAsync("/");
        homeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await homeResponse.Content.ReadAsStringAsync();

        var scriptTokenIndex = html.IndexOf("home-effects", StringComparison.Ordinal);
        scriptTokenIndex.Should().BeGreaterThan(0, "App.razor must render the home-effects.js script tag");
        var srcStart = html.LastIndexOf("src=\"", scriptTokenIndex, StringComparison.Ordinal) + "src=\"".Length;
        var srcEnd = html.IndexOf('"', scriptTokenIndex);
        var scriptSrc = html[srcStart..srcEnd];

        var jsResponse = await client.GetAsync("/" + scriptSrc.TrimStart('/'));
        jsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var js = await jsResponse.Content.ReadAsStringAsync();

        // Assert — accurate playing state, unloaded media recovery, media container observer
        js.Should().Contain("readyState >= 2");
        js.Should().Contain("defaultMuted = true");
        js.Should().Contain("ensureMediaReady");
        js.Should().Contain("video.load()");
        js.Should().Contain(".home-film__media");
        js.Should().Contain("0.25");
        js.Should().Contain("startPlayback");
        js.Should().Contain("'playing'");
    }

    [Fact]
    public void OasisReferenceVenueFilmMp4_UsesWebFaststartAtomOrder_WithMoovBeforeMdat()
    {
        // Arrange
        var repoRoot = FindRepositoryRoot();
        var mp4Path = Path.Combine(repoRoot, "assets", "oasis-grand-hall", "oasis-grand-hall-en.mp4");
        File.Exists(mp4Path).Should().BeTrue($"reference MP4 must exist at {mp4Path}");

        // Act — parse top-level MP4 boxes
        var atomOrder = new List<string>();
        using var stream = File.OpenRead(mp4Path);
        Span<byte> header = stackalloc byte[8];
        while (stream.Position + 8 <= stream.Length)
        {
            var bytesRead = stream.Read(header);
            if (bytesRead < 8)
            {
                break;
            }

            var boxSize = BinaryPrimitives.ReadUInt32BigEndian(header[..4]);
            var boxType = Encoding.ASCII.GetString(header[4..8]);
            atomOrder.Add(boxType);

            if (boxSize < 8)
            {
                break;
            }

            stream.Position += boxSize - 8;
        }

        // Assert — moov metadata box must precede mdat media payload for instant web playback
        var moovIndex = atomOrder.IndexOf("moov");
        var mdatIndex = atomOrder.IndexOf("mdat");
        moovIndex.Should().BeGreaterThanOrEqualTo(0, "MP4 must contain a moov atom");
        mdatIndex.Should().BeGreaterThanOrEqualTo(0, "MP4 must contain an mdat atom");
        moovIndex.Should().BeLessThan(mdatIndex, "moov must precede mdat (web faststart) so browsers decode frame 1 immediately");
    }

    [Fact]
    public async Task StorefrontVenueFilmMp4_WhenRequestedWithByteRange_Returns206PartialContentWithVideoMp4()
    {
        // Arrange
        using var client = CreateHostClient(OasisHost);
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4");
        request.Headers.Range = new RangeHeaderValue(0, 1023);

        // Act
        using var response = await client.SendAsync(request);
        var payload = await response.Content.ReadAsByteArrayAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        response.Content.Headers.ContentType?.MediaType.Should().Be("video/mp4");
        response.Headers.AcceptRanges.Should().Contain("bytes");
        response.Content.Headers.ContentRange.Should().NotBeNull();
        response.Content.Headers.ContentRange!.Unit.Should().Be("bytes");
        response.Content.Headers.ContentRange.From.Should().Be(0);
        response.Content.Headers.ContentRange.To.Should().Be(1023);
        response.Content.Headers.ContentRange.Length.Should().BeGreaterThan(1024);
        response.Content.Headers.ContentLength.Should().Be(1024);
        payload.Should().HaveCount(1024);
        Encoding.ASCII.GetString(payload, 4, 4).Should().Be("ftyp");
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "ZeroCoolVenue.slnx"))
                || Directory.Exists(Path.Combine(current.FullName, "assets", "oasis-grand-hall")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate repository root from test base directory.");
    }
}
