# Slice 119: Venue Review Settings Admin UI (Shared RCL)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Owner / Stage**: Stage 2 -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1` build/test/CSS gate) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384`)

---

## 1. Scope & Target Files

### In Scope
- Shared RCL admin page `VenueAdminReviewSettings.razor` at `/admin/reviews/settings` guarded by `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, working in both Blazor Server web admin and MAUI/Android WebView.
- Isolated mobile-first stylesheet `VenueAdminReviewSettings.razor.css` using pure CSS Grid/Flexbox and `app.css` tokens only (zero inline styles, zero hard-coded hex colors, zero hard-coded `px` spacing/radii, zero Bootstrap/Tailwind classes, `min-height: 44px` touch targets).
- Wire `IReviewSettingsService` (`GetSettingsAsync` and `UpdateSettingsAsync`) with loading error banner, success status banner (`role="status"`), and validation/server error alert (`role="alert"`).
- Plain honesty & legal policy notice (`data-testid="reviews-honesty-notice"`, `role="note"`) stating: no review gating, customer words are never edited, all approved verified reviews (1-5 stars) display and count equally, manual testimonials are excluded from aggregates/markup by default, search engines do not guarantee star rich results, and the software does not certify legal compliance (attorney review recommended before launch).
- Display configurable policy bounds and retention metadata (`RetentionMonths`, delay/expiry min/max ranges) without exposing any rating-threshold or review-gating controls.
- Conditional `Reviews` navigation link in `VenueAdminNav.razor` (rendered when `IReviewSettingsService` is registered in DI so existing 13-link nav tests stay green) and `@using ZeroCoolVenue.Shared.UI.Features.Reviews` in `_Imports.razor`.
- bUnit tests in `Slice119ReviewSettingsUiTests.cs` covering all scenarios below.

### Out of Scope
- Review moderation queue (`/admin/reviews`), scheduler, public review form, emails, photos, manual testimonials, and JSON-LD (Slices 120-127).
- Changes to `IReviewSettingsService`, backend endpoints, entities, or `app.css`.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviewSettings.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviewSettings.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice119ReviewSettingsUiTests.cs`

---

## 2. Design Tokens & UI Contract

- **Route(s)**: `/admin/reviews/settings` *(authenticated venue admin route; no public Oasis reference counterpart — verified via `verify-slice.ps1` deterministic CSS checks `ZC1001`-`ZC1005` + bUnit)*
- **Tokens to use (from `wwwroot/css/app.css`)**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--card-radius`, `--btn-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **Key `data-testid` hooks**:
  - `venue-admin-reviews-settings-hero` (header)
  - `reviews-status-badge` (shows `Disabled (Default)` or `Enabled`)
  - `reviews-honesty-notice` (honesty & legal disclaimer note)
  - `reviews-settings-form` (settings `EditForm`)
  - `reviews-save-btn` (submit button)
  - `reviews-status-banner` (`role="status"` success message)
  - `reviews-error-banner` (`role="alert"` error message)
  - `reviews-nav-link` (nav link to `/admin/reviews/settings` in `VenueAdminNav`)

---

## 3. Behavior (Gherkin -> bUnit Tests)

```gherkin
Feature: Venue Review Settings Admin UI

  Scenario: Disabled default settings load with policy bounds, nav link, and honesty notice
    Given IReviewSettingsService returns default disabled VenueReviewSettingsResponse (Enabled=false, RequestDelayDays=2, ReminderEnabled=true, ReminderDelayDays=7, TokenExpiryDays=30, AutoPublish=false, PhotosAllowed=false, HideWhenEmpty=true, ShowAggregateRating=true, ShowRatingDistribution=true, RetentionMonths=12)
    When VenueAdminReviewSettings renders
    Then the status badge shows Disabled
    And the form inputs reflect all default values
    And VenueAdminNav renders the link to /admin/reviews/settings
    And the honesty notice states no review gating, no editing customer words, no guaranteed search stars, and not legal advice
    And no minimum-rating threshold or review-gating control is rendered

  Scenario: Saving valid updated settings calls UpdateSettingsAsync and updates status banner
    Given IReviewSettingsService returns default settings and UpdateSettingsAsync succeeds with Enabled=true and RequestDelayDays=3
    When the venue admin checks Enabled, changes RequestDelayDays to 3, and submits the form
    Then UpdateSettingsAsync is called once with Enabled=true and RequestDelayDays=3
    And the status badge updates to Enabled
    And a success banner with role status is displayed

  Scenario: Service error on save shows error alert and preserves user inputs
    Given IReviewSettingsService.UpdateSettingsAsync returns a 400 ReviewResult failure ("ReminderDelayDays must be greater than RequestDelayDays.")
    When the venue admin submits invalid timing values
    Then an error banner with role alert displays the server error message
    And the form retains the submitted values without crashing

  Scenario: Service failure on initial load displays error alert without throwing
    Given IReviewSettingsService.GetSettingsAsync returns a 403 ReviewResult failure ("You do not have permission to manage review settings.")
    When VenueAdminReviewSettings renders
    Then an error banner with role alert displays the error message
    And the settings form is not rendered
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice 119 UI mini-spec created (`Type: UI`, `Risk: Low`)
- [x] **Stage 3 (Red)**: bUnit tests generated via local `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implemented `VenueAdminReviewSettings.razor`, `VenueAdminReviewSettings.razor.css`, `VenueAdminNav.razor`, and `_Imports.razor`
- [x] **Stage 5**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-119.md -SkipVisual` green (build, full test suite, CSS checks `ZC1001`-`ZC1005`)
- [x] **Stage 6**: Pass-1 local diff reviews (`Review` `qwen3:8b`, `Review2` `gemma4:e4b` at `16384`) + commit + `update-repo-map.ps1`
