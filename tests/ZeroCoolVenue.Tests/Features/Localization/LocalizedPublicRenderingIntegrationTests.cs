using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Tests.Features.Localization;

public sealed class LocalizedPublicRenderingIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _aboutPageId;
    private string _aboutHeroBlockId = string.Empty;
    private string _aboutStoryBlockId = string.Empty;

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
        _oasisTenantId = oasis.Id;

        var aboutPage = await db.CmsPages
            .IgnoreQueryFilters()
            .SingleAsync(p => p.TenantId == _oasisTenantId && p.Slug == "about");
        _aboutPageId = aboutPage.Id;

        var blocks = JsonSerializer.Deserialize<List<CmsBlockDto>>(
            aboutPage.PublishedBlocksJson!,
            JsonOptions) ?? [];

        _aboutHeroBlockId = blocks.First(b => b.Type == CmsBlockTypes.PageHero).Id;
        _aboutStoryBlockId = blocks.First(b => b.Id == "about-story" || b.Type == CmsBlockTypes.SplitTextMedia).Id;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private HttpClient CreateTenantClient()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Host = OasisHost;
        return client;
    }

    private async Task SetEnabledLanguagesAsync(params string[] cultureCodes)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var oasis = await db.Tenants.SingleAsync(t => t.Id == _oasisTenantId);
        oasis.LocalizationConfigJson = JsonSerializer.Serialize(new TenantLocalizationConfigDto(cultureCodes));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task EnglishOnlyVenue_RendersLangEnUsWithNoLanguageDropdownOrHreflang()
    {
        await SetEnabledLanguagesAsync("en-US");
        using var client = CreateTenantClient();

        var homeResponse = await client.GetAsync("/");
        homeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var homeHtml = await homeResponse.Content.ReadAsStringAsync();

        homeHtml.Should().Contain("<html lang=\"en-US\"");
        homeHtml.Should().NotContain("data-testid=\"language-switcher\"");
        homeHtml.Should().NotContain("data-testid=\"mobile-language-switcher\"");
        homeHtml.Should().NotContain("rel=\"alternate\" hreflang=");

        var aboutResponse = await client.GetAsync("/about");
        aboutResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var aboutHtml = await aboutResponse.Content.ReadAsStringAsync();
        aboutHtml.Should().Contain("<html lang=\"en-US\"");
        aboutHtml.Should().NotContain("data-testid=\"language-switcher\"");
    }

    [Fact]
    public async Task SpanishEnabledVenue_RendersSpanishOverlayWithEnglishFallbackAndHreflang()
    {
        await SetEnabledLanguagesAsync("en-US", "es-US");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

            var esPayload = JsonSerializer.Serialize(new CmsPageTranslationPayload(
                Title: "Sobre Nosotros",
                MetaDescription: "Conozca Oasis Grand Hall en Oklahoma City.",
                Blocks:
                [
                    new CmsBlockTranslationDto(
                        BlockId: _aboutHeroBlockId,
                        Heading: "El mismo salón de confianza, renovado."),
                    new CmsBlockTranslationDto(
                        BlockId: _aboutStoryBlockId,
                        Heading: "Nuestra Historia",
                        Body: null)
                ]));

            db.ContentTranslations.Add(new ContentTranslation
            {
                Id = Guid.NewGuid(),
                TenantId = _oasisTenantId,
                EntityType = LocalizableEntityTypes.CmsPage,
                EntityId = _aboutPageId,
                CultureCode = "es-US",
                DraftPayloadJson = esPayload,
                PublishedPayloadJson = esPayload,
                IsStale = false,
                UpdatedAtUtc = now,
                PublishedAtUtc = now
            });
            await db.SaveChangesAsync();
        }

        using var client = CreateTenantClient();

        var response = await client.GetAsync("/es/about");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync();
        var decodedHtml = WebUtility.HtmlDecode(html);

        html.Should().Contain("<html lang=\"es-US\"");
        decodedHtml.Should().Contain("Sobre Nosotros");
        decodedHtml.Should().Contain("El mismo salón de confianza, renovado.");
        decodedHtml.Should().Contain("Nuestra Historia");
        // Missing Spanish body falls back to English body (no blank section)
        decodedHtml.Should().Contain("Oklahoma City");
        // Language switcher rendered with links preserving /about
        html.Should().Contain("data-testid=\"language-switcher\"");
        html.Should().Contain("href=\"/about\"");
        html.Should().Contain("href=\"/es/about\"");
        // Internal header links stay in Spanish prefix
        html.Should().Contain("href=\"/es/book-a-tour\"");
        // SEO canonical + hreflang alternates
        html.Should().Contain("rel=\"canonical\" href=\"https://oasisgrandhall.com/es/about\"");
        html.Should().Contain("rel=\"alternate\" hreflang=\"en-US\" href=\"https://oasisgrandhall.com/about\"");
        html.Should().Contain("rel=\"alternate\" hreflang=\"es-US\" href=\"https://oasisgrandhall.com/es/about\"");
        html.Should().Contain("rel=\"alternate\" hreflang=\"x-default\" href=\"https://oasisgrandhall.com/about\"");
    }

    [Fact]
    public async Task RegionalVariantEsHn_FallsBackThroughEsUsToEnglish()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

            db.SupportedLanguages.Add(new SupportedLanguage
            {
                Id = Guid.NewGuid(),
                CultureCode = "es-HN",
                ParentCultureCode = "es-US",
                EnglishName = "Spanish (Honduras)",
                NativeName = "Español (Honduras)",
                UrlPrefix = "es-hn",
                IsDefault = false,
                IsActive = true,
                SortOrder = 10,
                CreatedAtUtc = now
            });

            var esUsPayload = JsonSerializer.Serialize(new CmsPageTranslationPayload(
                Title: "Sobre Nosotros General",
                Blocks:
                [
                    new CmsBlockTranslationDto(
                        BlockId: _aboutHeroBlockId,
                        Heading: "Encabezado Español General",
                        Subheading: "Subtítulo heredado de es-US")
                ]));

            var esHnPayload = JsonSerializer.Serialize(new CmsPageTranslationPayload(
                Title: "Sobre Nosotros Honduras",
                Blocks:
                [
                    new CmsBlockTranslationDto(
                        BlockId: _aboutHeroBlockId,
                        Heading: "Encabezado Especial Honduras",
                        Subheading: null)
                ]));

            db.ContentTranslations.AddRange(
                new ContentTranslation
                {
                    Id = Guid.NewGuid(),
                    TenantId = _oasisTenantId,
                    EntityType = LocalizableEntityTypes.CmsPage,
                    EntityId = _aboutPageId,
                    CultureCode = "es-US",
                    DraftPayloadJson = esUsPayload,
                    PublishedPayloadJson = esUsPayload,
                    IsStale = false,
                    UpdatedAtUtc = now,
                    PublishedAtUtc = now
                },
                new ContentTranslation
                {
                    Id = Guid.NewGuid(),
                    TenantId = _oasisTenantId,
                    EntityType = LocalizableEntityTypes.CmsPage,
                    EntityId = _aboutPageId,
                    CultureCode = "es-HN",
                    DraftPayloadJson = esHnPayload,
                    PublishedPayloadJson = esHnPayload,
                    IsStale = false,
                    UpdatedAtUtc = now,
                    PublishedAtUtc = now
                });

            await db.SaveChangesAsync();
        }

        await SetEnabledLanguagesAsync("en-US", "es-US", "es-HN");

        using var client = CreateTenantClient();
        var response = await client.GetAsync("/es-hn/about");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync();
        var decodedHtml = WebUtility.HtmlDecode(html);

        html.Should().Contain("<html lang=\"es-HN\"");
        decodedHtml.Should().Contain("Sobre Nosotros Honduras");
        decodedHtml.Should().Contain("Encabezado Especial Honduras");
        decodedHtml.Should().Contain("Subtítulo heredado de es-US");
        html.Should().Contain("rel=\"alternate\" hreflang=\"es-HN\" href=\"https://oasisgrandhall.com/es-hn/about\"");
    }

    [Fact]
    public async Task DisabledOrUnknownLanguagePrefix_Returns404()
    {
        await SetEnabledLanguagesAsync("en-US", "es-US");
        using var client = CreateTenantClient();

        var disabledResponse = await client.GetAsync("/bn/about");
        disabledResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var unknownResponse = await client.GetAsync("/xx/weddings-events");
        unknownResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
