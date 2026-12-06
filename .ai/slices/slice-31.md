# Slice 31: Home Venue Film (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match the Home Venue Film (`<section class="home-film">`) on `/` across mobile (375px, y=666 h=591), tablet (768px, y=860 h=761), and desktop (1280px, y=800 h=1142).
- Extract `HomeVenueFilm` component and scoped stylesheet from `Home` so local `ui-loop.ps1` target files stay within the 8,192-token budget.
- Keep existing video autoplay, play/pause toggle, sound toggle, and EN/ES language selector behavior intact (all existing `HomeTests` green).

### Out of Scope
- Site header, Home Hero, and all home page bands below Venue Film (About Us, Experiences, Gallery, Tour Banner, Footer) and other routes.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeVenueFilm.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeVenueFilm.razor.css`

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks**: `3`
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-champagne-gold`, `--font-heading`, `--font-body`, `--radius-pill`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped and `HomeVenueFilm` extracted
- [x] **U3/U4**: `ui-loop.ps1` + escalation converged to `divergences=0`, `missing=0`, `regressions=0` on `-Routes / -Scope '1,2,3'` (`pixelBandsOver=10`, score `27.1`, driven by missing local `.mp4` media asset + hero photo delta)
- [x] **Tests**: `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS`)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation
