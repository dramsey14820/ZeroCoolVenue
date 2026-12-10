# Slice 42: Getting Ready Suites on /pricing/ (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

---

## 1. Scope & Target Files

### In Scope
- Extract GettingReadySuites component from WeddingsEvents during U2 prep so local ui-loop target files stay comfortably within the 8192-token context budget.
- Match Band 2 (Getting Ready Suites section) on /pricing/ (/weddings-events) across all three viewports:
  - **mobile (375px)**: Getting Ready section `y=1670 h=1063` (block `4`)
  - **tablet (768px)**: Getting Ready section `y=1554 h=980` (block `4`)
  - **desktop (1280px)**: Getting Ready section `y=883 h=928` (block `3`)
- Preserve suite rendering from `IReadOnlyList<VenueSpaceResponse>` (`Slug`, `Name`, `ImageUrls`, `AvailabilityLabel`, `BadgeLabel`, `Description`, `Amenities`) and all StorefrontPagesTests expectations on WeddingsEvents.

### Out of Scope
- Band 1 (PricingHero) and Bands 3–6 of /weddings-events (Event Spaces showcase, Packages grid, Booking Terms, Next Step CTA).
- Site header, site footer, MainLayout, weddings availability script, and backend services or DTOs.

### Target Files
> The local `ui-loop.ps1` may write ONLY these files (kept compact for the 8192-token budget; GettingReadySuites extraction is completed in U2 prep).
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/GettingReadySuites.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/GettingReadySuites.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/pricing/` *(mapped to Blazor `@page "/weddings-events"` via ui.config.json routeMap)*
- **Scope blocks**: `3` (desktop; block `4` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from ui.config.json)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Behavior *(preserved storefront rendering)*

```gherkin
Feature: Getting Ready Suites Section
  Scenario: Private suites render from storefront snapshot
    Given a storefront snapshot with suite-category venue spaces
    When the user visits /weddings-events
    Then the Getting Ready section renders each suite with its image, availability label, badge, description, and amenities
```

---

## 4. Subtasks

- [x] **U2**: slice scoped and GettingReadySuites extracted from WeddingsEvents
- [x] **U3/U4**: `ui-loop.ps1` + T2 escalation brought `/pricing/` (`-Scope 3`) from `score=155.8` (`missing=4`) to `score=53.4` (`missing=0`, `regressions=0`, `stylelint` clean) and achieved 0 Getting Ready Suites divergences on mobile & tablet (`-Scope 4`)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS` on staged diff)
- [x] **Lessons**: lessons.md updated after escalation

## 5. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
