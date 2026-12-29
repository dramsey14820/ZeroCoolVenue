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
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Features.Homepage;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice109SetupDesignServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly HomePageStyleDto DefaultStyle = new(
        VenueTitle: "Cedar Creek Estate",
        HeaderByline: "Luxury Wedding and Event Venue",
        Tagline: "Where Milestones Become Masterpieces.",
        PrimaryColor: "#093d2f",
        SecondaryColor: "#faf7f2",
        AccentColor: "#a98754",
        TextColor: "#000000",
        SurfaceWarmColor: "#f4ede3",
        ErrorColor: "#600a0a",
        HeadingFont: FontCatalog.CormorantGaramond,
        BodyFont: FontCatalog.Inter,
        ButtonShape: ButtonShapes.Pill,
        EnableAnimations: true,
        HeroOverlayOpacity: 0.45,
        TourBannerOverlayOpacity: 0.42);

    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 28, 18, 0, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private IDbContextFactory<AppDbContext> _dbContextFactory = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _managerUserId;
    private Guid _readOnlyUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice109_svc_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _connection = new SqliteConnection(connectionString);
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        _dbContextFactory = new SimpleDbContextFactory(options);

        await using var db = await _dbContextFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, fixedTime);

        _tenantAId = Guid.NewGuid();
        _tenantBId = Guid.NewGuid();
        _managerUserId = Guid.NewGuid();
        _readOnlyUserId = Guid.NewGuid();

        db.Tenants.AddRange(
            new Tenant
            {
                Id = _tenantAId,
                Name = "Cedar Creek Estate",
                Slug = "cedar-creek-estate",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
            },
            new Tenant
            {
                Id = _tenantBId,
                Name = "Other Estate",
                Slug = "other-estate",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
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

    private (SetupDesignService DesignService, SetupChecklistService ChecklistService, IHomePageService HomePageMock) CreateServices(
        Guid tenantId,
        Guid userId,
        string membershipRole,
        ISetupPresetProvider? presetProvider = null)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(true);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.UserId.Returns(userId);
        currentUser.IsAdministrator.Returns(false);

        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(userId, tenantId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                "manager@cedarcreek.com",
                "Venue Manager",
                tenantId,
                "Cedar Creek Estate",
                "cedar-creek-estate",
                membershipRole,
                string.Equals(membershipRole, VenueMembershipRoles.Owner, StringComparison.Ordinal),
                true,
                FixedUtcNow,
                FixedUtcNow));

        var currentStyle = DefaultStyle;
        var homePageService = Substitute.For<IHomePageService>();
        homePageService.GetAdminStyleAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(HomePageResult.Ok(currentStyle)));
        homePageService.UpdateAdminStyleAsync(Arg.Any<HomePageStyleDto>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                currentStyle = callInfo.ArgAt<HomePageStyleDto>(0);
                return Task.FromResult(HomePageResult.Ok(currentStyle));
            });

        var fixedTime = new FixedTimeProvider(FixedUtcNow);
        var designService = new SetupDesignService(
            _dbContextFactory,
            tenantContext,
            currentUser,
            membershipService,
            homePageService,
            presetProvider ?? new UnavailableSetupPresetProvider(),
            fixedTime,
            NullLogger<SetupDesignService>.Instance);

        var checklistService = new SetupChecklistService(
            _dbContextFactory,
            tenantContext,
            currentUser,
            membershipService,
            Options.Create(new SelfServeSetupPolicyOptions()),
            fixedTime);

        return (designService, checklistService, homePageService);
    }

    [Fact]
    public async Task UnavailablePresetProvider_DegradesCleanly_AndConfirmBlankStart_CompletesStepWithAudit()
    {
        var (designService, checklistService, _) = CreateServices(_tenantAId, _managerUserId, VenueMembershipRoles.Manager);

        var overview = await designService.GetDesignOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.PresetCatalog.IsAvailable.Should().BeFalse();
        overview.Value.PresetCatalog.UnavailableReason.Should().Contain("not available yet");
        overview.Value.IsDesignComplete.Should().BeFalse();

        var confirmResult = await designService.ConfirmBlankStartAsync(new ConfirmBlankDesignRequest("Starting clean"));
        confirmResult.Succeeded.Should().BeTrue();
        confirmResult.Value!.IsDesignComplete.Should().BeTrue();
        confirmResult.Value.BlankStartConfirmed.Should().BeTrue();
        confirmResult.Value.CompletionSource.Should().Be(SetupCompletionSources.ManualAttestation);

        var checklist = await checklistService.GetChecklistAsync();
        checklist.Succeeded.Should().BeTrue();
        var step = checklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.StartingDesign);
        step.Status.Should().Be(SetupStepStatuses.Complete);
        step.CompletionSource.Should().Be(SetupCompletionSources.ManualAttestation);

        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var audit = await db.SetupAuditEntries
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _tenantAId && a.Action == "StartingDesignBlankConfirmed");
        audit.Should().NotBeNull();
    }

    [Fact]
    public async Task ApplyPresetAsync_WhenProviderSuppliesPreset_UpdatesStyleAndCompletesStep()
    {
        var preset = new SetupPresetSummaryDto(
            Key: "warm-editorial",
            Name: "Warm Editorial",
            Description: "Soft cream canvas with editorial serif headings.",
            Category: "Editorial",
            PreviewImageUrl: null,
            PrimaryColor: "#3b4a3e",
            SecondaryColor: "#faf6f0",
            AccentColor: "#b89552",
            HeadingFont: FontCatalog.PlayfairDisplay,
            BodyFont: FontCatalog.PlusJakartaSans);

        var presetProvider = Substitute.For<ISetupPresetProvider>();
        presetProvider.GetAvailablePresetsAsync(Arg.Any<CancellationToken>())
            .Returns(new SetupPresetCatalogDto(true, null, [preset]));
        presetProvider.GetPresetByKeyAsync("warm-editorial", Arg.Any<CancellationToken>())
            .Returns(preset);

        var (designService, _, homePageMock) = CreateServices(
            _tenantAId,
            _managerUserId,
            VenueMembershipRoles.Manager,
            presetProvider);

        var applyResult = await designService.ApplyPresetAsync(new ApplySetupPresetRequest("warm-editorial"));
        applyResult.Succeeded.Should().BeTrue();
        applyResult.Value!.IsDesignComplete.Should().BeTrue();
        applyResult.Value.SelectedPresetKey.Should().Be("warm-editorial");
        applyResult.Value.CurrentStyle.PrimaryColor.Should().Be("#3b4a3e");
        applyResult.Value.CurrentStyle.HeadingFont.Should().Be(FontCatalog.PlayfairDisplay);

        await homePageMock.Received(1).UpdateAdminStyleAsync(
            Arg.Is<HomePageStyleDto>(s => s.PrimaryColor == "#3b4a3e" && s.HeadingFont == FontCatalog.PlayfairDisplay),
            Arg.Any<CancellationToken>());

        var missingResult = await designService.ApplyPresetAsync(new ApplySetupPresetRequest("does-not-exist"));
        missingResult.Succeeded.Should().BeFalse();
        missingResult.StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task SaveQuickBrandStyleAsync_ValidatesHexColors_AndPersistsValidStyle()
    {
        var (designService, _, homePageMock) = CreateServices(_tenantAId, _managerUserId, VenueMembershipRoles.Manager);

        var invalidResult = await designService.SaveQuickBrandStyleAsync(new UpdateSetupBrandStyleRequest(
            PrimaryColor: "#zzzzzz",
            SecondaryColor: "#f7f4ef",
            AccentColor: "#c5a365",
            HeadingFont: FontCatalog.CormorantGaramond,
            BodyFont: FontCatalog.Inter,
            ButtonShape: ButtonShapes.Pill));

        invalidResult.Succeeded.Should().BeFalse();
        invalidResult.StatusCode.Should().Be(400);

        var validResult = await designService.SaveQuickBrandStyleAsync(new UpdateSetupBrandStyleRequest(
            PrimaryColor: "#2e4036",
            SecondaryColor: "#f7f4ef",
            AccentColor: "#c5a365",
            HeadingFont: FontCatalog.Lora,
            BodyFont: FontCatalog.DmSans,
            ButtonShape: ButtonShapes.Rounded));

        validResult.Succeeded.Should().BeTrue();
        validResult.Value!.IsDesignComplete.Should().BeTrue();
        validResult.Value.CurrentStyle.PrimaryColor.Should().Be("#2e4036");
        validResult.Value.CurrentStyle.ButtonShape.Should().Be(ButtonShapes.Rounded);

        await homePageMock.Received(1).UpdateAdminStyleAsync(
            Arg.Is<HomePageStyleDto>(s => s.PrimaryColor == "#2e4036" && s.ButtonShape == ButtonShapes.Rounded),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetDesignOverviewAsync_CountsUnifiedPlaceholders_AndIsolatesTenants()
    {
        await using (var db = await _dbContextFactory.CreateDbContextAsync())
        {
            db.GalleryMedia.AddRange(
                new GalleryMedia
                {
                    Id = Guid.NewGuid(),
                    TenantId = _tenantAId,
                    Title = "Sample Hero",
                    Category = "Venue",
                    MediaType = MediaTypes.Image,
                    StorageProvider = MediaStorageProviders.LocalDisk,
                    StorageKey = "tenants/a/sample-hero.jpg",
                    PublicUrl = "/uploads/a/sample-hero.jpg",
                    AltText = "Sample hero",
                    MediaSlot = SetupMediaSlots.Hero,
                    IsPublished = true,
                    IsSample = true,
                    StockConfirmedAtUtc = null,
                    CreatedAtUtc = FixedUtcNow
                },
                new GalleryMedia
                {
                    Id = Guid.NewGuid(),
                    TenantId = _tenantBId,
                    Title = "Tenant B Sample",
                    Category = "Venue",
                    MediaType = MediaTypes.Image,
                    StorageProvider = MediaStorageProviders.LocalDisk,
                    StorageKey = "tenants/b/sample-hero.jpg",
                    PublicUrl = "/uploads/b/sample-hero.jpg",
                    AltText = "Other sample",
                    MediaSlot = SetupMediaSlots.Hero,
                    IsPublished = true,
                    IsSample = true,
                    StockConfirmedAtUtc = null,
                    CreatedAtUtc = FixedUtcNow
                });

            db.EventPackages.Add(new EventPackage
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantAId,
                Slug = "sample-pkg",
                Name = "Sample Package",
                GuestTierLabel = "Up to 150",
                PriceDisplay = "$3,500",
                IsActive = false,
                IsSample = true,
                IsDraft = false
            });

            db.VenueAddOns.Add(new VenueAddOn
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantAId,
                Name = "Draft Linens",
                Description = "Placeholder linens",
                PricingModel = VendorPricingModels.Flat,
                UnitPriceCents = 25000,
                IsSample = false,
                IsDraft = true,
                IsActive = false,
                CreatedAtUtc = FixedUtcNow,
                UpdatedAtUtc = FixedUtcNow
            });

            await db.SaveChangesAsync();
        }

        var (designService, _, _) = CreateServices(_tenantAId, _managerUserId, VenueMembershipRoles.Manager);
        var result = await designService.GetDesignOverviewAsync();

        result.Succeeded.Should().BeTrue();
        result.Value!.Placeholders.UnconfirmedSamplePhotoCount.Should().Be(1);
        result.Value.Placeholders.SampleOrDraftPackageCount.Should().Be(1);
        result.Value.Placeholders.SampleOrDraftAddOnCount.Should().Be(1);
        result.Value.Placeholders.TotalPlaceholderCount.Should().Be(3);
        result.Value.Placeholders.Warnings.Should().HaveCount(3);
    }

    [Fact]
    public async Task ReadOnlyMember_CanViewOverview_ButMutationsReturn403Forbidden()
    {
        var (designService, _, _) = CreateServices(_tenantAId, _readOnlyUserId, VenueMembershipRoles.ReadOnly);

        var overview = await designService.GetDesignOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.CanEdit.Should().BeFalse();

        var blankResult = await designService.ConfirmBlankStartAsync();
        blankResult.Succeeded.Should().BeFalse();
        blankResult.StatusCode.Should().Be(403);

        var styleResult = await designService.SaveQuickBrandStyleAsync(new UpdateSetupBrandStyleRequest(
            "#2e4036",
            "#f7f4ef",
            "#c5a365",
            FontCatalog.CormorantGaramond,
            FontCatalog.Inter,
            ButtonShapes.Pill));
        styleResult.Succeeded.Should().BeFalse();
        styleResult.StatusCode.Should().Be(403);
    }

    private sealed class SimpleDbContextFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext()
        {
            var tenantContext = Substitute.For<ITenantContext>();
            return new AppDbContext(options, tenantContext);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

public sealed class Slice109SetupDesignUiTests : TestContext
{
    private static readonly HomePageStyleDto DefaultStyle = new(
        VenueTitle: "Cedar Creek Estate",
        HeaderByline: "Luxury Wedding and Event Venue",
        Tagline: "Where Milestones Become Masterpieces.",
        PrimaryColor: "#093d2f",
        SecondaryColor: "#faf7f2",
        AccentColor: "#a98754",
        TextColor: "#000000",
        SurfaceWarmColor: "#f4ede3",
        ErrorColor: "#600a0a",
        HeadingFont: FontCatalog.CormorantGaramond,
        BodyFont: FontCatalog.Inter,
        ButtonShape: ButtonShapes.Pill,
        EnableAnimations: true,
        HeroOverlayOpacity: 0.45,
        TourBannerOverlayOpacity: 0.42);

    [Fact]
    public void VenueAdminSetupDesign_WhenPresetsUnavailable_ShowsUnavailableNoticeAndPlaceholders()
    {
        var service = Substitute.For<ISetupDesignService>();
        service.GetDesignOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new SetupDesignOverviewDto(
                VenueName: "Cedar Creek Estate",
                CanEdit: true,
                IsDesignComplete: false,
                CompletionSource: null,
                SelectedPresetKey: null,
                BlankStartConfirmed: false,
                CompletedAtUtc: null,
                PresetCatalog: new SetupPresetCatalogDto(
                    IsAvailable: false,
                    UnavailableReason: UnavailableSetupPresetProvider.DefaultUnavailableMessage,
                    Presets: []),
                CurrentStyle: DefaultStyle,
                Placeholders: new SetupPlaceholderSummaryDto(
                    UnconfirmedSamplePhotoCount: 1,
                    SampleOrDraftPackageCount: 1,
                    SampleOrDraftAddOnCount: 0,
                    TotalPlaceholderCount: 2,
                    Warnings:
                    [
                        "1 unconfirmed sample photo still need replacement or stock confirmation.",
                        "1 sample or draft event package cannot be booked until published as real packages."
                    ]))));

        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminSetupDesign>();

        cut.Find("[data-testid='setup-presets-unavailable']").TextContent.Should().Contain("Starter preset gallery coming soon");
        cut.Find("[data-testid='confirm-blank-start-btn']").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid='placeholder-warnings-list']").TextContent.Should().Contain("unconfirmed sample photo");
    }

    [Fact]
    public void VenueAdminSetupDesign_WhenReadOnlyAndPresetsAvailable_RendersPresetCardsDisabled()
    {
        var service = Substitute.For<ISetupDesignService>();
        service.GetDesignOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new SetupDesignOverviewDto(
                VenueName: "Cedar Creek Estate",
                CanEdit: false,
                IsDesignComplete: true,
                CompletionSource: SetupCompletionSources.Automatic,
                SelectedPresetKey: "warm-editorial",
                BlankStartConfirmed: false,
                CompletedAtUtc: DateTimeOffset.UtcNow,
                PresetCatalog: new SetupPresetCatalogDto(
                    IsAvailable: true,
                    UnavailableReason: null,
                    Presets:
                    [
                        new SetupPresetSummaryDto(
                            "warm-editorial",
                            "Warm Editorial",
                            "Soft cream editorial layout.",
                            "Editorial",
                            null,
                            "#3b4a3e",
                            "#faf6f0",
                            "#b89552",
                            FontCatalog.PlayfairDisplay,
                            FontCatalog.Inter)
                    ]),
                CurrentStyle: DefaultStyle,
                Placeholders: new SetupPlaceholderSummaryDto(0, 0, 0, 0, []))));

        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminSetupDesign>();

        cut.Find("[data-testid='setup-design-readonly-notice']").TextContent.Should().Contain("read-only access");
        cut.Find("[data-testid='preset-card-warm-editorial']").TextContent.Should().Contain("Warm Editorial");
        cut.Find("[data-testid='apply-preset-btn-warm-editorial']").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='save-brand-style-btn']").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='placeholder-summary-clean']").TextContent.Should().Contain("No unconfirmed sample");
    }
}
