using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Auth;

public sealed partial class MfaService : IMfaService
{
    public const string TotpSecretProtectorPurpose = "ZeroCoolVenue.MfaTotpSecrets.v1";
    private const string TotpIssuer = "ZeroCoolVenue";
    private const int ChallengeTtlMinutes = 10;
    private const int DefaultMaxAttempts = 5;
    private const int MaxResendsPerChallenge = 5;
    private const int RecoveryCodeCount = 10;
    private const string RecoveryCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ICurrentUserService _currentUser;
    private readonly ITenantContext _tenantContext;
    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly INotificationService _notificationService;
    private readonly IDataProtector _totpProtector;
    private readonly TimeProvider _timeProvider;

    public MfaService(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        ICurrentUserService currentUser,
        ITenantContext tenantContext,
        IDbContextFactory<AppDbContext> dbContextFactory,
        INotificationService notificationService,
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(signInManager);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _userManager = userManager;
        _signInManager = signInManager;
        _currentUser = currentUser;
        _tenantContext = tenantContext;
        _dbContextFactory = dbContextFactory;
        _notificationService = notificationService;
        _totpProtector = dataProtectionProvider.CreateProtector(TotpSecretProtectorPurpose);
        _timeProvider = timeProvider;
    }

    public async Task<MfaResult<MfaStatusResponse>> GetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaStatusResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        return MfaResult.Ok(BuildStatus(user));
    }

    public async Task<MfaResult<MfaAuthenticatorSetupResponse>> BeginAuthenticatorSetupAsync(
        CancellationToken cancellationToken = default)
    {
        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaAuthenticatorSetupResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (user.MfaAuthenticatorEnabled)
        {
            return MfaResult.Fail<MfaAuthenticatorSetupResponse>(
                StatusCodes.Status409Conflict,
                "Authenticator app MFA is already enabled. Disable it before setting up a new authenticator.");
        }

        var secretBase32 = TotpHelper.GenerateSecretBase32();
        user.MfaAuthenticatorKeyProtected = _totpProtector.Protect(secretBase32);
        user.MfaLastTotpStep = null;

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaAuthenticatorSetupResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not initialize authenticator setup.");
        }

        var accountLabel = string.IsNullOrWhiteSpace(user.Email) ? user.UserName ?? user.Id.ToString("N") : user.Email;
        var otpAuthUri = TotpHelper.BuildOtpAuthUri(TotpIssuer, accountLabel, secretBase32);
        var qrDataUri = QrCodeSvgGenerator.GenerateSvgDataUri(otpAuthUri);
        var manualKey = TotpHelper.FormatManualKey(secretBase32);

        return MfaResult.Ok(new MfaAuthenticatorSetupResponse(
            ManualEntryKey: manualKey,
            OtpAuthUri: otpAuthUri,
            QrCodeDataUri: qrDataUri));
    }

    public async Task<MfaResult<MfaEnrollmentCompletedResponse>> VerifyAuthenticatorSetupAsync(
        VerifyMfaCodeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (user.MfaAuthenticatorEnabled)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                StatusCodes.Status409Conflict,
                "Authenticator app MFA is already enabled.");
        }

        if (string.IsNullOrWhiteSpace(user.MfaAuthenticatorKeyProtected))
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                StatusCodes.Status400BadRequest,
                "Start authenticator setup before verifying a code.");
        }

        string secretBase32;
        try
        {
            secretBase32 = _totpProtector.Unprotect(user.MfaAuthenticatorKeyProtected);
        }
        catch (CryptographicException)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                StatusCodes.Status400BadRequest,
                "Authenticator setup expired or could not be decrypted. Please restart setup.");
        }

        if (!TotpHelper.TryVerifyCode(
                secretBase32,
                request.Code,
                _timeProvider.GetUtcNow(),
                lastAcceptedStep: null,
                out var matchedStep))
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                StatusCodes.Status400BadRequest,
                "Invalid authenticator verification code.");
        }

        user.MfaAuthenticatorEnabled = true;
        user.MfaLastTotpStep = matchedStep;
        user.MfaEnabled = true;

        var recoveryCodes = EnsureRecoveryCodesIfEmpty(user);

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not activate authenticator MFA.");
        }

        return MfaResult.Ok(new MfaEnrollmentCompletedResponse(BuildStatus(user), recoveryCodes));
    }

    public async Task<MfaResult<MfaStatusResponse>> DisableAuthenticatorAsync(
        DisableMfaMethodRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaStatusResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (!await VerifyCurrentPasswordAsync(user, request.CurrentPassword))
        {
            return MfaResult.Fail<MfaStatusResponse>(StatusCodes.Status401Unauthorized, "Current password is incorrect.");
        }

        user.MfaAuthenticatorEnabled = false;
        user.MfaAuthenticatorKeyProtected = null;
        user.MfaLastTotpStep = null;
        RecalculateMfaEnabled(user);

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaStatusResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not disable authenticator MFA.");
        }

        return MfaResult.Ok(BuildStatus(user));
    }

    public async Task<MfaResult<MfaChallengeStartedResponse>> BeginEmailEnrollmentAsync(
        CancellationToken cancellationToken = default)
    {
        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (string.IsNullOrWhiteSpace(user.Email))
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status400BadRequest,
                "An account email address is required to enable Email MFA.");
        }

        var now = _timeProvider.GetUtcNow();
        var rawToken = GenerateOpaqueToken();
        var otpCode = GenerateSixDigitCode();
        var challengeId = Guid.NewGuid();
        var expiresAt = now.AddMinutes(ChallengeTtlMinutes);

        var challenge = new MfaChallenge
        {
            Id = challengeId,
            UserId = user.Id,
            TenantId = _tenantContext.TenantId,
            Purpose = MfaChallengePurposes.EnrollEmail,
            Method = MfaMethods.Email,
            TargetDestination = user.Email.Trim(),
            ChallengeTokenHash = HashOpaqueToken(rawToken),
            CodeHash = HashVerificationCode(challengeId, otpCode),
            RememberMe = false,
            FailedAttempts = 0,
            MaxAttempts = DefaultMaxAttempts,
            ResendCount = 0,
            ExpiresAtUtc = expiresAt,
            CreatedAtUtc = now
        };

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            dbContext.MfaChallenges.Add(challenge);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var dispatch = await _notificationService.SendPlatformEmailAsync(
            new SendTemplatedEmailRequest(
                ToEmail: user.Email.Trim(),
                TemplateType: NotificationTemplates.MfaVerificationCode,
                Tokens: new Dictionary<string, string>
                {
                    ["Code"] = otpCode,
                    ["ExpiresMinutes"] = ChallengeTtlMinutes.ToString(CultureInfo.InvariantCulture),
                    ["ActionLabel"] = "enable Email Multi-Factor Authentication"
                },
                ToName: user.FullName),
            tenantId: _tenantContext.TenantId ?? user.TenantId,
            cancellationToken: cancellationToken);

        if (!dispatch.Succeeded || dispatch.Value is null || !string.Equals(dispatch.Value.Status, "Sent", StringComparison.Ordinal))
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status502BadGateway,
                dispatch.ErrorMessage ?? "Could not send verification email.");
        }

        return MfaResult.Ok(new MfaChallengeStartedResponse(
            ChallengeToken: rawToken,
            Method: MfaMethods.Email,
            MaskedDestination: MaskEmail(user.Email) ?? "your email",
            ExpiresAtUtc: expiresAt));
    }

    public async Task<MfaResult<MfaEnrollmentCompletedResponse>> VerifyEmailEnrollmentAsync(
        VerifyEnrollmentChallengeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        var verifyResult = await VerifyAndConsumeEnrollmentChallengeAsync(
            user.Id,
            MfaChallengePurposes.EnrollEmail,
            request.ChallengeToken,
            request.Code,
            cancellationToken);

        if (!verifyResult.Succeeded)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(verifyResult.StatusCode, verifyResult.ErrorMessage!);
        }

        user.MfaEmailEnabled = true;
        user.MfaEnabled = true;
        var recoveryCodes = EnsureRecoveryCodesIfEmpty(user);

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not enable Email MFA.");
        }

        return MfaResult.Ok(new MfaEnrollmentCompletedResponse(BuildStatus(user), recoveryCodes));
    }

    public async Task<MfaResult<MfaStatusResponse>> DisableEmailAsync(
        DisableMfaMethodRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaStatusResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (!await VerifyCurrentPasswordAsync(user, request.CurrentPassword))
        {
            return MfaResult.Fail<MfaStatusResponse>(StatusCodes.Status401Unauthorized, "Current password is incorrect.");
        }

        user.MfaEmailEnabled = false;
        RecalculateMfaEnabled(user);

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaStatusResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not disable Email MFA.");
        }

        return MfaResult.Ok(BuildStatus(user));
    }

    public async Task<MfaResult<MfaChallengeStartedResponse>> BeginSmsEnrollmentAsync(
        BeginSmsMfaEnrollmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (user.SmsOptOut)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status409Conflict,
                "SMS is disabled for your account. Opt back in to SMS before enabling SMS MFA.");
        }

        var phoneNumber = request.PhoneNumber?.Trim() ?? string.Empty;
        if (!IsValidE164Phone(phoneNumber))
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status400BadRequest,
                "Phone number must be a valid E.164 number (e.g. +14055550199).");
        }

        var now = _timeProvider.GetUtcNow();
        var rawToken = GenerateOpaqueToken();
        var otpCode = GenerateSixDigitCode();
        var challengeId = Guid.NewGuid();
        var expiresAt = now.AddMinutes(ChallengeTtlMinutes);

        var challenge = new MfaChallenge
        {
            Id = challengeId,
            UserId = user.Id,
            TenantId = _tenantContext.TenantId,
            Purpose = MfaChallengePurposes.EnrollSms,
            Method = MfaMethods.Sms,
            TargetDestination = phoneNumber,
            ChallengeTokenHash = HashOpaqueToken(rawToken),
            CodeHash = HashVerificationCode(challengeId, otpCode),
            RememberMe = false,
            FailedAttempts = 0,
            MaxAttempts = DefaultMaxAttempts,
            ResendCount = 0,
            ExpiresAtUtc = expiresAt,
            CreatedAtUtc = now
        };

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            dbContext.MfaChallenges.Add(challenge);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var dispatch = await _notificationService.SendPlatformSmsAsync(
            new SendTemplatedSmsRequest(
                ToPhoneNumber: phoneNumber,
                TemplateType: NotificationTemplates.MfaVerificationCode,
                Tokens: new Dictionary<string, string>
                {
                    ["Code"] = otpCode,
                    ["ExpiresMinutes"] = ChallengeTtlMinutes.ToString(CultureInfo.InvariantCulture),
                    ["ActionLabel"] = "enable SMS Multi-Factor Authentication"
                }),
            tenantId: _tenantContext.TenantId ?? user.TenantId,
            cancellationToken: cancellationToken);

        if (!dispatch.Succeeded || dispatch.Value is null || !string.Equals(dispatch.Value.Status, "Sent", StringComparison.Ordinal))
        {
            var statusCode = string.Equals(dispatch.Value?.Status, "Suppressed", StringComparison.Ordinal)
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status502BadGateway;
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                statusCode,
                dispatch.Value?.ErrorMessage ?? dispatch.ErrorMessage ?? "Could not send verification SMS.");
        }

        return MfaResult.Ok(new MfaChallengeStartedResponse(
            ChallengeToken: rawToken,
            Method: MfaMethods.Sms,
            MaskedDestination: MaskPhone(phoneNumber) ?? "your phone",
            ExpiresAtUtc: expiresAt));
    }

    public async Task<MfaResult<MfaEnrollmentCompletedResponse>> VerifySmsEnrollmentAsync(
        VerifyEnrollmentChallengeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (user.SmsOptOut)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                StatusCodes.Status409Conflict,
                "SMS is disabled for your account. Opt back in to SMS before enabling SMS MFA.");
        }

        var verifyResult = await VerifyAndConsumeEnrollmentChallengeAsync(
            user.Id,
            MfaChallengePurposes.EnrollSms,
            request.ChallengeToken,
            request.Code,
            cancellationToken);

        if (!verifyResult.Succeeded || string.IsNullOrWhiteSpace(verifyResult.Value))
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                verifyResult.StatusCode,
                verifyResult.ErrorMessage ?? "Invalid SMS verification code.");
        }

        user.MfaPhoneNumber = verifyResult.Value;
        user.MfaSmsEnabled = true;
        user.MfaEnabled = true;
        var recoveryCodes = EnsureRecoveryCodesIfEmpty(user);

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaEnrollmentCompletedResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not enable SMS MFA.");
        }

        return MfaResult.Ok(new MfaEnrollmentCompletedResponse(BuildStatus(user), recoveryCodes));
    }

    public async Task<MfaResult<MfaStatusResponse>> DisableSmsAsync(
        DisableMfaMethodRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaStatusResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (!await VerifyCurrentPasswordAsync(user, request.CurrentPassword))
        {
            return MfaResult.Fail<MfaStatusResponse>(StatusCodes.Status401Unauthorized, "Current password is incorrect.");
        }

        user.MfaSmsEnabled = false;
        RecalculateMfaEnabled(user);

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaStatusResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not disable SMS MFA.");
        }

        return MfaResult.Ok(BuildStatus(user));
    }

    public async Task<MfaResult<MfaRecoveryCodesResponse>> RegenerateRecoveryCodesAsync(
        RegenerateRecoveryCodesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaRecoveryCodesResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (!user.MfaEnabled)
        {
            return MfaResult.Fail<MfaRecoveryCodesResponse>(
                StatusCodes.Status400BadRequest,
                "Enable at least one MFA method before generating recovery codes.");
        }

        if (!await VerifyCurrentPasswordAsync(user, request.CurrentPassword))
        {
            return MfaResult.Fail<MfaRecoveryCodesResponse>(StatusCodes.Status401Unauthorized, "Current password is incorrect.");
        }

        var codes = GenerateAndStoreRecoveryCodes(user);
        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaRecoveryCodesResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not regenerate recovery codes.");
        }

        return MfaResult.Ok(new MfaRecoveryCodesResponse(codes));
    }

    public async Task<MfaResult<MfaStatusResponse>> UpdateSmsOptOutAsync(
        UpdateSmsOptOutRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await GetAuthenticatedUserAsync(cancellationToken);
        if (user is null)
        {
            return MfaResult.Fail<MfaStatusResponse>(StatusCodes.Status401Unauthorized, "Authentication is required.");
        }

        if (request.SmsOptOut && user.MfaSmsEnabled)
        {
            if (!await VerifyCurrentPasswordAsync(user, request.CurrentPassword))
            {
                return MfaResult.Fail<MfaStatusResponse>(
                    StatusCodes.Status401Unauthorized,
                    "Current password is required to opt out of SMS while SMS MFA is enabled.");
            }
        }

        user.SmsOptOut = request.SmsOptOut;
        user.SmsOptOutUpdatedAtUtc = _timeProvider.GetUtcNow();

        if (request.SmsOptOut && user.MfaSmsEnabled)
        {
            user.MfaSmsEnabled = false;
            RecalculateMfaEnabled(user);
        }

        var update = await _userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            return MfaResult.Fail<MfaStatusResponse>(
                StatusCodes.Status500InternalServerError,
                "Could not update SMS opt-out preference.");
        }

        return MfaResult.Ok(BuildStatus(user));
    }

    public async Task<MfaResult<MfaLoginChallengeResponse>> BeginLoginChallengeAsync(
        Guid userId,
        Guid? tenantId,
        bool rememberMe,
        CancellationToken cancellationToken = default)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive)
        {
            return MfaResult.Fail<MfaLoginChallengeResponse>(StatusCodes.Status401Unauthorized, "Invalid user.");
        }

        var methods = GetEffectiveMethods(user);
        if (methods.Count == 0)
        {
            return MfaResult.Fail<MfaLoginChallengeResponse>(
                StatusCodes.Status400BadRequest,
                "User has no active MFA methods.");
        }

        var defaultMethod = methods[0];
        var now = _timeProvider.GetUtcNow();
        var rawToken = GenerateOpaqueToken();
        var challengeId = Guid.NewGuid();
        var expiresAt = now.AddMinutes(ChallengeTtlMinutes);

        string? otpCode = null;
        string? codeHash = null;
        if (string.Equals(defaultMethod, MfaMethods.Email, StringComparison.Ordinal)
            || string.Equals(defaultMethod, MfaMethods.Sms, StringComparison.Ordinal))
        {
            otpCode = GenerateSixDigitCode();
            codeHash = HashVerificationCode(challengeId, otpCode);
        }

        var challenge = new MfaChallenge
        {
            Id = challengeId,
            UserId = user.Id,
            TenantId = tenantId,
            Purpose = MfaChallengePurposes.Login,
            Method = defaultMethod,
            TargetDestination = defaultMethod == MfaMethods.Sms ? user.MfaPhoneNumber : user.Email,
            ChallengeTokenHash = HashOpaqueToken(rawToken),
            CodeHash = codeHash,
            RememberMe = rememberMe,
            FailedAttempts = 0,
            MaxAttempts = DefaultMaxAttempts,
            ResendCount = 0,
            ExpiresAtUtc = expiresAt,
            CreatedAtUtc = now
        };

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            dbContext.MfaChallenges.Add(challenge);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (otpCode is not null)
        {
            var dispatchError = await DispatchLoginOtpAsync(user, defaultMethod, otpCode, tenantId, cancellationToken);
            if (dispatchError is not null)
            {
                return MfaResult.Fail<MfaLoginChallengeResponse>(StatusCodes.Status502BadGateway, dispatchError);
            }
        }

        var availableWithRecovery = new List<string>(methods);
        if (ParseRecoveryCodeHashes(user.MfaRecoveryCodesHashJson).Count > 0)
        {
            availableWithRecovery.Add(MfaMethods.RecoveryCode);
        }

        return MfaResult.Ok(new MfaLoginChallengeResponse(
            RequiresMfa: true,
            ChallengeToken: rawToken,
            AvailableMethods: availableWithRecovery,
            DefaultMethod: defaultMethod,
            MaskedEmail: user.MfaEmailEnabled ? MaskEmail(user.Email) : null,
            MaskedPhoneNumber: user.MfaSmsEnabled && !user.SmsOptOut ? MaskPhone(user.MfaPhoneNumber) : null));
    }

    public async Task<MfaResult<MfaChallengeStartedResponse>> SendLoginChallengeCodeAsync(
        SendLoginMfaChallengeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var method = request.Method?.Trim() ?? string.Empty;
        if (!string.Equals(method, MfaMethods.Email, StringComparison.Ordinal)
            && !string.Equals(method, MfaMethods.Sms, StringComparison.Ordinal))
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status400BadRequest,
                "Verification code dispatch is only supported for Email or Sms.");
        }

        if (string.IsNullOrWhiteSpace(request.ChallengeToken))
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status401Unauthorized,
                "Invalid or expired MFA challenge.");
        }

        var tokenHash = HashOpaqueToken(request.ChallengeToken.Trim());
        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var challenge = await dbContext.MfaChallenges
            .FirstOrDefaultAsync(
                c => c.ChallengeTokenHash == tokenHash && c.Purpose == MfaChallengePurposes.Login,
                cancellationToken);

        if (challenge is null
            || challenge.ConsumedAtUtc.HasValue
            || challenge.ExpiresAtUtc <= now
            || challenge.TenantId != _tenantContext.TenantId)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status401Unauthorized,
                "Invalid or expired MFA challenge.");
        }

        if (challenge.FailedAttempts >= challenge.MaxAttempts)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status429TooManyRequests,
                "Too many failed verification attempts. Please sign in again.");
        }

        if (challenge.ResendCount >= MaxResendsPerChallenge)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status429TooManyRequests,
                "Maximum verification code resends reached for this sign-in session. Please sign in again.");
        }

        var user = await _userManager.FindByIdAsync(challenge.UserId.ToString());
        if (user is null || !user.IsActive)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status401Unauthorized,
                "Invalid or expired MFA challenge.");
        }

        if (string.Equals(method, MfaMethods.Email, StringComparison.Ordinal) && !user.MfaEmailEnabled)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(
                StatusCodes.Status400BadRequest,
                "Email MFA is not enabled for this account.");
        }

        if (string.Equals(method, MfaMethods.Sms, StringComparison.Ordinal))
        {
            if (user.SmsOptOut)
            {
                return MfaResult.Fail<MfaChallengeStartedResponse>(
                    StatusCodes.Status409Conflict,
                    "SMS is disabled for this account.");
            }

            if (!user.MfaSmsEnabled || string.IsNullOrWhiteSpace(user.MfaPhoneNumber))
            {
                return MfaResult.Fail<MfaChallengeStartedResponse>(
                    StatusCodes.Status400BadRequest,
                    "SMS MFA is not enabled for this account.");
            }
        }

        var otpCode = GenerateSixDigitCode();
        challenge.Method = method;
        challenge.TargetDestination = method == MfaMethods.Sms ? user.MfaPhoneNumber : user.Email;
        challenge.CodeHash = HashVerificationCode(challenge.Id, otpCode);
        challenge.ResendCount += 1;
        await dbContext.SaveChangesAsync(cancellationToken);

        var dispatchError = await DispatchLoginOtpAsync(user, method, otpCode, challenge.TenantId, cancellationToken);
        if (dispatchError is not null)
        {
            return MfaResult.Fail<MfaChallengeStartedResponse>(StatusCodes.Status502BadGateway, dispatchError);
        }

        var masked = method == MfaMethods.Sms
            ? (MaskPhone(user.MfaPhoneNumber) ?? "your phone")
            : (MaskEmail(user.Email) ?? "your email");

        return MfaResult.Ok(new MfaChallengeStartedResponse(
            ChallengeToken: request.ChallengeToken.Trim(),
            Method: method,
            MaskedDestination: masked,
            ExpiresAtUtc: challenge.ExpiresAtUtc));
    }

    public async Task<AuthResult> VerifyLoginChallengeAsync(
        VerifyLoginMfaChallengeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.ChallengeToken)
            || string.IsNullOrWhiteSpace(request.Method)
            || string.IsNullOrWhiteSpace(request.Code))
        {
            return new AuthResult(false, StatusCodes.Status401Unauthorized, "Invalid verification code or challenge.", null);
        }

        var tokenHash = HashOpaqueToken(request.ChallengeToken.Trim());
        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var challenge = await dbContext.MfaChallenges
            .AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.ChallengeTokenHash == tokenHash && c.Purpose == MfaChallengePurposes.Login,
                cancellationToken);

        if (challenge is null
            || challenge.ConsumedAtUtc.HasValue
            || challenge.ExpiresAtUtc <= now
            || challenge.TenantId != _tenantContext.TenantId)
        {
            return new AuthResult(false, StatusCodes.Status401Unauthorized, "Invalid or expired MFA challenge.", null);
        }

        if (challenge.FailedAttempts >= challenge.MaxAttempts)
        {
            return new AuthResult(
                false,
                StatusCodes.Status429TooManyRequests,
                "Too many failed verification attempts. Please sign in again.",
                null);
        }

        var user = await _userManager.FindByIdAsync(challenge.UserId.ToString());
        if (user is null || !user.IsActive)
        {
            return new AuthResult(false, StatusCodes.Status401Unauthorized, "Invalid or expired MFA challenge.", null);
        }

        var method = request.Method.Trim();
        var verified = false;
        long? matchedTotpStep = null;
        int? matchedRecoveryIndex = null;

        if (string.Equals(method, MfaMethods.Authenticator, StringComparison.Ordinal))
        {
            if (user.MfaAuthenticatorEnabled && !string.IsNullOrWhiteSpace(user.MfaAuthenticatorKeyProtected))
            {
                try
                {
                    var secret = _totpProtector.Unprotect(user.MfaAuthenticatorKeyProtected);
                    if (TotpHelper.TryVerifyCode(secret, request.Code, now, user.MfaLastTotpStep, out var step))
                    {
                        verified = true;
                        matchedTotpStep = step;
                    }
                }
                catch (CryptographicException)
                {
                    verified = false;
                }
            }
        }
        else if (string.Equals(method, MfaMethods.Email, StringComparison.Ordinal))
        {
            if (user.MfaEmailEnabled
                && string.Equals(challenge.Method, MfaMethods.Email, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(challenge.CodeHash))
            {
                verified = VerifyOtpCodeHash(challenge.Id, request.Code, challenge.CodeHash);
            }
        }
        else if (string.Equals(method, MfaMethods.Sms, StringComparison.Ordinal))
        {
            if (user.SmsOptOut)
            {
                return new AuthResult(false, StatusCodes.Status409Conflict, "SMS is disabled for this account.", null);
            }

            if (user.MfaSmsEnabled
                && string.Equals(challenge.Method, MfaMethods.Sms, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(challenge.CodeHash))
            {
                verified = VerifyOtpCodeHash(challenge.Id, request.Code, challenge.CodeHash);
            }
        }
        else if (string.Equals(method, MfaMethods.RecoveryCode, StringComparison.Ordinal))
        {
            var hashes = ParseRecoveryCodeHashes(user.MfaRecoveryCodesHashJson);
            var idx = FindMatchingRecoveryCodeIndex(hashes, request.Code);
            if (idx >= 0)
            {
                verified = true;
                matchedRecoveryIndex = idx;
            }
        }
        else
        {
            return new AuthResult(false, StatusCodes.Status400BadRequest, "Unsupported MFA method.", null);
        }

        if (!verified)
        {
            await dbContext.MfaChallenges
                .Where(c => c.Id == challenge.Id && c.ConsumedAtUtc == null)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1),
                    cancellationToken);

            var updatedAttempts = challenge.FailedAttempts + 1;
            if (updatedAttempts >= challenge.MaxAttempts)
            {
                return new AuthResult(
                    false,
                    StatusCodes.Status429TooManyRequests,
                    "Too many failed verification attempts. Please sign in again.",
                    null);
            }

            return new AuthResult(false, StatusCodes.Status401Unauthorized, "Invalid verification code.", null);
        }

        // Atomic single-use consumption prevents concurrent replay attacks.
        var consumedRows = await dbContext.MfaChallenges
            .Where(c => c.Id == challenge.Id && c.ConsumedAtUtc == null && c.FailedAttempts < c.MaxAttempts)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(c => c.ConsumedAtUtc, now),
                cancellationToken);

        if (consumedRows != 1)
        {
            return new AuthResult(false, StatusCodes.Status401Unauthorized, "Invalid or already used MFA challenge.", null);
        }

        if (matchedTotpStep.HasValue)
        {
            user.MfaLastTotpStep = matchedTotpStep.Value;
            var totpUpdate = await _userManager.UpdateAsync(user);
            if (!totpUpdate.Succeeded)
            {
                return new AuthResult(
                    false,
                    StatusCodes.Status401Unauthorized,
                    "Verification code was already used. Please enter a fresh code.",
                    null);
            }
        }
        else if (matchedRecoveryIndex.HasValue)
        {
            var hashes = ParseRecoveryCodeHashes(user.MfaRecoveryCodesHashJson);
            if (matchedRecoveryIndex.Value >= hashes.Count)
            {
                return new AuthResult(
                    false,
                    StatusCodes.Status401Unauthorized,
                    "Recovery code was already used.",
                    null);
            }

            hashes.RemoveAt(matchedRecoveryIndex.Value);
            user.MfaRecoveryCodesHashJson = JsonSerializer.Serialize(hashes, JsonOptions);
            var recoveryUpdate = await _userManager.UpdateAsync(user);
            if (!recoveryUpdate.Succeeded)
            {
                return new AuthResult(
                    false,
                    StatusCodes.Status401Unauthorized,
                    "Recovery code was already used.",
                    null);
            }
        }

        var roles = (await _userManager.GetRolesAsync(user)).ToArray();
        var isAdministrator = roles.Contains(AppRoles.Administrator, StringComparer.Ordinal);
        var isVendor = roles.Contains(AppRoles.Vendor, StringComparer.Ordinal);

        await _signInManager.SignInAsync(user, challenge.RememberMe);

        var responseTenantId = isAdministrator || isVendor
            ? null
            : _tenantContext.TenantId ?? user.TenantId;

        var response = new AuthUserResponse(
            user.Id,
            user.Email ?? string.Empty,
            user.FullName,
            responseTenantId,
            roles);

        return new AuthResult(true, StatusCodes.Status200OK, null, response);
    }

    internal static List<string> GetEffectiveMethods(ApplicationUser user)
    {
        var methods = new List<string>(3);
        if (user.MfaAuthenticatorEnabled && !string.IsNullOrWhiteSpace(user.MfaAuthenticatorKeyProtected))
        {
            methods.Add(MfaMethods.Authenticator);
        }

        if (user.MfaEmailEnabled && !string.IsNullOrWhiteSpace(user.Email))
        {
            methods.Add(MfaMethods.Email);
        }

        if (user.MfaSmsEnabled && !user.SmsOptOut && !string.IsNullOrWhiteSpace(user.MfaPhoneNumber))
        {
            methods.Add(MfaMethods.Sms);
        }

        return methods;
    }

    private async Task<MfaResult<string>> VerifyAndConsumeEnrollmentChallengeAsync(
        Guid userId,
        string expectedPurpose,
        string? rawToken,
        string? submittedCode,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken) || string.IsNullOrWhiteSpace(submittedCode))
        {
            return MfaResult.Fail<string>(StatusCodes.Status400BadRequest, "Challenge token and verification code are required.");
        }

        var tokenHash = HashOpaqueToken(rawToken.Trim());
        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var challenge = await dbContext.MfaChallenges
            .AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.ChallengeTokenHash == tokenHash && c.UserId == userId && c.Purpose == expectedPurpose,
                cancellationToken);

        if (challenge is null || challenge.ConsumedAtUtc.HasValue || challenge.ExpiresAtUtc <= now)
        {
            return MfaResult.Fail<string>(StatusCodes.Status400BadRequest, "Verification challenge is invalid or expired.");
        }

        if (challenge.FailedAttempts >= challenge.MaxAttempts)
        {
            return MfaResult.Fail<string>(StatusCodes.Status429TooManyRequests, "Too many failed attempts. Request a new code.");
        }

        if (string.IsNullOrWhiteSpace(challenge.CodeHash)
            || !VerifyOtpCodeHash(challenge.Id, submittedCode, challenge.CodeHash))
        {
            await dbContext.MfaChallenges
                .Where(c => c.Id == challenge.Id && c.ConsumedAtUtc == null)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1),
                    cancellationToken);

            var status = challenge.FailedAttempts + 1 >= challenge.MaxAttempts
                ? StatusCodes.Status429TooManyRequests
                : StatusCodes.Status400BadRequest;

            return MfaResult.Fail<string>(status, "Invalid verification code.");
        }

        var consumed = await dbContext.MfaChallenges
            .Where(c => c.Id == challenge.Id && c.ConsumedAtUtc == null && c.FailedAttempts < c.MaxAttempts)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(c => c.ConsumedAtUtc, now),
                cancellationToken);

        if (consumed != 1)
        {
            return MfaResult.Fail<string>(StatusCodes.Status400BadRequest, "Verification challenge has already been used.");
        }

        return MfaResult.Ok(challenge.TargetDestination ?? string.Empty);
    }

    private async Task<string?> DispatchLoginOtpAsync(
        ApplicationUser user,
        string method,
        string otpCode,
        Guid? tenantId,
        CancellationToken cancellationToken)
    {
        var tokens = new Dictionary<string, string>
        {
            ["Code"] = otpCode,
            ["ExpiresMinutes"] = ChallengeTtlMinutes.ToString(CultureInfo.InvariantCulture),
            ["ActionLabel"] = "complete your sign-in"
        };

        if (string.Equals(method, MfaMethods.Email, StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(user.Email))
            {
                return "Account has no email address configured.";
            }

            var dispatch = await _notificationService.SendPlatformEmailAsync(
                new SendTemplatedEmailRequest(
                    ToEmail: user.Email.Trim(),
                    TemplateType: NotificationTemplates.MfaVerificationCode,
                    Tokens: tokens,
                    ToName: user.FullName),
                tenantId: tenantId ?? user.TenantId,
                cancellationToken: cancellationToken);

            if (!dispatch.Succeeded || dispatch.Value is null || !string.Equals(dispatch.Value.Status, "Sent", StringComparison.Ordinal))
            {
                return dispatch.ErrorMessage ?? "Could not send verification email.";
            }

            return null;
        }

        if (string.Equals(method, MfaMethods.Sms, StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(user.MfaPhoneNumber))
            {
                return "Account has no verified SMS phone number configured.";
            }

            var dispatch = await _notificationService.SendPlatformSmsAsync(
                new SendTemplatedSmsRequest(
                    ToPhoneNumber: user.MfaPhoneNumber,
                    TemplateType: NotificationTemplates.MfaVerificationCode,
                    Tokens: tokens),
                tenantId: tenantId ?? user.TenantId,
                cancellationToken: cancellationToken);

            if (!dispatch.Succeeded || dispatch.Value is null || !string.Equals(dispatch.Value.Status, "Sent", StringComparison.Ordinal))
            {
                return dispatch.Value?.ErrorMessage ?? dispatch.ErrorMessage ?? "Could not send verification SMS.";
            }

            return null;
        }

        return "Unsupported OTP dispatch method.";
    }

    private async Task<ApplicationUser?> GetAuthenticatedUserAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_currentUser.IsAuthenticated || !_currentUser.UserId.HasValue)
        {
            return null;
        }

        var user = await _userManager.FindByIdAsync(_currentUser.UserId.Value.ToString());
        return user is not null && user.IsActive ? user : null;
    }

    private async Task<bool> VerifyCurrentPasswordAsync(ApplicationUser user, string? currentPassword)
    {
        if (string.IsNullOrWhiteSpace(currentPassword))
        {
            return false;
        }

        return await _userManager.CheckPasswordAsync(user, currentPassword);
    }

    private static void RecalculateMfaEnabled(ApplicationUser user)
    {
        user.MfaEnabled = user.MfaAuthenticatorEnabled || user.MfaEmailEnabled || user.MfaSmsEnabled;
        if (!user.MfaEnabled)
        {
            user.MfaRecoveryCodesHashJson = "[]";
        }
    }

    private static MfaStatusResponse BuildStatus(ApplicationUser user)
    {
        var remaining = ParseRecoveryCodeHashes(user.MfaRecoveryCodesHashJson).Count;
        return new MfaStatusResponse(
            MfaEnabled: user.MfaEnabled,
            AuthenticatorEnabled: user.MfaAuthenticatorEnabled,
            EmailEnabled: user.MfaEmailEnabled,
            SmsEnabled: user.MfaSmsEnabled && !user.SmsOptOut,
            MaskedEmail: MaskEmail(user.Email),
            MaskedPhoneNumber: MaskPhone(user.MfaPhoneNumber),
            SmsOptOut: user.SmsOptOut,
            SmsOptOutUpdatedAtUtc: user.SmsOptOutUpdatedAtUtc,
            RemainingRecoveryCodesCount: remaining);
    }

    private static List<string>? EnsureRecoveryCodesIfEmpty(ApplicationUser user)
    {
        var existing = ParseRecoveryCodeHashes(user.MfaRecoveryCodesHashJson);
        if (existing.Count > 0)
        {
            return null;
        }

        return GenerateAndStoreRecoveryCodes(user);
    }

    private static List<string> GenerateAndStoreRecoveryCodes(ApplicationUser user)
    {
        var plainCodes = new List<string>(RecoveryCodeCount);
        var storedHashes = new List<HashedRecoveryCode>(RecoveryCodeCount);

        for (var i = 0; i < RecoveryCodeCount; i++)
        {
            var code = GenerateSingleRecoveryCode();
            var salt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            var hash = HashRecoveryCode(salt, code);
            plainCodes.Add(code);
            storedHashes.Add(new HashedRecoveryCode(salt, hash));
        }

        user.MfaRecoveryCodesHashJson = JsonSerializer.Serialize(storedHashes, JsonOptions);
        return plainCodes;
    }

    private static string GenerateSingleRecoveryCode()
    {
        Span<char> chars = stackalloc char[9];
        for (var i = 0; i < 4; i++)
        {
            chars[i] = RecoveryCodeAlphabet[RandomNumberGenerator.GetInt32(RecoveryCodeAlphabet.Length)];
        }

        chars[4] = '-';
        for (var i = 5; i < 9; i++)
        {
            chars[i] = RecoveryCodeAlphabet[RandomNumberGenerator.GetInt32(RecoveryCodeAlphabet.Length)];
        }

        return new string(chars);
    }

    private static string NormalizeRecoveryCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(code.Length);
        foreach (var ch in code)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToUpperInvariant(ch));
            }
        }

        return sb.ToString();
    }

    private static string HashRecoveryCode(string salt, string code)
    {
        var normalized = NormalizeRecoveryCode(code);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}:{normalized}"));
        return Convert.ToHexString(bytes);
    }

    private static int FindMatchingRecoveryCodeIndex(List<HashedRecoveryCode> hashes, string? submittedCode)
    {
        var normalized = NormalizeRecoveryCode(submittedCode);
        if (normalized.Length == 0)
        {
            return -1;
        }

        var matched = -1;
        for (var i = 0; i < hashes.Count; i++)
        {
            var expectedBytes = Encoding.ASCII.GetBytes(hashes[i].Hash);
            var candidateBytes = Encoding.ASCII.GetBytes(HashRecoveryCode(hashes[i].Salt, normalized));
            if (expectedBytes.Length == candidateBytes.Length
                && CryptographicOperations.FixedTimeEquals(expectedBytes, candidateBytes)
                && matched < 0)
            {
                matched = i;
            }
        }

        return matched;
    }

    private static List<HashedRecoveryCode> ParseRecoveryCodeHashes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<HashedRecoveryCode>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string GenerateOpaqueToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    private static string GenerateSixDigitCode() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    private static string HashOpaqueToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes);
    }

    private static string HashVerificationCode(Guid challengeId, string code)
    {
        var normalized = TotpHelper.NormalizeNumericCode(code);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{challengeId:N}:{normalized}"));
        return Convert.ToHexString(bytes);
    }

    private static bool VerifyOtpCodeHash(Guid challengeId, string? submittedCode, string expectedHashHex)
    {
        var normalized = TotpHelper.NormalizeNumericCode(submittedCode);
        if (normalized.Length != 6)
        {
            return false;
        }

        var candidateHex = HashVerificationCode(challengeId, normalized);
        var expectedBytes = Encoding.ASCII.GetBytes(expectedHashHex);
        var candidateBytes = Encoding.ASCII.GetBytes(candidateHex);
        return expectedBytes.Length == candidateBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, candidateBytes);
    }

    private static string? MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@', StringComparison.Ordinal);
        if (atIndex <= 0 || atIndex >= trimmed.Length - 1)
        {
            return "***";
        }

        var local = trimmed[..atIndex];
        var domain = trimmed[(atIndex + 1)..];
        var visible = local.Length <= 2 ? local[..1] : local[..2];
        return $"{visible}***@{domain}";
    }

    private static string? MaskPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return null;
        }

        var trimmed = phone.Trim();
        if (trimmed.Length <= 4)
        {
            return "****";
        }

        return $"***-***-{trimmed[^4..]}";
    }

    private static bool IsValidE164Phone(string? value) =>
        !string.IsNullOrWhiteSpace(value) && E164PhonePattern().IsMatch(value.Trim());

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex E164PhonePattern();

    private sealed record HashedRecoveryCode(string Salt, string Hash);
}
