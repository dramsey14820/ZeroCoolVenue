using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Features.Cms;
using ZeroCoolVenue.Web.Features.Homepage;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Features.Storefront;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Localization;

public sealed class LocalizationEditorModelsAndStalenessTests : IAsyncLifetime, IAsyncDisposable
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
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, _timeProvider, CancellationToken.None);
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
    public void TranslationEditorHelper_NormalizeOptional_TrimsOrReturnsNullForWhitespace()
    {
        TranslationEditorHelper.NormalizeOptional(null).Should().BeNull();
        TranslationEditorHelper.NormalizeOptional("   ").Should().BeNull();
        TranslationEditorHelper.NormalizeOptional("  Sobre Nosotros  ").Should().Be("Sobre Nosotros");
    }

    [Fact]
    public void CmsPageTranslationEditorModel_SerializesSparsePayloadAndTracksUnsavedChanges()
    {
        // Arrange
        var englishPage = new CmsPageDetailResponse(
            Id: Guid.NewGuid(),
            Slug: "about",
            Title: "About Us",
            MetaDescription: "Learn about Oasis Grand Hall",
            IsBuiltIn: true,
            IsEnabled: true,
            IncludeInSitemap: true,
            Status: CmsPageStatuses.Published,
            HasUnpublishedChanges: false,
            SortOrder: 1,
            DraftBlocks:
            [
                new CmsBlockDto(
                    Id: "hero-1",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Welcome",
                    Heading: "Our Story",
                    Body: "English body",
                    CtaLabel: "Book a Tour",
                    Items: [new CmsBlockItemDto("Item 1", "Item body 1")]),
                new CmsBlockDto(
                    Id: "cta-1",
                    Type: CmsBlockTypes.CtaBanner,
                    SortOrder: 1,
                    Heading: "Ready to Celebrate?",
                    CtaLabel: "Schedule Now")
            ],
            PublishedBlocks: [],
            CreatedAtUtc: _timeProvider.GetUtcNow(),
            UpdatedAtUtc: _timeProvider.GetUtcNow(),
            PublishedAtUtc: _timeProvider.GetUtcNow());

        var existingPayload = new CmsPageTranslationPayload(
            Title: "Sobre Nosotros",
            Blocks:
            [
                new CmsBlockTranslationDto("hero-1", Heading: "Nuestra Historia")
            ]);

        var existingJson = JsonSerializer.Serialize(existingPayload);

        // Act
        var model = CmsPageTranslationEditorModel.FromJson(existingJson, englishPage);

        // Assert initial load & sparse emission
        model.Title.Should().Be("Sobre Nosotros");
        model.MetaDescription.Should().BeEmpty();
        model.Blocks.Should().HaveCount(2);
        model.Blocks[0].Heading.Should().Be("Nuestra Historia");
        model.Blocks[1].Heading.Should().BeEmpty();

        var sparsePayload = model.ToPayload();
        sparsePayload.Title.Should().Be("Sobre Nosotros");
        sparsePayload.MetaDescription.Should().BeNull();
        sparsePayload.Blocks.Should().ContainSingle(b => b.BlockId == "hero-1" && b.Heading == "Nuestra Historia" && b.Body == null);

        var savedJson = model.ToJson();
        model.MatchesSavedJson(savedJson).Should().BeTrue();

        // Act — edit unsaved field
        model.MetaDescription = "Conoce Oasis Grand Hall";

        // Assert dirty detection
        model.MatchesSavedJson(savedJson).Should().BeFalse();
        englishPage.Title.Should().Be("About Us");
    }

    [Fact]
    public void SiteNavigationAndCatalogTranslationModels_OmitBlankFieldsForEnglishFallback()
    {
        // Arrange
        var englishNav = new SiteNavigationConfigDto(
            HeaderLinks:
            [
                new SiteNavLinkDto("Home", "/", true, 0),
                new SiteNavLinkDto("Gallery", "/gallery", true, 1)
            ],
            PrimaryCta: new SiteNavLinkDto("Book a Tour", "/book-a-tour", true, 0),
            UtilityLinks: [new SiteNavLinkDto("Portal", "/portal", true, 0)],
            FooterColumns:
            [
                new SiteFooterColumnDto("Company", [new SiteNavLinkDto("About", "/about", true, 0)], 0)
            ]);

        var navModel = SiteNavigationTranslationEditorModel.FromJson(null, englishNav);
        navModel.HeaderLabels[0] = "Inicio";
        navModel.HeaderLabels[1] = "   ";
        navModel.PrimaryCtaLabel = "Reservar Visita";

        var navPayload = navModel.ToPayload();
        navPayload.HeaderLinks.Should().ContainSingle(l => l.Index == 0 && l.Label == "Inicio");
        navPayload.PrimaryCtaLabel.Should().Be("Reservar Visita");
        navPayload.UtilityLinks.Should().BeNull();
        navPayload.FooterColumns.Should().BeNull();

        var englishSpace = new VenueSpaceResponse(
            Id: Guid.NewGuid(),
            Slug: "grand-ballroom",
            Name: "Grand Ballroom",
            CapacityMin: 100,
            CapacityMax: 400,
            Description: "Crystal ballroom",
            Amenities: ["Chandeliers", "Bridal Suite"],
            SortOrder: 1,
            IsActive: true);

        var spaceModel = VenueSpaceTranslationEditorModel.FromJson(null, englishSpace);
        spaceModel.Name = "Gran Salón";
        spaceModel.Amenities[0] = "Candelabros";
        spaceModel.Amenities[1] = " ";

        var spacePayload = spaceModel.ToPayload();
        spacePayload.Name.Should().Be("Gran Salón");
        spacePayload.Description.Should().BeNull();
        spacePayload.Amenities.Should().Equal("Candelabros", null);
    }

    [Fact]
    public async Task LocalizationService_SingletonEntityTypes_ResolveGuidEmptyToActiveTenantId()
    {
        // Arrange
        var tenantId = await SeedTenantAsync("venue-singleton", """{"EnabledCultureCodes":["en-US","es-US"]}""");
        var service = CreateLocalizationService(tenantId);

        var navJson = JsonSerializer.Serialize(new SiteNavigationTranslationPayload(PrimaryCtaLabel: "Reservar Visita"));

        // Act
        var saveResult = await service.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            EntityType: LocalizableEntityTypes.SiteNavigation,
            EntityId: Guid.Empty,
            CultureCode: "es-US",
            DraftPayloadJson: navJson,
            PublishImmediately: true));

        var getResult = await service.GetContentTranslationAsync(
            LocalizableEntityTypes.SiteNavigation,
            Guid.Empty,
            "es-US");

        var statusesResult = await service.GetContentTranslationStatusesAsync(
            LocalizableEntityTypes.SiteNavigation,
            Guid.Empty);

        // Assert
        saveResult.Succeeded.Should().BeTrue();
        saveResult.Value!.EntityId.Should().Be(tenantId);
        getResult.Succeeded.Should().BeTrue();
        getResult.Value.Should().NotBeNull();
        getResult.Value!.DraftPayloadJson.Should().Be(navJson);
        statusesResult.Succeeded.Should().BeTrue();
        statusesResult.Value!.Single(s => s.CultureCode == "es-US").Completeness
            .Should().Be(TranslationCompletenessStatuses.Complete);
    }

    [Fact]
    public async Task EditingCanonicalEnglishContent_MarksExistingTranslationsStale_AndResavingTranslationClearsStale()
    {
        // Arrange
        var tenantId = await SeedTenantAsync("venue-stale", """{"EnabledCultureCodes":["en-US","es-US"]}""");
        var tenantContext = CreateTenantContext(tenantId, "venue-stale");
        var dbFactory = new TestDbContextFactory(_dbOptions, tenantContext);
        var localizationService = new LocalizationService(dbFactory, tenantContext, _timeProvider);
        var tenantResolver = Substitute.For<ITenantResolver>();

        var cmsService = new CmsService(dbFactory, tenantContext, _timeProvider, localizationService);
        var homePageService = new HomePageService(dbFactory, tenantContext, tenantResolver, localizationService);
        var catalogService = new StorefrontCatalogService(dbFactory, tenantContext, localizationService);

        // Create English entities
        var pageResult = await cmsService.CreatePageAsync(new CreateCmsPageRequest(
            Slug: "weddings-guide",
            Title: "Weddings Guide",
            MetaDescription: "Original meta",
            IsEnabled: true,
            IncludeInSitemap: true,
            SortOrder: 1,
            Blocks: [new CmsBlockDto("hero-1", CmsBlockTypes.PageHero, 0, Heading: "English Heading")]));
        pageResult.Succeeded.Should().BeTrue();
        var pageId = pageResult.Value!.Id;

        var spaceResult = await catalogService.CreateSpaceAsync(new UpsertVenueSpaceRequest(
            Slug: "grand-ballroom",
            Name: "Grand Ballroom",
            CapacityMin: 100,
            CapacityMax: 400,
            Description: "English description",
            Amenities: ["Chandeliers"],
            SortOrder: 1,
            IsActive: true));
        spaceResult.Succeeded.Should().BeTrue();
        var spaceId = spaceResult.Value!.Id;

        var packageResult = await catalogService.CreatePackageAsync(new UpsertEventPackageRequest(
            Slug: "signature-pkg",
            Name: "Signature Package",
            GuestTierLabel: "Up to 250 Guests",
            IncludedSpaces: ["Grand Ballroom"],
            Features: ["10-hour access"],
            PriceDisplay: "$6,500",
            PriceCents: 650000,
            SortOrder: 1,
            IsActive: true));
        packageResult.Succeeded.Should().BeTrue();
        var packageId = packageResult.Value!.Id;

        // Save initial Spanish translations for all 5 entity types
        await localizationService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            LocalizableEntityTypes.CmsPage, pageId, "es-US",
            JsonSerializer.Serialize(new CmsPageTranslationPayload(Title: "Guía de Bodas")), PublishImmediately: true));
        await localizationService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            LocalizableEntityTypes.SiteNavigation, tenantId, "es-US",
            JsonSerializer.Serialize(new SiteNavigationTranslationPayload(PrimaryCtaLabel: "Reservar Visita")), PublishImmediately: true));
        await localizationService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            LocalizableEntityTypes.HomePage, tenantId, "es-US",
            JsonSerializer.Serialize(new HomePageTranslationPayload(Hero: new HomeHeroTranslationDto(Headline: "Salón Oasis"))), PublishImmediately: true));
        await localizationService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            LocalizableEntityTypes.VenueSpace, spaceId, "es-US",
            JsonSerializer.Serialize(new VenueSpaceTranslationPayload(Name: "Gran Salón")), PublishImmediately: true));
        await localizationService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            LocalizableEntityTypes.EventPackage, packageId, "es-US",
            JsonSerializer.Serialize(new EventPackageTranslationPayload(Name: "Paquete Signature")), PublishImmediately: true));

        _timeProvider.Advance(TimeSpan.FromHours(2));

        // Act — edit canonical English content across all 5 entity types
        var updatedPage = await cmsService.SavePageDraftAsync(pageId, new SaveCmsPageDraftRequest(
            Slug: "weddings-guide",
            Title: "Updated Weddings Guide",
            MetaDescription: "Updated meta",
            IsEnabled: true,
            IncludeInSitemap: true,
            SortOrder: 1,
            Blocks: [new CmsBlockDto("hero-1", CmsBlockTypes.PageHero, 0, Heading: "Updated English Heading")]));
        updatedPage.Succeeded.Should().BeTrue();

        var defaultNav = SiteNavigationDefaults.CreateDefault();
        var updatedNav = await cmsService.SaveNavigationDraftAsync(
            new UpdateSiteNavigationRequest(
                defaultNav.HeaderLinks,
                defaultNav.PrimaryCta,
                defaultNav.UtilityLinks,
                defaultNav.FooterColumns));
        updatedNav.Succeeded.Should().BeTrue();

        var currentHome = await homePageService.GetAdminHomePageAsync();
        currentHome.Succeeded.Should().BeTrue();
        var updatedHome = await homePageService.UpdateHomePageAsync(new UpdateHomePageRequest(
            Style: currentHome.Value!.Style,
            Content: currentHome.Value.Content with
            {
                Hero = currentHome.Value.Content.Hero with { Headline = "Updated Oasis Grand Hall" }
            }));
        updatedHome.Succeeded.Should().BeTrue();

        var updatedSpace = await catalogService.UpdateSpaceAsync(spaceId, new UpsertVenueSpaceRequest(
            Slug: "grand-ballroom",
            Name: "Updated Grand Ballroom",
            CapacityMin: 100,
            CapacityMax: 450,
            Description: "Updated English description",
            Amenities: ["Chandeliers"],
            SortOrder: 1,
            IsActive: true));
        updatedSpace.Succeeded.Should().BeTrue();

        var updatedPkg = await catalogService.UpdatePackageAsync(packageId, new UpsertEventPackageRequest(
            Slug: "signature-pkg",
            Name: "Updated Signature Package",
            GuestTierLabel: "Up to 300 Guests",
            IncludedSpaces: ["Grand Ballroom"],
            Features: ["12-hour access"],
            PriceDisplay: "$7,000",
            PriceCents: 700000,
            SortOrder: 1,
            IsActive: true));
        updatedPkg.Succeeded.Should().BeTrue();

        // Assert — all 5 Spanish translations are now marked IsStale = true
        (await localizationService.GetContentTranslationAsync(LocalizableEntityTypes.CmsPage, pageId, "es-US"))
            .Value!.IsStale.Should().BeTrue();
        (await localizationService.GetContentTranslationAsync(LocalizableEntityTypes.SiteNavigation, tenantId, "es-US"))
            .Value!.IsStale.Should().BeTrue();
        (await localizationService.GetContentTranslationAsync(LocalizableEntityTypes.HomePage, tenantId, "es-US"))
            .Value!.IsStale.Should().BeTrue();
        (await localizationService.GetContentTranslationAsync(LocalizableEntityTypes.VenueSpace, spaceId, "es-US"))
            .Value!.IsStale.Should().BeTrue();
        (await localizationService.GetContentTranslationAsync(LocalizableEntityTypes.EventPackage, packageId, "es-US"))
            .Value!.IsStale.Should().BeTrue();

        // Act — re-save Spanish CMS page translation
        var reSaved = await localizationService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(
            LocalizableEntityTypes.CmsPage,
            pageId,
            "es-US",
            JsonSerializer.Serialize(new CmsPageTranslationPayload(Title: "Guía Actualizada de Bodas")),
            PublishImmediately: true));

        // Assert — staleness cleared and English source untouched
        reSaved.Succeeded.Should().BeTrue();
        reSaved.Value!.IsStale.Should().BeFalse();

        var pageAfterSpanishSave = await cmsService.GetAdminPageByIdAsync(pageId);
        pageAfterSpanishSave.Value!.Title.Should().Be("Updated Weddings Guide");
    }

    private async Task<Guid> SeedTenantAsync(string slug, string localizationJson)
    {
        var tenantId = Guid.NewGuid();
        await using var db = new AppDbContext(_dbOptions, new TenantContext());
        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = $"Venue {slug}",
            Slug = slug,
            IsActive = true,
            MaxAdminSeats = 5,
            TimeZoneId = "America/Chicago",
            ThemeJson = "{}",
            BookingRulesJson = "{}",
            PaymentRulesJson = "{}",
            ProviderConfigJson = "{}",
            HomePageConfigJson = "{}",
            SiteNavigationJson = "{}",
            LocalizationConfigJson = localizationJson,
            CreatedAtUtc = _timeProvider.GetUtcNow()
        });
        await db.SaveChangesAsync();
        return tenantId;
    }

    private static TenantContext CreateTenantContext(Guid tenantId, string slug)
    {
        var ctx = new TenantContext();
        ctx.SetTenant(new ResolvedTenant(
            TenantId: tenantId,
            Slug: slug,
            Name: $"Venue {slug}",
            TimeZoneId: "America/Chicago",
            IsActive: true,
            Theme: new TenantThemeSnapshot(
                VenueName: $"Venue {slug}",
                Tagline: "Test Tagline",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                HeadingFont: "Cormorant Garamond",
                BodyFont: "Inter")));
        return ctx;
    }

    private LocalizationService CreateLocalizationService(Guid tenantId)
    {
        var tenantContext = CreateTenantContext(tenantId, "test-venue");
        var factory = new TestDbContextFactory(_dbOptions, tenantContext);
        return new LocalizationService(factory, tenantContext, _timeProvider);
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class MutableTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
