# Slice 51: Customer Self-Service Portal `/portal` UI Polish (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: Standard UI pipeline (non-reference authenticated customer route — no Oasis Grand Hall reference capture). Stage 5 gate = `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-51.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, and deterministic CSS checks ZC1001–ZC1005).
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (bUnit) -> Stage 4 Green (`.razor` + `.razor.css`) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (Pass-1 local diff review + repo-map refresh)

---

## 1. Scope & Target Files

### In Scope
- **Customer Portal (`CustomerPortal.razor` & `CustomerPortal.razor.css`)**:
  - Add `<PageTitle>` reflecting the venue name (`Customer Portal | <VenueName>`).
  - Upgrade `.customer-portal` and `.portal-hero` to match the Oasis Grand Hall editorial visual language using `app.css` tokens (`--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--container-max`, `--card-radius`, `--btn-radius`, `--space-*`, `--transition-smooth`).
  - Add a compact editorial summary strip inside `.portal-hero` showing counts for Tours, Reservations, Requests, and Payments when `_overview` is loaded.
  - Replace legacy `.btn-primary` and `.btn-secondary` with `.btn-luxury`, `.btn-luxury--gold` (for `Pay Remaining Balance`), and `.btn-luxury--outline` (for `Book Another Tour` and `Check Dates`).
  - Replace legacy `.btn-danger` with an editorial `.btn-portal-danger` styled with `--brand-error`, `--btn-radius`, `min-height: 44px`, and accessible `:focus-visible` outline.
  - Remove all hard-coded hex colors (`#ffffff`, `#fafafa`, `#e5e7eb`, `#dcfce7`, `#fef3c7`, `#fee2e2`, `#dc2626`, `#ecfdf5`, `#fef2f2`, `#1b365d`, `#c5a059`, etc.) and hard-coded `px` padding/margin/gap; derive status badge tints, banner tints, card surfaces, and borders with `color-mix()` against `app.css` tokens.
  - Upgrade reservation financial details into a clean structured summary grid (`Total`, `Paid`, `Remaining`, and optional `Due` date).
  - Preserve all existing `ICustomerPortalService` interactions (`GetOverviewAsync`, `CancelTourAsync`, `InitiateReservationPaymentAsync`), `@formname` values, `<AntiforgeryToken />`, `role="status"` / `role="alert"` banners, empty states, notice-window messaging, and `[Authorize(Policy = AppPolicies.RequireVenueCustomer)]`.
- **bUnit Coverage (`CustomerPortalUiTests.cs`)**:
  - Keep existing test verifying overview rendering of requests, tours, reservations, and payments.
  - Add bUnit tests verifying:
    - Editorial hero summary metrics, `.btn-luxury` CTAs (`/book-a-tour`, `/availability`, and `Pay Remaining Balance` button), and `Cancel Tour` button.
    - Empty states across all four panels when collections are empty.
    - Error alert (`role="alert"`) when `GetOverviewAsync` fails.
    - Tour cancellation notice-window message when `CanCancel` is `false` for a confirmed tour.

### Out of Scope
- Any backend, `ICustomerPortalService`, DTO, endpoint, database, or authorization-policy changes.
- Changes to `MainLayout.razor`, `SiteHeader.razor`, `SiteFooter.razor`, or `wwwroot/css/app.css`.
- Admin portals (`/admin/*`, `/superadmin/*`).
- Playwright visual diffing against `oasisgrandhall.com` (`/portal` is not a reference route).

### Target Files
> Edit or create ONLY these files:
- `src/ZeroCoolVenue.Shared.UI/Features/Portal/CustomerPortal.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Portal/CustomerPortal.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/Portal/CustomerPortalUiTests.cs`

---

## 2. Design Tokens & CSS Gate Rules

- **Non-Reference Route**: `/portal` *(no reference capture; run `verify-slice.ps1 -SkipVisual`)*
- **Allowed `app.css` Tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`
  - Typography: `--font-heading`, `--font-body`
  - Layout & Radii: `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared button utilities from `app.css`: `.btn-luxury`, `.btn-luxury--gold`, `.btn-luxury--outline`
- **Deterministic CSS Gate Requirements**:
  - **ZC1001**: No inline `style="..."` attributes in `.razor` files.
  - **ZC1002**: No hard-coded hex colors (`#...`) in `.razor.css` files; use `var(--...)` or `color-mix(in srgb, var(--...) X%, transparent)`.
  - **ZC1003**: No hard-coded `px` values for `padding`, `margin`, or `gap`; use `var(--space-*)` or `rem`.
  - **ZC1004**: Every `var(--...)` must be defined in `wwwroot/css/app.css`.
  - **ZC1005**: No Bootstrap or Tailwind utility class names.
  - **Touch Targets & A11y**: All interactive controls `min-height: 44px`; visible `:focus-visible` outlines; `role="alert"` on error messages and `role="status"` on confirmations.

---

## 3. Behavior (Gherkin for bUnit)

```gherkin
Feature: Customer Self-Service Portal UI polish and accessibility

  Scenario: Portal renders editorial hero, summary metrics, and luxury CTAs
    Given ICustomerPortalService returns an overview with tours, reservations, requests, and payments
    When CustomerPortal renders
    Then the hero displays the customer name, venue name, and summary counts
    And panel links use ".btn-luxury.btn-luxury--outline" for "/book-a-tour" and "/availability"
    And the balance payment button uses ".btn-luxury.btn-luxury--gold"
    And the tour cancellation button uses ".btn-portal-danger"

  Scenario: Portal renders empty states when customer has no records yet
    Given ICustomerPortalService returns an overview with empty collections
    When CustomerPortal renders
    Then each of the four panels displays its empty-state guidance

  Scenario: Portal renders error alert when overview fails to load
    Given ICustomerPortalService fails to load the overview
    When CustomerPortal renders
    Then an alert banner with role="alert" displays the error message

  Scenario: Portal renders notice-window guidance when confirmed tour cannot be cancelled
    Given a confirmed tour has CanCancel set to false
    When CustomerPortal renders
    Then the notice-window message is shown instead of the Cancel Tour button
```

---

## 4. Subtasks

- [x] **Stage 2 (Spec)**: Scope `/portal`, target files, `app.css` tokens, CSS gate constraints, and Gherkin scenarios
- [x] **Stage 3 (Red)**: Add failing bUnit tests in `CustomerPortalUiTests.cs`
- [x] **Stage 4 (Green)**: Polish `CustomerPortal.razor` and `CustomerPortal.razor.css`
- [x] **Stage 5 (Verify & Repair)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-51.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, ZC1001–ZC1005: 100% green)
- [x] **Stage 6 (Review & Commit)**: Run Pass-1 local diff review (`qwen3:8b` `16384`: 0 High findings), mark `Done`, commit, and refresh `.ai/repo-map.md`
