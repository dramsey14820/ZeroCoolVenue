# Slice 127: Genuine JSON-LD Markup, Accessibility Polish & 12-Month Retention Purge (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `IReviewRetentionService`, cross-tenant retention purge with physical photo blob deletion, and `StorefrontSeoHead` JSON-LD extension)*
- **Requirements Source**: `.ai/requirements-post-event-reviews.md` (Section 1, 2.7, 3.9, 4)
- **Visual Reference**: No Oasis reference counterpart for dynamic Reviews JSON-LD, admin settings/moderation queue, or public review form; existing Oasis `/about` page parity preserved untouched. Verified via `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-127.md -SkipVisual` (`dotnet build -warnaserror`, full `dotnet test`, CSS checks `ZC1001`–`ZC1005`).

---

## 1. Scope & Target Files

### In Scope
1. **Genuine `EventVenue` JSON-LD Structured Data (`StorefrontSeoHead.razor` + `CmsPageView.razor`)**:
   - Extend `StorefrontSeoHead.razor` with an optional `[Parameter] public PublicReviewsPageResponse? ReviewsStructuredData { get; set; }`.
   - Emit `schema.org` `aggregateRating` and visible approved `Review` entries inside the existing `EventVenue` JSON-LD **only** when:
     - `ReviewsStructuredData` is provided (meaning a `CmsBlockTypes.Reviews` block is rendered on the page), AND
     - `ReviewsStructuredData.IsEnabled` is `true`, AND
     - `ReviewsStructuredData.Aggregate is { VerifiedReviewCount: > 0 }`.
   - When `ReviewsStructuredData.ShowAggregateRating` is `true`, emit `aggregateRating` (`@type: "AggregateRating"`, `ratingValue`, `reviewCount`, `bestRating: 5`, `worstRating: 1`) matching the visible verified aggregate **exactly**.
   - Emit `review` array containing **only** visible approved `ReviewSources.VerifiedBooking` items on that page with valid `1..5` ratings (`@type: "Review"`, `author: { "@type": "Person", "name": ... }`, `reviewRating: { "@type": "Rating", "ratingValue": ..., "bestRating": 5, "worstRating": 1 }`, `reviewBody`, `datePublished` in `yyyy-MM-dd`). Strictly exclude `ReviewSources.Manual` testimonials from both `aggregateRating` and `review`.
   - When venue reviews are disabled, no Reviews block is rendered on the page, or `VerifiedReviewCount == 0` (even if approved manual testimonials exist), emit **no** `aggregateRating` and **no** `review` property (never emit `0.0` or `0` counts).
   - Keep `SafeJsonOptions` (`JavaScriptEncoder.Default`) so customer review text and author names are XSS-safe (`</script>` escaped).
   - Update `CmsPageView.razor` to inspect `_page.Blocks` for `CmsBlockTypes.Reviews`; only when present (and `IPublicReviewsService` is registered), fetch page 1 (`pageSize: 6`) and pass `ReviewsStructuredData` and `IncludeEventVenueJsonLd="@(IncludeEventVenueJsonLd || HasVerifiedReviewsStructuredData)"` to `StorefrontSeoHead`. Pages without a `Reviews` block (including Oasis `/about`) remain 100% unchanged.
   - Add explicit plain-language comments in `StorefrontSeoHead.razor` AND a visible caveat in `VenueAdminReviewSettings.razor` (`Public Site Display` fieldset, `data-testid="reviews-jsonld-caveat"`) stating that search engines treat self-hosted business reviews as self-serving and do not guarantee star rich results.

2. **12-Month Retention Purge (`IReviewRetentionService`, `ReviewRetentionService`, `ReviewSchedulerBackgroundService`, `Program.cs`)**:
   - Create `IReviewRetentionService` and `ReviewRetentionPurgeOptions` / `ReviewRetentionPurgeResult` in `ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewRetentionModels.cs`.
   - Implement `ReviewRetentionService` in `ZeroCoolVenue.Web/Features/Reviews/ReviewRetentionService.cs` using `IDbContextFactory<AppDbContext>`, `IReviewPhotoStorageService`, `IOptions<ReviewPolicyOptions>`, and `TimeProvider`:
     - Compute `cutoffUtc = _timeProvider.GetUtcNow().AddMonths(-Math.Max(1, _policyOptions.RetentionMonths))` (default 12 months).
     - Query across all tenants (`IgnoreQueryFilters()`) grouped by `TenantId`.
     - **Purge expired/unsubmitted `ReviewRequest` rows** older than `cutoffUtc` (`SubmittedAtUtc == null`, `Status != ReviewRequestStatuses.Submitted`, not referenced by any `Review.ReviewRequestId`, where `(ExpiresAtUtc ?? UpdatedAtUtc) < cutoffUtc`).
     - **Purge `Rejected` `Review` rows** older than `cutoffUtc` (`Status == ReviewStatuses.Rejected` and `(ModeratedAtUtc ?? UpdatedAtUtc) < cutoffUtc`), physically deleting every associated `ReviewPhoto` full + thumbnail blob via `IReviewPhotoStorageService.DeletePhotoBlobsAsync(tenant, blobs, cancellationToken)` and removing DB rows.
     - **Strictly retain**: all `Approved` reviews of any age, all `Pending` reviews, all `Withdrawn` reviews, all `< RetentionMonths` requests/rejected reviews, and **all `ReviewOptOut` records indefinitely**.
     - Write one `ReviewAuditEntry` per affected tenant (`Action = ReviewAuditActions.RetentionPurged`, `ActorRole = "System"`, counts + `cutoffUtc` in `MetadataJson`).
     - Support `DryRun: true` (returns exact counts without deleting rows, blobs, or writing audit entries).
   - Register `IReviewRetentionService` as Scoped in `Program.cs` and invoke `PurgeExpiredRecordsAsync(new ReviewRetentionPurgeOptions(DryRun: false), cancellationToken)` inside `ReviewSchedulerBackgroundService.RunSweepSafelyAsync`.

3. **Accessibility Polish Pass (Review Components & Scoped CSS)**:
   - `PublicReviewForm.razor` + `.razor.css`: `aria-required`, `aria-invalid`, `aria-describedby` linking inputs to error banner & character counter, `aria-live="polite"` on status/counter regions, visible `:focus-visible` keyboard outlines (`var(--brand-accent)`) on photo picker, remove buttons, choices, and consent box.
   - `PublicReviewOptOut.razor`: `aria-live="polite"` on status containers and `role="alert"` on invalid token state.
   - `CmsReviewsBlock.razor` + `.razor.css`: accessible `aria-label` on each rating distribution `<progress>`, `aria-live="polite"` on page indicator, visible `:focus-visible` keyboard outlines on photo links and pagination buttons.
   - `VenueAdminReviews.razor` + `.razor.css`: `aria-pressed` on status & source filter buttons, `aria-controls` on manual testimonial toggle, `aria-live="polite"` on status banner, `aria-describedby`/`aria-invalid` on manual form fields when error present, visible `:focus-visible` keyboard outlines on interactive controls.
   - `VenueAdminReviewSettings.razor`: `aria-describedby` linking numeric fields to their hint text, `aria-live="polite"` on status banner, and plain JSON-LD self-serving-review caveat (`data-testid="reviews-jsonld-caveat"`).

### Out of Scope
- Modifying Oasis `/about` legacy editorial reviews block (`CmsRenderHelpers.CreateDefaultOasisReviewsBlock()`).
- Adding vendor reviews UI/aggregates or third-party review syndication.
- Allowing manual testimonials into `AggregateRating` or JSON-LD `review` entries.
- Deleting `Approved` reviews or `ReviewOptOut` records during retention purge.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewRetentionModels.cs`
- `src/ZeroCoolVenue.Web/Features/Reviews/ReviewRetentionService.cs`
- `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSchedulerBackgroundService.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/StorefrontSeoHead.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsPageView.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviewSettings.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewForm.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewForm.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewOptOut.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsReviewsBlock.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsReviewsBlock.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviews.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviews.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice127JsonLdAccessibilityAndRetentionTests.cs`

---

## 2. Contracts & Data Flow

```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public sealed record ReviewRetentionPurgeOptions(bool DryRun = false);

public sealed record ReviewRetentionPurgeResult(
    bool DryRun,
    DateTimeOffset CutoffUtc,
    int RetentionMonths,
    int TenantsAffected,
    int PurgedRequestCount,
    int PurgedRejectedReviewCount,
    int DeletedPhotoBlobCount);

public interface IReviewRetentionService
{
    Task<ReviewRetentionPurgeResult> PurgeExpiredRecordsAsync(
        ReviewRetentionPurgeOptions? options = null,
        CancellationToken cancellationToken = default);
}
```

---

## 3. Gherkin Acceptance Criteria

```gherkin
Feature: Genuine JSON-LD Markup, Accessibility Polish & 12-Month Retention Purge

  Scenario: Emit EventVenue AggregateRating and verified Review JSON-LD matching visible verified aggregate
    Given a venue has reviews enabled with 2 approved verified-booking reviews (5 stars and 3 stars) and 1 approved manual testimonial (5 stars)
    When a page displaying the Reviews block renders StorefrontSeoHead with the public reviews data
    Then the EventVenue JSON-LD script contains aggregateRating with ratingValue 4 and reviewCount 2
    And the review array contains only the 2 verified-booking reviews and strictly excludes the manual testimonial
    And customer review text is XSS-safely encoded without raw closing script tags

  Scenario: Omit AggregateRating and Review JSON-LD when zero approved verified reviews exist or reviews are disabled
    Given a venue has reviews enabled with zero approved verified-booking reviews and 2 approved manual testimonials
    When StorefrontSeoHead renders for a page with EventVenue JSON-LD
    Then the EventVenue JSON-LD contains neither aggregateRating nor review properties
    And when a CMS page has no Reviews block no reviews structured data is attached

  Scenario: Admin review settings clearly disclose self-serving review JSON-LD caveat
    Given a venue admin opens the Post-Event Review Settings page
    When the page renders the Public Site Display section
    Then it displays a plain notice stating that search engines treat self-hosted business reviews as self-serving and do not guarantee star rich results

  Scenario: 12-month retention purge deletes expired unsubmitted requests and old rejected reviews with their photo blobs while preserving approved reviews and opt-outs
    Given a tenant has an expired unsubmitted ReviewRequest older than 12 months, a recent unsubmitted ReviewRequest under 12 months, a Rejected Review older than 12 months with a stored ReviewPhoto, a recent Rejected Review under 12 months, an Approved Review older than 18 months, and a ReviewOptOut older than 24 months
    When IReviewRetentionService.PurgeExpiredRecordsAsync runs
    Then the expired unsubmitted ReviewRequest older than 12 months is deleted
    And the old Rejected Review and its ReviewPhoto DB row are deleted and IReviewPhotoStorageService.DeletePhotoBlobsAsync is invoked with its blob keys
    And the recent ReviewRequest, recent Rejected Review, 18-month-old Approved Review, and 24-month-old ReviewOptOut remain intact
    And a ReviewAuditEntry with action RetentionPurged and ActorRole System is recorded for the tenant

  Scenario: Retention purge dry-run reports eligible counts without deleting data or writing audit entries
    Given a tenant has purge-eligible expired requests and rejected reviews older than 12 months
    When IReviewRetentionService.PurgeExpiredRecordsAsync runs with DryRun true
    Then the result reports the exact eligible counts
    And zero database rows, zero photo blobs, and zero RetentionPurged audit entries are written or deleted

  Scenario: Public review form, public reviews block, and admin queue expose accessible ARIA attributes
    Given the public review form, CMS reviews block, and moderation queue are rendered
    Then required inputs expose aria-required and update aria-invalid and aria-describedby on validation failure
    And rating distribution progress bars expose descriptive aria-label attributes and filter toggle buttons expose aria-pressed states
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice mini-spec authored (`.ai/slices/slice-127.md`)
- [x] **Stage 3 (Red)**: Generate failing xUnit/bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`) in `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice127JsonLdAccessibilityAndRetentionTests.cs`
- [x] **Stage 4 (Green)**: Implement retention service, background sweep hook, `StorefrontSeoHead` + `CmsPageView` JSON-LD, admin settings caveat, and accessibility polish
- [x] **Stage 5 (Verify)**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-127.md -SkipVisual` green (build `-warnaserror`, full `dotnet test`, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6 (Pass-1 Review)**: Local Ollama `Review` (`qwen3:8b`, `16384`) + `Review2` (`gemma4:e4b` / fallback) with 0 High findings
- [x] **Post-Commit**: Mark `Status: Done`, commit on `main`, and refresh `.ai/repo-map.md` + `.ai/index.json`
