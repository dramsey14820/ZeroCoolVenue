using ZeroCoolVenue.Shared.UI.Features.Auth;

namespace ZeroCoolVenue.Web.Features.Auth;

public static class MfaEndpoints
{
    public static IEndpointRouteBuilder MapMfaEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/auth/mfa");

        group.MapGet("/status", async (
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.GetStatusAsync(cancellationToken);
            return ToHttpResult(result, "Unable to load MFA status");
        }).RequireAuthorization();

        group.MapPost("/authenticator/begin", async (
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.BeginAuthenticatorSetupAsync(cancellationToken);
            return ToHttpResult(result, "Unable to start authenticator setup");
        }).RequireAuthorization();

        group.MapPost("/authenticator/verify", async (
            VerifyMfaCodeRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.VerifyAuthenticatorSetupAsync(request, cancellationToken);
            return ToHttpResult(result, "Authenticator verification failed");
        }).RequireAuthorization();

        group.MapPost("/authenticator/disable", async (
            DisableMfaMethodRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.DisableAuthenticatorAsync(request, cancellationToken);
            return ToHttpResult(result, "Unable to disable authenticator MFA");
        }).RequireAuthorization();

        group.MapPost("/email/enable", async (
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.BeginEmailEnrollmentAsync(cancellationToken);
            return ToHttpResult(result, "Unable to start Email MFA enrollment");
        }).RequireAuthorization();

        group.MapPost("/email/verify", async (
            VerifyEnrollmentChallengeRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.VerifyEmailEnrollmentAsync(request, cancellationToken);
            return ToHttpResult(result, "Email MFA verification failed");
        }).RequireAuthorization();

        group.MapPost("/email/disable", async (
            DisableMfaMethodRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.DisableEmailAsync(request, cancellationToken);
            return ToHttpResult(result, "Unable to disable Email MFA");
        }).RequireAuthorization();

        group.MapPost("/sms/enable", async (
            BeginSmsMfaEnrollmentRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.BeginSmsEnrollmentAsync(request, cancellationToken);
            return ToHttpResult(result, "Unable to start SMS MFA enrollment");
        }).RequireAuthorization();

        group.MapPost("/sms/verify", async (
            VerifyEnrollmentChallengeRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.VerifySmsEnrollmentAsync(request, cancellationToken);
            return ToHttpResult(result, "SMS MFA verification failed");
        }).RequireAuthorization();

        group.MapPost("/sms/disable", async (
            DisableMfaMethodRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.DisableSmsAsync(request, cancellationToken);
            return ToHttpResult(result, "Unable to disable SMS MFA");
        }).RequireAuthorization();

        group.MapPost("/recovery-codes/regenerate", async (
            RegenerateRecoveryCodesRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.RegenerateRecoveryCodesAsync(request, cancellationToken);
            return ToHttpResult(result, "Unable to regenerate recovery codes");
        }).RequireAuthorization();

        group.MapPut("/sms-opt-out", async (
            UpdateSmsOptOutRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.UpdateSmsOptOutAsync(request, cancellationToken);
            return ToHttpResult(result, "Unable to update SMS opt-out preference");
        }).RequireAuthorization();

        group.MapPost("/challenge/send", async (
            SendLoginMfaChallengeRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.SendLoginChallengeCodeAsync(request, cancellationToken);
            return ToHttpResult(result, "Unable to send verification code");
        }).AllowAnonymous();

        group.MapPost("/challenge/verify", async (
            VerifyLoginMfaChallengeRequest request,
            IMfaService mfaService,
            CancellationToken cancellationToken) =>
        {
            var result = await mfaService.VerifyLoginChallengeAsync(request, cancellationToken);
            if (!result.Succeeded)
            {
                return Results.Problem(
                    title: "MFA verification failed",
                    detail: result.ErrorMessage,
                    statusCode: result.StatusCode);
            }

            return Results.Ok(result.User);
        }).AllowAnonymous();

        return endpoints;
    }

    private static IResult ToHttpResult<T>(MfaResult<T> result, string errorTitle)
    {
        if (!result.Succeeded)
        {
            return Results.Problem(
                title: errorTitle,
                detail: result.ErrorMessage,
                statusCode: result.StatusCode);
        }

        return Results.Ok(result.Value);
    }
}
