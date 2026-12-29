using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Reviews;

namespace ZeroCoolVenue.Web.Features.Reviews;

/// <summary>
/// Default no-op captcha verifier seam. Allows submissions when <see cref="ReviewPolicyOptions.CaptchaEnabled"/>
/// is false, and fails closed if captcha is enabled without a concrete provider registered.
/// </summary>
public sealed class NoOpReviewCaptchaVerifier : IReviewCaptchaVerifier
{
    private readonly IOptions<ReviewPolicyOptions> _policyOptions;

    public NoOpReviewCaptchaVerifier(IOptions<ReviewPolicyOptions> policyOptions)
    {
        ArgumentNullException.ThrowIfNull(policyOptions);
        _policyOptions = policyOptions;
    }

    public Task<ReviewCaptchaVerificationResult> VerifyAsync(
        string? captchaToken,
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        if (!_policyOptions.Value.CaptchaEnabled)
        {
            return Task.FromResult(new ReviewCaptchaVerificationResult(true));
        }

        if (string.IsNullOrWhiteSpace(captchaToken))
        {
            return Task.FromResult(new ReviewCaptchaVerificationResult(
                false,
                "Captcha verification is required."));
        }

        return Task.FromResult(new ReviewCaptchaVerificationResult(
            false,
            "Captcha verification is enabled but no captcha provider is configured."));
    }
}
