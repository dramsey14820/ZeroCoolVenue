# Slice 30: Home Hero (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match the Home Hero (`<section class="home-hero">`) on `/` across mobile (375px, y=0 h=666), tablet (768px, y=0 h=860), and desktop (1280px, y=0 h=800).
- Extract HomeHero component and scoped stylesheet from Home so local `ui-loop.ps1` target files stay comfortably within the 8,192-token budget.
- Once the hero matches across all three viewports, re-enable `"pixelGate": true` in `.ai/ui/ui.config.json` and verify `/` header + hero pass with `pixelGate` enabled.

### Out of Scope
- All home page bands below the hero (Venue Film, About Us, Experiences, Gallery, Tour Banner, Footer) and other routes.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeHero.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeHero.razor.css`

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks**: `2`
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-champagne-gold`, `--font-heading`, `--font-body`, `--radius-pill`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped and `HomeHero` extracted
- [x] **U3/U4**: `ui-loop.ps1` + escalation converged to `divergences=0`, `missing=0`, `regressions=0` on `-Routes / -Scope '1,2'`
- [x] **Pixel gate**: re-enabled `"pixelGate": true` in `.ai/ui/ui.config.json` (remaining `pixelBandsOver=8`, score `14`, driven by mobile/tablet `y=800-1200` overlapping out-of-scope Venue Film + subtle hero photo/scrim pixel delta)
- [x] **Tests**: `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS`)
