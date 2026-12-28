namespace ZeroCoolVenue.Shared.UI.Features.Auth;

public static class MfaMethods
{
    public const string Authenticator = "Authenticator";
    public const string Email = "Email";
    public const string Sms = "Sms";
    public const string RecoveryCode = "RecoveryCode";
}

public static class MfaChallengePurposes
{
    public const string Login = "Login";
    public const string EnrollEmail = "EnrollEmail";
    public const string EnrollSms = "EnrollSms";
}

public sealed record MfaStatusResponse(
    bool MfaEnabled,
    bool AuthenticatorEnabled,
    bool EmailEnabled,
    bool SmsEnabled,
    string? MaskedEmail,
    string? MaskedPhoneNumber,
    bool SmsOptOut,
    DateTimeOffset? SmsOptOutUpdatedAtUtc,
    int RemainingRecoveryCodesCount);

public sealed record MfaAuthenticatorSetupResponse(
    string ManualEntryKey,
    string OtpAuthUri,
    string QrCodeDataUri);

public sealed record VerifyMfaCodeRequest(string Code);

public sealed record DisableMfaMethodRequest(string CurrentPassword);

public sealed record BeginSmsMfaEnrollmentRequest(string PhoneNumber);

public sealed record VerifyEnrollmentChallengeRequest(
    string ChallengeToken,
    string Code);

public sealed record RegenerateRecoveryCodesRequest(string CurrentPassword);

public sealed record UpdateSmsOptOutRequest(
    bool SmsOptOut,
    string? CurrentPassword = null);

public sealed record MfaChallengeStartedResponse(
    string ChallengeToken,
    string Method,
    string MaskedDestination,
    DateTimeOffset ExpiresAtUtc);

public sealed record MfaEnrollmentCompletedResponse(
    MfaStatusResponse Status,
    IReadOnlyList<string>? RecoveryCodes);

public sealed record MfaRecoveryCodesResponse(
    IReadOnlyList<string> RecoveryCodes);

public sealed record MfaLoginChallengeResponse(
    bool RequiresMfa,
    string ChallengeToken,
    IReadOnlyList<string> AvailableMethods,
    string DefaultMethod,
    string? MaskedEmail,
    string? MaskedPhoneNumber);

public sealed record SendLoginMfaChallengeRequest(
    string ChallengeToken,
    string Method);

public sealed record VerifyLoginMfaChallengeRequest(
    string ChallengeToken,
    string Method,
    string Code);

public static class MfaResult
{
    public static MfaResult<T> Ok<T>(T value, int statusCode = 200) =>
        new(true, statusCode, null, value);

    public static MfaResult<T> Fail<T>(int statusCode, string errorMessage) =>
        new(false, statusCode, errorMessage, default);
}

public sealed record MfaResult<T>(
    bool Succeeded,
    int StatusCode,
    string? ErrorMessage,
    T? Value);

public interface IMfaService
{
    Task<MfaResult<MfaStatusResponse>> GetStatusAsync(
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaAuthenticatorSetupResponse>> BeginAuthenticatorSetupAsync(
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaEnrollmentCompletedResponse>> VerifyAuthenticatorSetupAsync(
        VerifyMfaCodeRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaStatusResponse>> DisableAuthenticatorAsync(
        DisableMfaMethodRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaChallengeStartedResponse>> BeginEmailEnrollmentAsync(
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaEnrollmentCompletedResponse>> VerifyEmailEnrollmentAsync(
        VerifyEnrollmentChallengeRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaStatusResponse>> DisableEmailAsync(
        DisableMfaMethodRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaChallengeStartedResponse>> BeginSmsEnrollmentAsync(
        BeginSmsMfaEnrollmentRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaEnrollmentCompletedResponse>> VerifySmsEnrollmentAsync(
        VerifyEnrollmentChallengeRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaStatusResponse>> DisableSmsAsync(
        DisableMfaMethodRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaRecoveryCodesResponse>> RegenerateRecoveryCodesAsync(
        RegenerateRecoveryCodesRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaStatusResponse>> UpdateSmsOptOutAsync(
        UpdateSmsOptOutRequest request,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaLoginChallengeResponse>> BeginLoginChallengeAsync(
        Guid userId,
        Guid? tenantId,
        bool rememberMe,
        CancellationToken cancellationToken = default);

    Task<MfaResult<MfaChallengeStartedResponse>> SendLoginChallengeCodeAsync(
        SendLoginMfaChallengeRequest request,
        CancellationToken cancellationToken = default);

    Task<AuthResult> VerifyLoginChallengeAsync(
        VerifyLoginMfaChallengeRequest request,
        CancellationToken cancellationToken = default);
}
