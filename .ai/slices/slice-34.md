# Slice 34: Home Gallery Preview (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match the Home Gallery Preview section (`<section class="home-gallery">`) on `/` across mobile (375px, y=5809 h=1864), tablet (768px, y=4376 h=1730), and desktop (1280px, y=4317 h=1324).
- Extract `HomeGalleryPreview` component and scoped stylesheet from `Home` so local `ui-loop.ps1` target files stay within the 8,192-token budget.
- Preserve `section.home-gallery`, `.gallery-card`, `.gallery-card--hero`, `.gallery-card--details`, lazy-loaded images (`loading="lazy"`), and `a[href='/gallery']` ("Explore the Full Gallery") behavior intact (all existing `HomeTests` green).

### Out of Scope
- Site header, Home Hero, Home Venue Film, Home About Us, Home Experiences, and all home page bands below Gallery Preview (Tour Banner, Footer) and other routes.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeGalleryPreview.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeGalleryPreview.razor.css`

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks**: `6` (desktop; block `7` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-surface-cream`, `--color-surface-gold`, `--font-heading`, `--font-body`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped and `HomeGalleryPreview` extracted
- [x] **U3/U4**: `ui-loop.ps1` + escalation converged to `0` desktop Gallery divergences (only pre-existing Hero/Venue Spaces `HomePageDefaults` alt-text collision remains), `0` tablet card/caption divergences, and `regressions=0` on `-Routes / -Scope '1,2,3,4,5,6'` (`divergences=4`, `missing=5`, `pixelBandsOver=36`, score `118`)
- [x] **Tests**: `dotnet build -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS`)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation
