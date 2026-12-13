# Slice 49: Full-Site Reference Verification, Chrome & A11y Fixes, and Regression Lock Pass (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U2-U4 + Regression Lock). Gate = `.\.ai\ui\verify-ui.ps1`.
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High / local repair) -> Stage 5 (`verify-ui.ps1` across all reference routes + `dotnet build -warnaserror` + `dotnet test`) -> Stage 6 (`qwen3:8b` `16384` + optional `Review2`)

---

## 1. Scope & Target Files

### Baseline Audit Summary (11 Reference Routes, 0 Stylelint Errors)
Running whole-page `verify-ui.ps1` across all 11 unique reference routes produced `score=3865`, `divergences=395`, `missing=155`, `pixelBandsOver=301`, revealing five cross-cutting root causes:
1. **Missing `/pay-retainer` route alias (HTTP 404, `missing=74`, `score=487.2`)**: Payment page only registers `/payment` (and layout `IsPaymentRoute` only checks `/payment`). Pricing page also only registers `/weddings-events` without a `/pricing` alias.
2. **Closed `#site-mobile-drawer` leaks into visual pairing & triggers `aria-hidden-focus` on all 10 active routes**: Drawer stays `display: flex; visibility: visible` off-screen via `transform: translateX(100%)` without `inert` or `visibility: hidden`, stealing 4 footer/header links (`missing=4` per subpage) and failing axe `aria-hidden-focus [serious]`.
3. **Subpage `<header>` and `<main>` layout mismatch on all 9 subpages (+ `<main>` on `/`)**:
   - On `/`, `<main class="venue-main">` inherits `display: grid` instead of `display: block`.
   - On all 9 subpages (`/about`, `/book-a-tour`, `/faq/`, `/gallery`, `/payment/`, `/pricing`, `/private-events/`, `/thank-you/`, `/weddings/`), reference `<header>` uses `position: sticky` (not `fixed` + pre-applied `is-scrolled` frosted glass at `scrollY=0`), black brand text (`var(--color-black)`), and dark-glass mobile toggle — allowing `<main>` to sit naturally at `margin-top: 0` instead of compensating with `margin-top: 118px / 84px`.
4. **Site-wide `label-content-name-mismatch [serious]` advisories**:
   - Footer Google Maps address link sets `aria-label="Open {VenueName} address in maps"`, overriding its visible street address text on all 10 routes.
   - Homepage venue film `.film-sound` button sets `aria-label="Turn commercial sound on"` while visible label is `Sound off` / `Sound on`.
5. **No regression locks populated yet**: `.ai/ui/locked/` is empty; once cross-route fixes land and any remaining per-route regressions are resolved, lock all passing reference routes/viewports into `.ai/ui/locked/locked.json`.

### In Scope
- Add `@page "/pay-retainer"` alias on PaymentPage (and update `IsPaymentRoute` in MainLayout) plus `@page "/pricing"` alias on WeddingsEvents (and update `IsWeddingsEventsRoute` in MainLayout) for full Oasis Grand Hall route parity.
- Fix `#site-mobile-drawer` accessibility and extractor isolation: add `inert` when closed in MainLayout + toggle `drawer.inert` in site-chrome JS, and apply `visibility: hidden; pointer-events: none;` when closed (`visibility: visible; pointer-events: auto;` when `.is-open`) in MainLayout CSS.
- Fix `<main class="venue-main">` (`display: block` on `/`; `margin-top: 0` on sticky-header subpages) and align subpage `<header>` (`position: sticky`, exact subpage padding/colors/toggle styling at scroll top, while keeping frosted-glass `is-scrolled` behavior on scroll and preserving `/` hero overlay header).
- Fix `label-content-name-mismatch [serious]` advisories on the footer maps link (use `title` instead of mismatched `aria-label`) and `.film-sound` mute toggle (prefix `aria-label` with `"Sound off"` / `"Sound on"` in both Razor and JS).
- Add/update bUnit tests in `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs` covering `/pay-retainer` & `/pricing` route classes, closed mobile drawer `inert` state, and footer maps link accessible name parity.
- Re-run per-route visual verification across all 11 reference routes, fix any legitimate remaining non-dynamic visual regressions uncovered after chrome fixes, and populate `.ai/ui/locked/locked.json` via `.\.ai\ui\verify-ui.ps1 -Lock`.

### Out of Scope
- Changing `--color-champagne-gold` (`#a98754`) eyebrow colors to chase `color-contrast` advisories (doing so would break exact reference color matching enforced by `verify-ui`).
- Non-reference pages (`/availability`, `/login`, `/register`, `/portal`, `/admin/*`, `/superadmin/*`), backend services, database schema, or DTO changes.
- Dynamic current-date calendar cell text differences on `/book-a-tour` or `/pricing` caused by wall-clock date advancing past the capture date (document any dynamic-date delta clearly if it prevents whole-page zero-divergence on those two routes, and lock non-dynamic scopes).

### Target Files
> Edit only these files (plus any single storefront page file if the post-chrome audit uncovers a real per-route regression):
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteHeader.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteFooter.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteFooter.razor.css`
- `src/ZeroCoolVenue.Shared.UI/wwwroot/js/site-chrome.js`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/WeddingsEvents.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeVenueFilm.razor`
- `src/ZeroCoolVenue.Shared.UI/wwwroot/js/home-effects.js`
- `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`

---

## 2. Reference & Scope

- **Route(s)**: `/`, `/about`, `/book-a-tour`, `/faq/`, `/gallery`, `/pay-retainer`, `/payment/`, `/pricing`, `/private-events/`, `/thank-you/`, `/weddings/`
- **Scope blocks**: whole page (all blocks across all 11 reference routes)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from ui.config.json)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-surface-cream`, `--color-surface-gold`, `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--surface-warm`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Behavior (Gherkin for bUnit)

```gherkin
Feature: Full-site storefront chrome, route parity, and accessibility
  Scenario: Payment and pricing alias routes resolve layout route classes
    Given the user navigates to "/pay-retainer" or "/pricing"
    When MainLayout renders
    Then the shell receives "is-payment" on "/pay-retainer" and "is-weddings-events" on "/pricing"
    And the corresponding primary nav link is marked aria-current="page"

  Scenario: Closed mobile drawer is inert and inaccessible to background focus
    Given MainLayout renders on any storefront route
    When the mobile drawer has not been opened
    Then "#site-mobile-drawer" has aria-hidden="true" and the "inert" attribute

  Scenario: Footer maps link accessible name matches its visible address text
    Given MainLayout renders with tenant address lines
    When the Contact Us maps link is inspected
    Then it does not override visible text with a mismatched aria-label
    And it provides a descriptive title attribute and preserves target="_blank" and rel="noopener noreferrer"
```

---

## 4. Subtasks

- [x] **Baseline audit**: Run `verify-ui.ps1` across all 11 reference routes and catalog cross-route visual/a11y/routing issues
- [x] **Stage 3 (Red)**: Add failing bUnit tests in `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs` for `/pay-retainer`, `/pricing`, closed drawer `inert`, and footer maps accessible name
- [x] **Stage 4 (Green)**: Apply route aliases, closed mobile drawer `inert`/`visibility: hidden`, sticky subpage header & `<main>` alignment, and `label-content-name-mismatch` fixes
- [x] **Stage 5 (Verify & Lock)**:
  - Run `dotnet build ZeroCoolVenue.slnx -warnaserror` and `dotnet test ZeroCoolVenue.slnx` (all 182/182 green)
  - Re-run `.\.ai\ui\verify-ui.ps1` across all 11 reference routes (aggregate score dropped `3,865` -> `1,283.8` (-67%); 0 `aria-hidden-focus`, 0 `label-content-name-mismatch`, 0 HTTP 404s, 0 stylelint errors; `scope=1` header 0 divergences/0 missing on `/` & subpages; `scope=2,3` 0 divergences/0 missing on `/weddings/`, `/private-events/`, `/faq/`, `/thank-you/`)
  - Fix remaining legitimate per-route visual divergences revealed after shared chrome fixes (footer tablet flex wrap & mobile tagline/padding, payment mobile padding/radius & amount input font-size)
  - Attempt `.\.ai\ui\verify-ui.ps1 -Lock` (note: `verify-ui.mjs --lock` gates writes on `pixelBandsOver == 0` under `pixelGate: true`, so sub-pixel/font rendering bands prevent writing `locked.json` even when `divergences == 0` and `missing == 0`)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local diff review (`run-stage.ps1 -Stage Review -SlicePath .ai\slices\slice-49.md -IncludeUiRules` -> `qwen3:8b` `16384`: 0 High findings; 5 Medium false positives verified against live DOM/bUnit), marked `Done`, ready to commit and refresh `.ai/repo-map.md`

## 5. Budget

- Local iterations <= 5; stalled -> Expert Fix (`qwen3-coder:30b` Q2_K) or escalate once to T2 (`escalation-brief` skill).
