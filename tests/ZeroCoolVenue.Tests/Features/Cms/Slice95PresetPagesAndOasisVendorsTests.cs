using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Cms;

public sealed class Slice95PresetPagesUiTests : TestContext
{
    private static readonly DateTimeOffset SampleUtc = new(2026, 12, 27, 19, 0, 0, TimeSpan.Zero);

    [Fact]
    public void VenueAdminPages_PresetPicker_DisablesExistingSlugs_AndCreatesSelectedPresetsAsDrafts()
    {
        // Arrange
        var cmsService = Substitute.For<ICmsService>();
        IReadOnlyList<CmsPageSummaryResponse> initialPages =
        [
            new(Guid.NewGuid(), "about", "About", "About us", true, true, true, CmsPageStatuses.Published, false, 1, SampleUtc, SampleUtc),
            new(Guid.NewGuid(), "rehearsal-dinners", "Rehearsal Dinners", "Existing", false, true, true, CmsPageStatuses.Draft, true, 10, SampleUtc, null)
        ];

        cmsService.GetAdminPagesAsync(Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok(initialPages));

        cmsService.CreatePageAsync(Arg.Any<CreateCmsPageRequest>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var req = ci.Arg<CreateCmsPageRequest>();
                return CmsResult.Ok(new CmsPageDetailResponse(
                    Id: Guid.NewGuid(),
                    Slug: req.Slug,
                    Title: req.Title,
                    MetaDescription: req.MetaDescription,
                    IsBuiltIn: false,
                    IsEnabled: req.IsEnabled,
                    IncludeInSitemap: req.IncludeInSitemap,
                    Status: CmsPageStatuses.Draft,
                    HasUnpublishedChanges: true,
                    SortOrder: req.SortOrder,
                    DraftBlocks: req.Blocks ?? [],
                    PublishedBlocks: null,
                    CreatedAtUtc: SampleUtc,
                    UpdatedAtUtc: SampleUtc,
                    PublishedAtUtc: null), 201);
            });

        Services.AddSingleton(cmsService);

        // Act: open preset library panel
        var cut = RenderComponent<VenueAdminPages>();
        cut.Find("[data-testid='open-preset-pages-btn']").Click();

        // Assert: panel visible and existing slug disabled
        cut.Find("[data-testid='preset-pages-panel']").Should().NotBeNull();
        cut.Find("[data-testid='preset-checkbox-rehearsal-dinners']").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='preset-exists-rehearsal-dinners']").TextContent.Should().Contain("Already Added");

        // Act: select two available presets and submit
        cut.Find("[data-testid='preset-checkbox-corporate-events']").Change(true);
        cut.Find("[data-testid='preset-checkbox-preferred-vendors']").Change(true);
        cut.Find("[data-testid='create-selected-presets-btn']").Click();

        // Assert: CreatePageAsync called for each selected preset with structured blocks
        cmsService.Received(1).CreatePageAsync(
            Arg.Is<CreateCmsPageRequest>(r =>
                r.Slug == "corporate-events"
                && r.Blocks != null
                && r.Blocks.Count >= 2),
            Arg.Any<CancellationToken>());

        cmsService.Received(1).CreatePageAsync(
            Arg.Is<CreateCmsPageRequest>(r =>
                r.Slug == "preferred-vendors"
                && r.Blocks != null
                && r.Blocks.Count >= 2),
            Arg.Any<CancellationToken>());

        cut.Find("[data-testid='pages-status-banner']").TextContent
            .Should().Contain("Created 2 preset page(s)");
        cut.FindAll("[data-testid='cms-page-row']").Should().HaveCount(4);
    }

    [Fact]
    public void CmsPresetPageCatalog_HasUniqueValidSlugsAndStructuredBlocks()
    {
        CmsPresetPageCatalog.All.Should().HaveCountGreaterThanOrEqualTo(6);
        CmsPresetPageCatalog.All.Select(p => p.Slug).Should().OnlyHaveUniqueItems();

        foreach (var preset in CmsPresetPageCatalog.All)
        {
            preset.Title.Should().NotBeNullOrWhiteSpace();
            preset.Blocks.Should().NotBeEmpty();
            preset.Blocks.Should().OnlyContain(b => CmsBlockTypes.All.Contains(b.Type));
        }
    }
}

public sealed class Slice95OasisExampleVendorsTests : IAsyncLifetime, IAsyncDisposable
{
    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        await using var db = new AppDbContext(_dbOptions, new TenantContext());
        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, TimeProvider.System, CancellationToken.None);
    }

    [Fact]
    public async Task SeedExampleVendorsAsync_SeedsSixApprovedOasisVendorsAndOfferingsIdempotently()
    {
        await using (var db = new AppDbContext(_dbOptions, new TenantContext()))
        {
            await OasisGrandHallSeeder.SeedExampleVendorsAsync(db, TimeProvider.System, CancellationToken.None);
            await OasisGrandHallSeeder.SeedExampleVendorsAsync(db, TimeProvider.System, CancellationToken.None);
        }

        await using var verifyDb = new AppDbContext(_dbOptions, new TenantContext());
        var oasisId = await verifyDb.Tenants
            .AsNoTracking()
            .Where(t => t.Slug == OasisGrandHallSeeder.OasisSlug)
            .Select(t => t.Id)
            .SingleAsync();

        var vendors = await verifyDb.VenueVendors
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .Include(v => v.Offerings)
            .Where(v => v.TenantId == oasisId)
            .ToListAsync();

        vendors.Should().HaveCount(6);
        vendors.Should().OnlyContain(v =>
            v.ApprovalStatus == VenueVendorApprovalStatuses.Approved
            && v.IsVisibleOnStorefront
            && v.ManagedByVenue);

        var names = vendors.Select(v => v.VendorAccount!.BusinessName).ToList();
        names.Should().Contain("Prairie Rose Catering Co.");
        names.Should().Contain("Sol y Maiz Elotes Bar");
        names.Should().Contain("Crown & Pour Mobile Bar");
        names.Should().Contain("Red River Event Security");
        names.Should().Contain("Pearl & Petal Boba Bar");
        names.Should().Contain("Bramble & Bloom Florals & Decor");

        vendors.Should().OnlyContain(v => v.Offerings.Count >= 2);
        vendors.SelectMany(v => v.Offerings)
            .Should().OnlyContain(o => o.IsActive && o.IsVisibleOnStorefront && o.UnitPriceCents > 0);
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();
}
