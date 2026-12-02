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
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Infrastructure.Persistence;

public sealed class DbContextConcurrencyTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";

    private string _dbFilePath = null!;
    private string _connectionString = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

    public async Task InitializeAsync()
    {
        _dbFilePath = Path.Combine(Path.GetTempPath(), $"zerocoolvenue-concurrency-{Guid.NewGuid():N}.db");
        _connectionString = $"DataSource={_dbFilePath}";

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connectionString));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            MaxAdminSeats = 3,
            TimeZoneId = "America/Chicago",
            ContactPhone = "(405) 555-0199",
            ContactEmail = "events@grandviewmanor.com",
            AddressLine = "100 Grandview Blvd",
            CityStateZip = "Edmond, OK 73034",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Historic Charm for Modern Events",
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
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = _grandviewTenantId,
                    HostName = "grandviewmanor.com",
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });

        db.GalleryMedia.Add(new GalleryMedia
        {
            Id = Guid.NewGuid(),
            TenantId = _grandviewTenantId,
            Title = "Grandview Courtyard",
            Category = "Spaces",
            MediaType = "Image",
            StorageProvider = MediaStorageProviders.LocalDisk,
            StorageKey = "tenants/grandview-manor/gallery/courtyard.jpg",
            PublicUrl = "/uploads/tenants/grandview-manor/gallery/courtyard.jpg",
            AltText = "Grandview Courtyard",
            SortOrder = 1,
            IsPublished = true,
            CreatedAtUtc = timeProvider.GetUtcNow()
        });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbFilePath))
        {
            File.Delete(_dbFilePath);
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task BlazorServices_WhenInvokedConcurrentlyInSingleScope_SucceedWithoutDbContextCollision()
    {
        // Arrange
        using var scope = _factory.Services.CreateScope();
        var resolver = scope.ServiceProvider.GetRequiredService<ITenantResolver>();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var resolved = await resolver.ResolveByHostAsync(OasisHost, CancellationToken.None);
        resolved.Should().NotBeNull();
        tenantContext.SetTenant(resolved!);

        var homePageService = scope.ServiceProvider.GetRequiredService<IHomePageService>();
        var storefrontService = scope.ServiceProvider.GetRequiredService<IStorefrontCatalogService>();
        var galleryService = scope.ServiceProvider.GetRequiredService<IGalleryMediaService>();

        // Act
        var homeTask1 = homePageService.GetPublicHomePageAsync(CancellationToken.None);
        var homeTask2 = homePageService.GetPublicHomePageAsync(CancellationToken.None);
        var snapshotTask = storefrontService.GetStorefrontSnapshotAsync(CancellationToken.None);
        var galleryTask = galleryService.GetPublishedGalleryAsync(cancellationToken: CancellationToken.None);

        await Task.WhenAll(homeTask1, homeTask2, snapshotTask, galleryTask);

        // Assert
        var home1 = await homeTask1;
        var home2 = await homeTask2;
        var snapshot = await snapshotTask;
        var gallery = await galleryTask;

        home1.Succeeded.Should().BeTrue();
        home1.StatusCode.Should().Be(200);
        home2.Succeeded.Should().BeTrue();
        home2.StatusCode.Should().Be(200);
        snapshot.Succeeded.Should().BeTrue();
        snapshot.StatusCode.Should().Be(200);
        gallery.Succeeded.Should().BeTrue();
        gallery.StatusCode.Should().Be(200);
    }

    [Fact]
    public async Task ScopedAppDbContextFactory_WhenCreatingMultipleContexts_EnforcesTenantIsolationAndDistinctInstances()
    {
        // Arrange
        using var scope = _factory.Services.CreateScope();
        var resolver = scope.ServiceProvider.GetRequiredService<ITenantResolver>();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var resolved = await resolver.ResolveByHostAsync(OasisHost, CancellationToken.None);
        resolved.Should().NotBeNull();
        tenantContext.SetTenant(resolved!);

        var dbContextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        dbContextFactory.Should().BeOfType<ScopedAppDbContextFactory>();

        // Act
        await using var ctx1 = await dbContextFactory.CreateDbContextAsync(CancellationToken.None);
        await using var ctx2 = await dbContextFactory.CreateDbContextAsync(CancellationToken.None);

        var mediaTask1 = ctx1.GalleryMedia.AsNoTracking().ToListAsync(CancellationToken.None);
        var mediaTask2 = ctx2.GalleryMedia.AsNoTracking().ToListAsync(CancellationToken.None);
        await Task.WhenAll(mediaTask1, mediaTask2);

        // Assert
        ctx1.Should().NotBeSameAs(ctx2);
        var list1 = await mediaTask1;
        var list2 = await mediaTask2;
        list1.Should().NotBeEmpty().And.OnlyContain(m => m.TenantId == _oasisTenantId);
        list2.Should().NotBeEmpty().And.OnlyContain(m => m.TenantId == _oasisTenantId);
        list1.Should().NotContain(m => m.TenantId == _grandviewTenantId);
    }

    [Fact]
    public async Task StorefrontHomePage_WhenRenderedViaSsr_SucceedsWithoutConcurrentDbContextError()
    {
        // Arrange
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = OasisHost;

        // Act
        using var response = await client.SendAsync(request, CancellationToken.None);
        var html = await response.Content.ReadAsStringAsync(CancellationToken.None);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("site-header");
        html.Should().Contain("Oasis Grand Hall");
        html.Should().Contain("home-hero");
    }
}
