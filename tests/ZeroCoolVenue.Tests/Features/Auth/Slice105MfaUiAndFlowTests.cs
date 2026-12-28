using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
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
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Layout;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed class Slice105MfaUiTests : TestContext
{
    private static MfaStatusResponse CreateStatus(
        bool mfaEnabled = false,
        bool auth = false,
        bool email = false,
        bool sms = false,
        bool smsOptOut = false,
        int recoveryCount = 0) =>
        new(
            MfaEnabled: mfaEnabled,
            AuthenticatorEnabled: auth,
            EmailEnabled: email,
            SmsEnabled: sms,
            MaskedEmail: "j***@example.com",
            MaskedPhoneNumber: sms ? "***-***-0199" : null,
            SmsOptOut: smsOptOut,
            SmsOptOutUpdatedAtUtc: smsOptOut ? DateTimeOffset.UtcNow : null,
            RemainingRecoveryCodesCount: recoveryCount);

    private static TenantThemeSnapshot CreateTheme(bool isPlatformRoot = false) =>
        new(
            VenueName: isPlatformRoot ? "ZeroCoolVenue" : "Oasis Grand Hall",
            Tagline: "Luxury Venue",
            PrimaryColor: "#093d2f",
            SecondaryColor: "#f8f4ee",
            AccentColor: "#a98754",
            TextColor: "#1a1a1a",
            HeadingFont: "'Cormorant Garamond', serif",
            BodyFont: "'Inter', sans-serif",
            IsPlatformRoot: isPlatformRoot);

    [Fact]
    public void AccountSecurity_RendersAllMfaCardsAndAccountPanelLinksToAccountSecurity()
    {
        // Arrange
        var mfaService = Substitute.For<IMfaService>();
        mfaService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(CreateStatus()));
        Services.AddSingleton(mfaService);

        // Act
        var securityCut = RenderComponent<AccountSecurity>();
        var panelCut = RenderComponent<AccountPanel>(p => p.Add(
            x => x.User,
            new AccountMenuUser("Pat Example", "pat@example.com", "Customer", "/portal", "My Portal")));

        // Assert
        securityCut.Find("[data-testid='mfa-overall-status']").TextContent.Should().Contain("MFA Off");
        securityCut.Find("[data-testid='mfa-card-authenticator']").Should().NotBeNull();
        securityCut.Find("[data-testid='mfa-card-email']").Should().NotBeNull();
        securityCut.Find("[data-testid='mfa-card-sms']").Should().NotBeNull();
        securityCut.Find("[data-testid='mfa-card-recovery']").Should().NotBeNull();
        securityCut.Find("[data-testid='mfa-card-sms-optout']").Should().NotBeNull();

        var securityLink = panelCut.Find("a[data-testid='account-security-link']");
        securityLink.GetAttribute("href").Should().Be("/account/security");
        securityLink.TextContent.Trim().Should().Be("Security & MFA");
    }

    [Fact]
    public void AccountSecurity_AuthenticatorSetupWizard_DisplaysQrManualKeyAndOneTimeRecoveryCodes()
    {
        // Arrange
        var mfaService = Substitute.For<IMfaService>();
        mfaService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(CreateStatus()));
        mfaService.BeginAuthenticatorSetupAsync(Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(new MfaAuthenticatorSetupResponse(
                ManualEntryKey: "ABCD EFGH IJKL MNOP",
                OtpAuthUri: "otpauth://totp/ZeroCoolVenue:j@example.com?secret=ABCDEFGHIJKLMNOP",
                QrCodeDataUri: "data:image/svg+xml;base64,PHN2Zz48L3N2Zz4=")));
        mfaService.VerifyAuthenticatorSetupAsync(Arg.Any<VerifyMfaCodeRequest>(), Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(new MfaEnrollmentCompletedResponse(
                Status: CreateStatus(mfaEnabled: true, auth: true, recoveryCount: 10),
                RecoveryCodes: ["AAAA-1111", "BBBB-2222"])));
        Services.AddSingleton(mfaService);

        var cut = RenderComponent<AccountSecurity>();

        // Act — start setup
        cut.Find("[data-testid='mfa-auth-begin-btn']").Click();

        // Assert — QR & manual key rendered
        cut.Find("img[data-testid='mfa-qr-image']").GetAttribute("src")
            .Should().StartWith("data:image/svg+xml;base64,");
        cut.Find("[data-testid='mfa-manual-key']").TextContent.Should().Contain("ABCD EFGH IJKL MNOP");

        // Act — verify 6-digit code
        cut.Find("#mfa-auth-verify-code").Change("654321");
        cut.Find("[data-testid='mfa-auth-verify-btn']").Click();

        // Assert — recovery codes displayed once and cleared on acknowledgment
        cut.Find("[data-testid='mfa-overall-status']").TextContent.Should().Contain("MFA Enabled");
        var codesBanner = cut.Find("[data-testid='mfa-recovery-codes-banner']");
        codesBanner.TextContent.Should().Contain("AAAA-1111");
        codesBanner.TextContent.Should().Contain("BBBB-2222");

        cut.Find("[data-testid='mfa-recovery-ack-btn']").Click();
        cut.FindAll("[data-testid='mfa-recovery-codes-banner']").Should().BeEmpty();
    }

    [Fact]
    public void AccountSecurity_EmailEnrollmentAndPasswordConfirmedDisable_UpdatesStatus()
    {
        // Arrange
        var mfaService = Substitute.For<IMfaService>();
        mfaService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(CreateStatus()));
        mfaService.BeginEmailEnrollmentAsync(Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(new MfaChallengeStartedResponse(
                ChallengeToken: "email-enroll-token-1",
                Method: MfaMethods.Email,
                MaskedDestination: "j***@example.com",
                ExpiresAtUtc: DateTimeOffset.UtcNow.AddMinutes(10))));
        mfaService.VerifyEmailEnrollmentAsync(
                Arg.Is<VerifyEnrollmentChallengeRequest>(r => r.ChallengeToken == "email-enroll-token-1" && r.Code == "123456"),
                Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(new MfaEnrollmentCompletedResponse(
                Status: CreateStatus(mfaEnabled: true, email: true, recoveryCount: 10),
                RecoveryCodes: ["CCCC-3333"])));
        mfaService.DisableEmailAsync(
                Arg.Is<DisableMfaMethodRequest>(r => r.CurrentPassword == "SecretPass123!"),
                Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(CreateStatus(mfaEnabled: false, email: false, recoveryCount: 10)));
        Services.AddSingleton(mfaService);

        var cut = RenderComponent<AccountSecurity>();

        // Act — enroll email MFA
        cut.Find("[data-testid='mfa-email-begin-btn']").Click();
        cut.Find("#mfa-email-verify-code").Change("123456");
        cut.Find("[data-testid='mfa-email-verify-btn']").Click();

        // Assert — enabled
        cut.Find("[data-testid='mfa-email-status']").TextContent.Trim().Should().Be("Enabled");

        // Act — disable with password
        cut.Find("#mfa-email-disable-password").Change("SecretPass123!");
        cut.Find("[data-testid='mfa-email-disable-btn']").Click();

        // Assert — disabled
        cut.Find("[data-testid='mfa-email-status']").TextContent.Trim().Should().Be("Not Enabled");
        mfaService.Received(1).DisableEmailAsync(
            Arg.Is<DisableMfaMethodRequest>(r => r.CurrentPassword == "SecretPass123!"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void AccountSecurity_SmsOptOut_RequiresPasswordWhenSmsMfaEnabled_AndBlocksEnrollmentWhenOptedOut()
    {
        // Arrange
        var mfaService = Substitute.For<IMfaService>();
        mfaService.GetStatusAsync(Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(CreateStatus(mfaEnabled: true, sms: true, smsOptOut: false, recoveryCount: 10)));
        mfaService.UpdateSmsOptOutAsync(
                Arg.Is<UpdateSmsOptOutRequest>(r => r.SmsOptOut && r.CurrentPassword == "MyPass123!"),
                Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(CreateStatus(mfaEnabled: false, sms: false, smsOptOut: true, recoveryCount: 10)));
        mfaService.UpdateSmsOptOutAsync(
                Arg.Is<UpdateSmsOptOutRequest>(r => !r.SmsOptOut && r.CurrentPassword == null),
                Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(CreateStatus(mfaEnabled: false, sms: false, smsOptOut: false, recoveryCount: 10)));
        Services.AddSingleton(mfaService);

        var cut = RenderComponent<AccountSecurity>();

        // Assert — password prompt and dual-impact warning shown
        cut.Find("[data-testid='mfa-card-sms-optout']").TextContent
            .Should().Contain("SMS Multi-Factor Authentication")
            .And.Contain("transactional SMS notifications");
        cut.Find("[data-testid='mfa-sms-optout-mfa-warning']").Should().NotBeNull();

        // Act — try opting out without password -> blocked client-side
        cut.Find("[data-testid='mfa-sms-optout-btn']").Click();
        cut.Find("[data-testid='mfa-error-banner']").TextContent.Should().Contain("current password");

        // Act — opt out with password
        cut.Find("#mfa-sms-optout-password").Change("MyPass123!");
        cut.Find("[data-testid='mfa-sms-optout-btn']").Click();

        // Assert — opted out disables SMS MFA enrollment controls and offers opt-in
        cut.Find("[data-testid='mfa-sms-opted-out-notice']").Should().NotBeNull();
        cut.FindAll("[data-testid='mfa-sms-begin-btn']").Should().BeEmpty();
        cut.Find("[data-testid='mfa-sms-optin-btn']").Should().NotBeNull();

        // Act — opt back in
        cut.Find("[data-testid='mfa-sms-optin-btn']").Click();
        cut.Find("[data-testid='mfa-sms-begin-btn']").Should().NotBeNull();
    }

    [Fact]
    public void Login_TwoStepMfa_TransitionsToChallenge_ResendsCode_AndNavigatesSafelyPreservingReturnUrl()
    {
        // Arrange
        var authService = Substitute.For<IAuthService>();
        var mfaService = Substitute.For<IMfaService>();
        var themeService = Substitute.For<ITenantThemeService>();

        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateTheme(isPlatformRoot: false));

        authService.LoginAsync(Arg.Any<LoginRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AuthResult(
                Succeeded: true,
                StatusCode: 200,
                ErrorMessage: null,
                User: null,
                RequiresMfa: true,
                MfaChallengeToken: "login-challenge-xyz",
                AvailableMfaMethods: [MfaMethods.Authenticator, MfaMethods.Email, MfaMethods.RecoveryCode],
                DefaultMfaMethod: MfaMethods.Authenticator,
                MfaMaskedEmail: "c***@example.com",
                MfaMaskedPhoneNumber: null));

        mfaService.SendLoginChallengeCodeAsync(
                Arg.Is<SendLoginMfaChallengeRequest>(r => r.ChallengeToken == "login-challenge-xyz" && r.Method == MfaMethods.Email),
                Arg.Any<CancellationToken>())
            .Returns(MfaResult.Ok(new MfaChallengeStartedResponse(
                ChallengeToken: "login-challenge-xyz",
                Method: MfaMethods.Email,
                MaskedDestination: "c***@example.com",
                ExpiresAtUtc: DateTimeOffset.UtcNow.AddMinutes(10))));

        mfaService.VerifyLoginChallengeAsync(
                Arg.Is<VerifyLoginMfaChallengeRequest>(r =>
                    r.ChallengeToken == "login-challenge-xyz"
                    && r.Method == MfaMethods.Email
                    && r.Code == "998877"),
                Arg.Any<CancellationToken>())
            .Returns(new AuthResult(
                Succeeded: true,
                StatusCode: 200,
                ErrorMessage: null,
                User: new AuthUserResponse(Guid.NewGuid(), "cust@example.com", "Cust", Guid.NewGuid(), [AppRoles.VenueCustomer])));

        Services.AddSingleton(authService);
        Services.AddSingleton(mfaService);
        Services.AddSingleton(themeService);

        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo("http://oasisgrandhall.com/login?ReturnUrl=%2Fportal");

        var cut = RenderComponent<Login>();

        // Act — Step 1 credentials submit
        cut.Find("#login-email").Change("cust@example.com");
        cut.Find("#login-password").Change("ValidPass123!");
        cut.Find("form").Submit();

        // Assert — Step 2 MFA form shown
        cut.Find("h1#login-heading").TextContent.Should().Contain("Verify Your Sign-In");
        cut.Find("[data-testid='login-mfa-form']").Should().NotBeNull();
        cut.Find("[data-testid='mfa-method-select']").Should().NotBeNull();

        // Act — Switch to Email & click Send/Resend
        cut.Find("[data-testid='mfa-method-select']").Change(MfaMethods.Email);
        cut.Find("[data-testid='mfa-send-code-button']").Click();
        cut.Find("[data-testid='login-mfa-form']").Submit();

        // Assert — resend dispatched
        cut.Find("[data-testid='login-mfa-status']").TextContent.Should().Contain("c***@example.com");

        // Act — Enter OTP and verify
        cut.Find("[data-testid='mfa-code-input']").Change("998877");
        cut.Find("[data-testid='mfa-verify-submit']").Click();
        cut.Find("[data-testid='login-mfa-form']").Submit();

        // Assert — navigated safely to ReturnUrl
        nav.Uri.Should().EndWith("/portal");
    }

    [Fact]
    public void Login_TwoStepMfa_RejectsUnsafeExternalReturnUrl_AndFallsBackToRoleLanding()
    {
        // Arrange
        var authService = Substitute.For<IAuthService>();
        var mfaService = Substitute.For<IMfaService>();
        var themeService = Substitute.For<ITenantThemeService>();

        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(CreateTheme(isPlatformRoot: false));

        authService.LoginAsync(Arg.Any<LoginRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AuthResult(
                Succeeded: true,
                StatusCode: 200,
                ErrorMessage: null,
                User: null,
                RequiresMfa: true,
                MfaChallengeToken: "challenge-open-redirect",
                AvailableMfaMethods: [MfaMethods.Authenticator],
                DefaultMfaMethod: MfaMethods.Authenticator));

        mfaService.VerifyLoginChallengeAsync(Arg.Any<VerifyLoginMfaChallengeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AuthResult(
                Succeeded: true,
                StatusCode: 200,
                ErrorMessage: null,
                User: new AuthUserResponse(Guid.NewGuid(), "cust@example.com", "Cust", Guid.NewGuid(), [AppRoles.VenueCustomer])));

        Services.AddSingleton(authService);
        Services.AddSingleton(mfaService);
        Services.AddSingleton(themeService);

        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo("http://oasisgrandhall.com/login?ReturnUrl=https%3A%2F%2Fevil.example%2Fphish");

        var cut = RenderComponent<Login>();

        // Act
        cut.Find("#login-email").Change("cust@example.com");
        cut.Find("#login-password").Change("ValidPass123!");
        cut.Find("form").Submit();

        cut.Find("[data-testid='mfa-code-input']").Change("123456");
        cut.Find("[data-testid='mfa-verify-submit']").Click();
        cut.Find("[data-testid='login-mfa-form']").Submit();

        // Assert — open redirect rejected, routed safely to /portal
        nav.Uri.Should().EndWith("/portal");
    }
}

public sealed partial class Slice105MfaHttpFlowTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string PlatformRootHost = "zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private CapturingNotificationFactory _notifications = null!;
    private FixedClock _clock = null!;
    private Guid _oasisTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _notifications = new CapturingNotificationFactory();
        _clock = new FixedClock(new DateTimeOffset(2026, 12, 28, 17, 0, 0, TimeSpan.Zero));

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Tenancy:PlatformHosts:0"] = PlatformRootHost,
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Notifications:DefaultFromEmail"] = "noreply@zerocoolvenue.local",
                        ["Notifications:DefaultFromName"] = "ZeroCoolVenue",
                        ["Notifications:DefaultFromPhoneNumber"] = "+15550000000"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));

                    services.RemoveAll<INotificationProviderFactory>();
                    services.AddSingleton<INotificationProviderFactory>(_notifications);

                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(_clock);
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, _clock, CancellationToken.None);

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _clock,
            email: "platform@zerocoolvenue.local",
            password: TestPassword,
            fullName: "Platform Owner",
            role: AppRoles.Administrator,
            tenantId: null,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _clock,
            email: "mfa.ssr@oasisgrandhall.com",
            password: TestPassword,
            fullName: "SSR MFA Customer",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);
    }

    public Task DisposeAsync() => DisposeCoreAsync();

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeCoreAsync();

    private async Task DisposeCoreAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private HttpClient CreateClientForHost(string host, bool allowAutoRedirect = false)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = allowAutoRedirect,
            HandleCookies = true
        });
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    [Fact]
    public async Task AccountSecurity_Route_WorksOnPlatformRootAndTenantHost_AndGatesAnonymousUsers()
    {
        // Arrange — anonymous client on Platform Root is redirected to /login?ReturnUrl=/account/security
        using var anonPlatform = CreateClientForHost(PlatformRootHost);
        var anonPlatformResponse = await anonPlatform.GetAsync("/account/security");
        anonPlatformResponse.StatusCode.Should().Be(HttpStatusCode.Found);
        anonPlatformResponse.Headers.Location?.ToString().Should().Contain("/login");
        anonPlatformResponse.Headers.Location?.ToString().Should().Contain("ReturnUrl");

        // Act — authenticate Platform Administrator on Platform Root
        using var adminClient = CreateClientForHost(PlatformRootHost);
        var loginResp = await adminClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("platform@zerocoolvenue.local", TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var platformSecurityResp = await adminClient.GetAsync("/account/security");

        // Assert — HTTP 200 (not 404 from TenantResolutionMiddleware) and renders page shell
        platformSecurityResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminHtml = await platformSecurityResp.Content.ReadAsStringAsync();
        adminHtml.Should().Contain("Multi-Factor Authentication");

        // Act — authenticate Venue Customer on tenant host
        using var customerClient = CreateClientForHost(OasisHost);
        var custLoginResp = await customerClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("mfa.ssr@oasisgrandhall.com", TestPassword));
        custLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var tenantSecurityResp = await customerClient.GetAsync("/account/security");
        tenantSecurityResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await tenantSecurityResp.Content.ReadAsStringAsync()).Should().Contain("Multi-Factor Authentication");
    }

    [Fact]
    public async Task SsrLogin_TwoStepMfaFlow_CompletesViaHttpPost_SetsAuthCookie_AndRedirectsToRoleLanding()
    {
        // Arrange — enable Email MFA on mfa.ssr@oasisgrandhall.com via API first
        using (var setupClient = CreateClientForHost(OasisHost))
        {
            var loginResp = await setupClient.PostAsJsonAsync(
                "/api/auth/login",
                new LoginRequest("mfa.ssr@oasisgrandhall.com", TestPassword));
            loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

            var beginEmail = await setupClient.PostAsync("/api/auth/mfa/email/enable", content: null);
            beginEmail.StatusCode.Should().Be(HttpStatusCode.OK);
            var started = await beginEmail.Content.ReadFromJsonAsync<MfaChallengeStartedResponse>();
            started.Should().NotBeNull();

            var enrollCode = ExtractSixDigitCode(_notifications.SentEmails[^1].PlainTextBody);
            var verifyEmail = await setupClient.PostAsJsonAsync(
                "/api/auth/mfa/email/verify",
                new VerifyEnrollmentChallengeRequest(started!.ChallengeToken, enrollCode));
            verifyEmail.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Act — fresh anonymous client performs real SSR GET /login -> POST /login (Step 1) -> POST /login (Step 2)
        using var browserClient = CreateClientForHost(OasisHost, allowAutoRedirect: false);
        var getLogin = await browserClient.GetAsync("/login?ReturnUrl=%2Faccount%2Fsecurity");
        getLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var step1Html = await getLogin.Content.ReadAsStringAsync();
        var step1Token = ExtractHiddenInput(step1Html, "__RequestVerificationToken");
        step1Token.Should().NotBeNullOrWhiteSpace();

        var step1CountBefore = _notifications.SentEmails.Length;
        using var step1Form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = step1Token!,
            ["_handler"] = "login",
            ["Input.Email"] = "mfa.ssr@oasisgrandhall.com",
            ["Input.Password"] = TestPassword,
            ["Input.RememberMe"] = "false"
        });

        var step1Response = await browserClient.PostAsync("/login?ReturnUrl=%2Faccount%2Fsecurity", step1Form);
        step1Response.StatusCode.Should().Be(HttpStatusCode.OK);
        var step2Html = await step1Response.Content.ReadAsStringAsync();

        // Assert — rendered Step 2 MFA verification form with no auth cookie yet
        step2Html.Should().Contain("Verify Your Sign-In");
        step2Html.Should().Contain("login-mfa");
        step1Response.Headers.TryGetValues("Set-Cookie", out var step1Cookies);
        (step1Cookies ?? []).Should().NotContain(c => c.Contains("ZeroCoolVenue.Auth=", StringComparison.Ordinal));
        _notifications.SentEmails.Length.Should().BeGreaterThan(step1CountBefore);

        var step2Antiforgery = ExtractHiddenInput(step2Html, "__RequestVerificationToken");
        var challengeToken = ExtractHiddenInput(step2Html, "MfaInput.ChallengeToken");
        var availableCsv = ExtractHiddenInput(step2Html, "MfaInput.AvailableMethodsCsv");
        var maskedEmail = ExtractHiddenInput(step2Html, "MfaInput.MaskedEmail");
        var returnUrl = ExtractHiddenInput(step2Html, "MfaInput.ReturnUrl");
        challengeToken.Should().NotBeNullOrWhiteSpace();

        var otpCode = ExtractSixDigitCode(_notifications.SentEmails[^1].PlainTextBody);

        // Act — submit Step 2 verification code via SSR POST
        using var step2Form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = step2Antiforgery!,
            ["_handler"] = "login-mfa",
            ["MfaInput.ChallengeToken"] = challengeToken!,
            ["MfaInput.AvailableMethodsCsv"] = availableCsv ?? MfaMethods.Email,
            ["MfaInput.MaskedEmail"] = maskedEmail ?? string.Empty,
            ["MfaInput.ReturnUrl"] = returnUrl ?? "/account/security",
            ["MfaInput.SelectedMethod"] = MfaMethods.Email,
            ["MfaInput.Code"] = otpCode,
            ["MfaInput.Action"] = "verify"
        });

        var step2Response = await browserClient.PostAsync("/login?ReturnUrl=%2Faccount%2Fsecurity", step2Form);

        // Assert — 302 redirect to preserved ReturnUrl AND ZeroCoolVenue.Auth cookie issued!
        step2Response.StatusCode.Should().Be(HttpStatusCode.Found);
        step2Response.Headers.Location?.ToString().Should().EndWith("/account/security");
        step2Response.Headers.TryGetValues("Set-Cookie", out var step2Cookies).Should().BeTrue();
        step2Cookies!.Should().Contain(c => c.Contains("ZeroCoolVenue.Auth=", StringComparison.Ordinal));
    }

    private static string? ExtractHiddenInput(string html, string name)
    {
        var pattern = $@"<input[^>]*name=""{Regex.Escape(name)}""[^>]*value=""([^""]*)""|<input[^>]*value=""([^""]*)""[^>]*name=""{Regex.Escape(name)}""";
        var match = Regex.Match(html, pattern, RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        return WebUtility.HtmlDecode(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
    }

    private static string ExtractSixDigitCode(string? text)
    {
        text.Should().NotBeNullOrWhiteSpace();
        var match = SixDigitCodeRegex().Match(text!);
        match.Success.Should().BeTrue($"expected a 6-digit code in notification body: {text}");
        return match.Value;
    }

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex SixDigitCodeRegex();

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class CapturingNotificationFactory : INotificationProviderFactory
    {
        private readonly ConcurrentQueue<EmailMessagePayload> _emails = new();
        private readonly ConcurrentQueue<SmsMessagePayload> _sms = new();

        public EmailMessagePayload[] SentEmails => _emails.ToArray();
        public SmsMessagePayload[] SentSms => _sms.ToArray();

        public IEmailProvider CreateEmailProvider(TenantNotificationConfig? tenantConfig) =>
            new CapturingEmailProvider(_emails);

        public ISmsProvider CreateSmsProvider(TenantNotificationConfig? tenantConfig) =>
            new CapturingSmsProvider(_sms);

        private sealed class CapturingEmailProvider(ConcurrentQueue<EmailMessagePayload> sink) : IEmailProvider
        {
            public string ProviderName => "TestCapture";

            public Task<ProviderDeliveryResult> SendAsync(EmailMessagePayload message, CancellationToken cancellationToken = default)
            {
                sink.Enqueue(message);
                return Task.FromResult(new ProviderDeliveryResult(ProviderName, true, Guid.NewGuid().ToString("N")));
            }
        }

        private sealed class CapturingSmsProvider(ConcurrentQueue<SmsMessagePayload> sink) : ISmsProvider
        {
            public string ProviderName => "TestCapture";

            public Task<ProviderDeliveryResult> SendAsync(SmsMessagePayload message, CancellationToken cancellationToken = default)
            {
                sink.Enqueue(message);
                return Task.FromResult(new ProviderDeliveryResult(ProviderName, true, Guid.NewGuid().ToString("N")));
            }
        }
    }
}
