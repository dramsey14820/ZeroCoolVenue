# Slice 126: Manual Testimonials

- **Type**: `UI` *(Shared RCL `/admin/reviews` add-manual-testimonial flow + `IReviewModerationService` additive method + `POST /api/admin/reviews/manual`, verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Status**: `Done`
- **Risk**: `Low` *(additive `RequireVenueAdmin`-gated write on existing `IReviewModerationService`, zero schema changes, zero edit endpoints, strict honesty guardrails covered by automated xUnit/bUnit tests)*
- **Owner / Stage**: Stage 2 (Mini-Spec) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1 -SkipVisual` build/test/CSS gate) -> Stage 6 (Pass-1 Local Multi-Family `16384` + commit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Contracts (`ReviewModerationModels.cs`)**:
  - Add `CreateManualTestimonialRequest`:
    - `ReviewText` (`string`, required, trimmed, max `ReviewPolicyOptions.MaxReviewTextLength` = 4000)
    - `AuthorDisplayName` (`string`, required, trimmed, max 150)
    - `ManualSourceLabel` (`string`, required, must be valid `ManualTestimonialSources`: `Email`, `InPerson`, `Google`, `Facebook`, `Other`)
    - `PermissionAttested` (`bool`, required `true` — explicit customer permission attestation)
    - `Rating` (`int?`, optional — if provided, must be `1..5`)
    - `DateReceived` (`DateOnly?`, optional — if provided, must not be more than 1 day in the future UTC; mapped to `SubmittedAtUtc` UTC midnight when supplied, otherwise `TimeProvider.GetUtcNow()`)
    - `AuthorLocale` (`string?`, optional, defaults to `"en-US"`, trimmed max 20)
    - `PublishImmediately` (`bool`, default `true` -> `Approved`; `false` -> `Pending`)
  - Add optional trailing parameter `bool ManualPermissionAttested = false` to `ModerationReviewItemDto` (preserving backward compatibility for existing tests).
  - Add `AddManualTestimonialAsync(CreateManualTestimonialRequest request, CancellationToken cancellationToken = default)` to `IReviewModerationService`.
  - Intentionally expose **ZERO** edit methods anywhere on `IReviewModerationService` (staff must withdraw/delete and re-add with full audit trail).
- **Backend Service & Endpoint (`ReviewModerationService.cs`, `ReviewModerationEndpoints.cs`)**:
  - Inject optional `IOptions<ReviewPolicyOptions>? policyOptions = null` into `ReviewModerationService`.
  - Implement `AddManualTestimonialAsync`:
    - Enforces `AuthorizeAsync(requireWrite: true, cancellationToken)` (`Owner`, `Manager`, `Administrator` only; `ReadOnly`, `Vendor`, `VenueCustomer`, and unauthenticated callers rejected with `401`/`403`).
    - Validates `PermissionAttested == true`, valid `ManualSourceLabel`, non-blank `ReviewText` within `MaxReviewTextLength`, non-blank `AuthorDisplayName` (<= 150), optional `Rating` within `1..5`, and optional `DateReceived` not in the future beyond `todayUtc.AddDays(1)`. Returns `400 Bad Request` on validation failure.
    - Persists `Review` with `TenantId = tenantId`, `SubjectType = ReviewSubjectTypes.Venue`, `SubjectId = tenantId`, `ReservationId = null`, `ReviewRequestId = null`, `Source = ReviewSources.Manual`, `ManualSourceLabel = trimmedSource`, `ManualPermissionAttested = true`, `AuthorDisplayMode = ReviewDisplayNameModes.FullName`, `ConsentedAtUtc = nowUtc`, `SubmittedAtUtc = dateReceivedUtc ?? nowUtc`, `CreatedByUserId = _currentUser.UserId`, `Status = request.PublishImmediately ? ReviewStatuses.Approved : ReviewStatuses.Pending`, `ModeratedByUserId`/`ModeratedAtUtc` populated when published immediately.
    - Writes immutable `ReviewAuditEntry` with `Action = ReviewAuditActions.ManualTestimonialAdded`, `ActorUserId`, `ActorRole`, `FromStatus = null`, `ToStatus = review.Status`, and structured `MetadataJson`.
    - Maps `ManualPermissionAttested` in `MapItem(...)`.
  - Add `POST /api/admin/reviews/manual` on `writeGroup` (`AppPolicies.RequireVenueAdmin`) in `ReviewModerationEndpoints.cs` returning `201 Created` on success (or `ProblemDetails` on error). Keep **ZERO** `PUT`/`PATCH` edit endpoints.
- **Admin UI (`VenueAdminReviews.razor` + `VenueAdminReviews.razor.css`)**:
  - Mobile-first pure CSS Grid/Flexbox with `app.css` tokens only (zero inline styles, zero hard-coded hex/px spacing/radii, zero Bootstrap/Tailwind, `min-height: 44px` touch targets).
  - Add Source filter (`All`, `VerifiedBooking`, `Manual`) alongside existing Status filter in `/admin/reviews`.
  - When `_queue.CanModerate`, provide an **"Add Manual Testimonial"** toggle button (`data-testid="toggle-manual-testimonial-btn"`) and accessible form panel (`data-testid="manual-testimonial-panel"`):
    - Plain honesty notice: manual testimonials require explicit customer permission, show a source label (never a Verified Booking badge), are excluded from verified average rating / count / distribution / JSON-LD, and **cannot be edited after saving** (withdraw or delete and re-add instead).
    - Inputs: Author Display Name (`manual-author-input`), Source select (`manual-source-select`), Optional Rating select (`manual-rating-select`), Optional Date Received (`manual-date-input`), Testimonial Text textarea (`manual-text-input`), Publish Immediately checkbox (`manual-publish-checkbox`, default checked), Required **unchecked by default** Permission Attestation checkbox (`manual-permission-checkbox`), and Submit (`manual-submit-btn`) / Cancel buttons.
  - Display `"Permission attested"` badge on manual review cards in the queue.
  - Keep **ZERO** edit buttons or inline edit inputs on any review card (verified or manual).
- **End-to-End Exclusion Verification (`PublicReviewsService` + `CmsReviewsBlock.razor`)**:
  - Verify via automated tests that approved manual testimonials created through `AddManualTestimonialAsync` are strictly excluded from `ReviewHeaderStatsDto` (`ApprovedVerifiedCount`, `AverageVerifiedRating`, `TotalVerifiedSubmitted`, `ResponseRatePercent`) and `PublicReviewsService` (`Aggregate` average/count/distribution remains `null` when only manual testimonials exist and unchanged when mixed with verified reviews), while rendering publicly with `cms-review-manual-source` (`Source: {ManualSourceLabel}`) and **never** `cms-review-verified-badge`.

### Out of Scope
- Editing saved manual testimonials (explicitly forbidden by honesty guardrails).
- Toggling `AllowManualTestimonialsInAggregate` in UI (explicitly forbidden without product owner approval).
- `EventVenue` JSON-LD `AggregateRating`/`Review` extension, accessibility sweep, and 12-month retention purge (Slice 127).

### Target Files
- **Create**:
  - `.ai/slices/slice-126.md`
  - `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice126ManualTestimonialsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewModerationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewModerationService.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewModerationEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviews.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviews.razor.css`

---

## 2. Design Tokens, Contracts & Security Notes

- **Route(s)**: `/admin/reviews` (`POST /api/admin/reviews/manual`) *(verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Tokens to use (from `wwwroot/css/app.css`)**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--surface-warm`, `--section-about-bg`, `--font-heading`, `--font-body`, `--font-script-heading`, `--font-script-body`, `--card-radius`, `--btn-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **Key `data-testid` hooks**:
  - `toggle-manual-testimonial-btn`, `manual-testimonial-panel`, `manual-author-input`, `manual-source-select`, `manual-rating-select`, `manual-date-input`, `manual-text-input`, `manual-publish-checkbox`, `manual-permission-checkbox`, `manual-submit-btn`, `manual-cancel-btn`, `reviews-source-filter-all`, `reviews-source-filter-verifiedbooking`, `reviews-source-filter-manual`, `review-permission-attested-badge-{id}`

### Contracts (`ZeroCoolVenue.Shared.UI.Features.Reviews`)
```csharp
public sealed record CreateManualTestimonialRequest(
    string ReviewText,
    string AuthorDisplayName,
    string ManualSourceLabel,
    bool PermissionAttested,
    int? Rating = null,
    DateOnly? DateReceived = null,
    string? AuthorLocale = null,
    bool PublishImmediately = true);

public interface IReviewModerationService
{
    // ... existing moderation methods ...

    Task<ReviewResult<ModerationReviewItemDto>> AddManualTestimonialAsync(
        CreateManualTestimonialRequest request,
        CancellationToken cancellationToken = default);
}
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Manual Testimonials with Source Attribution & Strict Aggregate Exclusion

  Scenario: Owner/Manager adds an attested manual testimonial and records immutable audit trail
    Given an authenticated Venue Manager on Venue A
    When AddManualTestimonialAsync is called with valid text, author name, source "Google", PermissionAttested=true, Rating=5, DateReceived=2026-12-15, and PublishImmediately=true
    Then the call succeeds and persists a Review with Source="Manual", ManualSourceLabel="Google", ManualPermissionAttested=true, Status="Approved", Rating=5, SubmittedAtUtc on 2026-12-15 UTC, and CreatedByUserId set
    And a ReviewAuditEntry with Action="ManualTestimonialAdded" is written for Venue A

  Scenario: Missing permission attestation, invalid source, blank required fields, invalid rating, or future date are rejected
    Given an authenticated Venue Manager on Venue A
    When AddManualTestimonialAsync is called with PermissionAttested=false OR an unknown ManualSourceLabel OR blank ReviewText OR blank AuthorDisplayName OR Rating=6 OR DateReceived in the distant future
    Then the call fails with 400 Bad Request and persists zero Review or ReviewAuditEntry rows

  Scenario: RBAC blocks ReadOnly, Vendor, and VenueCustomer roles from adding manual testimonials
    Given an authenticated ReadOnly member, Vendor, or VenueCustomer on Venue A
    When AddManualTestimonialAsync is called
    Then the call fails with 403 Forbidden and persists zero rows

  Scenario: Approved manual testimonials are strictly excluded from verified aggregate rating, count, distribution, and admin stats
    Given enabled Venue A has an approved 5-star Manual testimonial (Email) added via AddManualTestimonialAsync
    When GetPublicReviewsAsync and GetModerationQueueAsync are called with zero verified reviews
    Then PublicReviewsService returns Aggregate=null and displays the manual card with Source="Manual" and ManualSourceLabel="Email"
    And ReviewModerationService stats report ApprovedVerifiedCount=0 and AverageVerifiedRating=null
    When a 3-star Approved VerifiedBooking review is also present
    Then PublicReviewsService returns Aggregate.VerifiedReviewCount=1, Aggregate.AverageRating=3.0, and 100% in the 3-star bucket (strictly excluding the 5-star manual testimonial)

  Scenario: Zero post-save edit capability exists — manual testimonials can only be withdrawn or deleted and re-added with audit trail
    Given IReviewModerationService and an approved manual testimonial on Venue A
    When the service interface is inspected and the testimonial is deleted then re-added
    Then IReviewModerationService exposes zero Update/Edit methods
    And both ReviewDeleted and ManualTestimonialAdded audit entries exist in the audit trail

  Scenario: VenueAdminReviews renders the Add Manual Testimonial form (unchecked permission box, honesty notice, zero edit inputs) and CmsReviewsBlock renders source label without verified badge
    Given VenueAdminReviews rendered via bUnit for a Manager and CmsReviewsBlock rendered via bUnit with an approved Manual testimonial
    Then VenueAdminReviews shows the toggleable Add Manual Testimonial form with unchecked permission checkbox, submits to AddManualTestimonialAsync, and exposes zero edit controls on review cards
    And CmsReviewsBlock displays the manual source label badge ("Source: Google") and never renders the Verified Booking badge
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 126 mini-spec authored (`Type: UI`, `Risk: Low`)
- [x] **Stage 3 (Red)**: Generate xUnit + bUnit tests via local `qwen2.5-coder:7b` (`num_ctx: 8192`) covering all Gherkin scenarios
- [x] **Stage 4 (Green)**: Implement `CreateManualTestimonialRequest`, `IReviewModerationService.AddManualTestimonialAsync`, `ReviewModerationService`, `POST /api/admin/reviews/manual`, and `VenueAdminReviews.razor` + `.razor.css`
- [x] **Stage 5**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-126.md -SkipVisual` (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6**: Run local Pass-1 multi-family diff reviews (`Review` `qwen3:8b`, `Review2` `gemma4:e4b` at `16384`), mark `Done`, commit, and refresh repo map
