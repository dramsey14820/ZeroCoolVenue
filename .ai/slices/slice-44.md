# Slice 44: Packages Grid, Booking Terms, and Next Step CTA on /pricing/ (UI)

- **Type**: `UI`
- **Status**: `Complete`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

---

## 1. Scope & Target Files

### In Scope
- Extract PricingPackagesAndTerms component from WeddingsEvents during U2 prep so local ui-loop target files stay comfortably within the 8192-token context budget.
- Match Bands 4–6 on /pricing/ (/weddings-events) across all three viewports:
  - **mobile (375px)**: Packages `y=5834 h=1856` (block `6`), Booking Terms `y=7690 h=1032` (block `7`), Next Step CTA `y=8722 h=441` (block `8`)
  - **tablet (768px)**: Packages `y=5374 h=1132` (block `6`), Booking Terms `y=6507 h=799` (block `7`), Next Step CTA `y=7306 h=377` (block `8`)
  - **desktop (1280px)**: Packages `y=4828 h=772` (block `5`), Booking Terms `y=5600 h=510` (block `6`), Next Step CTA `y=6110 h=319` (block `7`)
- Preserve dynamic package rendering from `IReadOnlyList<EventPackageResponse>` (`GuestTierLabel`, `Name`, `PriceCents`, `PriceDisplay`, `Summary`, `Features`), call-for-pricing note, dynamic deposit/balance terms (`DepositAmountCents`, `DepositNonRefundable`, `BalanceDueDaysBeforeEvent`), `/book-a-tour` CTA link, and all StorefrontPagesTests expectations on WeddingsEvents.

### Out of Scope
- Bands 1–3 (PricingHero, GettingReadySuites, EventSpacesShowcase) of /weddings-events.
- Site header, site footer, MainLayout, weddings availability script, and backend services or DTOs.

### Target Files
> The local ui-loop may write ONLY these files (kept compact for the 8192-token budget; PricingPackagesAndTerms extraction is completed in U2 prep).
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/PricingPackagesAndTerms.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/PricingPackagesAndTerms.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/pricing/` *(mapped to Blazor `@page "/weddings-events"` via ui.config.json routeMap)*
- **Scope blocks**: `5,6,7` (desktop; blocks `6,7,8` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from ui.config.json)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Behavior *(preserved storefront rendering)*

```gherkin
Feature: Packages, Booking Terms, and Next Step CTA
  Scenario: Packages and booking terms render from storefront snapshot
    Given a storefront snapshot with event packages and venue deposit policy
    When the user visits /weddings-events
    Then the Packages grid renders each package card with tier label, name, optional price badge, summary, features, and call-for-pricing note
    And Booking Terms renders the two step cards with the tenant deposit and balance timeline
    And Next Step CTA renders the Book a Tour link to /book-a-tour
```

---

## 4. Subtasks

- [x] **U2**: slice scoped and PricingPackagesAndTerms extracted from WeddingsEvents
- [x] **U3/U4**: `.\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-44.md -Routes /pricing/ -Scope "5,6,7"` escalated once to T2 -> score `465.1 -> 83.5` (`divergences: 100 -> 15`, `missing: 9 -> 5` with 0 missing in Bands 4–6; exact desktop heights `772px` / `510px` / `319px`, tablet `1132px` / `796px` / `377px`, mobile `1852px` / `1029px` / `442px`)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `run-stage.ps1 -Stage Review` -> `PASS` (`qwen3.5:9b`)
- [x] **Lessons**: lessons.md updated after T2 escalation

## 5. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
