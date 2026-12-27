using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed class Slice83VenueMembershipUnitTests
{
    [Theory]
    [InlineData(VenueMembershipRoles.Owner, VenueMembershipRoles.Owner, true)]
    [InlineData(VenueMembershipRoles.Owner, VenueMembershipRoles.Manager, true)]
    [InlineData(VenueMembershipRoles.Owner, VenueMembershipRoles.ReadOnly, true)]
    [InlineData(VenueMembershipRoles.Manager, VenueMembershipRoles.Owner, false)]
    [InlineData(VenueMembershipRoles.Manager, VenueMembershipRoles.Manager, true)]
    [InlineData(VenueMembershipRoles.Manager, VenueMembershipRoles.ReadOnly, true)]
    [InlineData(VenueMembershipRoles.ReadOnly, VenueMembershipRoles.Manager, false)]
    [InlineData(VenueMembershipRoles.ReadOnly, VenueMembershipRoles.ReadOnly, true)]
    [InlineData("InvalidRole", VenueMembershipRoles.ReadOnly, false)]
    public void VenueMembershipRoles_MeetsMinimum_EvaluatesHierarchyCorrectly(
        string actualRole,
        string minimumRole,
        bool expected)
    {
        VenueMembershipRoles.MeetsMinimum(actualRole, minimumRole).Should().Be(expected);
    }

    [Fact]
    public void MultiVenueOptions_DefaultsMatchConfirmedPolicyDefaults()
    {
        var options = new MultiVenueOptions();
        options.AllowSelfServeVenueCreation.Should().BeFalse();
        options.EnableOwnerPublicLanding.Should().BeFalse();
    }
}

public sealed class Slice83VenueMembershipIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string HostA = "oasisgrandhall.com";
    private const string HostB = "grandview.zerocoolvenue.com";
    private const string HostC = "sunset.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _tenantCId;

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
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _tenantAId = oasis.Id;

        _tenantBId = CreateAdditionalTenant(db, timeProvider, "Grandview Manor", "grandview-manor", HostB, "Tulsa, OK 74103");
        _tenantCId = CreateAdditionalTenant(db, timeProvider, "Sunset Pavilion", "sunset-pavilion", HostC, "Norman, OK 73069");
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task IdempotentBackfill_MigratesLegacySingleVenueAdminsWithoutDuplicatesOrOverwritingCustomRoles()
    {
        // Arrange
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var firstAdmin = await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "first-legacy@oasis.example", TestPassword, "First Legacy Admin",
            AppRoles.VenueAdmin, _tenantAId, isActive: true);

        var secondAdmin = await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "second-legacy@oasis.example", TestPassword, "Second Legacy Admin",
            AppRoles.VenueAdmin, _tenantAId, isActive: true);

        // Ensure deterministic creation order for primary-owner selection
        var trackedFirst = await db.Users.SingleAsync(u => u.Id == firstAdmin.Id);
        trackedFirst.CreatedAtUtc = timeProvider.GetUtcNow().AddDays(-10);
        var trackedSecond = await db.Users.SingleAsync(u => u.Id == secondAdmin.Id);
        trackedSecond.CreatedAtUtc = timeProvider.GetUtcNow().AddDays(-1);
        await db.SaveChangesAsync();

        // Act: run backfill twice
        var addedFirstRun = await VenueMembershipBackfiller.BackfillFromLegacyUsersAsync(db, timeProvider);
        var addedSecondRun = await VenueMembershipBackfiller.BackfillFromLegacyUsersAsync(db, timeProvider);

        // Assert
        addedFirstRun.Should().Be(2);
        addedSecondRun.Should().Be(0);

        var memberships = await db.UserVenueMemberships
            .AsNoTracking()
            .Where(m => m.TenantId == _tenantAId)
            .ToListAsync();

        memberships.Should().HaveCount(2);
        memberships.Single(m => m.UserId == firstAdmin.Id).Should().Match<UserVenueMembership>(m =>
            m.Role == VenueMembershipRoles.Owner && m.IsPrimaryOwner && m.IsActive);
        memberships.Single(m => m.UserId == secondAdmin.Id).Should().Match<UserVenueMembership>(m =>
            m.Role == VenueMembershipRoles.Owner && !m.IsPrimaryOwner && m.IsActive);

        // Customize second admin role to Manager and re-run backfill
        var secondMembership = await db.UserVenueMemberships.SingleAsync(m => m.UserId == secondAdmin.Id && m.TenantId == _tenantAId);
        secondMembership.Role = VenueMembershipRoles.Manager;
        await db.SaveChangesAsync();

        var addedThirdRun = await VenueMembershipBackfiller.BackfillFromLegacyUsersAsync(db, timeProvider);
        addedThirdRun.Should().Be(0);

        var reloadedSecond = await db.UserVenueMemberships.AsNoTracking()
            .SingleAsync(m => m.UserId == secondAdmin.Id && m.TenantId == _tenantAId);
        reloadedSecond.Role.Should().Be(VenueMembershipRoles.Manager);
    }

    [Fact]
    public async Task MultiVenueOwner_ListsOnlyMemberVenuesAndCanLogInToVenueAAndVenueBNotVenueC()
    {
        // Arrange
        Guid ownerId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            var owner = await IdentitySeeder.EnsureVenueMemberAsync(
                db, userManager, roleManager, timeProvider,
                "multi-owner@venues.example", TestPassword, "Dana Owner",
                _tenantAId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

            await IdentitySeeder.EnsureVenueMemberAsync(
                db, userManager, roleManager, timeProvider,
                "multi-owner@venues.example", TestPassword, "Dana Owner",
                _tenantBId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

            ownerId = owner.Id;
        }

        // Act & Assert: GetUserVenuesAsync
        using (var scope = _factory.Services.CreateScope())
        {
            var membershipService = scope.ServiceProvider.GetRequiredService<IVenueMembershipService>();
            var venues = await membershipService.GetUserVenuesAsync(ownerId);
            venues.Should().HaveCount(2);
            venues.Select(v => v.TenantId).Should().BeEquivalentTo([_tenantAId, _tenantBId]);
            venues.Should().NotContain(v => v.TenantId == _tenantCId);
        }

        // Act & Assert: HTTP Login on HostA (200), HostB (200), HostC (401)
        using var client = CreateNoRedirectClient();
        var loginA = await PostLoginAsync(client, HostA, "multi-owner@venues.example", TestPassword);
        var loginB = await PostLoginAsync(client, HostB, "multi-owner@venues.example", TestPassword);
        var loginC = await PostLoginAsync(client, HostC, "multi-owner@venues.example", TestPassword);

        loginA.StatusCode.Should().Be(HttpStatusCode.OK);
        loginB.StatusCode.Should().Be(HttpStatusCode.OK);
        loginC.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Verify authenticated cookie from Venue B accesses Venue B admin settings
        var cookieB = ExtractCookieHeader(loginB);
        cookieB.Should().NotBeNullOrWhiteSpace();
        using var settingsReqB = new HttpRequestMessage(HttpMethod.Get, "/api/admin/settings");
        settingsReqB.Headers.Host = HostB;
        settingsReqB.Headers.Add("Cookie", cookieB);
        var settingsRespB = await client.SendAsync(settingsReqB);
        settingsRespB.StatusCode.Should().Be(HttpStatusCode.OK);

        // Same owner cookie on Venue C (not a member) is denied with 403
        using var settingsReqC = new HttpRequestMessage(HttpMethod.Get, "/api/admin/settings");
        settingsReqC.Headers.Host = HostC;
        settingsReqC.Headers.Add("Cookie", cookieB);
        var settingsRespC = await client.SendAsync(settingsReqC);
        settingsRespC.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PerVenueStaffRoles_EvaluateAgainstSelectedVenueMembershipNotGlobalRole()
    {
        // Arrange
        Guid staffId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            var staff = await IdentitySeeder.EnsureVenueMemberAsync(
                db, userManager, roleManager, timeProvider,
                "staff-roles@venues.example", TestPassword, "Sam Staff",
                _tenantAId, VenueMembershipRoles.Manager, isPrimaryOwner: false);

            await IdentitySeeder.EnsureVenueMemberAsync(
                db, userManager, roleManager, timeProvider,
                "staff-roles@venues.example", TestPassword, "Sam Staff",
                _tenantBId, VenueMembershipRoles.ReadOnly, isPrimaryOwner: false);

            staffId = staff.Id;
        }

        // Act & Assert across Tenant A (Manager), Tenant B (ReadOnly), Tenant C (None)
        (await EvaluatePolicyAsync(staffId, _tenantAId, AppPolicies.RequireVenueReadOnly)).Should().BeTrue();
        (await EvaluatePolicyAsync(staffId, _tenantAId, AppPolicies.RequireVenueManager)).Should().BeTrue();
        (await EvaluatePolicyAsync(staffId, _tenantAId, AppPolicies.RequireVenueAdmin)).Should().BeTrue();
        (await EvaluatePolicyAsync(staffId, _tenantAId, AppPolicies.RequireVenueOwner)).Should().BeFalse();

        (await EvaluatePolicyAsync(staffId, _tenantBId, AppPolicies.RequireVenueReadOnly)).Should().BeTrue();
        (await EvaluatePolicyAsync(staffId, _tenantBId, AppPolicies.RequireVenueManager)).Should().BeFalse();
        (await EvaluatePolicyAsync(staffId, _tenantBId, AppPolicies.RequireVenueAdmin)).Should().BeFalse();
        (await EvaluatePolicyAsync(staffId, _tenantBId, AppPolicies.RequireVenueOwner)).Should().BeFalse();

        (await EvaluatePolicyAsync(staffId, _tenantCId, AppPolicies.RequireVenueReadOnly)).Should().BeFalse();
        (await EvaluatePolicyAsync(staffId, _tenantCId, AppPolicies.RequireVenueManager)).Should().BeFalse();
        (await EvaluatePolicyAsync(staffId, _tenantCId, AppPolicies.RequireVenueOwner)).Should().BeFalse();
        (await EvaluatePolicyAsync(staffId, _tenantCId, AppPolicies.RequireTenantAccess)).Should().BeFalse();
    }

    [Fact]
    public async Task DeactivatedMembership_DeniesAccessEvenWhenLegacyApplicationUserTenantIdMatches()
    {
        // Arrange: user has ApplicationUser.TenantId == _tenantAId AND a deactivated membership row for _tenantAId
        Guid deactivatedUserId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            var user = await IdentitySeeder.EnsureVenueMemberAsync(
                db, userManager, roleManager, timeProvider,
                "revoked-member@venues.example", TestPassword, "Revoked Member",
                _tenantAId, VenueMembershipRoles.Manager, isPrimaryOwner: false, isActive: false);

            deactivatedUserId = user.Id;
        }

        // Act & Assert: policy checks deny even with matching tenant_id claim
        (await EvaluatePolicyAsync(deactivatedUserId, _tenantAId, AppPolicies.RequireTenantAccess, claimTenantId: _tenantAId))
            .Should().BeFalse();
        (await EvaluatePolicyAsync(deactivatedUserId, _tenantAId, AppPolicies.RequireVenueReadOnly, claimTenantId: _tenantAId))
            .Should().BeFalse();
        (await EvaluatePolicyAsync(deactivatedUserId, _tenantAId, AppPolicies.RequireVenueAdmin, claimTenantId: _tenantAId))
            .Should().BeFalse();

        using var client = CreateNoRedirectClient();
        var loginResp = await PostLoginAsync(client, HostA, "revoked-member@venues.example", TestPassword);
        loginResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PrimaryOwnerUniqueness_AndLastOwnerLastVenueProtections_AreEnforced()
    {
        // Arrange
        Guid owner1Id;
        Guid owner2Id;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

            var owner1 = await IdentitySeeder.EnsureVenueMemberAsync(
                db, userManager, roleManager, timeProvider,
                "sole-owner@sunset.example", TestPassword, "Sole Owner",
                _tenantCId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
            owner1Id = owner1.Id;

            var owner2 = await IdentitySeeder.EnsureUserAsync(
                userManager, roleManager, timeProvider,
                "co-owner@sunset.example", TestPassword, "Co Owner",
                AppRoles.VenueAdmin, _tenantCId, isActive: true);
            owner2Id = owner2.Id;
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var membershipService = scope.ServiceProvider.GetRequiredService<IVenueMembershipService>();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // Act 1: Deactivating sole active owner without override fails with 400
            var deactivateLastOwner = await membershipService.DeactivateMembershipAsync(
                owner1Id, _tenantCId, allowRemoveLastVenue: false);
            deactivateLastOwner.Succeeded.Should().BeFalse();
            deactivateLastOwner.StatusCode.Should().Be(400);

            // Act 2: Promote owner2 to IsPrimaryOwner = true -> atomically clears owner1's IsPrimaryOwner
            var promoteResult = await membershipService.UpsertMembershipAsync(
                new UpsertVenueMembershipRequest(owner2Id, _tenantCId, VenueMembershipRoles.Owner, IsPrimaryOwner: true, IsActive: true));
            promoteResult.Succeeded.Should().BeTrue();
            promoteResult.Value!.IsPrimaryOwner.Should().BeTrue();

            var owner1Membership = await db.UserVenueMemberships.AsNoTracking()
                .SingleAsync(m => m.UserId == owner1Id && m.TenantId == _tenantCId);
            owner1Membership.IsPrimaryOwner.Should().BeFalse();

            // Act 3: Even though venue now has another Owner, removing owner1's LAST venue without platform-admin override fails with 400
            var removeLastVenue = await membershipService.DeactivateMembershipAsync(
                owner1Id, _tenantCId, allowRemoveLastVenue: false);
            removeLastVenue.Succeeded.Should().BeFalse();
            removeLastVenue.StatusCode.Should().Be(400);

            // Act 4: With platform-admin override (allowRemoveLastVenue: true), deactivation succeeds
            var adminOverrideRemove = await membershipService.DeactivateMembershipAsync(
                owner1Id, _tenantCId, allowRemoveLastVenue: true);
            adminOverrideRemove.Succeeded.Should().BeTrue();
        }
    }

    private async Task<bool> EvaluatePolicyAsync(
        Guid userId,
        Guid activeTenantId,
        string policyName,
        Guid? claimTenantId = null)
    {
        using var scope = _factory.Services.CreateScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == activeTenantId);

        tenantContext.SetTenant(new ResolvedTenant(
            tenant.Id,
            tenant.Slug,
            tenant.Name,
            tenant.TimeZoneId,
            tenant.IsActive,
            new TenantThemeSnapshot(tenant.Name, "Tagline", "#1B365D", "#F8F5F0", "#C5A059", "#222222", "serif", "sans-serif")));

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, AppRoles.VenueAdmin)
        };
        if (claimTenantId.HasValue)
        {
            claims.Add(new Claim(AppClaimTypes.TenantId, claimTenantId.Value.ToString()));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var authService = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var result = await authService.AuthorizeAsync(principal, policyName);
        return result.Succeeded;
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> PostLoginAsync(
        HttpClient client,
        string host,
        string email,
        string password)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(email, password, RememberMe: false))
        };
        request.Headers.Host = host;
        return await client.SendAsync(request);
    }

    private static string? ExtractCookieHeader(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return null;
        }

        var parts = setCookies
            .Select(c => c.Split(';', 2)[0].Trim())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .ToArray();

        return parts.Length == 0 ? null : string.Join("; ", parts);
    }

    private static Guid CreateAdditionalTenant(
        AppDbContext db,
        TimeProvider timeProvider,
        string name,
        string slug,
        string host,
        string cityStateZip)
    {
        var tenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = name,
            Slug = slug,
            IsActive = true,
            MaxAdminSeats = 5,
            TimeZoneId = "America/Chicago",
            ContactEmail = $"events@{slug}.example",
            CityStateZip = cityStateZip,
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: $"Welcome to {name}",
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F8F5F0",
                AccentColor: "#C5A059",
                TextColor: "#222222",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(50000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    HostName = host,
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });
        return tenantId;
    }
}
