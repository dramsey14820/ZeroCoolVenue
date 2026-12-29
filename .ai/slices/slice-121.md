# Slice 121: Signed Single-Use Token & Mobile-First Localized Review Form

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(public anonymous token-verified submission endpoint, single-use concurrency/replay protection, tenant isolation, ASP.NET Core rate limiting, captcha seam, spam-signal flagging)*
- **Owner / Stage**: Stage 2 (Mini-Spec) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1` build/test/CSS gate) -> Stage 6 (Pass-1 Local Multi-Family `16384` + Pass-2 Architectural & Security Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Contracts & Localization (`ZeroCoolVenue.Shared.UI`)**:
  - `ReviewSubmissionModels.cs`: `ReviewTokenLookupStates` (`Valid`, `AlreadySubmitted`, `Expired`, `Revoked`, `OptedOut`, `Invalid`), `ReviewRateLimitPolicies` (`PublicRead`, `PublicSubmit`), `ReviewFormContextResponse`, `SubmitPublicReviewRequest`, `SubmitPublicReviewResponse`, `ReviewCaptchaVerificationResult`, `IReviewCaptchaVerifier`, `IReviewSubmissionService`.
  - Extend `ReviewConstants.cs` (`ReviewPolicyOptions`) with configurable public rate-limit settings (`RateLimitingEnabled`, `PublicReadPermitLimitPerMinute`, `PublicSubmitPermitLimitPerMinute`).
  - Add localized review form, rating, display-name, consent, confirmation, and dead-link/status keys in `UiStringModels.cs` (`UiStringKeys`) and `UiStringDefaults.cs` (`en-US`, `es-US`, `bn`, `ne`; admin-added languages inherit via `LocalizationFallbackResolver`).
- **Backend Submission Engine, Captcha Seam, Spam Flagger & Rate Limiting (`ZeroCoolVenue.Web`)**:
  - `NoOpReviewCaptchaVerifier`: default `IReviewCaptchaVerifier` seam (allows submissions when `ReviewPolicyOptions.CaptchaEnabled == false`; returns failure if `CaptchaEnabled == true` without a configured verifier implementation).
  - `ReviewSpamSignalDetector`: pure helper evaluating honeypot (`HoneypotTriggered`), excessive URLs/links (`ExcessiveLinks`), repeated characters/shouting (`RepeatedPattern`), and duplicate review text within the same tenant (`DuplicateReviewText`). **Flags only — never auto-rejects or silently deletes.** Spam-flagged reviews always land in `ReviewStatuses.Pending` even when `VenueReviewSettings.AutoPublish == true`.
  - `ReviewSubmissionService` (`IReviewSubmissionService`):
    - Looks up `ReviewRequest` by SHA-256 hash (`ReviewTokenUtility.HashToken`) matching either `TokenHash` or `ReminderTokenHash` strictly scoped to `_tenantContext.TenantId.Value` (cross-tenant tokens return `Invalid` with zero leakage).
    - Evaluates live token validity: venue `VenueReviewSettings.Enabled == true`, request status in (`Created`, `Sent`, `Reminded`), not expired (`ExpiresAtUtc > nowUtc`), customer not in `ReviewOptOut`, booking status not `Cancelled`/`NoShow`, and no existing non-withdrawn `Review` for the reservation.
    - Returns distinct localized-ready states (`Valid`, `AlreadySubmitted`, `Expired`, `Revoked`, `OptedOut`, `Invalid`) with safe booking summary (`VenueName`, `EventDate`, `PackageName`, `SpaceLabel`, `Locale`, `FullNamePreview`, `FirstAndLastInitialPreview`, `MaxReviewTextLength`, `CaptchaEnabled`) and zero PII (no email/phone).
    - Submits verified-booking review: validates `Rating` (`1..5`), required non-empty trimmed `ReviewText` (`<= MaxReviewTextLength`), valid `AuthorDisplayMode`, and explicit `ConsentAccepted == true` (`400 Bad Request` otherwise); runs `IReviewCaptchaVerifier`; runs `ReviewSpamSignalDetector`; creates `Review` (`Source = VerifiedBooking`, `SubjectType = Venue`, `SubjectId = tenantId`, `ConsentedAtUtc = nowUtc`, `SubmittedAtUtc = nowUtc`, `Status = (!isSpamFlagged && settings.AutoPublish) ? Approved : Pending` — **no minimum-rating gating**); marks `ReviewRequest.Status = Submitted` and `SubmittedAtUtc = nowUtc` (keeping hashes intact so revisiting the link renders `AlreadySubmitted` while preventing reuse); records `ReviewAuditEntry` (`Action = ReviewSubmitted`, `ActorRole = "Customer"`); catches concurrent unique constraint violations as `409 Conflict` (`AlreadySubmitted`).
  - `ReviewSubmissionEndpoints`: anonymous `GET /api/reviews/submit/{token}` (`ReviewRateLimitPolicies.PublicRead`) and `POST /api/reviews/submit/{token}` (`ReviewRateLimitPolicies.PublicSubmit`).
  - Wire built-in ASP.NET Core `AddRateLimiter` / `UseRateLimiter` (per-IP + token-hash partition, `429 Too Many Requests`), DI registrations, and `MapReviewSubmissionEndpoints()` in `Program.cs`.
  - Update `LanguageResolutionMiddleware.cs` so `/reviews/...` is allowed as a valid multi-segment public path (not 404) and `/api/reviews` bypasses language prefix checks.
- **Mobile-First Accessible Localized UI (`ZeroCoolVenue.Shared.UI`)**:
  - `PublicReviewForm.razor` (`@page "/reviews/submit/{Token}"`, `@page "/{LangPrefix}/reviews/submit/{Token}"`, `@rendermode InteractiveServer`, `<meta name="robots" content="noindex, nofollow" />`) and `PublicReviewForm.razor.css` (pure CSS Grid/Flexbox, `app.css` tokens only, `min-height: 44px` touch targets, `dir`/`lang` aware).
  - Accessible 1–5 star `<fieldset>`/`<legend>` radio controls, written review `<textarea>` with live character count, name display mode radio group with previews, **unchecked-by-default** required publication consent checkbox, visually/AT-hidden honeypot input, validation/error banner (`role="alert"`), submitted confirmation (`role="status"`), and distinct localized dead-link/already-submitted/expired/revoked/opted-out views. No edit button anywhere; no photo upload UI yet.

### Out of Scope
- Sending review request/reminder emails, signed opt-out page (`/reviews/opt-out/{token}`), and manual send/resend (Slice 122).
- Moderation queue UI (`/admin/reviews`), public CMS Reviews section, customer photo uploads (SkiaSharp EXIF stripping), manual testimonials, and JSON-LD (Slices 123–127).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewSubmissionModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewForm.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewForm.razor.css`
  - `src/ZeroCoolVenue.Web/Features/Reviews/NoOpReviewCaptchaVerifier.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSpamSignalDetector.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSubmissionService.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSubmissionEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice121ReviewTokenAndFormTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewConstants.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/LanguageResolutionMiddleware.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Design Tokens, Contracts & Security Notes

### Route(s) & CSS Verification
- **Route(s)**: `/reviews/submit/{Token}`, `/{LangPrefix}/reviews/submit/{Token}` *(no Oasis reference counterpart — verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Tokens to use (from `wwwroot/css/app.css`)**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--font-script-heading`, `--font-script-body`, `--card-radius`, `--btn-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **Key `data-testid` hooks**:
  - `public-review-page` (outer container with `lang` and `dir`)
  - `review-booking-summary` (venue name, event date, package/space label)
  - `review-submission-form` (the form element)
  - `review-star-group` + `review-star-1`..`review-star-5` (1–5 star radio inputs)
  - `review-text-input` (`textarea`)
  - `review-display-mode-group` (name display radio options)
  - `review-consent-checkbox` (unchecked-by-default required publication consent)
  - `review-submit-btn` (submit button)
  - `review-honeypot-field` (hidden honeypot input)
  - `review-error-banner` (`role="alert"`)
  - `review-state-submitted`, `review-state-already-submitted`, `review-state-expired`, `review-state-revoked`, `review-state-opted-out`, `review-state-invalid`

### Contracts (`ZeroCoolVenue.Shared.UI.Features.Reviews`)
```csharp
public static class ReviewTokenLookupStates
{
    public const string Valid = "Valid";
    public const string AlreadySubmitted = "AlreadySubmitted";
    public const string Expired = "Expired";
    public const string Revoked = "Revoked";
    public const string OptedOut = "OptedOut";
    public const string Invalid = "Invalid";
}

public static class ReviewRateLimitPolicies
{
    public const string PublicRead = "ReviewPublicRead";
    public const string PublicSubmit = "ReviewPublicSubmit";
}

public sealed record ReviewFormContextResponse(
    string State,
    string VenueName,
    string Locale,
    DateOnly? EventDate,
    string? PackageName,
    string? SpaceLabel,
    string? FullNamePreview,
    string? FirstAndLastInitialPreview,
    int MaxReviewTextLength,
    bool CaptchaEnabled,
    bool AutoPublish);

public sealed record SubmitPublicReviewRequest(
    int Rating,
    string ReviewText,
    string AuthorDisplayMode,
    bool ConsentAccepted,
    string? AuthorLocale = null,
    string? WebsiteHoneypot = null,
    string? CaptchaToken = null);

public sealed record SubmitPublicReviewResponse(
    Guid ReviewId,
    string Status,
    bool IsPublishedImmediately,
    DateTimeOffset SubmittedAtUtc);

public sealed record ReviewCaptchaVerificationResult(bool Succeeded, string? ErrorMessage = null);

public interface IReviewCaptchaVerifier
{
    Task<ReviewCaptchaVerificationResult> VerifyAsync(
        string? captchaToken,
        string? remoteIp,
        CancellationToken cancellationToken = default);
}

public interface IReviewSubmissionService
{
    Task<ReviewResult<ReviewFormContextResponse>> GetFormByTokenAsync(
        string rawToken,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<SubmitPublicReviewResponse>> SubmitByTokenAsync(
        string rawToken,
        SubmitPublicReviewRequest request,
        string? remoteIp = null,
        CancellationToken cancellationToken = default);
}
```

### Required Namespaces & Packages
- `System.Threading.RateLimiting`
- `Microsoft.AspNetCore.RateLimiting`
- `Microsoft.EntityFrameworkCore`
- `Microsoft.Extensions.Options`
- `ZeroCoolVenue.Shared.UI.Features.Localization`
- `ZeroCoolVenue.Shared.UI.Features.Pipeline`
- `ZeroCoolVenue.Shared.UI.Features.Reviews`
- `ZeroCoolVenue.Web.Infrastructure.Persistence`
- `ZeroCoolVenue.Web.Infrastructure.Persistence.Entities`
- `ZeroCoolVenue.Web.Infrastructure.Tenancy`

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Signed Single-Use Review Token & Mobile-First Localized Review Form

  Scenario: Valid primary or reminder token resolves booking context strictly within the bound venue
    Given Venue A has reviews enabled and a Sent ReviewRequest with SHA-256 TokenHash and ReminderTokenHash for a booking in locale "es-US"
    When GetFormByTokenAsync is called on Venue A with either the primary raw token or the reminder raw token
    Then State is "Valid", Locale is "es-US", and VenueName, EventDate, PackageName, and name previews are returned with no email PII
    When the same raw token is requested on Venue B's TenantContext
    Then State is "Invalid" and zero Venue A details are exposed

  Scenario: Submitting a valid review consumes the token once, records consent and audit, and never gates low ratings
    Given Venue A has AutoPublish enabled and a valid Sent ReviewRequest
    When a customer submits a 1-star review with valid text, FirstAndLastInitial display mode, and ConsentAccepted = true
    Then a VerifiedBooking Review is persisted with Rating = 1, Status = "Approved", non-null ConsentedAtUtc, and ReviewRequest.Status becomes "Submitted"
    And a ReviewAuditEntry with Action = "ReviewSubmitted" is created
    When the same token is submitted a second time or loaded again
    Then the second submit returns 409 Conflict and GetFormByTokenAsync returns State = "AlreadySubmitted"

  Scenario: Missing consent, invalid rating, expired, revoked, and opted-out tokens are rejected cleanly
    Given requests that are Expired, Revoked, OptedOut, or Valid
    When GetFormByTokenAsync is called for each terminal token
    Then each returns its corresponding non-editable state ("Expired", "Revoked", "OptedOut")
    When SubmitByTokenAsync is called on a Valid token with ConsentAccepted = false or Rating = 0
    Then it returns 400 Bad Request and persists zero Review rows

  Scenario: Honeypot or link-stuffing/duplicate spam signals flag the review for human moderation without auto-rejecting
    Given Venue A has AutoPublish = true and a valid Sent ReviewRequest
    When a submission triggers the honeypot field or contains multiple URLs (link stuffing)
    Then the review IS still saved (never auto-rejected or silently deleted) with IsSpamFlagged = true, non-empty SpamSignalSummary, and Status = "Pending"

  Scenario: PublicReviewForm renders accessible mobile-first localized controls with unchecked consent and dead-link views
    Given IReviewSubmissionService returns a Valid ReviewFormContextResponse in locale "es-US"
    When PublicReviewForm renders
    Then the form renders with lang="es-US", localized Spanish labels, 5 accessible radio inputs for 1-5 stars, name display radios, an unchecked consent checkbox, and a hidden honeypot field
    When the customer selects 5 stars, enters review text, checks consent, and submits
    Then SubmitByTokenAsync is called once and the submitted confirmation banner is shown with no edit button
    When IReviewSubmissionService returns AlreadySubmitted, Expired, or Invalid
    Then the matching localized dead-link / already-submitted state renders without the submission form

  Scenario: Public review endpoints enforce ASP.NET Core rate limiting with HTTP 429
    Given the public review read/submit rate-limit policies configured with a tight per-minute permit limit
    When repeated requests exceed the permit limit on /api/reviews/submit/{token}
    Then excess requests receive HTTP 429 Too Many Requests
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 121 mini-spec authored (`Type: UI`, `Risk: High`)
- [x] **Stage 3 (Red)**: Generate xUnit + bUnit tests via local `qwen2.5-coder:7b` (`num_ctx: 8192`) covering all Gherkin scenarios
- [x] **Stage 4 (Green)**: Implement contracts, localization strings (`en-US`, `es-US`, `bn`, `ne`), `NoOpReviewCaptchaVerifier`, `ReviewSpamSignalDetector`, `ReviewSubmissionService`, `ReviewSubmissionEndpoints`, rate limiting + DI in `Program.cs`, `LanguageResolutionMiddleware`, and `PublicReviewForm.razor` + `.razor.css`
- [x] **Stage 5**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-121.md -SkipVisual` (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6 Pass-1**: Run local multi-family diff reviews (`Review` `qwen3:8b`, `Review2` `gemma4:e4b`, `Review3` `llama3.1:8b` at `16384`) on `git diff --staged`
- [x] **Stage 6 Pass-2**: Complete architectural & security audit (`Risk: High`), update ledger, mark `Done`, commit, and refresh repo map
