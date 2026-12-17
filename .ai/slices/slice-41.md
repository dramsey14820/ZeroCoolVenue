# Slice 41: Weddings & Events Hero & Availability Calendar (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

---

## 1. Scope & Target Files

### In Scope
- Map reference route `/pricing/` (and `/pricing`) to Blazor route `/weddings-events` in UI config (`routeMap`).
- Add `is-weddings-events` subpage shell framing to MainLayout (matching `is-about`, `is-book-a-tour`, `is-gallery`, and `is-payment`: `display: block; margin-top: 118px; padding: 0;` on desktop/tablet and `margin-top: 84px;` at `<=720px`).
- Extract PricingHero component from WeddingsEvents during U2 prep so local `ui-loop.ps1` target files stay comfortably within the `8192`-token context budget.
- Match Band 1 (`Weddings & Events` hero + `Find Your Date.` availability calendar panel) on `/pricing/` (`/weddings-events`) across all three viewports:
  - **mobile (375px)**: hero section `y=84 h=1586` (block `3`)
  - **tablet (768px)**: hero section `y=118 h=1436` (block `3`)
  - **desktop (1280px)**: hero section `y=118 h=765` (block `2`)
- Preserve all DOM IDs and hooks consumed by the weddings availability script:
  - `#pricing-availability-checker`, `#pricing-calendar-year-trigger`, `#pricing-calendar-year-menu`, `#pricing-calendar-month-trigger`, `#pricing-calendar-month-menu`, `#pricing-calendar-grid`, `#pricing-availability-results`, `#pricing-check-availability`
  - `#pricing-availability-response`, `#pricing-availability-available`, `#pricing-availability-unavailable`, `#nearby-date-options`, `#availability-find-another`, `#available-book-tour`, `#available-reserve-date`, `#available-inquire-date`, `#availability-tour-anyway`, `#availability-inquire-anyway`
- Preserve all `StorefrontPagesTests` expectations on `WeddingsEvents`.

### Out of Scope
- Bands 2–6 of `/weddings-events` (Getting Ready suites, Event Spaces showcase, Packages grid, Booking Terms, Next Step CTA — planned as `slice-42` through `slice-45`).
- Site header (`SiteHeader`), site footer (`SiteFooter`), weddings availability script behavior, and backend services (`IStorefrontCatalogService`, `IPipelineService`) or DTOs.

### Target Files
> The local `ui-loop.ps1` may write ONLY these files (kept compact for the `8192`-token budget; MainLayout, UI config, and PricingHero extraction are completed in U2 prep).
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/PricingHero.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/PricingHero.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/pricing/` *(mapped to Blazor `@page "/weddings-events"` via `ui.config.json` `routeMap`)*
- **Scope blocks**: `2` (desktop; block `3` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Behavior *(preserved interactive bUnit scenario)*

```gherkin
Feature: Weddings & Events Hero and Availability Calendar
  Scenario: Hero stats and Find Your Date calendar render from storefront snapshot
    Given a storefront snapshot with venue spaces and event packages
    When the user visits /weddings-events
    Then the page renders the package count, guest range stat, pricing stat, and Find Your Date calendar controls
    And the DOM hooks for weddings-availability.js remain intact
```

---

## 4. Subtasks

- [x] **U2**: slice scoped, `routeMap` + `MainLayout` (`is-weddings-events`) updated, and `PricingHero` extracted from `WeddingsEvents`
- [x] **U3/U4**: `ui-loop.ps1` + T2 escalation brought `/pricing/` (`-Scope 2`) from `score=433.5` to `score=40.2` (`missing=0`, `regressions=0`, `stylelint` clean; remaining 18 lines are out-of-scope `<header>`, live calendar Dec 6 vs Dec 9 date drift, and 4–5px subpixel text width)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS` on Razor/Layout/Config diff; `PricingHero.razor.css` verified clean via `stylelint` + visual gate)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation

## 5. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
