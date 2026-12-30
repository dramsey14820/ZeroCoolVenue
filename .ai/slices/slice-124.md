# Slice 124: Public Reviews CMS Section & Aggregate Display

- **Type**: `UI` *(Shared RCL `CmsReviewsBlock.razor` + `.razor.css` + CMS block integration, verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Status**: `Done`
- **Risk**: `Low` *(public read-only display, CMS preset replacement, no new auth/SQL schema changes; strict honesty & aggregate consistency enforced via automated tests)*
- **Owner / Stage**: Stage 2 (Mini-Spec) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1` build/test/CSS gate) -> Stage 6 (Pass-1 Local Multi-Family `16384` + commit)

---

## 1. Scope & Target Files

### In Scope
- **CMS Block Registration (`ZeroCoolVenue.Shared.UI`)**:
  - Add `CmsBlockTypes.Reviews = "Reviews"` to `CmsModels.cs` (`CmsBlockTypes` + `CmsBlockTypes.All`), `CmsPageEditorModels.cs` (`BlockTypeOptions` + `CmsBlockEditorModel.CreateDefault`), and `CmsBlockRenderer.razor` (`case CmsBlockTypes.Reviews:`).
  - Keep `CmsRenderHelpers.CreateDefaultOasisReviewsBlock()` untouched so Oasis Grand Hall's legacy `/about` page preserves 100% visual parity.
  - Replace the 3 hardcoded placeholder review cards in `CmsPresetPageCatalog.cs` (`Key: "testimonials"`) with a single live `CmsBlockTypes.Reviews` block — ensuring zero starter presets seed fake reviews or fake aggregates.
- **Public Reviews Service & Endpoint (`ZeroCoolVenue.Shared.UI` + `ZeroCoolVenue.Web`)**:
  - `PublicReviewsModels.cs`: `PublicRatingBucketDto`, `PublicReviewsAggregateDto`, `PublicReviewCardDto`, `PublicReviewsPageResponse`, `IPublicReviewsService`.
  - `PublicReviewsService`:
    - Strictly scoped to active resolved tenant (`_tenantContext.TenantId.Value`).
    - When `VenueReviewSettings` is missing or `Enabled == false`: returns `IsEnabled = false, HideWhenEmpty = true, Aggregate = null, Items = []`.
    - Computes `PublicReviewsAggregateDto` strictly over `Status == Approved && Source == VerifiedBooking && Rating.HasValue` — guaranteed consistent with the pageable list (every approved verified review including 1–2★ counts equally; `Manual` testimonials, `Pending`, `Rejected`, and `Withdrawn` reviews are strictly excluded; zero verified reviews returns `Aggregate = null`, never `0.0 ★ (0 reviews)`).
    - Orders all `Approved` display items **featured-then-recent** (`IsFeatured` descending, then `SubmittedAtUtc` descending) with clean pagination (`page`, `pageSize` clamped `1..24`).
  - `PublicReviewsEndpoints.cs`: anonymous `GET /api/storefront/reviews?page=1&pageSize=6` registered in `Program.cs` alongside `IPublicReviewsService`.
- **Localized Public Reviews Chrome (`UiStringModels.cs` + `UiStringDefaults.cs`)**:
  - Add localized public reviews UI chrome keys (`en-US`, `es-US`, `bn`, `ne`; admin-added languages inherit fallback) for verified badge, featured badge, manual source label, aggregate summary, star distribution labels, honest empty state, and pagination buttons.
- **Placeable CMS Component (`CmsReviewsBlock.razor` + `CmsReviewsBlock.razor.css`)**:
  - Pure CSS Grid/Flexbox with `app.css` tokens only (zero inline styles — uses semantic `<progress>` for 5★–1★ distribution bars, zero hard-coded hex/px spacing/radii, zero Bootstrap/Tailwind, `min-height: 44px` touch targets).
  - Hides completely when `!IsEnabled` or (`TotalDisplayedCount == 0 && HideWhenEmpty`); renders honest localized empty state (zero stars/aggregate) when `TotalDisplayedCount == 0 && !HideWhenEmpty`.
  - Displays verified aggregate & 5★–1★ distribution (respecting `ShowAggregateRating` & `ShowRatingDistribution`), featured-then-recent paginated cards with Verified Booking badge (verified only) or small source label (manual only), localized event month & year (`MMMM yyyy`), package/space label, and verbatim `lang`-tagged `<blockquote lang="...">` review text.

### Out of Scope
- Customer photo upload & SkiaSharp EXIF stripping (Slice 125), manual testimonials admin form (Slice 126), `EventVenue` JSON-LD `AggregateRating`/`Review` extension & 12-month retention purge (Slice 127).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewsModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsReviewsBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsReviewsBlock.razor.css`
  - `src/ZeroCoolVenue.Web/Features/Reviews/PublicReviewsService.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/PublicReviewsEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice124PublicReviewsCmsBlockTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsPageEditorModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsBlockRenderer.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsPresetPageCatalog.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/VenueAdminPagesTests.cs`

---

## 2. Design Tokens, Contracts & Security Notes

- **Route(s)**: Dynamic CMS pages (`/{Slug}`, `/{LangPrefix}/{Slug}`) *(verified via `verify-slice.ps1 -SkipVisual` deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Tokens to use (from `wwwroot/css/app.css`)**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--font-heading`, `--font-body`, `--font-script-heading`, `--font-script-body`, `--card-radius`, `--btn-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **Key `data-testid` hooks**:
  - `cms-block-reviews`, `cms-reviews-aggregate`, `cms-reviews-distribution`, `cms-reviews-empty`, `cms-reviews-grid`, `cms-review-card-{id}`, `cms-review-verified-badge`, `cms-review-manual-source`, `cms-reviews-pagination`, `cms-reviews-prev`, `cms-reviews-next`

### Contracts (`ZeroCoolVenue.Shared.UI.Features.Reviews`)
```csharp
public sealed record PublicRatingBucketDto(int Stars, int Count, decimal Percentage);

public sealed record PublicReviewsAggregateDto(
    decimal AverageRating,
    int VerifiedReviewCount,
    IReadOnlyList<PublicRatingBucketDto> Distribution);

public sealed record PublicReviewCardDto(
    Guid Id,
    string Source,
    string? ManualSourceLabel,
    int? Rating,
    string ReviewText,
    string AuthorDisplayName,
    string? AuthorLocale,
    DateOnly? EventDate,
    string? PackageName,
    string? SpaceLabel,
    bool IsFeatured,
    DateTimeOffset SubmittedAtUtc);

public sealed record PublicReviewsPageResponse(
    bool IsEnabled,
    bool HideWhenEmpty,
    bool ShowAggregateRating,
    bool ShowRatingDistribution,
    PublicReviewsAggregateDto? Aggregate,
    IReadOnlyList<PublicReviewCardDto> Items,
    int TotalDisplayedCount,
    int Page,
    int PageSize,
    int TotalPages);

public interface IPublicReviewsService
{
    Task<ReviewResult<PublicReviewsPageResponse>> GetPublicReviewsAsync(
        int page = 1,
        int pageSize = 6,
        CancellationToken cancellationToken = default);
}
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Public Reviews CMS Section & Verified Aggregate Display

  Scenario: Disabled venue returns IsEnabled=false with zero reviews and zero aggregate
    Given Venue A has no VenueReviewSettings or Enabled=false and an Approved verified review
    When PublicReviewsService.GetPublicReviewsAsync is called on Venue A
    Then IsEnabled is false, Aggregate is null, and Items is empty

  Scenario: Aggregate rating, verified count, and 5-to-1 distribution include all approved verified reviews (including 1-star), exclude manual/non-approved reviews, and order featured-then-recent with pagination
    Given enabled Venue A has 1 Approved Featured 4-star verified review, 1 Approved Recent 1-star verified review, 1 Approved 5-star Manual testimonial (Google), 1 Pending 5-star verified review, and 1 Rejected 5-star verified review
    When GetPublicReviewsAsync(page: 1, pageSize: 2) is called
    Then Aggregate.VerifiedReviewCount is 2, Aggregate.AverageRating is 2.5, and Distribution counts sum to 2 (1 at 4-star, 1 at 1-star)
    And TotalDisplayedCount is 3, TotalPages is 2, and Page 1 orders the Featured review first followed by the most recent review

  Scenario: Zero approved verified reviews yields null aggregate (never 0.0 stars) and respects HideWhenEmpty
    Given enabled Venue A has zero approved reviews and HideWhenEmpty=true
    When CmsReviewsBlock renders
    Then the section renders nothing (hidden)
    When HideWhenEmpty=false
    Then CmsReviewsBlock renders an honest localized empty state with zero stars and no 0.0 aggregate

  Scenario: CmsReviewsBlock renders localized Spanish chrome, verbatim lang-tagged review text, verified vs manual badges, and working pagination
    Given ILanguageContext is "es-US" and IPublicReviewsService returns a VerifiedBooking review written in "en-US" and a Manual Google testimonial across 2 pages
    When CmsReviewsBlock renders via CmsBlockRenderer
    Then UI chrome renders in Spanish ("Reserva verificada"), the review blockquote preserves verbatim English text with lang="en-US", the manual card shows the source label without the verified badge, and clicking Next loads page 2

  Scenario: Testimonials CMS preset uses live CmsBlockTypes.Reviews with zero hardcoded fake reviews
    Given CmsPresetPageCatalog.All
    When the "testimonials" preset is inspected
    Then it contains a CmsBlockTypes.Reviews block and zero hardcoded placeholder review cards
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 124 mini-spec authored (`Type: UI`, `Risk: Low`)
- [x] **Stage 3 (Red)**: Generate xUnit + bUnit tests via local `qwen2.5-coder:7b` (`num_ctx: 8192`) covering all Gherkin scenarios
- [x] **Stage 4 (Green)**: Implement `CmsBlockTypes.Reviews`, `PublicReviewsModels`, `PublicReviewsService`, `PublicReviewsEndpoints`, localized UI strings, `CmsReviewsBlock.razor` + `.razor.css`, `CmsPresetPageCatalog` replacement, and `Program.cs` DI
- [x] **Stage 5**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-124.md -SkipVisual` (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6**: Run local Pass-1 multi-family diff reviews (`Review` `qwen3:8b`, `Review2` `gemma4:e4b` at `16384`), mark `Done`, commit, and refresh repo map
