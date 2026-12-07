# Slice 32: Home About Us (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match the Home About Us section (`<section class="home-about">`) on `/` across mobile (375px, y=1257 h=1064), tablet (768px, y=1621 h=588), and desktop (1280px, y=1942 h=989).
- Extract `HomeAboutUs` component and scoped stylesheet from `Home` so local `ui-loop.ps1` target files stay within the 8,192-token budget.
- Preserve `section.home-about`, `.about-formerly`, and `a[href='/about']` ("Learn More") behavior intact (all existing `HomeTests` green).

### Out of Scope
- Site header, Home Hero, Home Venue Film, and all home page bands below About Us (Experiences, Gallery, Tour Banner, Footer) and other routes.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeAboutUs.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeAboutUs.razor.css`

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks**: `4`
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--font-heading`, `--font-body`, `--radius-card`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped and `HomeAboutUs` extracted
- [x] **U3/U4**: `ui-loop.ps1` + escalation converged to `divergences=0`, `regressions=0` on `-Routes / -Scope '1,2,3,4'` (`missing=1`, `pixelBandsOver=16`, score `34.3`, driven by pre-existing missing local `.mp4` media asset on Venue Film)
- [x] **Tests**: `dotnet build -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS`)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation
