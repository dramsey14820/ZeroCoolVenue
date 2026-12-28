using System.Net;
using System.Net.Http.Json;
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
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.SitePublishing;

public sealed class Slice96SitePublishingSchemaTests
{
    [Fact]
    public void NpgsqlSitePublishingSchemaStatements_ContainIdempotentTableAndColumnDdl()
    {
        var ddl = string.Join("\n", DatabaseInitializer.NpgsqlSitePublishingSchemaStatements);

        ddl.Should().Contain("ALTER TABLE tenants ADD COLUMN IF NOT EXISTS is_site_published");
        ddl.Should().Contain("ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_draft_json");
        ddl.Should().Contain("ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_draft_updated_at_utc");
        ddl.Should().Contain("ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_published_at_utc");
        ddl.Should().Contain("CREATE TABLE IF NOT EXISTS site_version_snapshots");
        ddl.Should().Contain("ux_site_version_snapshots_tenant_version");
        ddl.Should().Contain("ix_site_version_snapshots_tenant_created");
    }
}

public sealed class Slice96SitePublishingIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string SiblingHost = "othervenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _otherTenantId;
    private Guid _mediaAId;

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

        var mediaA = new GalleryMedia
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            Title = "Grand Ballroom",
            Category = "Ballroom",
            MediaType = MediaTypes.Image,
            StorageProvider = MediaStorageProviders.LocalDisk,
            StorageKey = "oasis/grand-ballroom.jpg",
            PublicUrl = "/uploads/oasis/grand-ballroom.jpg",
            AltText = "Grand Ballroom chandelier hall",
            SortOrder = 1,
            IsPublished = true,
            UsageScope = MediaUsageScopes.Gallery,
            CreatedAtUtc = now
        };
        _mediaAId = mediaA.Id;

        var otherTenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Other Venue Estate",
            Slug = "other-venue-estate",
            TimeZoneId = "America/New_York",
            IsActive = true,
            IsSitePublished = true,
            CreatedAtUtc = now
        };
        _otherTenantId = otherTenant.Id;

        db.GalleryMedia.Add(mediaA);
        db.Tenants.Add(otherTenant);
        db.TenantDomains.Add(new TenantDomain
        {
            Id = Guid.NewGuid(),
            TenantId = _otherTenantId,
            HostName = SiblingHost,
            IsPrimary = true
        });
        await db.SaveChangesAsync();

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner@oasisgrandhall.com", TestPassword, "Oasis Owner",
            _oasisTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "readonly@oasisgrandhall.com", TestPassword, "Oasis Viewer",
            _oasisTenantId, VenueMembershipRoles.ReadOnly, isPrimaryOwner: false);

        await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "customer@oasisgrandhall.com", TestPassword, "Oasis Customer",
            AppRoles.VenueCustomer, _oasisTenantId);

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner@othervenue.com", TestPassword, "Other Venue Owner",
            _otherTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task SaveDraft_DoesNotMutateLiveSite_AndPreviewsOnlyForAuthorizedVenueUsers()
    {
        using var client = CreateClient();

        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner@oasisgrandhall.com", TestPassword);
        var customerCookie = await LoginAndGetCookieAsync(client, OasisHost, "customer@oasisgrandhall.com", TestPassword);

        // Fetch baseline live homepage
        var liveHomeResp = await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost);
        liveHomeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var liveHome = (await liveHomeResp.Content.ReadFromJsonAsync<HomePageResponse>())!;
        var originalPrimaryColor = liveHome.Style.PrimaryColor;
        var originalHeadline = liveHome.Content.Hero.Headline;

        // Save draft changing color, font, headline, and hiding Media A
        var draftStyle = liveHome.Style with
        {
            PrimaryColor = "#1b4d3e",
            HeadingFont = "\"Playfair Display\", Georgia, serif"
        };
        var draftContent = liveHome.Content with
        {
            Hero = liveHome.Content.Hero with { Headline = "Unpublished Draft Headline" }
        };
        var draftMedia = new List<SiteMediaStateDto>
        {
            new(_mediaAId, "Draft Hidden Ballroom", "Ballroom", "Draft Alt", 5, IsPublished: false, MediaUsageScopes.Gallery)
        };

        var saveResp = await SendAsync(
            client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, ownerCookie,
            new SaveSiteDraftRequest(
                HomePageStyle: draftStyle,
                HomePageContent: draftContent,
                MediaStates: draftMedia));
        saveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var savedDraft = (await saveResp.Content.ReadFromJsonAsync<SiteDraftResponse>())!;
        savedDraft.HasUnpublishedDraft.Should().BeTrue();
        savedDraft.Payload.Style.PrimaryColor.Should().Be("#1b4d3e");

        // Status reports HasUnpublishedDraft = true
        var statusResp = await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/status", OasisHost, ownerCookie);
        statusResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var status = (await statusResp.Content.ReadFromJsonAsync<SitePublishingStatusDto>())!;
        status.HasUnpublishedDraft.Should().BeTrue();

        // Anonymous without preview AND with ?preview=true still sees LIVE state
        var anonLive = await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost))
            .Content.ReadFromJsonAsync<HomePageResponse>();
        anonLive!.Style.PrimaryColor.Should().Be(originalPrimaryColor);
        anonLive.Content.Hero.Headline.Should().Be(originalHeadline);

        var anonPreview = await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage?preview=true", OasisHost))
            .Content.ReadFromJsonAsync<HomePageResponse>();
        anonPreview!.Style.PrimaryColor.Should().Be(originalPrimaryColor);
        anonPreview.Content.Hero.Headline.Should().Be(originalHeadline);

        var anonGallery = await (await SendAsync(client, HttpMethod.Get, "/api/gallery?preview=true", OasisHost))
            .Content.ReadFromJsonAsync<List<GalleryMediaItemResponse>>();
        anonGallery!.Should().Contain(m => m.Id == _mediaAId);

        // Authenticated VenueCustomer with ?preview=true still sees LIVE state
        var custPreview = await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage?preview=true", OasisHost, customerCookie))
            .Content.ReadFromJsonAsync<HomePageResponse>();
        custPreview!.Style.PrimaryColor.Should().Be(originalPrimaryColor);

        // Authenticated VenueAdmin with ?preview=true sees DRAFT state (homepage + gallery)
        var adminPreviewResp = await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage?preview=true", OasisHost, ownerCookie);
        adminPreviewResp.StatusCode.Should().Be(HttpStatusCode.OK);
        adminPreviewResp.Headers.CacheControl?.NoStore.Should().BeTrue();
        var adminPreview = (await adminPreviewResp.Content.ReadFromJsonAsync<HomePageResponse>())!;
        adminPreview.Style.PrimaryColor.Should().Be("#1b4d3e");
        adminPreview.Style.HeadingFont.Should().Be("\"Playfair Display\", Georgia, serif");
        adminPreview.Content.Hero.Headline.Should().Be("Unpublished Draft Headline");

        var adminPreviewGallery = await (await SendAsync(client, HttpMethod.Get, "/api/gallery?preview=true", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<List<GalleryMediaItemResponse>>();
        adminPreviewGallery!.Should().NotContain(m => m.Id == _mediaAId);

        // Enable preview cookie -> VenueAdmin sees draft WITHOUT ?preview=true
        var enableResp = await SendAsync(client, HttpMethod.Post, "/api/admin/site-publishing/preview/enable", OasisHost, ownerCookie);
        enableResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var previewCookie = ExtractCookie(enableResp, SitePublishingConstants.PreviewCookieName);
        previewCookie.Should().NotBeNullOrWhiteSpace();
        var combinedCookie = $"{ownerCookie}; {previewCookie}";

        var cookiePreviewHome = await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost, combinedCookie))
            .Content.ReadFromJsonAsync<HomePageResponse>();
        cookiePreviewHome!.Style.PrimaryColor.Should().Be("#1b4d3e");

        // Explicit ?preview=false overrides cookie and shows LIVE
        var overrideHome = await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage?preview=false", OasisHost, combinedCookie))
            .Content.ReadFromJsonAsync<HomePageResponse>();
        overrideHome!.Style.PrimaryColor.Should().Be(originalPrimaryColor);

        // Discard draft clears unpublished state
        var discardResp = await SendAsync(client, HttpMethod.Delete, "/api/admin/site-publishing/draft", OasisHost, ownerCookie);
        discardResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterDiscard = (await discardResp.Content.ReadFromJsonAsync<SitePublishingStatusDto>())!;
        afterDiscard.HasUnpublishedDraft.Should().BeFalse();
    }

    [Fact]
    public async Task PublishDraft_PromotesToLive_CapturesBaseline_AndEnforcesTenVersionRollingCap()
    {
        using var client = CreateClient();
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner@oasisgrandhall.com", TestPassword);

        var liveHome = (await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost))
            .Content.ReadFromJsonAsync<HomePageResponse>())!;

        // Save first draft & publish
        var firstDraftStyle = liveHome.Style with { PrimaryColor = "#1b4d3e" };
        var save1 = await SendAsync(
            client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, ownerCookie,
            new SaveSiteDraftRequest(HomePageStyle: firstDraftStyle));
        save1.StatusCode.Should().Be(HttpStatusCode.OK);

        var pub1Resp = await SendAsync(
            client, HttpMethod.Post, "/api/admin/site-publishing/publish", OasisHost, ownerCookie,
            new PublishSiteDraftRequest("Spring Refresh"));
        pub1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var pub1 = (await pub1Resp.Content.ReadFromJsonAsync<SiteVersionSummaryDto>())!;
        pub1.VersionNumber.Should().Be(2);
        pub1.Label.Should().Be("Spring Refresh");
        pub1.PrimaryColor.Should().Be("#1b4d3e");

        // Anonymous storefront immediately serves published color (cache evicted)
        var afterPubHome = (await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost))
            .Content.ReadFromJsonAsync<HomePageResponse>())!;
        afterPubHome.Style.PrimaryColor.Should().Be("#1b4d3e");

        var versionsAfterFirst = (await (await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/versions", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<List<SiteVersionSummaryDto>>())!;
        versionsAfterFirst.Should().HaveCount(2);
        versionsAfterFirst[0].VersionNumber.Should().Be(2);
        versionsAfterFirst[1].VersionNumber.Should().Be(1);

        // Publish 11 more sequential drafts (versions 3..13)
        for (var i = 1; i <= 11; i++)
        {
            var hex = $"#{(10 + i):x2}{(20 + i):x2}{(30 + i):x2}";
            var saveN = await SendAsync(
                client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, ownerCookie,
                new SaveSiteDraftRequest(HomePageStyle: liveHome.Style with { PrimaryColor = hex }));
            saveN.StatusCode.Should().Be(HttpStatusCode.OK);

            var pubN = await SendAsync(
                client, HttpMethod.Post, "/api/admin/site-publishing/publish", OasisHost, ownerCookie,
                new PublishSiteDraftRequest($"Release #{i + 2}"));
            pubN.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Exactly 10 versions retained, ordered newest-first (v13..v4)
        var versions = (await (await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/versions", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<List<SiteVersionSummaryDto>>())!;
        versions.Should().HaveCount(SitePublishingConstants.MaxRetainedVersions);
        versions.Select(v => v.VersionNumber).Should().BeInDescendingOrder();
        versions[0].VersionNumber.Should().Be(13);
        versions[^1].VersionNumber.Should().Be(4);
    }

    [Fact]
    public async Task RestoreVersion_RestoresAllSiteStateNonDestructively_WithoutDeletingNewMediaBlobs()
    {
        using var client = CreateClient();
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner@oasisgrandhall.com", TestPassword);

        var originalSettings = (await (await SendAsync(client, HttpMethod.Get, "/api/admin/settings", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<VenueSettingsResponse>())!;
        var originalHome = (await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost))
            .Content.ReadFromJsonAsync<HomePageResponse>())!;

        // Save draft updating settings, style/fonts, homepage, and hiding Media A, then publish
        var updatedSettings = new UpdateVenueSettingsRequest(
            Name: "Oasis Renovated Hall",
            TimeZoneId: "America/Denver",
            ContactPhone: "405-555-9999",
            ContactEmail: "renovated@oasisgrandhall.com",
            AddressLine: "999 New Plaza",
            CityStateZip: "Denver, CO 80202",
            Branding: originalSettings.Branding with
            {
                PrimaryColor = "#2c1a4d",
                HeadingFont = "\"Lora\", Georgia, serif",
                BodyFont = "\"DM Sans\", sans-serif"
            },
            BookingRules: originalSettings.BookingRules,
            PaymentRules: originalSettings.PaymentRules);

        var updatedHome = originalHome.Content with
        {
            Hero = originalHome.Content.Hero with { Headline = "Renovated Live Headline" }
        };

        var saveResp = await SendAsync(
            client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, ownerCookie,
            new SaveSiteDraftRequest(
                VenueSettings: updatedSettings,
                HomePageContent: updatedHome,
                MediaStates: [new SiteMediaStateDto(_mediaAId, "Hidden Ballroom", "Ballroom", "Hidden Alt", 99, IsPublished: false, MediaUsageScopes.Gallery)]));
        saveResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var pubResp = await SendAsync(
            client, HttpMethod.Post, "/api/admin/site-publishing/publish", OasisHost, ownerCookie,
            new PublishSiteDraftRequest("Renovation Launch"));
        pubResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Add newly uploaded Media B after publishing v2
        Guid mediaBId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mediaB = new GalleryMedia
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                Title = "New Rooftop Terrace",
                Category = "Exterior",
                MediaType = MediaTypes.Image,
                StorageProvider = MediaStorageProviders.LocalDisk,
                StorageKey = "oasis/rooftop-terrace.jpg",
                PublicUrl = "/uploads/oasis/rooftop-terrace.jpg",
                AltText = "Rooftop terrace at dusk",
                SortOrder = 2,
                IsPublished = true,
                UsageScope = MediaUsageScopes.Gallery,
                CreatedAtUtc = DateTimeOffset.UtcNow
            };
            mediaBId = mediaB.Id;
            db.GalleryMedia.Add(mediaB);
            await db.SaveChangesAsync();
        }

        // Locate version 1 (original baseline) and restore it
        var versions = (await (await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/versions", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<List<SiteVersionSummaryDto>>())!;
        var version1 = versions.Single(v => v.VersionNumber == 1);

        var restoreResp = await SendAsync(
            client, HttpMethod.Post, $"/api/admin/site-publishing/versions/{version1.Id}/restore", OasisHost, ownerCookie);
        restoreResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var restoredSummary = (await restoreResp.Content.ReadFromJsonAsync<SiteVersionSummaryDto>())!;
        restoredSummary.VersionNumber.Should().Be(3);

        // Verify live settings, style/fonts, and homepage restored to version 1
        var restoredSettings = (await (await SendAsync(client, HttpMethod.Get, "/api/admin/settings", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<VenueSettingsResponse>())!;
        restoredSettings.Name.Should().Be(originalSettings.Name);
        restoredSettings.TimeZoneId.Should().Be(originalSettings.TimeZoneId);
        restoredSettings.Branding.PrimaryColor.Should().Be(originalSettings.Branding.PrimaryColor);
        restoredSettings.Branding.HeadingFont.Should().Be(originalSettings.Branding.HeadingFont);

        var restoredHome = (await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost))
            .Content.ReadFromJsonAsync<HomePageResponse>())!;
        restoredHome.Content.Hero.Headline.Should().Be(originalHome.Content.Hero.Headline);

        // Verify non-destructive media restoration: Media A restored to published, Media B NOT deleted (only unpublished)
        using (var verifyScope = _factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mediaA = await db.GalleryMedia.IgnoreQueryFilters().SingleAsync(m => m.Id == _mediaAId);
            mediaA.IsPublished.Should().BeTrue();
            mediaA.Title.Should().Be("Grand Ballroom");
            mediaA.SortOrder.Should().Be(1);

            var mediaB = await db.GalleryMedia.IgnoreQueryFilters().SingleOrDefaultAsync(m => m.Id == mediaBId);
            mediaB.Should().NotBeNull("rollback must be non-destructive and never delete uploaded media rows or blobs");
            mediaB!.StorageKey.Should().Be("oasis/rooftop-terrace.jpg");
            mediaB.IsPublished.Should().BeFalse();
        }
    }

    [Fact]
    public async Task ValidationErrors_Return400_WithNoSideEffects()
    {
        using var client = CreateClient();
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner@oasisgrandhall.com", TestPassword);

        var liveHome = (await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost))
            .Content.ReadFromJsonAsync<HomePageResponse>())!;

        // Invalid hex color -> 400
        var badColorResp = await SendAsync(
            client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, ownerCookie,
            new SaveSiteDraftRequest(HomePageStyle: liveHome.Style with { PrimaryColor = "not-a-color" }));
        badColorResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Invalid font family -> 400
        var badFontResp = await SendAsync(
            client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, ownerCookie,
            new SaveSiteDraftRequest(HomePageStyle: liveHome.Style with { HeadingFont = "Inter; background:red" }));
        badFontResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // HasUnpublishedDraft remains false
        var status = (await (await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/status", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<SitePublishingStatusDto>())!;
        status.HasUnpublishedDraft.Should().BeFalse();

        // Publish without draft on already-published tenant -> 400
        var emptyPubResp = await SendAsync(
            client, HttpMethod.Post, "/api/admin/site-publishing/publish", OasisHost, ownerCookie,
            new PublishSiteDraftRequest("Nothing Changed"));
        emptyPubResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var versions = (await (await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/versions", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<List<SiteVersionSummaryDto>>())!;
        versions.Should().BeEmpty();
    }

    [Fact]
    public async Task RbacAndCrossTenantIsolation_BlockReadOnlyWrites_AndCrossTenantPreviewOrRestore()
    {
        using var client = CreateClient();

        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner@oasisgrandhall.com", TestPassword);
        var readOnlyCookie = await LoginAndGetCookieAsync(client, OasisHost, "readonly@oasisgrandhall.com", TestPassword);
        var otherOwnerCookie = await LoginAndGetCookieAsync(client, SiblingHost, "owner@othervenue.com", TestPassword);

        var liveHome = (await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage", OasisHost))
            .Content.ReadFromJsonAsync<HomePageResponse>())!;

        // Oasis owner saves draft and publishes v1/v2, then saves another unpublished draft
        await SendAsync(
            client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, ownerCookie,
            new SaveSiteDraftRequest(HomePageStyle: liveHome.Style with { PrimaryColor = "#112233" }));
        await SendAsync(
            client, HttpMethod.Post, "/api/admin/site-publishing/publish", OasisHost, ownerCookie,
            new PublishSiteDraftRequest("Oasis v2"));
        await SendAsync(
            client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, ownerCookie,
            new SaveSiteDraftRequest(HomePageStyle: liveHome.Style with { PrimaryColor = "#445566" }));

        var oasisVersions = (await (await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/versions", OasisHost, ownerCookie))
            .Content.ReadFromJsonAsync<List<SiteVersionSummaryDto>>())!;
        var oasisVersionId = oasisVersions[0].Id;

        // ReadOnly staff can read status & versions, but is denied on writes
        (await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/status", OasisHost, readOnlyCookie))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(client, HttpMethod.Put, "/api/admin/site-publishing/draft", OasisHost, readOnlyCookie,
            new SaveSiteDraftRequest(HomePageStyle: liveHome.Style with { PrimaryColor = "#778899" })))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(client, HttpMethod.Delete, "/api/admin/site-publishing/draft", OasisHost, readOnlyCookie))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(client, HttpMethod.Post, "/api/admin/site-publishing/publish", OasisHost, readOnlyCookie,
            new PublishSiteDraftRequest("Blocked")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(client, HttpMethod.Post, $"/api/admin/site-publishing/versions/{oasisVersionId}/restore", OasisHost, readOnlyCookie))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Tenant B owner cannot access Oasis admin endpoints or preview Oasis draft
        (await SendAsync(client, HttpMethod.Get, "/api/admin/site-publishing/status", OasisHost, otherOwnerCookie))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(client, HttpMethod.Post, $"/api/admin/site-publishing/versions/{oasisVersionId}/restore", OasisHost, otherOwnerCookie))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Tenant B owner requesting Oasis storefront with ?preview=true sees ONLY live published (#112233), NEVER draft (#445566)
        var crossPreview = (await (await SendAsync(client, HttpMethod.Get, "/api/storefront/homepage?preview=true", OasisHost, otherOwnerCookie))
            .Content.ReadFromJsonAsync<HomePageResponse>())!;
        crossPreview.Style.PrimaryColor.Should().Be("#112233");

        // Tenant B owner trying to fetch or restore Oasis versionId on Tenant B's own host gets 404 NotFound
        (await SendAsync(client, HttpMethod.Get, $"/api/admin/site-publishing/versions/{oasisVersionId}", SiblingHost, otherOwnerCookie))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(client, HttpMethod.Post, $"/api/admin/site-publishing/versions/{oasisVersionId}/restore", SiblingHost, otherOwnerCookie))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        var resp = await SendAsync(client, HttpMethod.Post, "/api/auth/login", host, body: new LoginRequest(email, password));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookie = ExtractCookie(resp, "ZeroCoolVenue.Auth");
        cookie.Should().NotBeNullOrWhiteSpace();
        return cookie!;
    }

    private static string? ExtractCookie(HttpResponseMessage response, string cookieName)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return null;
        }

        foreach (var header in setCookies)
        {
            var firstPart = header.Split(';', 2)[0].Trim();
            if (firstPart.StartsWith($"{cookieName}=", StringComparison.Ordinal))
            {
                return firstPart;
            }
        }

        return null;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string host,
        string? cookie = null,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Host = host;
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }
}
