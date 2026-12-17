# Slice 40: Venue Payment Page (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

---

## 1. Scope & Target Files

### In Scope
- Match the `/payment` (`Venue Payment`) page section to the captured reference (`/payment/`) across all three viewports:
  - **mobile (375px)**: Venue Payment section `y=84 h=2117` (page height `3167px`)
  - **tablet (768px)**: Venue Payment section `y=118 h=1950` (page height `2928px`)
  - **desktop (1280px)**: Venue Payment section `y=118 h=1402` (page height `1967px`)
- Add `is-payment` subpage shell framing to `MainLayout` (matching `is-about`, `is-book-a-tour`, and `is-gallery` full-bleed `.venue-main` offset of `118px` desktop/tablet and `84px` at `<=720px`).
- Keep target files compact so local `ui-loop.ps1` calls stay well within the `8192`-token context budget.
- Preserve existing `<StorefrontSeoHead>` (`CanonicalPath="/payment"`, `IncludeEventVenueJsonLd="false"`), graceful error state (`role="alert"`), checkout-ready confirmation (`role="status"`), `EditForm` (`FormName="payment-checkout"`), and all `PaymentUiTests` expectations:
  - Loads deposit policy via `PaymentService.GetPublicPolicyAsync` and venue profile via `StorefrontCatalogService.GetStorefrontSnapshotAsync`
  - Renders formatted deposit amount (e.g., `$500.00`), `non-refundable` terms acknowledgement checkbox, and `Proceed to Payment` submit button
  - Submits `CreateCheckoutRequest` via `PaymentService.CreateCheckoutSessionAsync`

### Out of Scope
- Site header (`SiteHeader`), site footer (`SiteFooter`), Home (`/`), other storefront routes (`/about`, `/book-a-tour`, `/gallery`, `/weddings-events`), admin payment management (`VenueAdminPayments`), and backend services (`IPaymentService`, `IStorefrontCatalogService`) or DTOs.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/payment/` *(maps to Blazor `@page "/payment"`)*
- **Scope blocks**: `2` (desktop; block `3` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Behavior *(preserved interactive bUnit scenario)*

```gherkin
Feature: Public Venue Payment Page
  Scenario: Deposit policy and non-refundable terms render for checkout
    Given a venue payment policy exists with a $500.00 non-refundable deposit due 30 days before the event
    When the user visits /payment
    Then the page renders "$500.00", the "non-refundable" terms checkbox, and the "Proceed to Payment" button
    And submitting valid checkout details invokes PaymentService.CreateCheckoutSessionAsync
```

---

## 4. Subtasks

- [x] **U2**: slice scoped (route `/payment/`, block `2` desktop / `3` mobile & tablet, target files)
- [x] **U3/U4**: `ui-loop.ps1` + T2 escalation brought `/payment/` (`-Scope 2`) from `score=196.1` (`missing=40`) to `score=31.2` (`missing=0`, `regressions=0`, `stylelint` clean; 0 `PaymentPage` divergences across mobile, tablet, and desktop)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS` on Razor/C#/Layout diff; `PaymentPage.razor.css` verified clean via `stylelint` + Gemini audit)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation

## 5. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
