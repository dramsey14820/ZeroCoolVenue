using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed class Slice89LocalizationGuardUnitTests : IAsyncLifetime, IAsyncDisposable
{
    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private Guid _venueAId;
    private Guid _venueBId;
    private Guid _ownerAId;
    private Guid _readOnlyAId;
    private Guid _customerAId;
    private Guid _platformAdminId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        await using var db = new AppDbContext(_dbOptions, new TenantContext());
        await db.Database.EnsureCreatedAsync();
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, TimeProvider.System, CancellationToken.None);

        var now = TimeProvider.System.GetUtcNow();
        _venueAId = Guid.NewGuid();
        _venueBId = Guid.NewGuid();
        _ownerAId = Guid.NewGuid();
        _readOnlyAId = Guid.NewGuid();
        _customerAId = Guid.NewGuid();
        _platformAdminId = Guid.NewGuid();

        db.Tenants.AddRange(
            new Tenant { Id = _venueAId, Name = "Venue A", Slug = "venue-a", IsActive = true, LocalizationConfigJson = """{"EnabledCultureCodes":["en-US"]}""", CreatedAtUtc = now },
            new Tenant { Id = _venueBId, Name = "Venue B", Slug = "venue-b", IsActive = true, LocalizationConfigJson = """{"EnabledCultureCodes":["en-US"]}""", CreatedAtUtc = now });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task LocalizationService_BlocksCrossTenantOverrides_AndEnforcesRoleGuardsOnMutations()
    {
        // Arrange — membership mock: Owner A is Owner at Venue A only; ReadOnly A is ReadOnly at Venue A only
        var membership = Substitute.For<IVenueMembershipService>();
        membership.HasAccessAsync(_ownerAId, _venueAId, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        membership.HasAccessAsync(_ownerAId, _venueBId, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
        membership.HasAccessAsync(_readOnlyAId, _venueAId, VenueMembershipRoles.ReadOnly, Arg.Any<CancellationToken>()).Returns(true);
        membership.HasAccessAsync(_readOnlyAId, _venueAId, VenueMembershipRoles.Manager, Arg.Any<CancellationToken>()).Returns(false);

        // 1. Owner A on Venue A passing explicit Venue B tenantId -> 403 on BOTH read & update; Venue B untouched
        var ownerAUser = CreateMockUser(_ownerAId, _venueAId, [AppRoles.VenueAdmin], isAdmin: false);
        var ownerAService = CreateService(_venueAId, ownerAUser, membership);

        var crossRead = await ownerAService.GetTenantEnabledLanguagesAsync(_venueBId);
        crossRead.Succeeded.Should().BeFalse();
        crossRead.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var crossUpdate = await ownerAService.UpdateTenantEnabledLanguagesAsync(
            new UpdateTenantLanguagesRequest(["en-US", "es-US"]),
            tenantId: _venueBId);
        crossUpdate.Succeeded.Should().BeFalse();
        crossUpdate.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        // Verify Venue B's config was NOT mutated
        await using (var verifyDb = new AppDbContext(_dbOptions, new TenantContext()))
        {
            var venueB = await verifyDb.Tenants.AsNoTracking().SingleAsync(t => t.Id == _venueBId);
            venueB.LocalizationConfigJson.Should().NotContain("es-US");
        }

        // Owner A updating own active Venue A succeeds
        var ownUpdate = await ownerAService.UpdateTenantEnabledLanguagesAsync(
            new UpdateTenantLanguagesRequest(["en-US", "es-US"]),
            tenantId: null);
        ownUpdate.Succeeded.Should().BeTrue();
        ownUpdate.Value!.Select(l => l.CultureCode).Should().Contain("es-US");

        // 2. ReadOnly staff at Venue A -> 403 on all 4 localization mutations
        var readOnlyUser = CreateMockUser(_readOnlyAId, _venueAId, [AppRoles.VenueAdmin], isAdmin: false);
        var readOnlyService = CreateService(_venueAId, readOnlyUser, membership);
        var pageId = Guid.NewGuid();

        (await readOnlyService.UpdateTenantEnabledLanguagesAsync(new UpdateTenantLanguagesRequest(["en-US"]))).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await readOnlyService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, pageId, "es-US", """{"Title":"Hola"}"""))).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await readOnlyService.PublishTranslationAsync(LocalizableEntityTypes.CmsPage, pageId, "es-US")).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await readOnlyService.MarkSourceUpdatedAsync(LocalizableEntityTypes.CmsPage, pageId)).StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        // 3. VenueCustomer at Venue A -> 403 on localization mutations
        var customerUser = CreateMockUser(_customerAId, _venueAId, [AppRoles.VenueCustomer], isAdmin: false);
        var customerService = CreateService(_venueAId, customerUser, membership);
        (await customerService.UpdateTenantEnabledLanguagesAsync(new UpdateTenantLanguagesRequest(["en-US"]))).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await customerService.SaveDraftTranslationAsync(new SaveContentTranslationRequest(LocalizableEntityTypes.CmsPage, pageId, "es-US", """{"Title":"Hola"}"""))).StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        // 4. Unauthenticated HTTP caller -> 401 Unauthorized on mutations
        var anonUser = Substitute.For<ICurrentUserService>();
        anonUser.IsAuthenticated.Returns(false);
        var httpAccessor = Substitute.For<IHttpContextAccessor>();
        httpAccessor.HttpContext.Returns(new DefaultHttpContext());
        var anonService = CreateService(_venueAId, anonUser, membership, httpAccessor);

        var anonUpdate = await anonService.UpdateTenantEnabledLanguagesAsync(new UpdateTenantLanguagesRequest(["en-US", "bn"]));
        anonUpdate.Succeeded.Should().BeFalse();
        anonUpdate.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);

        // 5. Unauthenticated Blazor circuit caller -> 401 Unauthorized on mutations
        var circuitAccessor = new CircuitUserAccessor { User = new ClaimsPrincipal(new ClaimsIdentity()) };
        var circuitAnonService = CreateService(_venueAId, anonUser, membership, httpAccessor: null, circuitAccessor: circuitAccessor);
        var circuitUpdate = await circuitAnonService.UpdateTenantEnabledLanguagesAsync(new UpdateTenantLanguagesRequest(["en-US", "bn"]));
        circuitUpdate.Succeeded.Should().BeFalse();
        circuitUpdate.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);

        // 6. PlatformAdmin passing explicit Venue B tenantId while on Venue A -> 200 OK
        var adminUser = CreateMockUser(_platformAdminId, tenantId: null, [AppRoles.Administrator], isAdmin: true);
        var adminService = CreateService(_venueAId, adminUser, membership);
        var adminOverrideUpdate = await adminService.UpdateTenantEnabledLanguagesAsync(
            new UpdateTenantLanguagesRequest(["en-US", "bn"]),
            tenantId: _venueBId);
        adminOverrideUpdate.Succeeded.Should().BeTrue();
        adminOverrideUpdate.Value!.Select(l => l.CultureCode).Should().Contain("bn");
    }

    private LocalizationService CreateService(
        Guid activeTenantId,
        ICurrentUserService currentUser,
        IVenueMembershipService membership,
        IHttpContextAccessor? httpAccessor = null,
        ICircuitUserAccessor? circuitAccessor = null)
    {
        var tenantContext = new TenantContext();
        tenantContext.SetTenant(new ResolvedTenant(
            activeTenantId,
            "venue-a",
            "Venue A",
            "America/Chicago",
            true,
            new TenantThemeSnapshot("Venue A", "", "#093d2f", "#faf7f2", "#a98754", "#000000", "serif", "sans-serif")));

        return new LocalizationService(
            new TestDbContextFactory(_dbOptions, tenantContext),
            tenantContext,
            TimeProvider.System,
            currentUser,
            membership,
            httpAccessor,
            circuitAccessor);
    }

    private static ICurrentUserService CreateMockUser(Guid userId, Guid? tenantId, string[] roles, bool isAdmin)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.IsAuthenticated.Returns(true);
        user.UserId.Returns(userId);
        user.TenantId.Returns(tenantId);
        user.Roles.Returns(roles);
        user.IsAdministrator.Returns(isAdmin);
        user.IsInRole(Arg.Any<string>()).Returns(ci => roles.Contains(ci.Arg<string>(), StringComparer.Ordinal));
        return user;
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
    }
}

public sealed class Slice89CheckoutOwnershipIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _customerAReservationId;
    private Guid _unownedReservationId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Payments:DefaultProvider"] = PaymentProviders.Stub
                    });
                });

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
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        var now = timeProvider.GetUtcNow();
        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;
        oasis.ProviderConfigJson = """{"Storage":{"Provider":"LocalDisk"},"Notifications":{"EmailProvider":"Stub","SmsProvider":"Stub"},"Payments":{"Provider":"Stub"}}""";

        await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "superadmin@zerocoolvenue.com", TestPassword, "Platform Admin",
            AppRoles.Administrator, tenantId: null);

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner@oasisgrandhall.com", TestPassword, "Oasis Owner",
            _oasisTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "readonly@oasisgrandhall.com", TestPassword, "ReadOnly Staff",
            _oasisTenantId, VenueMembershipRoles.ReadOnly, isPrimaryOwner: false);

        var customerA = await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "customer-a@oasisgrandhall.com", TestPassword, "Alice Host",
            AppRoles.VenueCustomer, _oasisTenantId);

        await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "customer-b@oasisgrandhall.com", TestPassword, "Bob Intruder",
            AppRoles.VenueCustomer, _oasisTenantId);

        var leadA = new Lead { Id = Guid.NewGuid(), TenantId = _oasisTenantId, FullName = "Alice Host", Email = "customer-a@oasisgrandhall.com", Source = "Web", Status = "Booked", CreatedAtUtc = now };
        var leadUnowned = new Lead { Id = Guid.NewGuid(), TenantId = _oasisTenantId, FullName = "Walk-In Guest", Email = "walkin@example.com", Source = "Phone", Status = "Booked", CreatedAtUtc = now };
        db.Leads.AddRange(leadA, leadUnowned);

        var resA = new EventReservation
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            LeadId = leadA.Id,
            CustomerUserId = customerA.Id,
            EventDate = new DateOnly(2027, 9, 18),
            PackageName = "Grand Gala",
            Status = ReservationStatuses.DateHeld,
            TotalContractCents = 400000,
            DepositPaidCents = 100000,
            CreatedAtUtc = now
        };
        _customerAReservationId = resA.Id;

        var resUnowned = new EventReservation
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            LeadId = leadUnowned.Id,
            CustomerUserId = null,
            EventDate = new DateOnly(2027, 9, 25),
            PackageName = "Signature Package",
            Status = ReservationStatuses.DateHeld,
            TotalContractCents = 300000,
            DepositPaidCents = 50000,
            CreatedAtUtc = now
        };
        _unownedReservationId = resUnowned.Id;

        db.EventReservations.AddRange(resA, resUnowned);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task CheckoutWithExistingReservationId_EnforcesCustomerOwnershipAndVenueManagerRoles()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

        var customerACookie = await LoginAndGetCookieAsync(client, OasisHost, "customer-a@oasisgrandhall.com", TestPassword);
        var customerBCookie = await LoginAndGetCookieAsync(client, OasisHost, "customer-b@oasisgrandhall.com", TestPassword);
        var readOnlyCookie = await LoginAndGetCookieAsync(client, OasisHost, "readonly@oasisgrandhall.com", TestPassword);
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner@oasisgrandhall.com", TestPassword);
        var adminCookie = await LoginAndGetCookieAsync(client, OasisHost, "superadmin@zerocoolvenue.com", TestPassword);

        // 1. Customer B targeting Customer A's reservation on the SAME tenant -> 403 Forbidden
        var customerBAttack = await PostCheckoutAsync(client, customerBCookie, _customerAReservationId, "Bob Intruder", "customer-b@oasisgrandhall.com");
        customerBAttack.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Customer B targeting an unowned reservation (CustomerUserId == null) -> 403 Forbidden
        var unownedAttack = await PostCheckoutAsync(client, customerBCookie, _unownedReservationId, "Bob Intruder", "customer-b@oasisgrandhall.com");
        unownedAttack.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. ReadOnly staff targeting Customer A's reservation -> 403 Forbidden
        var readOnlyAttempt = await PostCheckoutAsync(client, readOnlyCookie, _customerAReservationId, "ReadOnly Staff", "readonly@oasisgrandhall.com");
        readOnlyAttempt.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Verify zero payments were created by the denied attempts
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Payments.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        }

        // 4. Owning Customer A paying remaining balance on their OWN reservation -> 201 Created ($3,000 remaining)
        var ownCheckout = await PostCheckoutAsync(client, customerACookie, _customerAReservationId, "Alice Host", "customer-a@oasisgrandhall.com");
        ownCheckout.StatusCode.Should().Be(HttpStatusCode.Created);
        var ownSession = (await ownCheckout.Content.ReadFromJsonAsync<CheckoutSessionResponse>())!;
        ownSession.AmountCents.Should().Be(300000);

        // 5. Venue Owner creating checkout for Customer A's reservation -> 201 Created
        var ownerCheckout = await PostCheckoutAsync(client, ownerCookie, _customerAReservationId, "Alice Host", "customer-a@oasisgrandhall.com");
        ownerCheckout.StatusCode.Should().Be(HttpStatusCode.Created);

        // 6. Platform Admin creating checkout for Customer A's reservation -> 201 Created
        var adminCheckout = await PostCheckoutAsync(client, adminCookie, _customerAReservationId, "Alice Host", "customer-a@oasisgrandhall.com");
        adminCheckout.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private static async Task<HttpResponseMessage> PostCheckoutAsync(
        HttpClient client,
        string cookie,
        Guid reservationId,
        string fullName,
        string email)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/payments/checkout");
        req.Headers.Host = OasisHost;
        req.Headers.TryAddWithoutValidation("Cookie", cookie);
        req.Content = JsonContent.Create(new CreateCheckoutRequest(
            PaymentType: PaymentTypes.Balance,
            ReservationId: reservationId,
            EventDate: null,
            FullName: fullName,
            Email: email,
            Phone: "+14055550199",
            EventType: "Wedding",
            PackageName: "Grand Gala",
            AcceptedNonRefundableTerms: true));
        return await client.SendAsync(req);
    }

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        req.Headers.Host = host;
        req.Content = JsonContent.Create(new LoginRequest(email, password, false));
        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK, $"login failed for {email} on {host}");
        return string.Join("; ", resp.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
    }
}
