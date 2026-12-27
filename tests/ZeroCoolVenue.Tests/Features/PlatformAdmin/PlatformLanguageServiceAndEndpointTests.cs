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
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class PlatformLanguageServiceAndEndpointTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "www.zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _aboutPageId;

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

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        var aboutPage = await db.CmsPages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstAsync(p => p.TenantId == _oasisTenantId && p.Slug == "about");
        _aboutPageId = aboutPage.Id;

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "owner@zerocoolvenue.com",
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
            email: "admin@oasisgrandhall.com",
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
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await DisposeAsync();
    }

    [Fact]
    public async Task SuperAdminAddsEsHn_VenueEnablesIt_PublicRendersEsHnThenEsUsThenEnglish_AndGuardsDeleteAndDeactivate()
    {
        // Arrange — sign in as Platform Administrator on root domain
        using var adminClient = await CreateSignedInClientAsync(PlatformHost, "owner@zerocoolvenue.com");

        // Act 1 — create Honduran Spanish (es-HN -> es-US -> en-US) with no code change
        var createResponse = await adminClient.PostAsJsonAsync(
            "/api/superadmin/languages",
            new CreateSupportedLanguageRequest(
                CultureCode: "es-hn",
                ParentCultureCode: "es-US",
                EnglishName: "Spanish (Honduras)",
                NativeName: "Español (Honduras)",
                UrlPrefix: "es-hn"));

        createResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResponse.Content.ReadFromJsonAsync<PlatformLanguageSummaryDto>();
        created.Should().NotBeNull();
        created!.CultureCode.Should().Be("es-HN");
        created.ParentCultureCode.Should().Be("es-US");
        created.UrlPrefix.Should().Be("es-hn");
        created.IsActive.Should().BeTrue();

        // Act 2 — save a UI chrome string override on es-HN only for footer.contact_us
        var uiOverrideResponse = await adminClient.PutAsJsonAsync(
            "/api/superadmin/languages/es-HN/strings",
            new UpsertUiStringRequest("es-HN", UiStringKeys.FooterContactUs, "Escríbenos en Honduras"));
        uiOverrideResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        // Act 3 — enable es-US and es-HN for Oasis tenant and add es-US + partial es-HN translations on /about
        using (var scope = _factory.Services.CreateScope())
        {
            var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            var resolver = scope.ServiceProvider.GetRequiredService<ITenantResolver>();
            var resolved = await resolver.ResolveBySlugAsync(OasisGrandHallSeeder.OasisSlug);
            tenantContext.SetTenant(resolved!);

            var locService = scope.ServiceProvider.GetRequiredService<ILocalizationService>();
            var enableResult = await locService.UpdateTenantEnabledLanguagesAsync(
                new UpdateTenantLanguagesRequest(["en-US", "es-US", "es-HN"]),
                _oasisTenantId);
            enableResult.Succeeded.Should().BeTrue();

            await locService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
                EntityType: LocalizableEntityTypes.CmsPage,
                EntityId: _aboutPageId,
                CultureCode: "es-US",
                DraftPayloadJson: JsonSerializer.Serialize(new CmsPageTranslationPayload(
                    Title: "Sobre Oasis (General Español)",
                    MetaDescription: "Meta en Español General")),
                PublishImmediately: true));

            await locService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
                EntityType: LocalizableEntityTypes.CmsPage,
                EntityId: _aboutPageId,
                CultureCode: "es-HN",
                DraftPayloadJson: JsonSerializer.Serialize(new CmsPageTranslationPayload(
                    Title: "Sobre Oasis (Honduras)")),
                PublishImmediately: true));
        }

        // Act 4 — request /es-hn/about on public storefront
        using var publicClient = CreateHostClient(OasisHost);
        var hnResponse = await publicClient.GetAsync("/es-hn/about");
        hnResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var hnHtml = WebUtility.HtmlDecode(await hnResponse.Content.ReadAsStringAsync());

        // Assert — es-HN title & es-HN UI chrome override win, es-US meta & es-US UI chrome inherit, English blocks render where missing
        hnHtml.Should().Contain("lang=\"es-HN\"");
        hnHtml.Should().Contain("Sobre Oasis (Honduras)");
        hnHtml.Should().Contain("Meta en Español General");
        hnHtml.Should().Contain("Escríbenos en Honduras");
        hnHtml.Should().Contain("Todos los derechos reservados.");

        // Act 5 — attempt to hard-delete es-HN while content translations exist -> 409 Conflict
        var deleteWithContent = await adminClient.DeleteAsync($"/api/superadmin/languages/{created.Id}");
        deleteWithContent.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Act 6 — deactivate es-HN -> succeeds, preserves content variants in DB, and public /es-hn/about returns 404
        var deactivateResponse = await adminClient.PatchAsJsonAsync(
            $"/api/superadmin/languages/{created.Id}/status",
            new SetLanguageStatusRequest(IsActive: false));
        deactivateResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var deactivated = await deactivateResponse.Content.ReadFromJsonAsync<PlatformLanguageSummaryDto>();
        deactivated!.IsActive.Should().BeFalse();
        deactivated.ContentTranslationCount.Should().Be(1);

        var afterDeactivatePublic = await publicClient.GetAsync("/es-hn/about");
        afterDeactivatePublic.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateLanguage_RejectsReservedPrefixesDuplicatesAndInvalidParent_AndAllowsDeletingUnusedLanguage()
    {
        // Arrange
        using var adminClient = await CreateSignedInClientAsync(PlatformHost, "owner@zerocoolvenue.com");

        // Act & Assert — reserved prefix rejected
        var reservedResp = await adminClient.PostAsJsonAsync(
            "/api/superadmin/languages",
            new CreateSupportedLanguageRequest("fr-FR", null, "French", "Français", "admin"));
        reservedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var storefrontReservedResp = await adminClient.PostAsJsonAsync(
            "/api/superadmin/languages",
            new CreateSupportedLanguageRequest("fr-FR", null, "French", "Français", "about"));
        storefrontReservedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Duplicate culture rejected
        var duplicateResp = await adminClient.PostAsJsonAsync(
            "/api/superadmin/languages",
            new CreateSupportedLanguageRequest("es-US", null, "Duplicate Spanish", "Español", "es-dup"));
        duplicateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Non-existent parent rejected
        var badParentResp = await adminClient.PostAsJsonAsync(
            "/api/superadmin/languages",
            new CreateSupportedLanguageRequest("es-GT", "zz-ZZ", "Spanish (Guatemala)", "Español (Guatemala)", "es-gt"));
        badParentResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Default en-US cannot be deactivated
        var list = await adminClient.GetFromJsonAsync<List<PlatformLanguageSummaryDto>>("/api/superadmin/languages");
        var english = list!.Single(l => l.IsDefault);
        var deactivateEn = await adminClient.PatchAsJsonAsync(
            $"/api/superadmin/languages/{english.Id}/status",
            new SetLanguageStatusRequest(false));
        deactivateEn.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Unused brand-new language CAN be hard-deleted
        var createdResp = await adminClient.PostAsJsonAsync(
            "/api/superadmin/languages",
            new CreateSupportedLanguageRequest("vi", null, "Vietnamese", "Tiếng Việt", "vi"));
        createdResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createdResp.Content.ReadFromJsonAsync<PlatformLanguageSummaryDto>();

        var deleteResp = await adminClient.DeleteAsync($"/api/superadmin/languages/{created!.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task SuperAdminLanguageEndpoints_RejectAnonymousAndVenueAdminCallers()
    {
        // Anonymous on platform root -> 401
        using var anonClient = CreateHostClient(PlatformHost);
        var anonResp = await anonClient.GetAsync("/api/superadmin/languages");
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // VenueAdmin on tenant host -> 404 (root-domain lockdown) or 403
        using var venueAdminClient = await CreateSignedInClientAsync(OasisHost, "admin@oasisgrandhall.com");
        var tenantResp = await venueAdminClient.GetAsync("/api/superadmin/languages");
        tenantResp.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
    }

    private HttpClient CreateHostClient(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{host}"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private async Task<HttpClient> CreateSignedInClientAsync(string host, string email)
    {
        var client = CreateHostClient(host);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }
}
