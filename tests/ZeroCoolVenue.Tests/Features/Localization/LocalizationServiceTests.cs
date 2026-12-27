using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Localization;

public sealed class LocalizationServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private MutableTimeProvider _timeProvider = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;
        _timeProvider = new MutableTimeProvider(new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero));

        await using var db = new AppDbContext(_dbOptions, new TenantContext());
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await DisposeAsync();
    }

    [Fact]
    public async Task SeedDefaultLanguagesAsync_IsIdempotentAndExistingTenantDefaultsToEnglishOnly()
    {
        // Arrange
        var tenantId = await SeedTenantAsync("venue-a", "{}");
        await using (var db = new AppDbContext(_dbOptions, new TenantContext()))
        {
            await LocalizationSeeder.SeedDefaultLanguagesAsync(db, _timeProvider, CancellationToken.None);
            await LocalizationSeeder.SeedDefaultLanguagesAsync(db, _timeProvider, CancellationToken.None);
        }

        var service = CreateService(tenantId);

        // Act
        var supportedResult = await service.GetSupportedLanguagesAsync();
        var enabledResult = await service.GetTenantEnabledLanguagesAsync();

        // Assert
        supportedResult.Succeeded.Should().BeTrue();
        supportedResult.Value!.Select(l => l.CultureCode).Should().Equal("en-US", "es-US", "bn", "ne");

        enabledResult.Succeeded.Should().BeTrue();
        enabledResult.Value!.Select(l => l.CultureCode).Should().Equal("en-US");
    }

    [Fact]
    public async Task ResolveCmsPageAsync_RegionalFallbackChain_MergesEsHnOverEsUsOverEnglish()
    {
        // Arrange
        var tenantId = await SeedTenantAsync("venue-hn", "{}");
        await SeedDefaultLanguagesAsync();
        await using (var db = new AppDbContext(_dbOptions, new TenantContext()))
        {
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
                SortOrder = 4,
                CreatedAtUtc = _timeProvider.GetUtcNow()
            });
            await db.SaveChangesAsync();
        }

        var service = CreateService(tenantId);
        var pageId = Guid.NewGuid();
        var englishPage = new PublicCmsPageResponse(
            Id: pageId,
            Slug: "about",
            Title: "About Us",
            MetaDescription: "English meta",
            IsBuiltIn: true,
            IsPreview: false,
            Blocks:
            [
                new CmsBlockDto("b1", CmsBlockTypes.PageHero, 0, Heading: "Our Story", Body: "English body", MediaUrl: "/hero.jpg"),
                new CmsBlockDto("b2", CmsBlockTypes.RichText, 1, Heading: "Our Team", Body: "Team body")
            ],
            PublishedAtUtc: _timeProvider.GetUtcNow());

        var esUsJson = JsonSerializer.Serialize(new CmsPageTranslationPayload(
            Title: "Sobre Nosotros",
            Blocks:
            [
                new CmsBlockTranslationDto("b1", Heading: "Nuestra Historia"),
                new CmsBlockTranslationDto("b2", Heading: "Nuestro Equipo")
            ]));

        var esHnJson = JsonSerializer.Serialize(new CmsPageTranslationPayload(
            Title: null,
            Blocks:
            [
                new CmsBlockTranslationDto("b1", Heading: "Nuestra Historia Catracha"),
                new CmsBlockTranslationDto("b2", Heading: "")
            ]));

        var saveEsUs = await service.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, pageId, "es-US", esUsJson, PublishImmediately: true));
        var saveEsHn = await service.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, pageId, "es-HN", esHnJson, PublishImmediately: true));
        saveEsUs.Succeeded.Should().BeTrue();
        saveEsHn.Succeeded.Should().BeTrue();

        // Act
        var resolved = await service.ResolveCmsPageAsync(englishPage, "es-HN", includeDraft: false);

        // Assert
        resolved.Title.Should().Be("Sobre Nosotros");
        resolved.Blocks[0].Heading.Should().Be("Nuestra Historia Catracha");
        resolved.Blocks[0].Body.Should().Be("English body");
        resolved.Blocks[0].MediaUrl.Should().Be("/hero.jpg");
        resolved.Blocks[1].Heading.Should().Be("Nuestro Equipo");
    }

    [Fact]
    public async Task StalenessLifecycle_MarkSourceUpdatedSetsIsStaleAndResavingClearsIt()
    {
        // Arrange
        var tenantId = await SeedTenantAsync("venue-stale", "{}");
        await SeedDefaultLanguagesAsync();
        var service = CreateService(tenantId);
        var pageId = Guid.NewGuid();
        var payload = JsonSerializer.Serialize(new CmsPageTranslationPayload(Title: "Sobre Nosotros"));

        var saved = await service.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, pageId, "es-US", payload));
        saved.Succeeded.Should().BeTrue();
        saved.Value!.IsStale.Should().BeFalse();

        // Act 1: English source edited
        _timeProvider.Advance(TimeSpan.FromMinutes(5));
        var markResult = await service.MarkSourceUpdatedAsync(LocalizableEntityTypes.CmsPage, pageId);
        var afterMark = await service.GetContentTranslationAsync(LocalizableEntityTypes.CmsPage, pageId, "es-US");

        // Assert 1
        markResult.Succeeded.Should().BeTrue();
        afterMark.Value!.IsStale.Should().BeTrue();
        afterMark.Value.SourceUpdatedAtUtc.Should().Be(_timeProvider.GetUtcNow());

        // Act 2: Re-save Spanish translation
        _timeProvider.Advance(TimeSpan.FromMinutes(2));
        var resaved = await service.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, pageId, "es-US", payload));

        // Assert 2
        resaved.Succeeded.Should().BeTrue();
        resaved.Value!.IsStale.Should().BeFalse();
        resaved.Value.UpdatedAtUtc.Should().Be(_timeProvider.GetUtcNow());
    }

    [Fact]
    public async Task TenantIsolationAndValidation_BlocksCrossTenantReadsAndInvalidCultures()
    {
        // Arrange
        var tenantA = await SeedTenantAsync("venue-alpha", "{}");
        var tenantB = await SeedTenantAsync("venue-beta", "{}");
        await SeedDefaultLanguagesAsync();

        var serviceA = CreateService(tenantA);
        var serviceB = CreateService(tenantB);
        var entityId = Guid.NewGuid();
        var payload = JsonSerializer.Serialize(new CmsPageTranslationPayload(Title: "Hola"));

        (await serviceA.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, entityId, "es-US", payload, PublishImmediately: true)))
            .Succeeded.Should().BeTrue();

        // Act & Assert: Tenant B cannot see Tenant A's translation
        var crossTenantLookup = await serviceB.GetContentTranslationAsync(LocalizableEntityTypes.CmsPage, entityId, "es-US");
        crossTenantLookup.Succeeded.Should().BeTrue();
        crossTenantLookup.Value.Should().BeNull();

        // Act & Assert: Cannot save translation for en-US or unknown culture
        var enSave = await serviceA.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, entityId, "en-US", payload));
        enSave.Succeeded.Should().BeFalse();
        enSave.StatusCode.Should().Be(400);

        var unknownSave = await serviceA.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, entityId, "xx-ZZ", payload));
        unknownSave.Succeeded.Should().BeFalse();
        unknownSave.StatusCode.Should().Be(400);

        // Act & Assert: Updating tenant languages without en-US still preserves en-US
        var updateResult = await serviceA.UpdateTenantEnabledLanguagesAsync(new UpdateTenantLanguagesRequest(["es-US", "bn"]));
        updateResult.Succeeded.Should().BeTrue();
        updateResult.Value!.Select(l => l.CultureCode).Should().Contain("en-US").And.Contain("es-US").And.Contain("bn");
    }

    [Fact]
    public void NpgsqlLocalizationSchemaStatements_BuildCleanlyWithoutFormatException()
    {
        // Arrange
        using var dbContext = new AppDbContext(_dbOptions, new TenantContext());
        var rawSqlBuilder = dbContext.GetService<IRawSqlCommandBuilder>();

        // Act & Assert
        DatabaseInitializer.NpgsqlLocalizationSchemaStatements.Should().NotBeEmpty();
        var builtSql = new List<string>();
        foreach (var statement in DatabaseInitializer.NpgsqlLocalizationSchemaStatements)
        {
            var act = () => rawSqlBuilder.Build(statement, Array.Empty<object>(), dbContext.Model);
            var rawCommand = act.Should().NotThrow().Subject;
            builtSql.Add(rawCommand.RelationalCommand.CommandText);
        }

        var combined = string.Join("\n", builtSql);
        combined.Should().Contain("localization_config_json");
        combined.Should().Contain("supported_languages");
        combined.Should().Contain("content_translations");
        combined.Should().Contain("ui_string_translations");
    }

    private async Task<Guid> SeedTenantAsync(string slug, string localizationJson)
    {
        var id = Guid.NewGuid();
        await using var db = new AppDbContext(_dbOptions, new TenantContext());
        db.Tenants.Add(new Tenant
        {
            Id = id,
            Name = slug,
            Slug = slug,
            IsActive = true,
            LocalizationConfigJson = localizationJson,
            CreatedAtUtc = _timeProvider.GetUtcNow()
        });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task SeedDefaultLanguagesAsync()
    {
        await using var db = new AppDbContext(_dbOptions, new TenantContext());
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, _timeProvider, CancellationToken.None);
    }

    private LocalizationService CreateService(Guid tenantId)
    {
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(new ResolvedTenant(
            TenantId: tenantId,
            Slug: "test-venue",
            Name: "Test Venue",
            TimeZoneId: "America/Chicago",
            IsActive: true,
            Theme: new TenantThemeSnapshot(
                VenueName: "Test Venue",
                Tagline: "Test Tagline",
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F9F8F6",
                AccentColor: "#C5A059",
                TextColor: "#1A1A1A",
                HeadingFont: "Playfair Display",
                BodyFont: "Plus Jakarta Sans")));

        var factory = new TestDbContextFactory(_dbOptions, tenantContext);
        return new LocalizationService(factory, tenantContext, _timeProvider);
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
    }

    private sealed class MutableTimeProvider(DateTimeOffset current) : TimeProvider
    {
        private DateTimeOffset _current = current;
        public override DateTimeOffset GetUtcNow() => _current;
        public void Advance(TimeSpan delta) => _current = _current.Add(delta);
    }
}
