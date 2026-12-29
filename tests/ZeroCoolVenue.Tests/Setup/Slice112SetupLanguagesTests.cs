using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice112SetupLanguagesServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 28, 21, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _ownerUserId;
    private Guid _readOnlyUserId;
    private Guid _packageAId;
    private Guid _packageBId;
    private Guid _spaceAId;
    private Guid _cmsPageAId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice112_svc_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _connection = new SqliteConnection(connectionString);
        await _connection.OpenAsync();

        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        var bootstrapFactory = CreateDbContextFactory(tenantId: null);
        await using var db = await bootstrapFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, fixedTime);
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, fixedTime);

        // Add an RTL language (Arabic) to verify RTL direction metadata
        db.SupportedLanguages.Add(new SupportedLanguage
        {
            Id = Guid.NewGuid(),
            CultureCode = "ar",
            ParentCultureCode = null,
            EnglishName = "Arabic",
            NativeName = "العربية",
            UrlPrefix = "ar",
            IsDefault = false,
            IsActive = true,
            SortOrder = 4,
            CreatedAtUtc = FixedUtcNow
        });

        _tenantAId = Guid.NewGuid();
        _tenantBId = Guid.NewGuid();
        _ownerUserId = Guid.NewGuid();
        _readOnlyUserId = Guid.NewGuid();
        _packageAId = Guid.NewGuid();
        _packageBId = Guid.NewGuid();
        _spaceAId = Guid.NewGuid();
        _cmsPageAId = Guid.NewGuid();

        db.Tenants.AddRange(
            new Tenant
            {
                Id = _tenantAId,
                Name = "Alpha Hall",
                Slug = "alpha-hall",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                BookingRulesJson = "{}",
                PaymentRulesJson = "{}",
                HomePageConfigJson = "{}",
                SiteNavigationJson = "{}",
                LocalizationConfigJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
            },
            new Tenant
            {
                Id = _tenantBId,
                Name = "Beta Gardens",
                Slug = "beta-gardens",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                BookingRulesJson = "{}",
                PaymentRulesJson = "{}",
                HomePageConfigJson = "{}",
                SiteNavigationJson = "{}",
                LocalizationConfigJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
            });

        db.EventPackages.AddRange(
            new EventPackage
            {
                Id = _packageAId,
                TenantId = _tenantAId,
                Slug = "grand-ballroom",
                Name = "Grand Ballroom",
                GuestTierLabel = "Up to 250 Guests",
                IncludedSpacesJson = """["Main Ballroom","Bridal Suite"]""",
                FeaturesJson = """["Full-day access","Tables and chairs"]""",
                PriceDisplay = "$6,500",
                PriceCents = 650000,
                SortOrder = 1,
                IsActive = true,
                IsSample = false,
                IsDraft = false,
                Description = "Our signature full-day celebration package."
            },
            new EventPackage
            {
                Id = _packageBId,
                TenantId = _tenantBId,
                Slug = "garden-pavilion",
                Name = "Garden Pavilion",
                GuestTierLabel = "Up to 150 Guests",
                IncludedSpacesJson = """["Pavilion"]""",
                FeaturesJson = """["Outdoor lighting"]""",
                PriceDisplay = "$4,000",
                PriceCents = 400000,
                SortOrder = 1,
                IsActive = true,
                IsSample = false,
                IsDraft = false,
                Description = "Outdoor garden event."
            });

        db.VenueSpaces.Add(new VenueSpace
        {
            Id = _spaceAId,
            TenantId = _tenantAId,
            Slug = "main-ballroom",
            Name = "Main Ballroom",
            CapacityMin = 50,
            CapacityMax = 300,
            Description = "High-ceiling ballroom with crystal chandeliers.",
            AmenitiesJson = """["Dance floor","Stage"]""",
            PresentationJson = "{}",
            SortOrder = 1,
            IsActive = true
        });

        db.CmsPages.Add(new CmsPage
        {
            Id = _cmsPageAId,
            TenantId = _tenantAId,
            Slug = "about",
            Title = "About Alpha Hall",
            MetaDescription = "Learn about Alpha Hall weddings and events.",
            IsBuiltIn = false,
            IsEnabled = true,
            IncludeInSitemap = true,
            Status = CmsPageStatuses.Published,
            DraftBlocksJson = """[{"Id":"hero-1","Type":"PageHero","SortOrder":0,"Heading":"Welcome to Alpha Hall","Body":"A timeless setting for celebrations."}]""",
            PublishedBlocksJson = """[{"Id":"hero-1","Type":"PageHero","SortOrder":0,"Heading":"Welcome to Alpha Hall","Body":"A timeless setting for celebrations."}]""",
            SortOrder = 1,
            CreatedAtUtc = FixedUtcNow.AddDays(-1),
            UpdatedAtUtc = FixedUtcNow.AddDays(-1),
            PublishedAtUtc = FixedUtcNow.AddDays(-1)
        });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private TenantScopedDbContextFactory CreateDbContextFactory(Guid? tenantId)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(tenantId.HasValue);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);
        return new TenantScopedDbContextFactory(_dbOptions, tenantContext);
    }

    private (SetupLanguagesService LanguagesService, LocalizationService LocalizationService, SetupChecklistService ChecklistService) CreateServices(
        Guid tenantId,
        Guid userId,
        string role,
        bool isAdministrator = false)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(true);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(userId);
        currentUser.IsAdministrator.Returns(isAdministrator);

        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(userId, tenantId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                "user@alphahall.com",
                "Venue Team Member",
                tenantId,
                "Alpha Hall",
                "alpha-hall",
                role,
                VenueMembershipRoles.IsOwner(role),
                true,
                FixedUtcNow.AddDays(-1),
                FixedUtcNow.AddDays(-1)));
        membershipService.HasAccessAsync(userId, tenantId, VenueMembershipRoles.ReadOnly, Arg.Any<CancellationToken>())
            .Returns(true);
        membershipService.HasAccessAsync(userId, tenantId, VenueMembershipRoles.Manager, Arg.Any<CancellationToken>())
            .Returns(VenueMembershipRoles.CanWrite(role));

        var timeProvider = new FixedTimeProvider(FixedUtcNow);
        var options = Options.Create(new SelfServeSetupPolicyOptions());
        var dbFactory = new TenantScopedDbContextFactory(_dbOptions, tenantContext);

        var localizationService = new LocalizationService(
            dbFactory,
            tenantContext,
            timeProvider,
            currentUser,
            membershipService);

        var languagesService = new SetupLanguagesService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            localizationService,
            options,
            timeProvider,
            NullLogger<SetupLanguagesService>.Instance);

        var checklistService = new SetupChecklistService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            options,
            timeProvider);

        return (languagesService, localizationService, checklistService);
    }

    [Fact]
    public async Task UpdateEnabledLanguagesAsync_EnablesSpanish_ReportsCountablePerAreaTranslationNeededAndAudits()
    {
        var (service, _, checklistService) = CreateServices(_tenantAId, _ownerUserId, VenueMembershipRoles.Owner);

        var result = await service.UpdateEnabledLanguagesAsync(
            new UpdateSetupLanguagesRequest(["en-US", "es-US"]));

        result.Succeeded.Should().BeTrue();
        var overview = result.Value!;
        overview.EnabledNonDefaultCount.Should().Be(1);
        overview.TotalAreaCount.Should().Be(5); // Homepage, SiteNavigation, EventPackage, VenueSpace, CmsPage
        overview.TotalTranslationNeededCount.Should().Be(5);
        overview.TotalOwnerTodoCount.Should().Be(5);
        overview.TotalNeedsHelpCount.Should().Be(0);
        overview.TotalTranslatedCount.Should().Be(0);
        overview.IsStepComplete.Should().BeTrue();
        overview.SupportedLanguages.Should().Contain(l => l.CultureCode == "es-US" && l.IsEnabled && l.TranslationNeededCount == 5);
        overview.Areas.Should().OnlyContain(a =>
            a.Languages.Count == 1
            && a.Languages[0].CultureCode == "es-US"
            && a.Languages[0].Status == SetupTranslationAreaStatuses.TranslationNeeded
            && a.Languages[0].WorkflowMode == TranslationWorkflowModes.OwnerSelf);

        await using var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
        var audit = await verifyDb.SetupAuditEntries
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _tenantAId && a.Action == "LanguagesUpdated");
        audit.Should().NotBeNull();

        var checklist = await checklistService.GetChecklistAsync();
        checklist.Succeeded.Should().BeTrue();
        var langStep = checklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Languages);
        langStep.Status.Should().Be(SetupStepStatuses.Complete);
        langStep.RouteHref.Should().Be("/admin/setup/languages");
    }

    [Fact]
    public async Task UpdateTranslationFlagAsync_MarksNeedsHelpPreservesOnLanguageToggleAndSwitchesBackToOwnerSelf()
    {
        var (service, _, _) = CreateServices(_tenantAId, _ownerUserId, VenueMembershipRoles.Owner);
        await service.UpdateEnabledLanguagesAsync(new UpdateSetupLanguagesRequest(["en-US", "es-US"]));

        var flagged = await service.UpdateTranslationFlagAsync(new UpdateTranslationFlagRequest(
            EntityType: LocalizableEntityTypes.EventPackage,
            EntityId: _packageAId,
            CultureCode: "es-US",
            WorkflowMode: TranslationWorkflowModes.NeedsHelp,
            Note: "Please help translate pricing details."));

        flagged.Succeeded.Should().BeTrue();
        flagged.Value!.TotalNeedsHelpCount.Should().Be(1);
        flagged.Value.TotalOwnerTodoCount.Should().Be(4);
        var pkgArea = flagged.Value.Areas.Single(a => a.EntityId == _packageAId);
        pkgArea.Languages.Single(l => l.CultureCode == "es-US").WorkflowMode.Should().Be(TranslationWorkflowModes.NeedsHelp);
        pkgArea.Languages.Single(l => l.CultureCode == "es-US").WorkflowNote.Should().Be("Please help translate pricing details.");

        // Add Bengali while keeping Spanish — Spanish NeedsHelp flag must be preserved
        var afterToggle = await service.UpdateEnabledLanguagesAsync(new UpdateSetupLanguagesRequest(["en-US", "es-US", "bn"]));
        afterToggle.Succeeded.Should().BeTrue();
        afterToggle.Value!.EnabledNonDefaultCount.Should().Be(2);
        afterToggle.Value.TotalNeedsHelpCount.Should().Be(1);
        var preservedPkg = afterToggle.Value.Areas.Single(a => a.EntityId == _packageAId);
        preservedPkg.Languages.Single(l => l.CultureCode == "es-US").WorkflowMode.Should().Be(TranslationWorkflowModes.NeedsHelp);

        // Switch back to OwnerSelf ("I'll do it")
        var switchedBack = await service.UpdateTranslationFlagAsync(new UpdateTranslationFlagRequest(
            EntityType: LocalizableEntityTypes.EventPackage,
            EntityId: _packageAId,
            CultureCode: "es-US",
            WorkflowMode: TranslationWorkflowModes.OwnerSelf,
            Note: null));

        switchedBack.Succeeded.Should().BeTrue();
        switchedBack.Value!.TotalNeedsHelpCount.Should().Be(0);

        await using var verifyDb = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
        var flagAudits = await verifyDb.SetupAuditEntries
            .IgnoreQueryFilters()
            .CountAsync(a => a.TenantId == _tenantAId && a.Action == "TranslationFlagUpdated");
        flagAudits.Should().Be(2);
    }

    [Fact]
    public async Task SaveAreaTranslationAsync_SavesAndPublishesSideBySidePackageAndResolvesWithEnglishFallback()
    {
        var (service, localizationService, _) = CreateServices(_tenantAId, _ownerUserId, VenueMembershipRoles.Owner);
        await service.UpdateEnabledLanguagesAsync(new UpdateSetupLanguagesRequest(["en-US", "es-US"]));

        var editorResult = await service.GetAreaTranslationEditorAsync(
            LocalizableEntityTypes.EventPackage,
            _packageAId,
            "es-US");

        editorResult.Succeeded.Should().BeTrue();
        editorResult.Value!.Direction.Should().Be("ltr");
        editorResult.Value.IsRtl.Should().BeFalse();
        editorResult.Value.Fields.Should().Contain(f => f.FieldKey == "Name" && f.EnglishValue == "Grand Ballroom");

        var saved = await service.SaveAreaTranslationAsync(new SaveSetupAreaTranslationRequest(
            EntityType: LocalizableEntityTypes.EventPackage,
            EntityId: _packageAId,
            CultureCode: "es-US",
            FieldValues: new Dictionary<string, string?>
            {
                ["Name"] = "Gran Salón",
                ["Summary"] = "Nuestro paquete exclusivo de día completo."
            },
            PublishImmediately: true));

        saved.Succeeded.Should().BeTrue();
        saved.Value!.Status.Should().Be(SetupTranslationAreaStatuses.Translated);
        saved.Value.HasPublished.Should().BeTrue();

        var overview = await service.GetOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.TotalTranslatedCount.Should().Be(1);
        overview.Value.TotalTranslationNeededCount.Should().Be(4);

        var englishPackage = new EventPackageResponse(
            Id: _packageAId,
            Slug: "grand-ballroom",
            Name: "Grand Ballroom",
            GuestTierLabel: "Up to 250 Guests",
            IncludedSpaces: ["Main Ballroom", "Bridal Suite"],
            Features: ["Full-day access", "Tables and chairs"],
            PriceDisplay: "$6,500",
            PriceCents: 650000,
            SortOrder: 1,
            IsActive: true,
            Summary: "Our signature full-day celebration package.");

        var resolved = await localizationService.ResolveEventPackageAsync(englishPackage, "es-US");
        resolved.Name.Should().Be("Gran Salón");
        resolved.GuestTierLabel.Should().Be("Up to 250 Guests"); // English fallback for blank field
    }

    [Fact]
    public async Task GetOverviewAsync_PlaceholderCopyInTranslatedLanguage_WarnsIdenticallyToEnglish()
    {
        var (service, _, _) = CreateServices(_tenantAId, _ownerUserId, VenueMembershipRoles.Owner);
        await service.UpdateEnabledLanguagesAsync(new UpdateSetupLanguagesRequest(["en-US", "es-US"]));

        var saved = await service.SaveAreaTranslationAsync(new SaveSetupAreaTranslationRequest(
            EntityType: LocalizableEntityTypes.EventPackage,
            EntityId: _packageAId,
            CultureCode: "es-US",
            FieldValues: new Dictionary<string, string?>
            {
                ["Name"] = "[placeholder] Paquete de prueba"
            },
            PublishImmediately: true));

        saved.Succeeded.Should().BeTrue();
        saved.Value!.Status.Should().Be(SetupTranslationAreaStatuses.TranslatedWithPlaceholder);

        var overview = await service.GetOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.PlaceholderCopyWarningCount.Should().BeGreaterThanOrEqualTo(1);
        overview.Value.PlaceholderWarnings.Should().Contain(w =>
            w.CultureCode == "es-US"
            && w.EntityType == LocalizableEntityTypes.EventPackage
            && w.EntityId == _packageAId);

        var pkgLang = overview.Value.Areas
            .Single(a => a.EntityId == _packageAId)
            .Languages
            .Single(l => l.CultureCode == "es-US");
        pkgLang.HasPlaceholderCopy.Should().BeTrue();
        pkgLang.Status.Should().Be(SetupTranslationAreaStatuses.TranslatedWithPlaceholder);
    }

    [Fact]
    public async Task SingleLanguageAttestation_ReadOnlyGuards_AndCrossTenantIsolation_AreEnforced()
    {
        var (ownerService, _, checklistService) = CreateServices(_tenantAId, _ownerUserId, VenueMembershipRoles.Owner);

        var attested = await ownerService.ConfirmSingleLanguageAsync(
            new ConfirmSingleLanguageRequest("Only serving English-speaking clients for launch."));
        attested.Succeeded.Should().BeTrue();
        attested.Value!.SingleLanguageConfirmed.Should().BeTrue();
        attested.Value.IsStepComplete.Should().BeTrue();

        var checklist = await checklistService.GetChecklistAsync();
        checklist.Succeeded.Should().BeTrue();
        var langStep = checklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Languages);
        langStep.Status.Should().Be(SetupStepStatuses.Complete);
        langStep.CompletionSource.Should().Be(SetupCompletionSources.ManualAttestation);

        // Cross-tenant package editor must return 404 NotFound
        await ownerService.UpdateEnabledLanguagesAsync(new UpdateSetupLanguagesRequest(["en-US", "ar"]));
        var crossTenantEditor = await ownerService.GetAreaTranslationEditorAsync(
            LocalizableEntityTypes.EventPackage,
            _packageBId,
            "ar");
        crossTenantEditor.Succeeded.Should().BeFalse();
        crossTenantEditor.StatusCode.Should().Be(404);

        // RTL language direction helper check
        LocalizationDirectionHelper.GetDirection("ar").Should().Be("rtl");
        LocalizationDirectionHelper.GetDirection("he-IL").Should().Be("rtl");
        LocalizationDirectionHelper.GetDirection("en-US").Should().Be("ltr");
        LocalizationDirectionHelper.GetDirection("es-US").Should().Be("ltr");

        // ReadOnly user receives 403 Forbidden on write actions
        var (readOnlyService, _, _) = CreateServices(_tenantAId, _readOnlyUserId, VenueMembershipRoles.ReadOnly);
        var readOnlyOverview = await readOnlyService.GetOverviewAsync();
        readOnlyOverview.Succeeded.Should().BeTrue();
        readOnlyOverview.Value!.CanEdit.Should().BeFalse();

        var readOnlyUpdate = await readOnlyService.UpdateEnabledLanguagesAsync(
            new UpdateSetupLanguagesRequest(["en-US", "es-US"]));
        readOnlyUpdate.Succeeded.Should().BeFalse();
        readOnlyUpdate.StatusCode.Should().Be(403);

        var readOnlyFlag = await readOnlyService.UpdateTranslationFlagAsync(new UpdateTranslationFlagRequest(
            LocalizableEntityTypes.EventPackage,
            _packageAId,
            "ar",
            TranslationWorkflowModes.NeedsHelp));
        readOnlyFlag.Succeeded.Should().BeFalse();
        readOnlyFlag.StatusCode.Should().Be(403);
    }

    private sealed class TenantScopedDbContextFactory(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

public sealed class Slice112SetupLanguagesUiTests : TestContext
{
    [Fact]
    public void VenueAdminSetupLanguages_RendersCountableFlagsRtlSideBySideEditorAndMultiVenueLinks()
    {
        var packageId = Guid.NewGuid();
        var overview = new SetupLanguagesOverviewDto(
            VenueName: "Alpha Hall",
            VenueSlug: "alpha-hall",
            CanEdit: true,
            IsStepComplete: true,
            CompletionSource: SetupCompletionSources.Automatic,
            SingleLanguageConfirmed: false,
            EnabledNonDefaultCount: 1,
            TotalAreaCount: 1,
            TotalTranslationNeededCount: 1,
            TotalNeedsHelpCount: 1,
            TotalOwnerTodoCount: 0,
            TotalTranslatedCount: 0,
            PlaceholderCopyWarningCount: 0,
            BlocksGoLiveOnMissingTranslations: false,
            FallbackPolicyNote: "English (en-US) fallback prevents blank sections.",
            NonBlockingPolicyNote: "Missing translations warn rather than blocking go-live.",
            SupportedLanguages:
            [
                new SetupLanguageOptionDto("en-US", "English (US)", "English", string.Empty, true, true, false, "ltr", 1, 1, 0, 0, 0),
                new SetupLanguageOptionDto("ar", "Arabic", "العربية", "ar", false, true, true, "rtl", 0, 1, 1, 1, 0)
            ],
            PlaceholderWarnings: [],
            Areas:
            [
                new SetupTranslationAreaDto(
                    EntityType: LocalizableEntityTypes.EventPackage,
                    EntityId: packageId,
                    AreaLabel: "Grand Ballroom",
                    AreaCategory: "Event Package",
                    IsSample: false,
                    EnglishHasPlaceholder: false,
                    Languages:
                    [
                        new SetupTranslationAreaLanguageDto(
                            CultureCode: "ar",
                            LanguageName: "Arabic",
                            Direction: "rtl",
                            IsRtl: true,
                            Status: SetupTranslationAreaStatuses.TranslationNeeded,
                            IsTranslationNeeded: true,
                            IsStale: false,
                            HasDraft: false,
                            HasPublished: false,
                            HasPlaceholderCopy: false,
                            WorkflowMode: TranslationWorkflowModes.NeedsHelp,
                            WorkflowNote: "Need Arabic translator",
                            UpdatedAtUtc: null,
                            PublishedAtUtc: null)
                    ])
            ]);

        var rtlEditor = new SetupTranslationEditorDto(
            EntityType: LocalizableEntityTypes.EventPackage,
            EntityId: packageId,
            AreaLabel: "Grand Ballroom",
            CultureCode: "ar",
            LanguageDisplayName: "Arabic (العربية)",
            Direction: "rtl",
            IsRtl: true,
            Status: SetupTranslationAreaStatuses.TranslationNeeded,
            IsStale: false,
            HasPublished: false,
            WorkflowMode: TranslationWorkflowModes.NeedsHelp,
            WorkflowNote: "Need Arabic translator",
            UpdatedAtUtc: null,
            PublishedAtUtc: null,
            Fields:
            [
                new SetupTranslationFieldDto(
                    FieldKey: "Name",
                    SectionLabel: "Package Details",
                    FieldLabel: "Package Name",
                    EnglishValue: "Grand Ballroom",
                    TranslatedValue: string.Empty,
                    IsMultiline: false,
                    HasEnglishPlaceholder: false,
                    HasTranslatedPlaceholder: false)
            ]);

        var service = Substitute.For<ISetupLanguagesService>();
        service.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(overview));
        service.GetAreaTranslationEditorAsync(
                LocalizableEntityTypes.EventPackage,
                packageId,
                "ar",
                Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(rtlEditor));

        Services.AddSingleton(service);

        var navManager = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        navManager.NavigateTo("https://localhost/admin/setup/languages?venue=alpha-hall");

        var cut = RenderComponent<VenueAdminSetupLanguages>();

        cut.Find("[data-testid='languages-needed-count']").TextContent.Should().Contain("1");
        cut.Find("[data-testid='languages-needs-help-count']").TextContent.Should().Contain("1");
        cut.Find("[data-testid='languages-fallback-note']").TextContent.Should().Contain("English");
        cut.Find("[data-testid='languages-back-checklist']").GetAttribute("href")
            .Should().Be("/admin/setup?venue=alpha-hall");

        cut.Find($"[data-testid='open-editor-{packageId}-ar']").Click();

        var editorPanel = cut.Find("[data-testid='languages-side-by-side-editor']");
        editorPanel.TextContent.Should().Contain("Grand Ballroom");
        cut.Find("[data-testid='translation-input-Name']").GetAttribute("dir").Should().Be("rtl");
        cut.Find("[data-testid='translation-input-Name']").GetAttribute("lang").Should().Be("ar");
    }
}
