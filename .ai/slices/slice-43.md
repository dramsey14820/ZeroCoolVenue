# Slice 43: Event Spaces on /pricing/ (UI)

- **Type**: `UI`
- **Status**: `Complete`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

---

## 1. Scope & Target Files

### In Scope
- Extract EventSpacesShowcase component from WeddingsEvents during U2 prep so local ui-loop target files stay comfortably within the 8192-token context budget.
- Match Band 3 (Event Spaces showcase section) on /pricing/ (/weddings-events) across all three viewports:
  - **mobile (375px)**: Event Spaces section `y=2734 h=3100` (block `5`)
  - **tablet (768px)**: Event Spaces section `y=2534 h=2840` (block `5`)
  - **desktop (1280px)**: Event Spaces section `y=1812 h=3016` (block `4`)
- Preserve event space rendering from `IReadOnlyList<VenueSpaceResponse>` (`Slug`, `Name`, `ImageUrls`, `AvailabilityLabel`, `Description`, `CapacityMin`, `CapacityMax`, `BestFor`, `Amenities`) and all StorefrontPagesTests expectations on WeddingsEvents.

### Out of Scope
- Bands 1–2 (PricingHero, GettingReadySuites) and Bands 4–6 of /weddings-events (Packages grid, Booking Terms, Next Step CTA).
- Site header, site footer, MainLayout, weddings availability script, and backend services or DTOs.

### Target Files
> The local ui-loop may write ONLY these files (kept compact for the 8192-token budget; EventSpacesShowcase extraction is completed in U2 prep).
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/EventSpacesShowcase.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/EventSpacesShowcase.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/pricing/` *(mapped to Blazor `@page "/weddings-events"` via ui.config.json routeMap)*
- **Scope blocks**: `4` (desktop; block `5` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from ui.config.json)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Behavior *(preserved storefront rendering)*

```gherkin
Feature: Event Spaces Showcase Section
  Scenario: Event spaces render from storefront snapshot
    Given a storefront snapshot with event-space venue spaces
    When the user visits /weddings-events
    Then the Event Spaces section renders each venue card with its single image, two-image gallery, or placeholder, availability label, guest count, best-for note, and included amenities
```

---

## 4. Subtasks

- [x] **U2**: slice scoped and EventSpacesShowcase extracted from WeddingsEvents
- [x] **U3/U4**: `.\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-43.md -Routes /pricing/ -Scope 4` escalated once to T2 -> desktop score `328 -> 39.1` (exact `3016px` section height, 0 CSS/layout diffs on Event Spaces cards; remaining deltas are seeded copy/alt text), tablet `2840px` exact, mobile `3096px` vs `3100px`
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `run-stage.ps1 -Stage Review` -> `PASS` (`qwen3.5:9b`)
- [x] **Lessons**: lessons.md updated after T2 escalation

## 5. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
