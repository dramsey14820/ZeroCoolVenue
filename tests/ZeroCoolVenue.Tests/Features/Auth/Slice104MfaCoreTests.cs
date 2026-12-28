using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed partial class Slice104MfaCoreTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string PlatformRootHost = "zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private CapturingNotificationProviderFactory _notifications = null!;
    private MutableTimeProvider _clock = null!;
    private Guid _oasisTenantId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _notifications = new CapturingNotificationProviderFactory();
        _clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 28, 16, 0, 0, TimeSpan.Zero));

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
            email: "admin@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Venue Admin",
            role: AppRoles.VenueAdmin,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _clock,
            email: "customer@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Oasis Customer",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _clock,
            email: "smsuser@oasisgrandhall.com",
            password: TestPassword,
            fullName: "SMS Test Customer",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _clock,
            email: "recovery@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Recovery User",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _clock,
            email: "lockout@oasisgrandhall.com",
            password: TestPassword,
            fullName: "Lockout User",
            role: AppRoles.VenueCustomer,
            tenantId: _oasisTenantId,
            isActive: true,
            cancellationToken: CancellationToken.None);

        await IdentitySeeder.EnsureUserAsync(
            userManager,
            roleManager,
            _clock,
            email: "superadmin@zerocoolvenue.com",
            password: TestPassword,
            fullName: "Platform Admin",
            role: AppRoles.Administrator,
            tenantId: null,
            isActive: true,
            cancellationToken: CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void TotpHelper_GeneratesAndVerifiesRfc6238Codes_AndRejectsReplayInSameStep()
    {
        // RFC 6238 SHA-1 test secret "12345678901234567890" -> Base32 "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"
        const string rfcSecret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var t = DateTimeOffset.FromUnixTimeSeconds(59);

        var code6 = TotpHelper.ComputeCode(rfcSecret, t, periodSeconds: 30, digits: 6);
        code6.Should().Be("287082");

        TotpHelper.TryVerifyCode(rfcSecret, code6, t, lastAcceptedStep: null, out var step1).Should().BeTrue();
        step1.Should().Be(1);

        // Replay in the same step must be rejected.
        TotpHelper.TryVerifyCode(rfcSecret, code6, t, lastAcceptedStep: step1, out _).Should().BeFalse();

        // Next 30s step succeeds.
        var tNext = DateTimeOffset.FromUnixTimeSeconds(90);
        var nextCode = TotpHelper.ComputeCode(rfcSecret, tNext);
        TotpHelper.TryVerifyCode(rfcSecret, nextCode, tNext, lastAcceptedStep: step1, out var step2).Should().BeTrue();
        step2.Should().Be(3);
    }

    [Fact]
    public void QrCodeSvgGenerator_ProducesValidSvgDataUri_WithFinderPatterns()
    {
        var uri = TotpHelper.BuildOtpAuthUri("ZeroCoolVenue", "admin@oasisgrandhall.com", "JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP");
        var dataUri = QrCodeSvgGenerator.GenerateSvgDataUri(uri);

        dataUri.Should().StartWith("data:image/svg+xml;base64,");
        var svg = Encoding.UTF8.GetString(Convert.FromBase64String(dataUri["data:image/svg+xml;base64,".Length..]));
        svg.Should().StartWith("<svg ").And.Contain("<path ").And.EndWith("</svg>");

        var matrix = QrCodeSvgGenerator.Encode(uri);
        var size = matrix.GetLength(0);
        size.Should().BeGreaterThanOrEqualTo(21);
        // Top-left 7x7 finder outer border & center 3x3
        matrix[0, 0].Should().BeTrue();
        matrix[3, 3].Should().BeTrue();
        matrix[1, 1].Should().BeFalse();
        // Top-right & bottom-left finder centers
        matrix[3, size - 4].Should().BeTrue();
        matrix[size - 4, 3].Should().BeTrue();
    }

    [Fact]
    public async Task User_EnrollsAuthenticatorTotp_CompletesTwoStepLogin_AndBlocksChallengeReplay()
    {
        using var client = CreateClient(OasisHost);

        // Step 1: Normal login before MFA is enabled
        var initialLogin = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin@oasisgrandhall.com", TestPassword));
        initialLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialUser = await initialLogin.Content.ReadFromJsonAsync<AuthUserResponse>();
        initialUser.Should().NotBeNull();
        initialUser!.Email.Should().Be("admin@oasisgrandhall.com");

        // Step 2: Begin Authenticator setup
        var beginResp = await client.PostAsync("/api/auth/mfa/authenticator/begin", content: null);
        beginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var setup = await beginResp.Content.ReadFromJsonAsync<MfaAuthenticatorSetupResponse>();
        setup.Should().NotBeNull();
        setup!.ManualEntryKey.Should().NotBeNullOrWhiteSpace();
        setup.OtpAuthUri.Should().StartWith("otpauth://totp/ZeroCoolVenue:");
        setup.QrCodeDataUri.Should().StartWith("data:image/svg+xml;base64,");

        // Step 3: Verify Authenticator setup
        var setupCode = TotpHelper.ComputeCode(setup.ManualEntryKey, _clock.GetUtcNow());
        var verifySetupResp = await client.PostAsJsonAsync("/api/auth/mfa/authenticator/verify", new VerifyMfaCodeRequest(setupCode));
        verifySetupResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completed = await verifySetupResp.Content.ReadFromJsonAsync<MfaEnrollmentCompletedResponse>();
        completed.Should().NotBeNull();
        completed!.Status.MfaEnabled.Should().BeTrue();
        completed.Status.AuthenticatorEnabled.Should().BeTrue();
        completed.RecoveryCodes.Should().NotBeNull();
        completed.RecoveryCodes!.Count.Should().Be(10);

        // Step 4: Logout and login again with fresh client -> must require MFA and NOT issue auth cookie
        await client.PostAsync("/api/auth/logout", content: null);
        using var freshClient = CreateClient(OasisHost);
        var mfaLoginResp = await freshClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin@oasisgrandhall.com", TestPassword));
        mfaLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        mfaLoginResp.Headers.TryGetValues("Set-Cookie", out var setCookies).Should().BeFalse();

        var challenge = await mfaLoginResp.Content.ReadFromJsonAsync<MfaLoginChallengeResponse>();
        challenge.Should().NotBeNull();
        challenge!.RequiresMfa.Should().BeTrue();
        challenge.ChallengeToken.Should().NotBeNullOrWhiteSpace();
        challenge.DefaultMethod.Should().Be(MfaMethods.Authenticator);
        challenge.AvailableMethods.Should().Contain(MfaMethods.Authenticator);
        challenge.AvailableMethods.Should().Contain(MfaMethods.RecoveryCode);

        // Pre-MFA access to /api/auth/me must be rejected
        var meBefore = await freshClient.GetAsync("/api/auth/me");
        meBefore.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Advance clock by 35 seconds so TOTP step advances beyond enrollment step
        _clock.Advance(TimeSpan.FromSeconds(35));
        var loginTotp = TotpHelper.ComputeCode(setup.ManualEntryKey, _clock.GetUtcNow());

        // Step 5: Complete MFA challenge
        var verifyLoginResp = await freshClient.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge.ChallengeToken, MfaMethods.Authenticator, loginTotp));
        verifyLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var verifiedUser = await verifyLoginResp.Content.ReadFromJsonAsync<AuthUserResponse>();
        verifiedUser.Should().NotBeNull();
        verifiedUser!.Email.Should().Be("admin@oasisgrandhall.com");

        var meAfter = await freshClient.GetAsync("/api/auth/me");
        meAfter.StatusCode.Should().Be(HttpStatusCode.OK);

        // Step 6: Replay same challenge token must fail with 401
        _clock.Advance(TimeSpan.FromSeconds(35));
        var nextTotp = TotpHelper.ComputeCode(setup.ManualEntryKey, _clock.GetUtcNow());
        var replayResp = await freshClient.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge.ChallengeToken, MfaMethods.Authenticator, nextTotp));
        replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task User_EnrollsEmailOtpMfa_AndCompletesTwoStepLogin()
    {
        using var client = CreateClient(OasisHost);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("customer@oasisgrandhall.com", TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        _notifications.Clear();
        var enableResp = await client.PostAsync("/api/auth/mfa/email/enable", content: null);
        enableResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rawBody = await enableResp.Content.ReadAsStringAsync();

        var sentEmail = _notifications.SentEmails.LastOrDefault(e => e.ToEmail == "customer@oasisgrandhall.com");
        sentEmail.Should().NotBeNull();
        var enrollCode = ExtractSixDigitCode(sentEmail!.PlainTextBody);
        rawBody.Should().NotContain(enrollCode, "OTP codes must never be leaked in HTTP responses");

        var started = await enableResp.Content.ReadFromJsonAsync<MfaChallengeStartedResponse>();
        started.Should().NotBeNull();

        var verifyEnroll = await client.PostAsJsonAsync(
            "/api/auth/mfa/email/verify",
            new VerifyEnrollmentChallengeRequest(started!.ChallengeToken, enrollCode));
        verifyEnroll.StatusCode.Should().Be(HttpStatusCode.OK);
        var enrolled = await verifyEnroll.Content.ReadFromJsonAsync<MfaEnrollmentCompletedResponse>();
        enrolled!.Status.EmailEnabled.Should().BeTrue();
        enrolled.Status.MfaEnabled.Should().BeTrue();

        // Now perform two-step login with a fresh client
        _notifications.Clear();
        using var freshClient = CreateClient(OasisHost);
        var mfaLogin = await freshClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("customer@oasisgrandhall.com", TestPassword));
        mfaLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var challenge = await mfaLogin.Content.ReadFromJsonAsync<MfaLoginChallengeResponse>();
        challenge!.RequiresMfa.Should().BeTrue();
        challenge.DefaultMethod.Should().Be(MfaMethods.Email);

        var loginEmail = _notifications.SentEmails.LastOrDefault(e => e.ToEmail == "customer@oasisgrandhall.com");
        loginEmail.Should().NotBeNull();
        var loginCode = ExtractSixDigitCode(loginEmail!.PlainTextBody);

        var verifyLogin = await freshClient.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge.ChallengeToken, MfaMethods.Email, loginCode));
        verifyLogin.StatusCode.Should().Be(HttpStatusCode.OK);

        var meResp = await freshClient.GetAsync("/api/auth/me");
        meResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task User_EnrollsSmsOtpMfa_AndGlobalSmsOptOutDisablesSmsMfaAndSuppressesTransactionalSms()
    {
        const string phone = "+14055550177";
        using var client = CreateClient(OasisHost);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("smsuser@oasisgrandhall.com", TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        _notifications.Clear();
        var enableResp = await client.PostAsJsonAsync("/api/auth/mfa/sms/enable", new BeginSmsMfaEnrollmentRequest(phone));
        enableResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var started = await enableResp.Content.ReadFromJsonAsync<MfaChallengeStartedResponse>();

        var sentSms = _notifications.SentSms.LastOrDefault(s => s.ToPhoneNumber == phone);
        sentSms.Should().NotBeNull();
        var smsCode = ExtractSixDigitCode(sentSms!.Body);

        var verifySms = await client.PostAsJsonAsync(
            "/api/auth/mfa/sms/verify",
            new VerifyEnrollmentChallengeRequest(started!.ChallengeToken, smsCode));
        verifySms.StatusCode.Should().Be(HttpStatusCode.OK);
        var completed = await verifySms.Content.ReadFromJsonAsync<MfaEnrollmentCompletedResponse>();
        completed!.Status.SmsEnabled.Should().BeTrue();
        completed.Status.MfaEnabled.Should().BeTrue();

        // Opting out while SMS MFA is enabled requires current password
        var optOutNoPass = await client.PutAsJsonAsync("/api/auth/mfa/sms-opt-out", new UpdateSmsOptOutRequest(true));
        optOutNoPass.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Opting out with valid password succeeds, disables SMS MFA, and blocks re-enabling SMS MFA
        var optOutResp = await client.PutAsJsonAsync("/api/auth/mfa/sms-opt-out", new UpdateSmsOptOutRequest(true, TestPassword));
        optOutResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var optedOutStatus = await optOutResp.Content.ReadFromJsonAsync<MfaStatusResponse>();
        optedOutStatus!.SmsOptOut.Should().BeTrue();
        optedOutStatus.SmsEnabled.Should().BeFalse();
        optedOutStatus.MfaEnabled.Should().BeFalse();

        var blockedEnable = await client.PostAsJsonAsync("/api/auth/mfa/sms/enable", new BeginSmsMfaEnrollmentRequest(phone));
        blockedEnable.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Transactional SMS via INotificationService must be suppressed without invoking SMS provider
        _notifications.Clear();
        using var scope = _factory.Services.CreateScope();
        var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
        var smsResult = await notificationService.SendPlatformSmsAsync(
            new SendTemplatedSmsRequest(
                ToPhoneNumber: phone,
                TemplateType: NotificationTemplates.TourConfirmation,
                Tokens: new Dictionary<string, string>
                {
                    ["GuestName"] = "SMS Test Customer",
                    ["TourDateTime"] = "Friday 2:00 PM"
                }),
            tenantId: _oasisTenantId);

        smsResult.Succeeded.Should().BeTrue();
        smsResult.Value.Should().NotBeNull();
        smsResult.Value!.Status.Should().Be("Suppressed");
        _notifications.SentSms.Should().BeEmpty("SMS provider must not be invoked for opted-out recipients");
    }

    [Fact]
    public async Task RecoveryCode_SignsInOnce_DecrementsRemaining_AndCannotBeReused()
    {
        using var client = CreateClient(OasisHost);
        await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("recovery@oasisgrandhall.com", TestPassword));

        var begin = await (await client.PostAsync("/api/auth/mfa/authenticator/begin", null))
            .Content.ReadFromJsonAsync<MfaAuthenticatorSetupResponse>();
        var code = TotpHelper.ComputeCode(begin!.ManualEntryKey, _clock.GetUtcNow());
        var enrolled = await (await client.PostAsJsonAsync("/api/auth/mfa/authenticator/verify", new VerifyMfaCodeRequest(code)))
            .Content.ReadFromJsonAsync<MfaEnrollmentCompletedResponse>();

        var firstRecoveryCode = enrolled!.RecoveryCodes![0];
        enrolled.Status.RemainingRecoveryCodesCount.Should().Be(10);

        // Sign in using the recovery code
        using var loginClient1 = CreateClient(OasisHost);
        var challenge1 = await (await loginClient1.PostAsJsonAsync("/api/auth/login", new LoginRequest("recovery@oasisgrandhall.com", TestPassword)))
            .Content.ReadFromJsonAsync<MfaLoginChallengeResponse>();

        var verify1 = await loginClient1.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge1!.ChallengeToken, MfaMethods.RecoveryCode, firstRecoveryCode));
        verify1.StatusCode.Should().Be(HttpStatusCode.OK);

        var statusAfter = await (await loginClient1.GetAsync("/api/auth/mfa/status"))
            .Content.ReadFromJsonAsync<MfaStatusResponse>();
        statusAfter!.RemainingRecoveryCodesCount.Should().Be(9);

        // Attempt to reuse the exact same recovery code on a second login -> must fail with 401
        using var loginClient2 = CreateClient(OasisHost);
        var challenge2 = await (await loginClient2.PostAsJsonAsync("/api/auth/login", new LoginRequest("recovery@oasisgrandhall.com", TestPassword)))
            .Content.ReadFromJsonAsync<MfaLoginChallengeResponse>();

        var verifyReuse = await loginClient2.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge2!.ChallengeToken, MfaMethods.RecoveryCode, firstRecoveryCode));
        verifyReuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ChallengeLockout_AfterFiveInvalidAttempts_Returns429AndRejectsValidCode()
    {
        using var client = CreateClient(OasisHost);
        await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("lockout@oasisgrandhall.com", TestPassword));

        var begin = await (await client.PostAsync("/api/auth/mfa/authenticator/begin", null))
            .Content.ReadFromJsonAsync<MfaAuthenticatorSetupResponse>();
        var setupCode = TotpHelper.ComputeCode(begin!.ManualEntryKey, _clock.GetUtcNow());
        await client.PostAsJsonAsync("/api/auth/mfa/authenticator/verify", new VerifyMfaCodeRequest(setupCode));

        using var freshClient = CreateClient(OasisHost);
        var challenge = await (await freshClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("lockout@oasisgrandhall.com", TestPassword)))
            .Content.ReadFromJsonAsync<MfaLoginChallengeResponse>();

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var badResp = await freshClient.PostAsJsonAsync(
                "/api/auth/mfa/challenge/verify",
                new VerifyLoginMfaChallengeRequest(challenge!.ChallengeToken, MfaMethods.Authenticator, "000000"));
            badResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5th invalid attempt locks out the challenge with 429
        var fifthResp = await freshClient.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge!.ChallengeToken, MfaMethods.Authenticator, "000000"));
        fifthResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        // Even a valid TOTP code on the locked challenge must be rejected with 429
        _clock.Advance(TimeSpan.FromSeconds(35));
        var validCode = TotpHelper.ComputeCode(begin.ManualEntryKey, _clock.GetUtcNow());
        var afterLockResp = await freshClient.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge.ChallengeToken, MfaMethods.Authenticator, validCode));
        afterLockResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task PlatformAdmin_MfaEmailLogin_WorksOnPlatformRootWithoutActiveVenueTenant()
    {
        using var client = CreateClient(PlatformRootHost);
        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("superadmin@zerocoolvenue.com", TestPassword));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        _notifications.Clear();
        var enableResp = await client.PostAsync("/api/auth/mfa/email/enable", content: null);
        enableResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var started = await enableResp.Content.ReadFromJsonAsync<MfaChallengeStartedResponse>();

        var email = _notifications.SentEmails.LastOrDefault(e => e.ToEmail == "superadmin@zerocoolvenue.com");
        email.Should().NotBeNull();
        var enrollCode = ExtractSixDigitCode(email!.PlainTextBody);

        var verifyEnroll = await client.PostAsJsonAsync(
            "/api/auth/mfa/email/verify",
            new VerifyEnrollmentChallengeRequest(started!.ChallengeToken, enrollCode));
        verifyEnroll.StatusCode.Should().Be(HttpStatusCode.OK);

        // Fresh login on Platform Root
        _notifications.Clear();
        using var freshClient = CreateClient(PlatformRootHost);
        var mfaLogin = await freshClient.PostAsJsonAsync("/api/auth/login", new LoginRequest("superadmin@zerocoolvenue.com", TestPassword));
        mfaLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var challenge = await mfaLogin.Content.ReadFromJsonAsync<MfaLoginChallengeResponse>();
        challenge!.RequiresMfa.Should().BeTrue();
        challenge.DefaultMethod.Should().Be(MfaMethods.Email);

        var loginEmail = _notifications.SentEmails.LastOrDefault(e => e.ToEmail == "superadmin@zerocoolvenue.com");
        loginEmail.Should().NotBeNull();
        var loginCode = ExtractSixDigitCode(loginEmail!.PlainTextBody);

        // Cross-host redemption on a venue tenant must be rejected
        using var crossHostClient = CreateClient(OasisHost);
        var crossHostVerify = await crossHostClient.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge.ChallengeToken, MfaMethods.Email, loginCode));
        crossHostVerify.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Platform Root redemption succeeds
        var verifyLogin = await freshClient.PostAsJsonAsync(
            "/api/auth/mfa/challenge/verify",
            new VerifyLoginMfaChallengeRequest(challenge.ChallengeToken, MfaMethods.Email, loginCode));
        verifyLogin.StatusCode.Should().Be(HttpStatusCode.OK);

        // Disabling Email MFA requires correct current password
        var badDisable = await freshClient.PostAsJsonAsync("/api/auth/mfa/email/disable", new DisableMfaMethodRequest("WrongPass999"));
        badDisable.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var goodDisable = await freshClient.PostAsJsonAsync("/api/auth/mfa/email/disable", new DisableMfaMethodRequest(TestPassword));
        goodDisable.StatusCode.Should().Be(HttpStatusCode.OK);
        var finalStatus = await goodDisable.Content.ReadFromJsonAsync<MfaStatusResponse>();
        finalStatus!.MfaEnabled.Should().BeFalse();
        finalStatus.EmailEnabled.Should().BeFalse();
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

    private static string ExtractSixDigitCode(string text)
    {
        var match = SixDigitCodeRegex().Match(text);
        match.Success.Should().BeTrue($"Expected a 6-digit code in notification text: {text}");
        return match.Value;
    }

    [GeneratedRegex(@"\b\d{6}\b", RegexOptions.CultureInvariant)]
    private static partial Regex SixDigitCodeRegex();

    private sealed class MutableTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = startUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class CapturingNotificationProviderFactory : INotificationProviderFactory
    {
        private readonly ConcurrentQueue<EmailMessagePayload> _emails = new();
        private readonly ConcurrentQueue<SmsMessagePayload> _sms = new();

        public IReadOnlyList<EmailMessagePayload> SentEmails => _emails.ToArray();
        public IReadOnlyList<SmsMessagePayload> SentSms => _sms.ToArray();

        public void Clear()
        {
            while (_emails.TryDequeue(out _)) { }
            while (_sms.TryDequeue(out _)) { }
        }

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
