using System.Net;
using System.Net.Http.Json;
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
using ZeroCoolVenue.Shared.UI.Features.Platform;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Platform;

public sealed class Slice99VenueSelfRegistrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string PlatformHost = "zerocoolvenue.com";
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenueOwnerPass123!";
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private string _sqliteConnectionString = null!;
    private SqliteConnection _keepAliveConnection = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        var dbName = $"slice99_test_{Guid.NewGuid():N}";
        _sqliteConnectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _keepAliveConnection = new SqliteConnection(_sqliteConnectionString);
        await _keepAliveConnection.OpenAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(fixedTime);

                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_sqliteConnectionString));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, fixedTime, CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _keepAliveConnection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task PlatformRoot_AllowsRegisterVenueAndSlugAvailability_AndBlocksReservedSlugsAndTenantHostCalls()
    {
        // Arrange
        using var platformClient = CreateClient(PlatformHost);
        using var tenantClient = CreateClient(OasisHost);

        // Act
        var pageResp = await platformClient.GetAsync("/register-venue");
        var availableResp = await platformClient.GetFromJsonAsync<SlugAvailabilityResponse>(
            "/api/platform/slug-availability?slug=emerald-gardens");
        var reservedResp = await platformClient.GetFromJsonAsync<SlugAvailabilityResponse>(
            "/api/platform/slug-availability?slug=admin");
        var takenResp = await platformClient.GetFromJsonAsync<SlugAvailabilityResponse>(
            $"/api/platform/slug-availability?slug={OasisGrandHallSeeder.OasisSlug}");
        var tenantBlockedResp = await tenantClient.GetAsync("/api/platform/slug-availability?slug=emerald-gardens");

        // Assert
        pageResp.StatusCode.Should().Be(HttpStatusCode.OK);
        availableResp.Should().NotBeNull();
        availableResp!.IsAvailable.Should().BeTrue();
        availableResp.SubdomainHost.Should().Be("emerald-gardens.zerocoolvenue.com");

        reservedResp.Should().NotBeNull();
        reservedResp!.IsAvailable.Should().BeFalse();
        reservedResp.Reason.Should().Contain("reserved");

        takenResp.Should().NotBeNull();
        takenResp!.IsAvailable.Should().BeFalse();

        tenantBlockedResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RegisterVenue_ProvisionsSubdomainPrimaryOwnerMembershipTrialSubscriptionDraftStateAndImmediateLogin()
    {
        // Arrange
        using var platformClient = CreateClient(PlatformHost);

        // Act
        var registerResp = await platformClient.PostAsJsonAsync(
            "/api/platform/register-venue",
            new RegisterVenueRequest(
                VenueName: "Emerald Gardens Estate",
                Slug: "emerald-gardens",
                OwnerFullName: "Taylor Brooks",
                OwnerEmail: "taylor@emeraldgardens.com",
                Password: TestPassword,
                TimeZoneId: "America/Chicago",
                ContactPhone: "(405) 555-0190",
                ContactEmail: "events@emeraldgardens.com",
                AddressLine: "450 Conservatory Way",
                CityStateZip: "Oklahoma City, OK 73102",
                AcceptedTerms: true));

        // Assert 1: 201 Created with Draft state and Trialing subscription
        registerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await registerResp.Content.ReadFromJsonAsync<VenueSelfRegistrationResponse>();
        created.Should().NotBeNull();
        created!.Slug.Should().Be("emerald-gardens");
        created.SubdomainHost.Should().Be("emerald-gardens.zerocoolvenue.com");
        created.IsSitePublished.Should().BeFalse();
        created.Subscription.Status.Should().Be(VenueSubscriptionStatuses.Trialing);

        // Assert 2: Primary Owner membership + VenueAdmin role persisted
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            var tenant = await db.Tenants.AsNoTracking()
                .Include(t => t.Domains)
                .SingleAsync(t => t.Id == created.TenantId);
            tenant.IsActive.Should().BeTrue();
            tenant.IsSitePublished.Should().BeFalse();
            tenant.Domains.Should().ContainSingle(d => d.HostName == "emerald-gardens.zerocoolvenue.com" && d.IsPrimary);

            var membership = await db.UserVenueMemberships.AsNoTracking()
                .SingleAsync(m => m.TenantId == created.TenantId && m.UserId == created.OwnerUserId);
            membership.Role.Should().Be(VenueMembershipRoles.Owner);
            membership.IsPrimaryOwner.Should().BeTrue();
            membership.IsActive.Should().BeTrue();

            var owner = await userManager.FindByIdAsync(created.OwnerUserId.ToString());
            owner.Should().NotBeNull();
            (await userManager.IsInRoleAsync(owner!, AppRoles.VenueAdmin)).Should().BeTrue();
        }

        // Assert 3: Owner can immediately log in on the new subdomain and view Draft publishing status
        using var newVenueClient = CreateClient("emerald-gardens.zerocoolvenue.com");
        var loginResp = await newVenueClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("taylor@emeraldgardens.com", TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var pubStatus = await newVenueClient.GetFromJsonAsync<SitePublishingStatusDto>("/api/admin/site-publishing/status");
        pubStatus.Should().NotBeNull();
        pubStatus!.IsSitePublished.Should().BeFalse();
    }

    [Fact]
    public async Task RegisterVenue_RejectsInvalidReservedOrDuplicateInputsWithoutPersistingPartialRecords()
    {
        // Arrange
        using var platformClient = CreateClient(PlatformHost);

        // Seed one valid self-registered venue first
        var initialResp = await platformClient.PostAsJsonAsync(
            "/api/platform/register-venue",
            new RegisterVenueRequest(
                VenueName: "Silver Oak Pavilion",
                Slug: "silver-oak",
                OwnerFullName: "Morgan Ellis",
                OwnerEmail: "morgan@silveroak.com",
                Password: TestPassword,
                TimeZoneId: "America/Chicago",
                ContactPhone: null,
                ContactEmail: null,
                AddressLine: null,
                CityStateZip: null,
                AcceptedTerms: true));
        initialResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Act: Unaccepted terms (400), reserved slug (400), duplicate slug (409), duplicate email (409), weak password (400)
        var unacceptedTerms = await platformClient.PostAsJsonAsync(
            "/api/platform/register-venue",
            new RegisterVenueRequest("No Terms Hall", "no-terms-hall", "Alex Ray", "alex@noterms.com", TestPassword, "America/Chicago", null, null, null, null, false));
        var reservedSlug = await platformClient.PostAsJsonAsync(
            "/api/platform/register-venue",
            new RegisterVenueRequest("Admin Venue", "superadmin", "Alex Ray", "alex@reserved.com", TestPassword, "America/Chicago", null, null, null, null, true));
        var dupSlug = await platformClient.PostAsJsonAsync(
            "/api/platform/register-venue",
            new RegisterVenueRequest("Silver Oak Copy", "silver-oak", "Sam Lee", "sam@silveroak2.com", TestPassword, "America/Chicago", null, null, null, null, true));
        var dupEmail = await platformClient.PostAsJsonAsync(
            "/api/platform/register-venue",
            new RegisterVenueRequest("Different Venue", "different-venue", "Morgan Two", "morgan@silveroak.com", TestPassword, "America/Chicago", null, null, null, null, true));
        var weakPass = await platformClient.PostAsJsonAsync(
            "/api/platform/register-venue",
            new RegisterVenueRequest("Weak Pass Hall", "weak-pass-hall", "Pat Kim", "pat@weakpass.com", "short", "America/Chicago", null, null, null, null, true));

        // Assert
        unacceptedTerms.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        reservedSlug.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        dupSlug.StatusCode.Should().Be(HttpStatusCode.Conflict);
        dupEmail.StatusCode.Should().Be(HttpStatusCode.Conflict);
        weakPass.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenantSlugs = await db.Tenants.AsNoTracking().Select(t => t.Slug).ToListAsync();
        tenantSlugs.Should().NotContain(["no-terms-hall", "superadmin", "different-venue", "weak-pass-hall"]);

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        (await userManager.FindByEmailAsync("sam@silveroak2.com")).Should().BeNull();
        (await userManager.FindByEmailAsync("pat@weakpass.com")).Should().BeNull();
    }

    private HttpClient CreateClient(string host)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
