# Slice 122: Localized Emails, One Reminder, Signed Opt-Out & Manual Send/Resend

- **Type**: `UI` *(includes Shared RCL `PublicReviewOptOut.razor` + `.razor.css` and booking-card Send/Resend + Opted-Out badge in `VenueAdminPipeline.razor`, verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Status**: `Done`
- **Risk**: `High` *(multi-tenant email/reminder dispatch, SHA-256 token minting keeping both T+2 & T+7 hashes live, anonymous no-login opt-out endpoint/page, venue admin manual send/resend authorization & opt-out enforcement)*
- **Owner / Stage**: Stage 2 (Mini-Spec) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1` build/test/CSS gate) -> Stage 6 (Pass-1 Local Multi-Family `16384` + Pass-2 Architectural & Security Audit)

---

## 1. Scope & Target Files

### In Scope
- **Localized Email & Opt-Out Strings (`ZeroCoolVenue.Shared.UI`)**:
  - Add plain, non-promotional review request email, T+7 single-reminder email, and signed opt-out page keys in `UiStringModels.cs` (`UiStringKeys`) and `UiStringDefaults.cs` (`en-US`, `es-US`, `bn`, `ne`; admin-added languages inherit via `LocalizationFallbackResolver`).
  - Add `NotificationTemplates.ReviewRequest` and `NotificationTemplates.ReviewReminder` to `NotificationModels.cs`, `NotificationService.cs`, and `NotificationTemplateRenderer.cs` (plain, respectful, non-promotional templates inserting venue name, localized event date, package label, and signed links purely as data; zero machine translation; `lang` and `dir` on HTML shell).
- **Review Dispatch, Reminder, Opt-Out & Manual Send/Resend (`ZeroCoolVenue.Shared.UI` + `ZeroCoolVenue.Web`)**:
  - `ReviewDispatchModels.cs`: `ReviewOptOutStates` (`OptedOut`, `AlreadyOptedOut`, `Invalid`), `ReviewDispatchSweepOptions`, `ReviewDispatchSweepResult`, `ReviewOptOutResponse`, `BookingReviewStatusResponse`, `ManualSendReviewResponse`, `IReviewDispatchService`.
  - `ReviewDispatchService`:
    - `DispatchPendingAndRemindersAsync(ReviewDispatchSweepOptions? options = null, CancellationToken ct = default)`:
      - Runs across active, review-enabled venues respecting the venue-local send window (`PreferredSendWindowStartHourLocal`..`PreferredSendWindowEndHourLocal`, default 10:00–20:00 unless `IgnoreLocalSendWindow = true`), with `DryRun` mode.
      - **Initial T+2 Dispatch (`Status == Created`)**: re-verifies venue enabled, booking still eligible (not Cancelled/NoShow/PendingDeposit/fully refunded), not reviewed, not opted out (`ReviewOptOut`), and not expired; mints fresh 32-byte raw `reviewToken` + `optOutToken` via `ReviewTokenUtility.GenerateSecureToken()`, stores ONLY SHA-256 hashes (`TokenHash`, `OptOutTokenHash`), builds venue-host signed URLs (`/reviews/submit/{token}` and `/reviews/opt-out/{optOutToken}` with zero PII in URLs), renders localized strings via `IUiStringLocalizer.Get(key, request.Locale)`, sends via `INotificationService.SendTemplatedEmailForTenantAsync`, marks `Status = Sent`, `SentAtUtc = nowUtc`, and writes `ReviewAuditEntry` (`Action = RequestSent`).
      - **Single T+7 Reminder (`Status == Sent` && `settings.ReminderEnabled` && `ReminderSentAtUtc == null`)**: fires when `todayLocal >= reservation.EventDate.AddDays(settings.ReminderDelayDays)` and `ExpiresAtUtc > nowUtc`; mints fresh `reminderToken` stored in `ReminderTokenHash` **while preserving `TokenHash`** (both T+2 and T+7 links stay valid until submission, revocation, opt-out, or T+30 expiry!), updates `OptOutTokenHash` for the reminder's opt-out link, sends localized `ReviewReminder`, marks `Status = Reminded`, `ReminderSentAtUtc = nowUtc`, and writes `ReviewAuditEntry` (`Action = RequestReminded`). Strictly **at most one reminder**, then silence.
    - `OptOutByTokenAsync(string rawOptOutToken, CancellationToken ct = default)`:
      - Strictly scoped to `_tenantContext.TenantId.Value` (cross-tenant tokens return `Invalid` with zero leakage).
      - Looks up `ReviewRequest` by `OptOutTokenHash == ReviewTokenUtility.HashToken(rawOptOutToken)`. **Works without login even after the review token expires.**
      - Idempotently persists venue-scoped `ReviewOptOut` (`EmailHash`, `Source = EmailLink | ReminderLink`, `OptedOutAtUtc`), transitions all live requests (`Created`, `Sent`, `Reminded`) for `(TenantId, CustomerEmailHash)` to `Status = OptedOut` / `RevokedAtUtc = nowUtc`, and writes `ReviewAuditEntry` (`Action = OptOutRecorded`, `ActorRole = "Customer"`).
    - `GetBookingReviewStatusesAsync(IReadOnlyList<Guid> reservationIds, CancellationToken ct = default)`:
      - Authorized for `Administrator` or active venue member (`CanRead`); returns per-booking status (`NotSent`, `Created`, `Sent`, `Reminded`, `Submitted`, `Expired`, `Revoked`, `OptedOut`, `Skipped`), `IsOptedOut` flag (for showing only an `"Opted out"` badge to staff), and `CanManualSend` / `IsResend`.
    - `ManualSendOrResendAsync(Guid reservationId, CancellationToken ct = default)`:
      - Authorized for `Administrator` or active venue `Owner`/`Manager` (rejects `ReadOnly`, `Vendor`, `VenueCustomer`, cross-venue with `403 Forbidden`).
      - Requires venue `Enabled == true`, valid booking (not Cancelled/NoShow/PendingDeposit/fully refunded), valid email, no existing non-withdrawn `Review` (`409 Conflict`), and **strictly honors `ReviewOptOut`** (`409 Conflict` if opted out).
      - Dispatches initial `ReviewRequest` (if none/Created/Expired/Revoked/Skipped), sends `ReviewReminder` preserving `TokenHash` (if `Sent`), or revokes prior `Reminded` request (`RequestRevoked` audit) and issues a fresh `Sent` manual request (`IsManualSend = true`), recording `ReviewAuditEntry` with the staff actor.
  - Wire `ReviewSchedulerBackgroundService` to run `SweepEligibleBookingsAsync` followed by `DispatchPendingAndRemindersAsync` on each hourly tick.
  - `ReviewDispatchEndpoints.cs`: anonymous `GET/POST /api/reviews/opt-out/{token}` (`Cache-Control: no-store, private`, rate-limited), admin `GET /api/admin/reviews/bookings/{reservationId:guid}/status` (`RequireVenueReadOnly`), admin `POST /api/admin/reviews/bookings/{reservationId:guid}/send` (`RequireVenueAdmin`).
  - Update `Program.cs` to register `IReviewDispatchService`, map `MapReviewDispatchEndpoints()`, and extend `GlobalLimiter` to cover `/api/reviews/opt-out` and `/reviews/opt-out`.
  - Add `PublicReviewOptOut.razor` + `PublicReviewOptOut.razor.css` at `/reviews/opt-out/{Token}` and `/{LangPrefix}/reviews/opt-out/{Token}` (`<meta name="robots" content="noindex, nofollow" />`, localized, pure CSS Grid/Flexbox + `app.css` tokens).
  - Add optional booking-card review status / `"Opted out"` badge / Send & Resend action to `VenueAdminPipeline.razor` (resolving `IReviewDispatchService` optionally via `IServiceProvider` so existing tests stay 100% compatible).

### Out of Scope
- Moderation queue UI (`/admin/reviews`), public CMS Reviews block, customer photos (SkiaSharp), manual testimonials, JSON-LD, and retention purge (Slices 123–127).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewDispatchModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewOptOut.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewOptOut.razor.css`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewDispatchService.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewDispatchEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice122ReviewDispatchAndOptOutTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSchedulerBackgroundService.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/VenueAdminPipeline.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/VenueAdminPipeline.razor.css`

---

## 2. Design Tokens, Contracts & Security Notes

- **Route(s)**: `/reviews/opt-out/{Token}`, `/{LangPrefix}/reviews/opt-out/{Token}`, `/admin/pipeline` *(no Oasis reference counterpart — verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Tokens to use (from `wwwroot/css/app.css`)**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--font-script-heading`, `--font-script-body`, `--card-radius`, `--btn-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **Key `data-testid` hooks**:
  - `public-review-optout-page`, `review-optout-state-confirmed`, `review-optout-state-already`, `review-optout-state-invalid`
  - `booking-review-opted-out-{id}`, `booking-review-status-{id}`, `booking-review-send-btn-{id}`

### Contracts (`ZeroCoolVenue.Shared.UI.Features.Reviews`)
```csharp
public static class ReviewOptOutStates
{
    public const string OptedOut = "OptedOut";
    public const string AlreadyOptedOut = "AlreadyOptedOut";
    public const string Invalid = "Invalid";
}

public sealed record ReviewDispatchSweepOptions(
    bool DryRun = false,
    bool IgnoreLocalSendWindow = false,
    Guid? TenantId = null);

public sealed record ReviewDispatchSweepResult(
    bool DryRun,
    int VenuesEvaluated,
    int InitialEmailsSent,
    int ReminderEmailsSent,
    int RequestsInvalidated,
    int FailedDeliveries);

public sealed record ReviewOptOutResponse(
    string State,
    string VenueName,
    string Locale);

public sealed record BookingReviewStatusResponse(
    Guid ReservationId,
    string Status,
    bool IsOptedOut,
    bool ReviewsEnabled,
    bool CanManualSend,
    bool IsResend,
    DateTimeOffset? SentAtUtc,
    DateTimeOffset? ReminderSentAtUtc,
    DateTimeOffset? SubmittedAtUtc);

public sealed record ManualSendReviewResponse(
    Guid ReviewRequestId,
    Guid ReservationId,
    string Status,
    bool IsReminder,
    DateTimeOffset SentAtUtc);

public interface IReviewDispatchService
{
    Task<ReviewDispatchSweepResult> DispatchPendingAndRemindersAsync(
        ReviewDispatchSweepOptions? options = null,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ReviewOptOutResponse>> OptOutByTokenAsync(
        string rawOptOutToken,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<IReadOnlyDictionary<Guid, BookingReviewStatusResponse>>> GetBookingReviewStatusesAsync(
        IReadOnlyList<Guid> reservationIds,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ManualSendReviewResponse>> ManualSendOrResendAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);
}
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Localized Review Emails, Single Reminder, Signed Opt-Out & Manual Send/Resend

  Scenario: Initial T+2 dispatch sends localized email, stores only hashes, and both T+2 and T+7 tokens work until submit
    Given an enabled venue with a Created ReviewRequest in locale "es-US" for a booking 2 days ago
    When DispatchPendingAndRemindersAsync runs inside the venue-local send window
    Then a localized Spanish ReviewRequest email is sent with signed review and opt-out URLs containing zero email PII
    And TokenHash and OptOutTokenHash are stored as SHA-256 hashes with Status "Sent" and a RequestSent audit entry
    When 5 days pass (T+7) and DispatchPendingAndRemindersAsync runs again
    Then exactly one localized Spanish ReviewReminder email is sent, ReminderTokenHash is stored while preserving TokenHash, Status becomes "Reminded", and a RequestReminded audit entry is recorded
    And both the T+2 raw token and the T+7 raw token validate as Valid in ReviewSubmissionService
    When DispatchPendingAndRemindersAsync runs a third time
    Then zero additional emails are sent

  Scenario: Signed no-login opt-out works even after review token expiry, stays tenant-scoped, and blocks future sends
    Given a Sent ReviewRequest on Venue A whose ExpiresAtUtc has already passed and a live Created request for the same customer on Venue A
    When OptOutByTokenAsync is called on Venue B with Venue A's opt-out token
    Then State is "Invalid" and zero opt-outs are recorded
    When OptOutByTokenAsync is called on Venue A with the opt-out token
    Then State is "OptedOut", a venue-scoped ReviewOptOut row is created with EmailHash, live Venue A requests become "OptedOut", and an OptOutRecorded audit entry is written
    When OptOutByTokenAsync is called a second time with the same token
    Then State is "AlreadyOptedOut" idempotently

  Scenario: Manual send/resend enforces venue admin authorization, respects opt-out, and updates audit trail
    Given an eligible booking on Venue A and an opted-out booking on Venue A
    When a ReadOnly member or Vendor attempts ManualSendOrResendAsync
    Then 403 Forbidden is returned and zero emails are sent
    When a Venue Manager calls ManualSendOrResendAsync on the opted-out booking
    Then 409 Conflict is returned and zero emails are sent
    When a Venue Manager calls ManualSendOrResendAsync on the eligible booking twice
    Then the first call sends a localized ReviewRequest (IsManualSend = true, Status = "Sent") and the second call sends a ReviewReminder preserving TokenHash (Status = "Reminded") with staff-attributed audit entries

  Scenario: PublicReviewOptOut and VenueAdminPipeline render localized opt-out states and booking Opted-out badge / Send button
    Given IReviewDispatchService returns OptedOut in locale "es-US"
    When PublicReviewOptOut renders
    Then localized Spanish opt-out confirmation renders with lang="es-US" and no PII
    Given VenueAdminPipeline renders an eligible reservation and an opted-out reservation
    Then the opted-out reservation displays only an "Opted out" badge with no send button
    And the eligible reservation displays a Send Review Link button that invokes ManualSendOrResendAsync
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 122 mini-spec authored (`Type: UI`, `Risk: High`)
- [x] **Stage 3 (Red)**: Generate xUnit + bUnit tests via local `qwen2.5-coder:7b` (`num_ctx: 8192`) covering all Gherkin scenarios
- [x] **Stage 4 (Green)**: Implement localization keys, email templates, `ReviewDispatchService`, `ReviewDispatchEndpoints`, `ReviewSchedulerBackgroundService` wiring, `Program.cs` DI + rate limiting, `PublicReviewOptOut.razor` + `.razor.css`, and `VenueAdminPipeline.razor` hook
- [x] **Stage 5**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-122.md -SkipVisual` (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6 Pass-1**: Run local multi-family diff reviews (`Review` `qwen3:8b`, `Review2` `gemma4:e4b`, `Review3` `llama3.1:8b` at `16384`) on `git diff --staged`
- [x] **Stage 6 Pass-2**: Complete architectural & security audit (`Risk: High`), update ledger, mark `Done`, commit, and refresh repo map
