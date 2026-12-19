using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Cms;

public sealed class CmsEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string StarlightHost = "starlightpavilion.com";
    private const string PlatformRootHost = "zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _starlightTenantId;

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

        _starlightTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _starlightTenantId,
            Name = "Starlight Pavilion",
            Slug = "starlight-pavilion",
            IsActive = true,
            MaxAdminSeats = 3,
            TimeZoneId = "America/Chicago",
            ContactPhone = "(405) 555-0199",
            ContactEmail = "events@starlightpavilion.com",
            AddressLine = "100 Starlight Blvd",
            CityStateZip = "Edmond, OK 73034",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Modern Glass Venue",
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
            SiteNavigationJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = _starlightTenantId,
                    HostName = StarlightHost,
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
            email: "admin@starlightpavilion.com",
            password: TestPassword,
            fullName: "Starlight Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _starlightTenantId,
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
    public async Task PageLifecycle_DraftPreviewPublish_IsolatesDraftEditsFromPublicStorefront()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        var createRequest = new CreateCmsPageRequest(
            Slug: "corporate-retreats",
            Title: "Corporate Retreats",
            MetaDescription: "Host executive retreats at Oasis Grand Hall.",
            IsEnabled: true,
            IncludeInSitemap: true,
            SortOrder: 10,
            Blocks:
            [
                new CmsBlockDto(
                    Id: "hero-1",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Corporate",
                    Heading: "Executive Retreats in Style",
                    Body: "Private meeting and dining halls.")
            ]);

        // Act: Create Draft
        var createResponse = await adminClient.PostAsJsonAsync("/api/admin/cms/pages", createRequest);

        // Assert: Created in Draft
        createResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResponse.Content.ReadFromJsonAsync<CmsPageDetailResponse>();
        created.Should().NotBeNull();
        created!.Status.Should().Be(CmsPageStatuses.Draft);
        created.HasUnpublishedChanges.Should().BeTrue();
        created.PublishedBlocks.Should().BeNull();
        created.DraftBlocks.Should().ContainSingle(b => b.Heading == "Executive Retreats in Style");

        // Assert: Anonymous public GET returns 404 while Draft
        var publicDraftResponse = await publicClient.GetAsync("/api/storefront/cms/pages/corporate-retreats");
        publicDraftResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Assert: Authenticated VenueAdmin preview returns Draft block with no-store Cache-Control
        var previewResponse = await adminClient.GetAsync("/api/storefront/cms/pages/corporate-retreats?preview=true");
        previewResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        previewResponse.Headers.CacheControl?.NoStore.Should().BeTrue();
        var previewPage = await previewResponse.Content.ReadFromJsonAsync<PublicCmsPageResponse>();
        previewPage.Should().NotBeNull();
        previewPage!.IsPreview.Should().BeTrue();
        previewPage.Blocks.Should().ContainSingle(b => b.Heading == "Executive Retreats in Style");

        // Act: Publish
        var publishResponse = await adminClient.PostAsync($"/api/admin/cms/pages/{created.Id}/publish", content: null);
        publishResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var publishedDetail = await publishResponse.Content.ReadFromJsonAsync<CmsPageDetailResponse>();
        publishedDetail!.Status.Should().Be(CmsPageStatuses.Published);
        publishedDetail.HasUnpublishedChanges.Should().BeFalse();

        // Assert: Anonymous public GET returns Published content
        var publicPublishedResponse = await publicClient.GetAsync("/api/storefront/cms/pages/corporate-retreats");
        publicPublishedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var publicPage = await publicPublishedResponse.Content.ReadFromJsonAsync<PublicCmsPageResponse>();
        publicPage!.IsPreview.Should().BeFalse();
        publicPage.Blocks.Should().ContainSingle(b => b.Heading == "Executive Retreats in Style");

        // Act: Save new draft heading without publishing
        var draftUpdate = new SaveCmsPageDraftRequest(
            Slug: "corporate-retreats",
            Title: "Corporate Retreats",
            MetaDescription: "Host executive retreats at Oasis Grand Hall.",
            IsEnabled: true,
            IncludeInSitemap: true,
            SortOrder: 10,
            Blocks:
            [
                new CmsBlockDto(
                    Id: "hero-1",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Corporate",
                    Heading: "Updated Draft Retreat Heading",
                    Body: "Updated draft copy.")
            ]);

        var saveDraftResponse = await adminClient.PutAsJsonAsync($"/api/admin/cms/pages/{created.Id}", draftUpdate);
        saveDraftResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedDetail = await saveDraftResponse.Content.ReadFromJsonAsync<CmsPageDetailResponse>();
        updatedDetail!.HasUnpublishedChanges.Should().BeTrue();

        // Assert: Public still sees old published heading, preview sees updated draft heading
        var publicAfterDraft = await publicClient.GetFromJsonAsync<PublicCmsPageResponse>("/api/storefront/cms/pages/corporate-retreats");
        publicAfterDraft!.Blocks.Should().ContainSingle(b => b.Heading == "Executive Retreats in Style");

        var previewAfterDraft = await adminClient.GetFromJsonAsync<PublicCmsPageResponse>("/api/storefront/cms/pages/corporate-retreats?preview=true");
        previewAfterDraft!.IsPreview.Should().BeTrue();
        previewAfterDraft.Blocks.Should().ContainSingle(b => b.Heading == "Updated Draft Retreat Heading");
    }

    [Fact]
    public async Task ValidationGuards_RejectReservedSlugsUnsafeUrlsDuplicatesAndBuiltInDeletionOrRename()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");

        // Act & Assert: Reserved slugs rejected with 400
        foreach (var reservedSlug in new[] { "admin", "api", "gallery", "_framework", "superadmin", "weddings-events" })
        {
            var reservedResp = await adminClient.PostAsJsonAsync(
                "/api/admin/cms/pages",
                new CreateCmsPageRequest(reservedSlug, "Invalid Page"));
            reservedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"slug '{reservedSlug}' is reserved");
        }

        // Act & Assert: Invalid block type rejected with 400
        var invalidBlockResp = await adminClient.PostAsJsonAsync(
            "/api/admin/cms/pages",
            new CreateCmsPageRequest(
                "custom-invalid-block",
                "Invalid Block",
                Blocks: [new CmsBlockDto("b1", "RawHtmlInjection", 0, Body: "<script>alert(1)</script>")]));
        invalidBlockResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act & Assert: javascript: link rejected with 400
        var unsafeLinkResp = await adminClient.PostAsJsonAsync(
            "/api/admin/cms/pages",
            new CreateCmsPageRequest(
                "custom-unsafe-link",
                "Unsafe Link",
                Blocks: [new CmsBlockDto("b1", CmsBlockTypes.CtaBanner, 0, CtaLabel: "Click", CtaHref: "javascript:alert(1)")]));
        unsafeLinkResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act & Assert: Non-YouTube/Vimeo video embed URL and credential-bearing URL rejected with 400
        var unsafeVideoResp = await adminClient.PostAsJsonAsync(
            "/api/admin/cms/pages",
            new CreateCmsPageRequest(
                "custom-unsafe-video",
                "Unsafe Video",
                Blocks: [new CmsBlockDto("b1", CmsBlockTypes.VideoShowcase, 0, VideoEmbedUrl: "https://evil.example.com/embed/123")]));
        unsafeVideoResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var userInfoVideoResp = await adminClient.PostAsJsonAsync(
            "/api/admin/cms/pages",
            new CreateCmsPageRequest(
                "custom-userinfo-video",
                "UserInfo Video",
                Blocks: [new CmsBlockDto("b1", CmsBlockTypes.VideoShowcase, 0, VideoEmbedUrl: "https://user:pass@www.youtube.com/embed/abc")]));
        userInfoVideoResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act & Assert: Duplicate existing tenant slug returns 409 Conflict
        var duplicateResp = await adminClient.PostAsJsonAsync(
            "/api/admin/cms/pages",
            new CreateCmsPageRequest("about", "Duplicate About"));
        duplicateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Act & Assert: Built-in page cannot be renamed or deleted
        var adminPages = await adminClient.GetFromJsonAsync<List<CmsPageSummaryResponse>>("/api/admin/cms/pages");
        var aboutPage = adminPages!.Single(p => p.Slug == "about");
        aboutPage.IsBuiltIn.Should().BeTrue();

        var renameResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/cms/pages/{aboutPage.Id}",
            new SaveCmsPageDraftRequest("about-us-renamed", "About Renamed"));
        renameResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var deleteResp = await adminClient.DeleteAsync($"/api/admin/cms/pages/{aboutPage.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task NavigationWorkflow_EnforcesHeaderCapAndIsolatesDraftUntilPublish()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        // Act & Assert: 8 header links rejected with 400
        var tooManyHeaders = new UpdateSiteNavigationRequest(
            HeaderLinks: Enumerable.Range(1, 8).Select(i => new SiteNavLinkDto($"Link {i}", $"/link-{i}", true, i)).ToList(),
            PrimaryCta: new SiteNavLinkDto("Book a Tour", "/book-a-tour"),
            UtilityLinks: [new SiteNavLinkDto("Portal", "/portal")],
            FooterColumns: [new SiteFooterColumnDto("Company", [new SiteNavLinkDto("Home", "/")])]);

        var capResp = await adminClient.PutAsJsonAsync("/api/admin/cms/navigation", tooManyHeaders);
        capResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act & Assert: javascript: href rejected with 400
        var unsafeNav = new UpdateSiteNavigationRequest(
            HeaderLinks: [new SiteNavLinkDto("Home", "javascript:alert(1)")],
            PrimaryCta: new SiteNavLinkDto("Book a Tour", "/book-a-tour"),
            UtilityLinks: [new SiteNavLinkDto("Portal", "/portal")],
            FooterColumns: []);

        var unsafeResp = await adminClient.PutAsJsonAsync("/api/admin/cms/navigation", unsafeNav);
        unsafeResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Act: Save valid navigation draft with "Corporate Events"
        var validDraft = new UpdateSiteNavigationRequest(
            HeaderLinks:
            [
                new SiteNavLinkDto("Home", "/", true, 0),
                new SiteNavLinkDto("Weddings & Events", "/weddings-events", true, 1),
                new SiteNavLinkDto("Corporate Events", "/corporate-events", true, 2),
                new SiteNavLinkDto("Gallery", "/gallery", true, 3),
                new SiteNavLinkDto("About", "/about", true, 4)
            ],
            PrimaryCta: new SiteNavLinkDto("Book a Tour", "/book-a-tour"),
            UtilityLinks:
            [
                new SiteNavLinkDto("Availability", "/availability", true, 0),
                new SiteNavLinkDto("Portal", "/portal", true, 1),
                new SiteNavLinkDto("Sign In", "/login", true, 2)
            ],
            FooterColumns:
            [
                new SiteFooterColumnDto("Company", [new SiteNavLinkDto("Home", "/"), new SiteNavLinkDto("About", "/about")], 0)
            ]);

        var saveDraftResp = await adminClient.PutAsJsonAsync("/api/admin/cms/navigation", validDraft);
        saveDraftResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var navState = await saveDraftResp.Content.ReadFromJsonAsync<SiteNavigationResponse>();
        navState!.HasUnpublishedChanges.Should().BeTrue();

        // Assert: Public navigation still shows published Oasis links without "Corporate Events"
        var publicNavBefore = await publicClient.GetFromJsonAsync<SiteNavigationConfigDto>("/api/storefront/cms/navigation");
        publicNavBefore!.HeaderLinks.Select(l => l.Label).Should().NotContain("Corporate Events");

        // Assert: Authenticated preview returns draft navigation with "Corporate Events"
        var previewNav = await adminClient.GetFromJsonAsync<SiteNavigationConfigDto>("/api/storefront/cms/navigation?preview=true");
        previewNav!.HeaderLinks.Select(l => l.Label).Should().Contain("Corporate Events");

        // Act: Publish navigation
        var publishResp = await adminClient.PostAsync("/api/admin/cms/navigation/publish", content: null);
        publishResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Assert: Public navigation now includes "Corporate Events"
        var publicNavAfter = await publicClient.GetFromJsonAsync<SiteNavigationConfigDto>("/api/storefront/cms/navigation");
        publicNavAfter!.HeaderLinks.Select(l => l.Label).Should().Contain("Corporate Events");
    }

    [Fact]
    public async Task OasisSeed_PopulatesBuiltInPagesAndNavigationIdempotentlyWithoutOverwritingEdits()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        // Act: Inspect seeded pages & navigation
        var pages = await adminClient.GetFromJsonAsync<List<CmsPageSummaryResponse>>("/api/admin/cms/pages");
        var nav = await publicClient.GetFromJsonAsync<SiteNavigationConfigDto>("/api/storefront/cms/navigation");

        // Assert: 5 built-in Published pages with thank-you excluded from sitemap
        pages.Should().NotBeNull();
        pages!.Where(p => p.IsBuiltIn).Should().HaveCount(5);
        pages.Select(p => p.Slug).Should().Contain(["about", "faq", "weddings", "private-events", "thank-you"]);
        pages.Where(p => p.IsBuiltIn).Should().OnlyContain(p => p.Status == CmsPageStatuses.Published && p.IsEnabled);
        pages.Single(p => p.Slug == "thank-you").IncludeInSitemap.Should().BeFalse();
        pages.Where(p => p.IsBuiltIn && p.Slug != "thank-you").Should().OnlyContain(p => p.IncludeInSitemap);

        nav.Should().NotBeNull();
        nav!.HeaderLinks.Should().HaveCount(5);
        nav.PrimaryCta.Label.Should().Be("Book a Tour");
        nav.UtilityLinks.Should().HaveCount(3);
        nav.FooterColumns.Should().ContainSingle(c => c.Heading == "Company" && c.Links.Count == 5);

        // Act: Edit & publish "about", then re-run OasisGrandHallSeeder.SeedAsync
        var aboutId = pages.Single(p => p.Slug == "about").Id;
        var editResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/cms/pages/{aboutId}",
            new SaveCmsPageDraftRequest(
                Slug: "about",
                Title: "About Oasis Edited",
                MetaDescription: "Custom meta",
                IsEnabled: true,
                IncludeInSitemap: true,
                SortOrder: 1,
                Blocks: [new CmsBlockDto("hero", CmsBlockTypes.PageHero, 0, Heading: "Custom About Heading")]));
        editResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminClient.PostAsync($"/api/admin/cms/pages/{aboutId}/publish", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();
            await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        }

        // Assert: Admin's published edit was NOT overwritten
        var aboutAfterReseed = await publicClient.GetFromJsonAsync<PublicCmsPageResponse>("/api/storefront/cms/pages/about");
        aboutAfterReseed!.Title.Should().Be("About Oasis Edited");
        aboutAfterReseed.Blocks.Should().ContainSingle(b => b.Heading == "Custom About Heading");
    }

    [Fact]
    public async Task DynamicSitemap_ReflectsPublishedEnabledSitemapIncludedCmsPagesOnly()
    {
        // Arrange
        using var adminClient = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var publicClient = CreateHostClient(OasisHost);

        var createResp = await adminClient.PostAsJsonAsync(
            "/api/admin/cms/pages",
            new CreateCmsPageRequest(
                Slug: "corporate-retreats",
                Title: "Corporate Retreats",
                IsEnabled: true,
                IncludeInSitemap: true,
                Blocks: [new CmsBlockDto("h1", CmsBlockTypes.PageHero, 0, Heading: "Retreats")]));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<CmsPageDetailResponse>();

        // Act: Request sitemap while custom page is Draft
        var initialLocs = await GetSitemapLocsAsync(publicClient);

        // Assert: Core + published built-in pages included; thank-you and Draft excluded
        initialLocs.Should().Contain("https://oasisgrandhall.com/");
        initialLocs.Should().Contain("https://oasisgrandhall.com/weddings-events");
        initialLocs.Should().Contain("https://oasisgrandhall.com/about");
        initialLocs.Should().Contain("https://oasisgrandhall.com/faq");
        initialLocs.Should().Contain("https://oasisgrandhall.com/weddings");
        initialLocs.Should().Contain("https://oasisgrandhall.com/private-events");
        initialLocs.Should().NotContain("https://oasisgrandhall.com/thank-you");
        initialLocs.Should().NotContain("https://oasisgrandhall.com/corporate-retreats");

        // Act: Publish corporate-retreats and disable faq
        (await adminClient.PostAsync($"/api/admin/cms/pages/{created!.Id}/publish", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var pages = await adminClient.GetFromJsonAsync<List<CmsPageSummaryResponse>>("/api/admin/cms/pages");
        var faq = pages!.Single(p => p.Slug == "faq");
        var disableFaqResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/cms/pages/{faq.Id}",
            new SaveCmsPageDraftRequest(
                Slug: "faq",
                Title: faq.Title,
                MetaDescription: faq.MetaDescription,
                IsEnabled: false,
                IncludeInSitemap: true,
                SortOrder: faq.SortOrder));
        disableFaqResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var updatedLocs = await GetSitemapLocsAsync(publicClient);

        // Assert
        updatedLocs.Should().Contain("https://oasisgrandhall.com/corporate-retreats");
        updatedLocs.Should().NotContain("https://oasisgrandhall.com/faq");
    }

    [Fact]
    public async Task MultiTenantIsolation_PreviewAuthAndPlatformRootIsolation_AreStrictlyEnforced()
    {
        // Arrange
        using var anonymousOasis = CreateHostClient(OasisHost);
        using var oasisAdminOnStarlight = await CreateAuthenticatedClientAsync(OasisHost, "admin@oasisgrandhall.com");
        using var starlightAdmin = await CreateAuthenticatedClientAsync(StarlightHost, "admin@starlightpavilion.com");
        using var platformRootClient = CreateHostClient(PlatformRootHost);

        // Act & Assert: Anonymous preview returns 401
        var anonPreviewPage = await anonymousOasis.GetAsync("/api/storefront/cms/pages/about?preview=true");
        anonPreviewPage.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var anonPreviewNav = await anonymousOasis.GetAsync("/api/storefront/cms/navigation?preview=true");
        anonPreviewNav.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Act & Assert: Tenant A VenueAdmin calling preview or admin endpoints on Tenant B's host gets 403
        oasisAdminOnStarlight.DefaultRequestHeaders.Host = StarlightHost;

        var crossTenantPreview = await oasisAdminOnStarlight.GetAsync("/api/storefront/cms/pages/about?preview=true");
        crossTenantPreview.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var crossTenantAdmin = await oasisAdminOnStarlight.GetAsync("/api/admin/cms/pages");
        crossTenantAdmin.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Act & Assert: Tenant B admin page list never returns Tenant A's pages
        var starlightPagesResp = await starlightAdmin.GetAsync("/api/admin/cms/pages");
        starlightPagesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var starlightPages = await starlightPagesResp.Content.ReadFromJsonAsync<List<CmsPageSummaryResponse>>();
        starlightPages.Should().BeEmpty();

        // Act & Assert: Platform root returns 404 for storefront CMS and sitemap
        (await platformRootClient.GetAsync("/api/storefront/cms/pages/about"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await platformRootClient.GetAsync("/sitemap.xml"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void NpgsqlCmsSchemaStatements_BuildCleanlyThroughRawSqlCommandBuilderWithoutFormatException()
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
        DatabaseInitializer.NpgsqlCmsSchemaStatements.Should().NotBeEmpty();

        var commands = new List<string>();
        foreach (var statement in DatabaseInitializer.NpgsqlCmsSchemaStatements)
        {
            var act = () => rawSqlBuilder.Build(statement, Array.Empty<object>(), dbContext.Model);
            var rawCommand = act.Should().NotThrow().Subject;
            commands.Add(rawCommand.RelationalCommand.CommandText);
        }

        commands.Should().Contain(sql => sql.Contains("site_navigation_json", StringComparison.Ordinal));
        commands.Should().Contain(sql => sql.Contains("CREATE TABLE IF NOT EXISTS cms_pages", StringComparison.Ordinal));
    }

    private static async Task<List<string>> GetSitemapLocsAsync(HttpClient client)
    {
        var response = await client.GetAsync("/sitemap.xml");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var xml = await response.Content.ReadAsStringAsync();
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        return doc.Descendants(ns + "loc").Select(e => e.Value).ToList();
    }
}
