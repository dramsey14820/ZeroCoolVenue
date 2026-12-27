using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class Slice93SuperAdminDirectoryUiTests : TestContext
{
    private static readonly DateTimeOffset SampleUtc = new(2026, 12, 26, 19, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SuperAdminLanguages_WhenManageUiStringsClicked_RendersSectionIdAndInvokesScrollHelper()
    {
        // Arrange
        var enId = Guid.NewGuid();
        var esId = Guid.NewGuid();
        IReadOnlyList<PlatformLanguageSummaryDto> languages =
        [
            new(enId, "en-US", null, "English (US)", "English", string.Empty, true, true, 0, 0, 0, SampleUtc),
            new(esId, "es-US", null, "Spanish (US)", "Español", "es", false, true, 1, 2, 1, SampleUtc)
        ];

        IReadOnlyList<UiStringEntryDto> entries =
        [
            new(UiStringKeys.FooterContactUs, "footer", "Contact Us", null, null, "Contáctanos", "es-US")
        ];

        var languageService = Substitute.For<IPlatformLanguageService>();
        languageService.GetLanguagesAsync(Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(languages));

        var uiLocalizer = Substitute.For<IUiStringLocalizer>();
        uiLocalizer.GetUiStringsForCultureAsync("es-US", Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(entries));

        JSInterop.SetupVoid("zeroCoolScrollToElement", "salang-strings-section");

        Services.AddSingleton(languageService);
        Services.AddSingleton(uiLocalizer);

        // Act
        var cut = RenderComponent<SuperAdminLanguages>();
        cut.Find("[data-testid='salang-strings-btn-es-US']").Click();

        // Assert
        var section = cut.Find("#salang-strings-section");
        section.GetAttribute("data-testid").Should().Be("salang-strings-panel");
        JSInterop.VerifyInvoke("zeroCoolScrollToElement", 1);
    }

    [Fact]
    public void SuperAdminDashboard_RendersAllFiveMetricCardsAsClickableDirectoryLinks()
    {
        // Arrange
        var platformAdminService = Substitute.For<IPlatformAdminService>();
        platformAdminService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(new PlatformOverviewResponse(
                TotalTenants: 3,
                ActiveTenants: 2,
                SuspendedTenants: 1,
                TotalVenueAdmins: 5,
                TotalVenueCustomers: 12,
                Tenants: []));

        Services.AddSingleton(platformAdminService);

        // Act
        var cut = RenderComponent<SuperAdminDashboard>();

        // Assert
        var links = cut.FindAll("a.metric-card--link");
        links.Should().HaveCount(5);
        links.Select(a => a.GetAttribute("href")).Should().ContainInOrder(
            "/superadmin/directory/tenants",
            "/superadmin/directory/active-tenants",
            "/superadmin/directory/suspended-tenants",
            "/superadmin/directory/venue-admins",
            "/superadmin/directory/venue-customers");
    }

    [Fact]
    public void SuperAdminDirectory_WhenVenueAdminRecordClicked_DisplaysVenueAdminDetailPanel()
    {
        // Arrange
        var adminId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var directoryService = Substitute.For<IPlatformDirectoryService>();
        var platformAdminService = Substitute.For<IPlatformAdminService>();

        directoryService.GetVenueAdminsAsync(Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<PlatformVenueAdminSummaryDto>>(
            [
                new(adminId, "Alex Morgan", "alex@oasisgrandhall.com", true, SampleUtc, 1, "Oasis Grand Hall")
            ]));

        directoryService.GetVenueAdminByIdAsync(adminId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(new PlatformVenueAdminDetailDto(
                UserId: adminId,
                FullName: "Alex Morgan",
                Email: "alex@oasisgrandhall.com",
                PhoneNumber: "+14055550100",
                IsActive: true,
                CreatedAtUtc: SampleUtc,
                Memberships:
                [
                    new(tenantId, "Oasis Grand Hall", "oasis-grand-hall", VenueMembershipRoles.Owner, true, true)
                ])));

        Services.AddSingleton(directoryService);
        Services.AddSingleton(platformAdminService);

        // Act
        var cut = RenderComponent<SuperAdminDirectory>(p => p
            .Add(c => c.Category, PlatformDirectoryCategories.VenueAdmins));

        cut.Find($"[data-testid='dir-view-{adminId}']").Click();

        // Assert
        var detail = cut.Find("[data-testid='directory-detail-panel']");
        detail.TextContent.Should().Contain("Alex Morgan");
        detail.TextContent.Should().Contain("alex@oasisgrandhall.com");
        detail.TextContent.Should().Contain("+14055550100");
        detail.TextContent.Should().Contain("Oasis Grand Hall");
        detail.TextContent.Should().Contain(VenueMembershipRoles.Owner);
    }

    [Fact]
    public void SuperAdminDirectory_WhenVenueCustomerRecordClicked_DisplaysVenueCustomerDetailPanel()
    {
        // Arrange
        var customerId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var directoryService = Substitute.For<IPlatformDirectoryService>();
        var platformAdminService = Substitute.For<IPlatformAdminService>();

        directoryService.GetVenueCustomersAsync(Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<PlatformVenueCustomerSummaryDto>>(
            [
                new(customerId, "Jordan Taylor", "jordan@example.com", tenantId, "Oasis Grand Hall", "oasis-grand-hall", true, SampleUtc, 2, 1)
            ]));

        directoryService.GetVenueCustomerByIdAsync(customerId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(new PlatformVenueCustomerDetailDto(
                UserId: customerId,
                FullName: "Jordan Taylor",
                Email: "jordan@example.com",
                PhoneNumber: "+14055550199",
                TenantId: tenantId,
                TenantName: "Oasis Grand Hall",
                TenantSlug: "oasis-grand-hall",
                IsActive: true,
                CreatedAtUtc: SampleUtc,
                LeadCount: 3,
                TourCount: 2,
                ReservationCount: 1,
                PaymentCount: 1,
                TotalPaidCents: 50000)));

        Services.AddSingleton(directoryService);
        Services.AddSingleton(platformAdminService);

        // Act
        var cut = RenderComponent<SuperAdminDirectory>(p => p
            .Add(c => c.Category, PlatformDirectoryCategories.VenueCustomers));

        cut.Find($"[data-testid='dir-view-{customerId}']").Click();

        // Assert
        var detail = cut.Find("[data-testid='directory-detail-panel']");
        detail.TextContent.Should().Contain("Jordan Taylor");
        detail.TextContent.Should().Contain("jordan@example.com");
        detail.TextContent.Should().Contain("Oasis Grand Hall");
        detail.TextContent.Should().Contain("$500.00");
    }
}

public sealed class Slice93SuperAdminDirectoryIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "www.zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _suspendedTenantId;
    private Guid _venueAdminId;
    private Guid _venueCustomerId;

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

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        _suspendedTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _suspendedTenantId,
            Name = "Suspended Pavilion",
            Slug = "suspended-pavilion",
            IsActive = false,
            MaxAdminSeats = 3,
            TimeZoneId = "America/Chicago",
            ContactEmail = "info@suspendedpavilion.com",
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: "Paused Venue",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                HeadingFont: "\"Cormorant Garamond\", Georgia, serif",
                BodyFont: "\"Inter\", \"Segoe UI\", sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 11, 19, 60, 48)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(50000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = _suspendedTenantId,
                    HostName = "suspended.zerocoolvenue.com",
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
            email: "owner@zerocoolvenue.com",
            password: TestPassword,
            fullName: "Platform Owner",
            role: AppRoles.Administrator,
            tenantId: null,
            isActive: true,
            cancellationToken: CancellationToken.None);

        var adminUser = await IdentitySeeder.EnsureUserAsync(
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
        _venueAdminId = adminUser.Id;

        var customerUser = await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "customer@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Customer",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
        _venueCustomerId = customerUser.Id;

        await VenueMembershipBackfiller.BackfillFromLegacyUsersAsync(db, timeProvider, CancellationToken.None);
    }

    [Fact]
    public async Task DirectoryEndpoints_EnforceAdministratorAuthorization_AndReturnFilteredTablesAndDetails()
    {
        // Anonymous user on platform root -> 401
        using var anonClient = CreateClientForHost(PlatformHost);
        var anonResp = await anonClient.GetAsync("/api/superadmin/directory/venue-admins");
        anonResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // VenueAdmin on tenant host -> 404 (superadmin blocked on tenant host) or 403
        using var venueAdminClient = CreateClientForHost(OasisHost);
        var loginVenueAdmin = await venueAdminClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("admin@oasisgrandhall.com", TestPassword));
        loginVenueAdmin.StatusCode.Should().Be(HttpStatusCode.OK);
        var venueAdminResp = await venueAdminClient.GetAsync("/api/superadmin/directory/venue-admins");
        venueAdminResp.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        // Platform Administrator on platform root -> 200 OK
        using var adminClient = CreateClientForHost(PlatformHost);
        var loginAdmin = await adminClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("owner@zerocoolvenue.com", TestPassword));
        loginAdmin.StatusCode.Should().Be(HttpStatusCode.OK);

        var allTenants = await adminClient.GetFromJsonAsync<List<TenantSummaryResponse>>("/api/superadmin/directory/tenants?status=all");
        allTenants.Should().NotBeNull();
        allTenants!.Should().HaveCount(2);

        var activeTenants = await adminClient.GetFromJsonAsync<List<TenantSummaryResponse>>("/api/superadmin/directory/tenants?status=active");
        activeTenants.Should().NotBeNull();
        activeTenants!.Should().ContainSingle(t => t.Id == _oasisTenantId);

        var suspendedTenants = await adminClient.GetFromJsonAsync<List<TenantSummaryResponse>>("/api/superadmin/directory/tenants?status=suspended");
        suspendedTenants.Should().NotBeNull();
        suspendedTenants!.Should().ContainSingle(t => t.Id == _suspendedTenantId);

        var venueAdmins = await adminClient.GetFromJsonAsync<List<PlatformVenueAdminSummaryDto>>("/api/superadmin/directory/venue-admins");
        venueAdmins.Should().NotBeNull();
        venueAdmins!.Should().ContainSingle(a => a.UserId == _venueAdminId && a.Email == "admin@oasisgrandhall.com");

        var adminDetail = await adminClient.GetFromJsonAsync<PlatformVenueAdminDetailDto>($"/api/superadmin/directory/venue-admins/{_venueAdminId}");
        adminDetail.Should().NotBeNull();
        adminDetail!.FullName.Should().Be("Oasis Admin");
        adminDetail.Memberships.Should().ContainSingle(m => m.TenantId == _oasisTenantId);

        var venueCustomers = await adminClient.GetFromJsonAsync<List<PlatformVenueCustomerSummaryDto>>("/api/superadmin/directory/venue-customers");
        venueCustomers.Should().NotBeNull();
        venueCustomers!.Should().ContainSingle(c => c.UserId == _venueCustomerId && c.TenantId == _oasisTenantId);

        var customerDetail = await adminClient.GetFromJsonAsync<PlatformVenueCustomerDetailDto>($"/api/superadmin/directory/venue-customers/{_venueCustomerId}");
        customerDetail.Should().NotBeNull();
        customerDetail!.FullName.Should().Be("Oasis Customer");
        customerDetail.TenantId.Should().Be(_oasisTenantId);
    }

    private HttpClient CreateClientForHost(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri($"https://{host}")
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();
}
