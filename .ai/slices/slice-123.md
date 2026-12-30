# Slice 123: Moderation Queue, Audit Log, Notifications & Header Stats (Shared RCL)

- **Type**: `UI` *(Shared RCL `/admin/reviews` moderation queue for web admin + MAUI/Android WebView, verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Status**: `Done`
- **Risk**: `High` *(venue moderation authorization, tenant isolation, destructive withdraw/delete with audit preservation, new-pending venue notifications, and strict honesty guardrail enforcing zero review-content editing)*
- **Owner / Stage**: Stage 2 (Mini-Spec) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1` build/test/CSS gate) -> Stage 6 (Pass-1 Local Multi-Family `16384` + Pass-2 Architectural & Security Audit)

---

## 1. Scope & Target Files

### In Scope
- **Moderation Contracts (`ZeroCoolVenue.Shared.UI`)**:
  - `ReviewModerationModels.cs`: `ReviewModerationFilterRequest`, `ReviewHeaderStatsDto`, `ModerationReviewItemDto`, `ReviewAuditEntryDto`, `ReviewModerationQueueResponse`, `RejectReviewRequest`, `SetReviewFeaturedRequest`, `WithdrawReviewRequest`, `DeleteReviewRequest`, `IReviewModerationService`.
  - **Hard Honesty Guardrail**: `IReviewModerationService` exposes **zero** methods to edit a customer's rating, written review text, author display name, or photos.
- **Moderation Service & API Endpoints (`ZeroCoolVenue.Web`)**:
  - `ReviewModerationService`:
    - `GetModerationQueueAsync`: enforces `CanRead` authorization (`Administrator`, `Owner`, `Manager`, `ReadOnly`; rejects `Vendor`, `VenueCustomer`, cross-venue with `403`). Computes honest header stats (`PendingCount`, `ApprovedVerifiedCount`, `AverageVerifiedRating` strictly over `Approved` `VerifiedBooking` reviews — `null` when zero, never `0.0`, `RejectedCount`, `WithdrawnCount`, `SpamFlaggedPendingCount`, `LowRatingFollowUpCount`, `TotalRequestsSent`, `TotalVerifiedSubmitted`, `ResponseRatePercent`). Returns queue ordered **Pending first**, then newest `SubmittedAtUtc` descending, plus latest 50 `ReviewAuditEntry` rows and `CanModerate` flag.
    - `ApproveReviewAsync`: requires `Administrator` or active `Owner`/`Manager` (`403` for `ReadOnly`/`Vendor`/`VenueCustomer`/cross-venue); approves `Pending` or `Rejected` review (rejects `Withdrawn` with `409`), clears rejection fields, records `ModeratedByUserId`/`ModeratedAtUtc`, writes `ReviewAuditEntry` (`ReviewApproved`).
    - `RejectReviewAsync`: requires `Owner`/`Manager`/`Administrator`; validates `ReviewRejectionReasons.IsValid(request.ReasonCode)` (`400` otherwise); sets `Status = Rejected`, `IsFeatured = false`, `InternalRejectionReason`, `InternalRejectionNote`, writes `ReviewAuditEntry` (`ReviewRejected` with `ReasonCode`).
    - `SetFeaturedAsync`: requires `Owner`/`Manager`/`Administrator`; only `Approved` reviews may be featured (`400` otherwise); writes `ReviewAuditEntry` (`ReviewFeatured` / `ReviewUnfeatured`).
    - `WithdrawReviewAsync`: requires `Owner`/`Manager`/`Administrator`; transitions to `Withdrawn`, clears `IsFeatured`, writes `ReviewAuditEntry` (`ReviewWithdrawn`).
    - `DeleteReviewAsync`: requires `Owner`/`Manager`/`Administrator`; removes `Review` row while persisting a `ReviewAuditEntry` (`ReviewDeleted`, `FromStatus`, `ToStatus = "Deleted"`) in `review_audit_entries`.
    - `GetReviewAuditLogAsync`: `CanRead` tenant-scoped audit log retrieval.
  - `ReviewModerationEndpoints`:
    - Read (`RequireVenueReadOnly`): `GET /api/admin/reviews`, `GET /api/admin/reviews/audit`.
    - Write (`RequireVenueAdmin`): `POST /api/admin/reviews/{reviewId:guid}/approve`, `POST /api/admin/reviews/{reviewId:guid}/reject`, `POST /api/admin/reviews/{reviewId:guid}/feature`, `POST /api/admin/reviews/{reviewId:guid}/withdraw`, `DELETE /api/admin/reviews/{reviewId:guid}`.
    - **Zero edit endpoints anywhere.**
- **New-Pending Venue Notification (with Non-Pressuring ≤2★ Follow-Up Notice)**:
  - Add `NotificationTemplates.NewPendingReview = "NewPendingReview"` to `NotificationModels.cs`, `NotificationService.cs`, and `NotificationTemplateRenderer.cs`.
  - Wire optional `INotificationService?` and `IOptions<TenancyOptions>?` into `ReviewSubmissionService` so when a newly submitted review lands in `Pending`, the venue's owner/contact email receives a concise notification linking to `/admin/reviews`, with a non-pressuring service-recovery follow-up note whenever `Rating <= 2` (and a spam-flag note when `IsSpamFlagged == true`), without failing review persistence if email delivery errors.
- **Shared RCL Moderation Queue UI (`ZeroCoolVenue.Shared.UI`)**:
  - `VenueAdminReviews.razor` (`@page "/admin/reviews"`, `@rendermode InteractiveServer`, `[Authorize(Policy = AppPolicies.RequireVenueReadOnly)]`) and `VenueAdminReviews.razor.css` (pure CSS Grid/Flexbox, `app.css` tokens only, mobile-first `min-height: 44px` touch targets, web admin + MAUI/Android WebView).
  - Header stats strip (Pending, Verified Average or honest empty label, Approved Verified, Response Rate), status/spam filters, Pending-first verbatim review cards (`<blockquote lang="...">`), non-pressuring `Follow-up suggested (≤2★)` badge, spam-signal badge, Approve / Reject (with required internal reason code) / Feature / Withdraw / Delete actions (hidden for `ReadOnly`), recent audit trail table/list, link to `/admin/reviews/settings`, and **zero edit inputs/buttons**.
  - Conditional `Review Queue` nav link in `VenueAdminNav.razor` (rendered when `IReviewModerationService` is registered so existing nav tests stay green) and cross-link from `VenueAdminReviewSettings.razor`.
  - Register `IReviewModerationService` and `MapReviewModerationEndpoints()` in `Program.cs`.

### Out of Scope
- Public CMS Reviews block & preset replacement (Slice 124), customer photo uploads & SkiaSharp EXIF stripping (Slice 125), manual testimonials creation flow (Slice 126), JSON-LD & 12-month retention purge (Slice 127).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewModerationModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviews.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviews.razor.css`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewModerationService.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewModerationEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice123ReviewModerationAndAuditTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSubmissionService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviewSettings.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Design Tokens, Contracts & Security Notes

- **Route(s)**: `/admin/reviews` *(authenticated venue admin route; no public Oasis reference counterpart — verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Tokens to use (from `wwwroot/css/app.css`)**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--font-script-heading`, `--font-script-body`, `--card-radius`, `--btn-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **Key `data-testid` hooks**:
  - `venue-admin-reviews-hero`, `reviews-header-stats`, `reviews-stat-pending`, `reviews-stat-average`, `reviews-stat-approved`, `reviews-stat-response-rate`
  - `reviews-queue-list`, `review-card-{id}`, `review-followup-badge-{id}`, `review-spam-badge-{id}`
  - `review-approve-btn-{id}`, `review-reject-reason-{id}`, `review-reject-btn-{id}`, `review-feature-btn-{id}`, `review-withdraw-btn-{id}`, `review-delete-btn-{id}`
  - `reviews-audit-log`, `reviews-queue-nav-link`

### Contracts (`ZeroCoolVenue.Shared.UI.Features.Reviews`)
```csharp
public sealed record ReviewModerationFilterRequest(
    string? Status = null,
    string? Source = null,
    bool SpamOnly = false);

public sealed record ReviewHeaderStatsDto(
    int PendingCount,
    int ApprovedVerifiedCount,
    decimal? AverageVerifiedRating,
    int RejectedCount,
    int WithdrawnCount,
    int SpamFlaggedPendingCount,
    int LowRatingFollowUpCount,
    int TotalRequestsSent,
    int TotalVerifiedSubmitted,
    decimal? ResponseRatePercent);

public sealed record ModerationReviewItemDto(
    Guid Id,
    string Source,
    string? ManualSourceLabel,
    int? Rating,
    string ReviewText,
    string AuthorDisplayName,
    string AuthorDisplayMode,
    string? AuthorLocale,
    DateOnly? EventDate,
    string? PackageNameSnapshot,
    string? SpaceLabelSnapshot,
    string Status,
    bool IsFeatured,
    bool IsSpamFlagged,
    string? SpamSignalSummary,
    bool NeedsLowRatingFollowUp,
    string? InternalRejectionReason,
    string? InternalRejectionNote,
    DateTimeOffset? ConsentedAtUtc,
    DateTimeOffset SubmittedAtUtc,
    DateTimeOffset? ModeratedAtUtc);

public sealed record ReviewAuditEntryDto(
    Guid Id,
    Guid? ReviewId,
    Guid? ReviewRequestId,
    Guid? ActorUserId,
    string ActorRole,
    string Action,
    string? FromStatus,
    string? ToStatus,
    string? ReasonCode,
    string Summary,
    DateTimeOffset CreatedAtUtc);

public sealed record ReviewModerationQueueResponse(
    ReviewHeaderStatsDto Stats,
    IReadOnlyList<ModerationReviewItemDto> Items,
    IReadOnlyList<ReviewAuditEntryDto> RecentAuditEntries,
    bool CanModerate);

public sealed record RejectReviewRequest(string ReasonCode, string? InternalNote = null);
public sealed record SetReviewFeaturedRequest(bool IsFeatured);
public sealed record WithdrawReviewRequest(string? Reason = null);
public sealed record DeleteReviewRequest(string? Reason = null);

public interface IReviewModerationService
{
    Task<ReviewResult<ReviewModerationQueueResponse>> GetModerationQueueAsync(
        ReviewModerationFilterRequest? filter = null,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> ApproveReviewAsync(
        Guid reviewId,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> RejectReviewAsync(
        Guid reviewId,
        RejectReviewRequest request,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> SetFeaturedAsync(
        Guid reviewId,
        SetReviewFeaturedRequest request,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<ModerationReviewItemDto>> WithdrawReviewAsync(
        Guid reviewId,
        WithdrawReviewRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<ReviewResult> DeleteReviewAsync(
        Guid reviewId,
        DeleteReviewRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<ReviewResult<IReadOnlyList<ReviewAuditEntryDto>>> GetReviewAuditLogAsync(
        Guid? reviewId = null,
        int take = 50,
        CancellationToken cancellationToken = default);
}
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Review Moderation Queue, Audit Log, New-Pending Notifications & Header Stats

  Scenario: Queue orders Pending reviews first, computes honest verified header stats, and excludes manual/rejected reviews from verified average
    Given Venue A has 1 Pending 2-star verified review, 1 Approved 5-star verified review, 1 Approved 3-star verified review, 1 Approved 5-star manual testimonial, and 4 sent ReviewRequests
    When a Venue Manager calls GetModerationQueueAsync
    Then Pending reviews appear before Approved reviews
    And Stats reports PendingCount=1, ApprovedVerifiedCount=2, AverageVerifiedRating=4.0, LowRatingFollowUpCount=1, TotalRequestsSent=4, TotalVerifiedSubmitted=3, ResponseRatePercent=75.0
    And the 2-star item has NeedsLowRatingFollowUp=true

  Scenario: Approve, Reject (with required internal reason code), Feature/Unfeature, Withdraw, and Delete each persist state and write full audit entries
    Given a Pending verified review and an Approved verified review on Venue A
    When the Manager approves the Pending review, features it, unfeatures it, rejects it with ReasonCode="Spam", withdraws it, and deletes another review
    Then invalid RejectionReasonCode returns 400 Bad Request and featuring a non-Approved review returns 400 Bad Request
    And each valid action writes a ReviewAuditEntry with ActorUserId, ActorRole, FromStatus, ToStatus, and ReasonCode
    And deleting a review removes the Review row while keeping its ReviewDeleted audit entry

  Scenario: Authorization strictly enforces venue isolation and role boundaries while exposing zero edit methods
    Given a Venue ReadOnly user, a Vendor user, a VenueCustomer, and a Venue B Manager targeting Venue A
    When ReadOnly calls GetModerationQueueAsync
    Then it succeeds with CanModerate=false, while Approve/Reject/Feature/Withdraw/Delete return 403 Forbidden
    When Vendor, VenueCustomer, or Venue B Manager calls GetModerationQueueAsync or any mutation on Venue A
    Then 403 Forbidden is returned
    And IReviewModerationService has zero edit methods for rating, text, author name, or photos

  Scenario: Submitting a new Pending review dispatches a venue notification including a non-pressuring <=2-star follow-up notice
    Given Venue A has AutoPublish=false and an Owner email configured
    When a customer submits a 2-star verified review via ReviewSubmissionService
    Then INotificationService receives a NewPendingReview email to the Owner containing a non-pressuring service follow-up notice and link to /admin/reviews

  Scenario: VenueAdminReviews renders header stats, Pending-first verbatim cards, <=2-star badge, moderation actions, audit trail, and zero edit controls
    Given IReviewModerationService returns a Pending 2-star review and an Approved 5-star review with CanModerate=true
    When VenueAdminReviews renders in bUnit
    Then header stats, the non-pressuring <=2-star follow-up badge, verbatim blockquotes, audit trail, and Approve/Reject/Withdraw/Delete controls render with zero edit inputs for customer words or rating
    And clicking Approve invokes ApproveReviewAsync
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 123 mini-spec authored (`Type: UI`, `Risk: High`)
- [x] **Stage 3 (Red)**: Generate xUnit + bUnit tests via local `qwen2.5-coder:7b` (`num_ctx: 8192`) covering all Gherkin scenarios
- [x] **Stage 4 (Green)**: Implement contracts, `NewPendingReview` notification template + `ReviewSubmissionService` trigger, `ReviewModerationService`, `ReviewModerationEndpoints`, `Program.cs` DI, `VenueAdminReviews.razor` + `.razor.css`, and nav links
- [x] **Stage 5**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-123.md -SkipVisual` (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6 Pass-1**: Run local multi-family diff reviews (`Review` `qwen3:8b`, `Review2` `gemma4:e4b`, `Review3` `llama3.1:8b` at `16384`) on `git diff --staged`
- [x] **Stage 6 Pass-2**: Complete architectural & security audit (`Risk: High`), update ledger, mark `Done`, commit, and refresh repo map
