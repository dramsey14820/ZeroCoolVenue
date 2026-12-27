using System.Net;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Layout;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Localization;

public sealed class LocalizationFontsAndLayoutIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;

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
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        var aboutPage = await db.CmsPages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstAsync(p => p.TenantId == oasis.Id && p.Slug == "about");

        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var resolver = scope.ServiceProvider.GetRequiredService<ITenantResolver>();
        var resolved = await resolver.ResolveBySlugAsync(OasisGrandHallSeeder.OasisSlug);
        tenantContext.SetTenant(resolved!);

        var locService = scope.ServiceProvider.GetRequiredService<ILocalizationService>();
        await locService.UpdateTenantEnabledLanguagesAsync(
            new UpdateTenantLanguagesRequest(["en-US", "es-US", "bn", "ne"]),
            oasis.Id);

        await locService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            LocalizableEntityTypes.CmsPage,
            aboutPage.Id,
            "bn",
            JsonSerializer.Serialize(new CmsPageTranslationPayload(Title: "আমাদের সম্পর্কে")),
            PublishImmediately: true));

        await locService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            LocalizableEntityTypes.CmsPage,
            aboutPage.Id,
            "ne",
            JsonSerializer.Serialize(new CmsPageTranslationPayload(Title: "हाम्रो बारेमा")),
            PublishImmediately: true));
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

    [Theory]
    [InlineData("/", "en-US")]
    [InlineData("/es", "es-US")]
    [InlineData("/bn", "bn")]
    [InlineData("/ne", "ne")]
    public async Task PublicDocument_SetsLtrAndCultureLang_AndLoadsBengaliAndDevanagariGoogleFonts(
        string path,
        string expectedCulture)
    {
        // Arrange
        using var client = CreateHostClient();

        // Act
        var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain($"<html lang=\"{expectedCulture}\" dir=\"ltr\">");
        html.Should().Contain("Noto+Sans+Bengali");
        html.Should().Contain("Noto+Serif+Bengali");
        html.Should().Contain("Noto+Sans+Devanagari");
        html.Should().Contain("Noto+Serif+Devanagari");
        html.Should().Contain("display=swap");
    }

    [Fact]
    public async Task BengaliAndNepaliPages_RenderNativeScriptContentWithoutReplacementCharacters()
    {
        // Arrange
        using var client = CreateHostClient();

        // Act
        var bnResp = await client.GetAsync("/bn/about");
        var neResp = await client.GetAsync("/ne/about");
        var bnHtml = WebUtility.HtmlDecode(await bnResp.Content.ReadAsStringAsync());
        var neHtml = WebUtility.HtmlDecode(await neResp.Content.ReadAsStringAsync());

        // Assert
        bnResp.StatusCode.Should().Be(HttpStatusCode.OK);
        bnHtml.Should().Contain("আমাদের সম্পর্কে");
        bnHtml.Should().Contain("যোগাযোগ করুন");
        bnHtml.Should().NotContain("\uFFFD");

        neResp.StatusCode.Should().Be(HttpStatusCode.OK);
        neHtml.Should().Contain("हाम्रो बारेमा");
        neHtml.Should().Contain("सम्पर्क गर्नुहोस्");
        neHtml.Should().NotContain("\uFFFD");
    }

    private HttpClient CreateHostClient()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{OasisHost}"),
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Host = OasisHost;
        return client;
    }
}

public sealed class LocalizationFontsAndLayoutUiTests : TestContext
{
    [Fact]
    public void GlobalStylesheetAndLanguageSwitcherCss_ContainScriptFallbacksAndSpanishPolish()
    {
        // Arrange
        var repoRoot = FindRepoRoot();
        var appCss = File.ReadAllText(Path.Combine(repoRoot, "src", "ZeroCoolVenue.Shared.UI", "wwwroot", "css", "app.css"));
        var switcherCss = File.ReadAllText(Path.Combine(repoRoot, "src", "ZeroCoolVenue.Shared.UI", "Layout", "LanguageSwitcher.razor.css"));

        // Assert — script fallback tokens & Indic ligature-safe rules
        appCss.Should().Contain("--font-script-heading:");
        appCss.Should().Contain("--font-script-body:");
        appCss.Should().Contain("Noto Sans Bengali");
        appCss.Should().Contain("Noto Sans Devanagari");
        appCss.Should().Contain("html[lang^=\"bn\"]");
        appCss.Should().Contain("html[lang^=\"ne\"]");
        appCss.Should().Contain("letter-spacing: normal;");
        appCss.Should().Contain("html:not([lang=\"en-US\"])");
        appCss.Should().Contain("overflow-wrap: break-word;");

        // Assert — LanguageSwitcher font fallback & ellipsis truncation for long regional names
        switcherCss.Should().Contain("var(--font-script-body)");
        switcherCss.Should().Contain("text-overflow: ellipsis;");
        switcherCss.Should().Contain("max-width: 11.5rem;");
    }

    [Fact]
    public void LanguageSwitcher_RendersNativeScriptsAndLongRegionalNamesWithHrefLang()
    {
        // Arrange
        IReadOnlyList<SupportedLanguageDto> languages =
        [
            LanguageContext.DefaultEnglishLanguage,
            new(Guid.NewGuid(), "es-US", null, "Spanish (US)", "Español", "es", false, true, 1),
            new(Guid.NewGuid(), "es-HN", "es-US", "Spanish (Honduras)", "Español (Honduras)", "es-hn", false, true, 2),
            new(Guid.NewGuid(), "bn", null, "Bengali", "বাংলা", "bn", false, true, 3),
            new(Guid.NewGuid(), "ne", null, "Nepali", "नेपाली", "ne", false, true, 4)
        ];

        var languageContext = new LanguageContext();
        languageContext.SetLanguage(languages[2], languages);
        Services.AddSingleton<ILanguageContext>(languageContext);

        // Act
        var cut = RenderComponent<LanguageSwitcher>();

        // Assert
        cut.Find(".site-lang-switcher__current").TextContent.Should().Be("Español (Honduras)");
        cut.Find("a[hreflang='bn']").TextContent.Should().Contain("বাংলা");
        cut.Find("a[hreflang='ne']").TextContent.Should().Contain("नेपाली");
        cut.Find("a[hreflang='es-HN']").TextContent.Should().Contain("Español (Honduras)");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ZeroCoolVenue.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ZeroCoolVenue.slnx from test base directory.");
    }
}
