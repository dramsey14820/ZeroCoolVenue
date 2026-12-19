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
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class PlatformAdminEndpointsTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "www.zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandview.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;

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

        _grandviewTenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = _grandviewTenantId,
            Name = "Grandview Manor",
            Slug = "grandview-manor",
            IsActive = true,
            MaxAdminSeats = 4,
            TimeZoneId = "America/Chicago",
            ContactEmail = "events@grandviewmanor.com",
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
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = _grandviewTenantId,
                    HostName = GrandviewHost,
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

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            email: "admin@grandviewmanor.com",
            password: TestPassword,
            fullName: "Grandview Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _grandviewTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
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
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task ProvisionTenant_ValidRequest_CreatesTenantDefaultConfigAndInitialVenueAdmin()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);

        var provisionRequest = new ProvisionTenantRequest(
            Name: "Starlight Pavilion",
            Slug: "starlight-pavilion",
            PrimaryHostName: "starlight.zerocoolvenue.com",
            TimeZoneId: "America/Chicago",
            MaxAdminSeats: 3,
            InitialAdminFullName: "Sam Starlight",
            InitialAdminEmail: "sam@starlightpavilion.com",
            InitialAdminPassword: TestPassword,
            ContactPhone: "(405) 555-0199",
            ContactEmail: "hello@starlightpavilion.com",
            AddressLine: "100 Starlight Way",
            CityStateZip: "Oklahoma City, OK 73102");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/superadmin/tenants")
        {
            Content = JsonContent.Create(provisionRequest)
        };
        request.Headers.Host = PlatformHost;
        request.Headers.Add("Cookie", adminCookie);

        // Act
        var response = await client.SendAsync(request);
        var created = await response.Content.ReadFromJsonAsync<TenantDetailResponse>();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        created.Should().NotBeNull();
        created!.Name.Should().Be("Starlight Pavilion");
        created.Slug.Should().Be("starlight-pavilion");
        created.IsActive.Should().BeTrue();
        created.MaxAdminSeats.Should().Be(3);
        created.UsedAdminSeats.Should().Be(1);
        created.Domains.Should().ContainSingle(d => d.HostName == "starlight.zerocoolvenue.com" && d.IsPrimary);

        using var storefrontRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        storefrontRequest.Headers.Host = "starlight.zerocoolvenue.com";
        var storefrontResponse = await client.SendAsync(storefrontRequest);
        var storefrontHtml = await storefrontResponse.Content.ReadAsStringAsync();

        storefrontResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        storefrontHtml.Should().Contain("Starlight Pavilion");

        using var venueAdminLogin = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest("sam@starlightpavilion.com", TestPassword))
        };
        venueAdminLogin.Headers.Host = "starlight.zerocoolvenue.com";
        var venueAdminLoginResponse = await client.SendAsync(venueAdminLogin);
        var venueAdminUser = await venueAdminLoginResponse.Content.ReadFromJsonAsync<AuthUserResponse>();

        venueAdminLoginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        venueAdminUser.Should().NotBeNull();
        venueAdminUser!.TenantId.Should().Be(created.Id);
        venueAdminUser.Roles.Should().Contain(AppRoles.VenueAdmin);
    }

    [Fact]
    public async Task ProvisionTenant_DuplicateSlugHostOrEmail_Returns409AndCreatesNoPartialRecords()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);

        var duplicateRequests = new[]
        {
            new ProvisionTenantRequest("Dup Slug", "oasis-grand-hall", "dupslug.zerocoolvenue.com", "America/Chicago", 3, "Admin One", "dupslug@example.com", TestPassword),
            new ProvisionTenantRequest("Dup Host", "dup-host-venue", OasisHost, "America/Chicago", 3, "Admin Two", "duphost@example.com", TestPassword),
            new ProvisionTenantRequest("Dup Email", "dup-email-venue", "dupemail.zerocoolvenue.com", "America/Chicago", 3, "Admin Three", "admin@oasisgrandhall.com", TestPassword)
        };

        // Act & Assert
        foreach (var payload in duplicateRequests)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/superadmin/tenants")
            {
                Content = JsonContent.Create(payload)
            };
            req.Headers.Host = PlatformHost;
            req.Headers.Add("Cookie", adminCookie);

            var resp = await client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Tenants.AsNoTracking().CountAsync()).Should().Be(2);
        (await db.Users.AsNoTracking().AnyAsync(u => u.Email == "dupslug@example.com")).Should().BeFalse();
        (await db.Users.AsNoTracking().AnyAsync(u => u.Email == "duphost@example.com")).Should().BeFalse();
    }

    [Fact]
    public async Task SuperAdminEndpoints_AnonymousAndNonAdministratorCallers_AreBlockedWith401And403()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var venueAdminCookie = await LoginAsync(client, OasisHost, "admin@oasisgrandhall.com", TestPassword);
        var customerCookie = await LoginAsync(client, OasisHost, "customer@oasisgrandhall.com", TestPassword);

        // Act 1: Anonymous
        using var anonGet = new HttpRequestMessage(HttpMethod.Get, "/api/superadmin/overview");
        anonGet.Headers.Host = PlatformHost;
        var anonResponse = await client.SendAsync(anonGet);

        // Act 2: VenueAdmin
        using var venueAdminGet = new HttpRequestMessage(HttpMethod.Get, "/api/superadmin/overview");
        venueAdminGet.Headers.Host = PlatformHost;
        venueAdminGet.Headers.Add("Cookie", venueAdminCookie);
        var venueAdminResponse = await client.SendAsync(venueAdminGet);

        // Act 3: VenueCustomer
        using var customerPost = new HttpRequestMessage(HttpMethod.Post, "/api/superadmin/tenants")
        {
            Content = JsonContent.Create(new ProvisionTenantRequest("Nope", "nope-venue", "nope.zerocoolvenue.com", "America/Chicago", 2, "No One", "nope@example.com", TestPassword))
        };
        customerPost.Headers.Host = PlatformHost;
        customerPost.Headers.Add("Cookie", customerCookie);
        var customerResponse = await client.SendAsync(customerPost);

        // Assert
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        venueAdminResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        customerResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SetTenantStatus_SuspendActiveTenant_ImmediatelyEvictsCacheAndBlocksStorefront()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);

        // Warm up host cache for Grandview Manor
        using var warmRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        warmRequest.Headers.Host = GrandviewHost;
        var warmResponse = await client.SendAsync(warmRequest);
        warmResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        // Act: Suspend Grandview Manor
        using var suspendRequest = new HttpRequestMessage(HttpMethod.Patch, $"/api/superadmin/tenants/{_grandviewTenantId}/status")
        {
            Content = JsonContent.Create(new SetTenantStatusRequest(false))
        };
        suspendRequest.Headers.Host = PlatformHost;
        suspendRequest.Headers.Add("Cookie", adminCookie);

        var suspendResponse = await client.SendAsync(suspendRequest);
        var updated = await suspendResponse.Content.ReadFromJsonAsync<TenantDetailResponse>();

        // Assert
        suspendResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        updated.Should().NotBeNull();
        updated!.IsActive.Should().BeFalse();

        using var afterSuspendRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        afterSuspendRequest.Headers.Host = GrandviewHost;
        var afterSuspendResponse = await client.SendAsync(afterSuspendRequest);
        afterSuspendResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdateTenantAndManageDomains_EnforcesGuardrailsAndPromotesPrimaryOnRemoval()
    {
        // Arrange
        using var client = CreateNoRedirectClient();
        var adminCookie = await LoginAsync(client, PlatformHost, "owner@zerocoolvenue.com", TestPassword);

        // Act 1: Update tenant settings
        using var updateRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/superadmin/tenants/{_grandviewTenantId}")
        {
            Content = JsonContent.Create(new UpdateTenantRequest(
                Name: "Grandview Estate",
                TimeZoneId: "America/Chicago",
                MaxAdminSeats: 6,
                ContactPhone: "(405) 555-0200",
                ContactEmail: "hello@grandviewestate.com",
                AddressLine: "500 Grandview Blvd",
                CityStateZip: "Edmond, OK 73003"))
        };
        updateRequest.Headers.Host = PlatformHost;
        updateRequest.Headers.Add("Cookie", adminCookie);
        var updateResponse = await client.SendAsync(updateRequest);
        var updatedTenant = await updateResponse.Content.ReadFromJsonAsync<TenantDetailResponse>();

        // Assert 1
        updateResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        updatedTenant.Should().NotBeNull();
        updatedTenant!.Name.Should().Be("Grandview Estate");
        updatedTenant.MaxAdminSeats.Should().Be(6);
        var originalPrimaryDomainId = updatedTenant.Domains.Single(d => d.IsPrimary).Id;

        // Act 2: Add secondary domain
        using var addDomainRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/superadmin/tenants/{_grandviewTenantId}/domains")
        {
            Content = JsonContent.Create(new AddTenantDomainRequest("grandviewestate.com", IsPrimary: false, SslVerified: true))
        };
        addDomainRequest.Headers.Host = PlatformHost;
        addDomainRequest.Headers.Add("Cookie", adminCookie);
        var addDomainResponse = await client.SendAsync(addDomainRequest);
        var addedDomain = await addDomainResponse.Content.ReadFromJsonAsync<TenantDomainResponse>();

        addDomainResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        addedDomain.Should().NotBeNull();
        addedDomain!.HostName.Should().Be("grandviewestate.com");

        // Act 3: Delete original primary domain -> remaining domain promoted to primary
        using var deleteOriginalRequest = new HttpRequestMessage(HttpMethod.Delete, $"/api/superadmin/tenants/{_grandviewTenantId}/domains/{originalPrimaryDomainId}");
        deleteOriginalRequest.Headers.Host = PlatformHost;
        deleteOriginalRequest.Headers.Add("Cookie", adminCookie);
        var deleteOriginalResponse = await client.SendAsync(deleteOriginalRequest);

        deleteOriginalResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var detailRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/superadmin/tenants/{_grandviewTenantId}");
        detailRequest.Headers.Host = PlatformHost;
        detailRequest.Headers.Add("Cookie", adminCookie);
        var detailResponse = await client.SendAsync(detailRequest);
        var detail = await detailResponse.Content.ReadFromJsonAsync<TenantDetailResponse>();

        detailResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        detail!.Domains.Should().ContainSingle(d => d.Id == addedDomain.Id && d.IsPrimary);

        // Act 4: Attempting to delete the last remaining domain returns 400 Bad Request
        using var deleteLastRequest = new HttpRequestMessage(HttpMethod.Delete, $"/api/superadmin/tenants/{_grandviewTenantId}/domains/{addedDomain.Id}");
        deleteLastRequest.Headers.Host = PlatformHost;
        deleteLastRequest.Headers.Add("Cookie", adminCookie);
        var deleteLastResponse = await client.SendAsync(deleteLastRequest);

        deleteLastResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static async Task<string> LoginAsync(HttpClient client, string host, string email, string password)
    {
        using var loginRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(email, password))
        };
        loginRequest.Headers.Host = host;

        var response = await client.SendAsync(loginRequest);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookie = ExtractCookieHeader(response);
        cookie.Should().NotBeNullOrWhiteSpace();
        return cookie;
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static string ExtractCookieHeader(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return string.Empty;
        }

        return string.Join("; ", setCookies.Select(c => c.Split(';', 2)[0]));
    }
}
