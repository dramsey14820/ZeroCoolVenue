using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed class Slice67AuthNavigationUnitTests
{
    [Theory]
    [InlineData(AppRoles.Administrator, true, "/superadmin")]
    [InlineData(AppRoles.Administrator, false, "/admin")]
    [InlineData(AppRoles.VenueAdmin, true, "/admin")]
    [InlineData(AppRoles.VenueAdmin, false, "/admin")]
    [InlineData(AppRoles.VenueCustomer, true, "/portal")]
    [InlineData(AppRoles.VenueCustomer, false, "/portal")]
    public void GetDefaultLandingPath_RoutesByRoleAndSuperAdminAvailability(
        string role,
        bool allowSuperAdminRoute,
        string expectedPath)
    {
        var path = AuthNavigationHelper.GetDefaultLandingPath([role], allowSuperAdminRoute);
        path.Should().Be(expectedPath);
    }

    [Theory]
    [InlineData(AppRoles.Administrator, null, true, "/superadmin")]
    [InlineData(AppRoles.Administrator, "/", true, "/superadmin")]
    [InlineData(AppRoles.Administrator, "/login", true, "/superadmin")]
    [InlineData(AppRoles.VenueAdmin, "/", true, "/admin")]
    [InlineData(AppRoles.VenueCustomer, "/", true, "/portal")]
    [InlineData(AppRoles.VenueCustomer, "/payment", true, "/payment")]
    [InlineData(AppRoles.VenueCustomer, "/pay-retainer?step=1", true, "/pay-retainer?step=1")]
    [InlineData(AppRoles.VenueCustomer, "/portal", true, "/portal")]
    [InlineData(AppRoles.VenueCustomer, "/admin/pages", true, "/portal")]
    [InlineData(AppRoles.VenueCustomer, "/superadmin", true, "/portal")]
    [InlineData(AppRoles.VenueAdmin, "/admin/pages", true, "/admin/pages")]
    [InlineData(AppRoles.VenueAdmin, "/superadmin", true, "/admin")]
    [InlineData(AppRoles.VenueAdmin, "/portal", true, "/admin")]
    [InlineData(AppRoles.Administrator, "/superadmin/tenants/123", true, "/superadmin/tenants/123")]
    [InlineData(AppRoles.Administrator, "/superadmin/tenants/123", false, "/admin")]
    [InlineData(AppRoles.VenueCustomer, "https://evil.example/phish", true, "/portal")]
    [InlineData(AppRoles.VenueCustomer, "//evil.example/phish", true, "/portal")]
    [InlineData(AppRoles.VenueCustomer, "/\\evil.example", true, "/portal")]
    public void ResolvePostLoginPath_EnforcesRoleCompatibilityAndSafeReturnUrl(
        string role,
        string? returnUrl,
        bool allowSuperAdminRoute,
        string expectedPath)
    {
        var target = AuthNavigationHelper.ResolvePostLoginPath([role], returnUrl, allowSuperAdminRoute);
        target.Should().Be(expectedPath);
    }

    [Theory]
    [InlineData(null, "/login")]
    [InlineData("", "/login")]
    [InlineData("/", "/login")]
    [InlineData("/login", "/login")]
    [InlineData("/register", "/login")]
    [InlineData("/access-denied", "/login")]
    [InlineData("payment", "/login?ReturnUrl=%2Fpayment")]
    [InlineData("/payment", "/login?ReturnUrl=%2Fpayment")]
    [InlineData("/portal", "/login?ReturnUrl=%2Fportal")]
    public void BuildLoginUrl_PreservesNonGenericReturnUrlOnly(string? currentPath, string expected)
    {
        AuthNavigationHelper.BuildLoginUrl(currentPath).Should().Be(expected);
    }

    [Theory]
    [InlineData("http://localhost:5000/login", true)]
    [InlineData("https://127.0.0.1:5001/login", true)]
    [InlineData("http://zerocoolvenue.localtest.me:5000/login", false)]
    [InlineData("https://oasisgrandhall.com/login", false)]
    public void IsLocalHostUri_IdentifiesLoopbackHosts(string uri, bool expected)
    {
        AuthNavigationHelper.IsLocalHostUri(uri).Should().Be(expected);
    }
}

public sealed class Slice67CircuitTenancyUnitTests
{
    [Fact]
    public async Task TenantCircuitHandler_ResolvesFallbackTenantAndCircuitUser_WhenHttpContextIsNull()
    {
        // Arrange
        var oasisId = Guid.NewGuid();
        var resolvedOasis = new ResolvedTenant(
            TenantId: oasisId,
            Slug: "oasis-grand-hall",
            Name: "Oasis Grand Hall",
            TimeZoneId: "America/Chicago",
            IsActive: true,
            Theme: CreateTheme("Oasis Grand Hall"));

        var tenantResolver = Substitute.For<ITenantResolver>();
        tenantResolver.ResolveByHostAsync("localhost", Arg.Any<CancellationToken>()).Returns((ResolvedTenant?)null);
        tenantResolver.ResolveBySlugAsync("oasis-grand-hall", Arg.Any<CancellationToken>()).Returns(resolvedOasis);

        var hostResolver = new TenantHostResolver(tenantResolver, Options.Create(new TenancyOptions()));
        var tenantContext = new TenantContext();
        var navManager = new TestNavigationManager("http://localhost:5000/", "http://localhost:5000/admin/pages");
        var httpContextAccessor = Substitute.For<IHttpContextAccessor>();
        httpContextAccessor.HttpContext.Returns((HttpContext?)null);

        var userId = Guid.NewGuid();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Email, "admin@oasisgrandhall.com"),
            new Claim(AppClaimTypes.FullName, "Oasis Venue Admin"),
            new Claim(AppClaimTypes.TenantId, oasisId.ToString()),
            new Claim(ClaimTypes.Role, AppRoles.VenueAdmin)
        ], "TestAuth"));
        var authStateProvider = new StaticAuthenticationStateProvider(principal);
        var circuitUserAccessor = new CircuitUserAccessor();

        var handler = new TenantCircuitHandler(
            tenantContext,
            hostResolver,
            navManager,
            httpContextAccessor,
            authStateProvider,
            circuitUserAccessor);

        // Act
        await handler.OnCircuitOpenedAsync(null!, CancellationToken.None);
        var currentUser = new HttpCurrentUserService(httpContextAccessor, circuitUserAccessor);

        // Assert
        tenantContext.IsResolved.Should().BeTrue();
        tenantContext.IsPlatformRoot.Should().BeFalse();
        tenantContext.TenantId.Should().Be(oasisId);
        tenantContext.Slug.Should().Be("oasis-grand-hall");

        currentUser.IsAuthenticated.Should().BeTrue();
        currentUser.UserId.Should().Be(userId);
        currentUser.TenantId.Should().Be(oasisId);
        currentUser.Email.Should().Be("admin@oasisgrandhall.com");
        currentUser.IsInRole(AppRoles.VenueAdmin).Should().BeTrue();
    }

    [Fact]
    public async Task TenantCircuitHandler_SetsPlatformRoot_WhenCircuitOpensOnPlatformHost()
    {
        // Arrange
        var tenantResolver = Substitute.For<ITenantResolver>();
        var hostResolver = new TenantHostResolver(tenantResolver, Options.Create(new TenancyOptions()));
        var tenantContext = new TenantContext();
        var navManager = new TestNavigationManager(
            "http://zerocoolvenue.localtest.me:5000/",
            "http://zerocoolvenue.localtest.me:5000/superadmin");
        var httpContextAccessor = Substitute.For<IHttpContextAccessor>();
        httpContextAccessor.HttpContext.Returns((HttpContext?)null);
        var authStateProvider = new StaticAuthenticationStateProvider(new ClaimsPrincipal(new ClaimsIdentity()));
        var circuitUserAccessor = new CircuitUserAccessor();

        var handler = new TenantCircuitHandler(
            tenantContext,
            hostResolver,
            navManager,
            httpContextAccessor,
            authStateProvider,
            circuitUserAccessor);

        // Act
        await handler.OnCircuitOpenedAsync(null!, CancellationToken.None);

        // Assert
        tenantContext.IsPlatformRoot.Should().BeTrue();
        tenantContext.IsResolved.Should().BeFalse();
    }

    [Fact]
    public async Task TenantCircuitHandler_CreateInboundActivityHandler_ResolvesBeforeNextExecutes()
    {
        // Arrange
        var oasisId = Guid.NewGuid();
        var resolvedOasis = new ResolvedTenant(
            TenantId: oasisId,
            Slug: "oasis-grand-hall",
            Name: "Oasis Grand Hall",
            TimeZoneId: "America/Chicago",
            IsActive: true,
            Theme: CreateTheme("Oasis Grand Hall"));

        var tenantResolver = Substitute.For<ITenantResolver>();
        tenantResolver.ResolveBySlugAsync("oasis-grand-hall", Arg.Any<CancellationToken>()).Returns(resolvedOasis);

        var hostResolver = new TenantHostResolver(tenantResolver, Options.Create(new TenancyOptions()));
        var tenantContext = new TenantContext();
        var navManager = new TestNavigationManager("http://localhost:5000/", "http://localhost:5000/admin/design");
        var httpContextAccessor = Substitute.For<IHttpContextAccessor>();
        var authStateProvider = new StaticAuthenticationStateProvider(new ClaimsPrincipal(new ClaimsIdentity()));
        var circuitUserAccessor = new CircuitUserAccessor();

        var handler = new TenantCircuitHandler(
            tenantContext,
            hostResolver,
            navManager,
            httpContextAccessor,
            authStateProvider,
            circuitUserAccessor);

        var resolvedInsideNext = false;
        var inbound = handler.CreateInboundActivityHandler(_ =>
        {
            resolvedInsideNext = tenantContext.IsResolved && tenantContext.TenantId == oasisId;
            return Task.CompletedTask;
        });

        // Act
        await inbound(null!);

        // Assert
        resolvedInsideNext.Should().BeTrue();
    }

    private static TenantThemeSnapshot CreateTheme(string venueName, bool isPlatformRoot = false) =>
        new(
            VenueName: venueName,
            Tagline: "Luxury Venue",
            PrimaryColor: "#093d2f",
            SecondaryColor: "#f8f4ee",
            AccentColor: "#a98754",
            TextColor: "#1a1a1a",
            HeadingFont: "'Cormorant Garamond', serif",
            BodyFont: "'Plus Jakarta Sans', sans-serif",
            IsPlatformRoot: isPlatformRoot);

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager(string baseUri, string uri)
        {
            Initialize(baseUri, uri);
        }

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
            Uri = ToAbsoluteUri(uri).ToString();
        }
    }

    private sealed class StaticAuthenticationStateProvider(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(user));
    }
}

public sealed class Slice67AuthUiTests : TestContext
{
    [Fact]
    public void SignInRequired_AppendsReturnUrl_WhenRenderedOnPaymentRoute()
    {
        // Arrange
        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo("http://localhost/payment");

        // Act
        var cut = RenderComponent<SignInRequired>();

        // Assert
        var loginLink = cut.Find("a.btn-luxury");
        loginLink.GetAttribute("href").Should().Be("/login?ReturnUrl=%2Fpayment");
    }

    [Theory]
    [InlineData(AppRoles.Administrator, "http://localhost/login", true, "http://localhost/superadmin")]
    [InlineData(AppRoles.VenueAdmin, "http://localhost/login", false, "http://localhost/admin")]
    [InlineData(AppRoles.VenueCustomer, "http://localhost/login", false, "http://localhost/portal")]
    [InlineData(AppRoles.VenueCustomer, "http://localhost/login?ReturnUrl=%2Fpayment", false, "http://localhost/payment")]
    [InlineData(AppRoles.VenueCustomer, "http://localhost/login?ReturnUrl=%2Fadmin%2Fpages", false, "http://localhost/portal")]
    public void Login_RedirectsToRoleOrCompatibleReturnUrl_OnSuccessfulSubmit(
        string role,
        string initialUrl,
        bool isPlatformRoot,
        string expectedUri)
    {
        // Arrange
        var authService = Substitute.For<IAuthService>();
        authService.LoginAsync(Arg.Any<LoginRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AuthResult(
                Succeeded: true,
                StatusCode: 200,
                ErrorMessage: null,
                User: new AuthUserResponse(
                    UserId: Guid.NewGuid(),
                    Email: "user@example.com",
                    FullName: "Test User",
                    TenantId: role == AppRoles.Administrator ? null : Guid.NewGuid(),
                    Roles: [role])));

        var themeService = Substitute.For<ITenantThemeService>();
        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                VenueName: isPlatformRoot ? "ZeroCoolVenue" : "Oasis Grand Hall",
                Tagline: "Luxury Venue",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#f8f4ee",
                AccentColor: "#a98754",
                TextColor: "#1a1a1a",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif",
                IsPlatformRoot: isPlatformRoot));

        Services.AddSingleton(authService);
        Services.AddSingleton(themeService);

        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo(initialUrl);

        var cut = RenderComponent<Login>();
        cut.Find("input#login-email").Change("user@example.com");
        cut.Find("input#login-password").Change("DevPassword123");

        // Act
        cut.Find("form").Submit();

        // Assert
        nav.Uri.Should().Be(expectedUri);
    }

    [Fact]
    public void Register_RedirectsCustomerToPortal_WhenNoReturnUrlSpecified()
    {
        // Arrange
        var authService = Substitute.For<IAuthService>();
        authService.RegisterCustomerAsync(Arg.Any<RegisterCustomerRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AuthResult(
                Succeeded: true,
                StatusCode: 201,
                ErrorMessage: null,
                User: new AuthUserResponse(
                    UserId: Guid.NewGuid(),
                    Email: "new@example.com",
                    FullName: "New Customer",
                    TenantId: Guid.NewGuid(),
                    Roles: [AppRoles.VenueCustomer])));

        Services.AddSingleton(authService);

        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo("http://localhost/register");

        var cut = RenderComponent<Register>();
        cut.Find("input#register-fullname").Change("New Customer");
        cut.Find("input#register-email").Change("new@example.com");
        cut.Find("input#register-password").Change("DevPassword123");

        // Act
        cut.Find("form").Submit();

        // Assert
        nav.Uri.Should().Be("http://localhost/portal");
    }
}

public sealed class Slice67AuthAndPaymentIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string PlatformHost = "www.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;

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
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);
        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            "customer@oasisgrandhall.com",
            TestPassword,
            "Oasis Customer",
            AppRoles.VenueCustomer,
            _oasisTenantId);
        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            timeProvider,
            "superadmin@zerocoolvenue.local",
            TestPassword,
            "Platform Admin",
            AppRoles.Administrator,
            tenantId: null);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task AnonymousPaymentPage_ShowsSignInRequiredImmediately_AndBlocksCheckoutApi()
    {
        // Arrange
        using var client = CreateClient(OasisHost);

        // Act
        var pageResp = await client.GetAsync("/payment");
        var html = await pageResp.Content.ReadAsStringAsync();

        var checkoutResp = await client.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                PaymentType: PaymentTypes.Deposit,
                ReservationId: null,
                EventDate: new DateOnly(2027, 9, 10),
                FullName: "Anon Guest",
                Email: "anon@example.com",
                Phone: null,
                EventType: "Wedding",
                PackageName: "Gold",
                AcceptedNonRefundableTerms: true));

        var policyResp = await client.GetAsync("/api/payments/policy");

        // Assert
        pageResp.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("signin-required-hero");
        html.Should().Contain("/login?ReturnUrl=%2Fpayment");
        html.Should().NotContain("payment-checkout-form");

        checkoutResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        policyResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AuthenticatedCustomer_CanViewPaymentCheckoutForm()
    {
        // Arrange
        using var client = CreateClient(OasisHost);
        var loginResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("customer@oasisgrandhall.com", TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Act
        var pageResp = await client.GetAsync("/payment");
        var html = await pageResp.Content.ReadAsStringAsync();

        // Assert
        pageResp.StatusCode.Should().Be(HttpStatusCode.OK);
        html.Should().Contain("payment-checkout-form");
        html.Should().NotContain("signin-required-hero");
    }

    [Theory]
    [InlineData(OasisHost, "customer@oasisgrandhall.com")]
    [InlineData(PlatformHost, "superadmin@zerocoolvenue.local")]
    public async Task PostLogout_ClearsAuthCookieAndRedirectsToRoot_OnTenantAndPlatformHosts(
        string host,
        string email)
    {
        // Arrange
        using var client = CreateClient(host);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var meBefore = await client.GetAsync("/api/auth/me");
        meBefore.StatusCode.Should().Be(HttpStatusCode.OK);

        // Grab a valid antiforgery token from /login
        var loginPageHtml = await client.GetStringAsync("/login");
        var tokenMatch = Regex.Match(
            loginPageHtml,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            RegexOptions.IgnoreCase);
        tokenMatch.Success.Should().BeTrue();
        var antiForgeryToken = WebUtility.HtmlDecode(tokenMatch.Groups[1].Value);

        // Act
        using var formContent = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("__RequestVerificationToken", antiForgeryToken)
        ]);
        var logoutResp = await client.PostAsync("/logout", formContent);

        // Assert
        logoutResp.StatusCode.Should().Be(HttpStatusCode.Redirect);
        logoutResp.Headers.Location?.ToString().Should().Be("/");

        var meAfter = await client.GetAsync("/api/auth/me");
        meAfter.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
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
}
