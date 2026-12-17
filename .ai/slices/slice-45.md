# Slice 45: Weddings Page (/weddings/) (UI)

- **Type**: `UI`
- **Status**: `Complete`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

---

## 1. Scope & Target Files

### In Scope
- Create the `/weddings` storefront page and wire full-bleed subpage layout offset in MainLayout during U2 prep so local ui-loop target files stay comfortably within the 8192-token context budget.
- Match both reference sections on `/weddings/` across all three viewports:
  - **mobile (375px)**: Hero (`Weddings`) `y=84 h=555` (block `3`), Content (`Flexible layouts`) `y=639 h=555` (block `4`)
  - **tablet (768px)**: Hero (`Weddings`) `y=118 h=567` (block `3`), Content (`Flexible layouts`) `y=685 h=478` (block `4`)
  - **desktop (1280px)**: Hero (`Weddings`) `y=118 h=817` (block `2`), Content (`Flexible layouts`) `y=935 h=286` (block `3`)
- Include `<StorefrontSeoHead>` (`CanonicalPath="/weddings"`, `IncludeEventVenueJsonLd="true"`) and graceful error state (`role="alert"`) using `IStorefrontCatalogService`.

### Out of Scope
- Site header, site footer, Home, other storefront routes (`/about`, `/gallery`, `/book-a-tour`, `/weddings-events`, `/payment`, `/private-events`), and backend services or DTOs.

### Target Files
> The local ui-loop may write ONLY these files (MainLayout route class wiring is completed in U2 prep).
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Weddings.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Weddings.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/weddings/`
- **Scope blocks**: `2,3` (desktop; blocks `3,4` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from ui.config.json)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Subtasks

- [x] **U2**: slice scoped (route `/weddings/`, blocks `2,3` desktop / `3,4` mobile & tablet, target files) and MainLayout route class wired
- [x] **U3/U4**: `.\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-45.md -Routes /weddings/ -Scope "2,3"` improved `126.8 -> 121` and escalated once to T2 -> `verify-ui.ps1` `score=26.2` (`divergences=7`, `missing=0`, `regressions=0`; 0 in-scope divergences across mobile, tablet, and desktop)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` green (175/175)
- [x] **Pass-1 review**: `run-stage.ps1 -Stage Review` -> `PASS` (`qwen3.5:9b`)
- [x] **Lessons**: `.ai/lessons.md` updated after T2 escalation

## 4. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
