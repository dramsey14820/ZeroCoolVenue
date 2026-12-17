# Slice 35: Home Tour Banner (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match the Home Tour Banner section (`<section class="home-tour-banner">`) on `/` across mobile (375px, y=7673 h=473), tablet (768px, y=6106 h=460), and desktop (1280px, y=5641 h=560).
- Extract `HomeTourBanner` component and scoped stylesheet from `Home` so local `ui-loop.ps1` target files stay within the 8,192-token budget.
- Preserve `section.home-tour-banner`, background image (`loading="lazy"`), scrim overlay, eyebrow/heading/body copy, and `a[href='/book-a-tour']` ("Book a Tour") behavior intact (all existing `HomeTests` green).

### Out of Scope
- Site header, Home Hero, Home Venue Film, Home About Us, Home Experiences, Home Gallery Preview, site footer, and other routes.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeTourBanner.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeTourBanner.razor.css`

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks**: `7` (desktop; block `8` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-champagne-gold`, `--color-black`, `--font-heading`, `--font-body`, `--radius-pill`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped and `HomeTourBanner` extracted
- [x] **U3/U4**: `ui-loop.ps1` + T2 escalation converged to `0` Tour Banner divergences across mobile (375px), tablet (768px), and desktop (1280px) with `regressions=0` on `-Routes / -Scope 7` (`score=68.3`) and `-Routes / -Scope 8` (`score=130.8`; only the off-screen mobile nav drawer `a "Book a Tour"` text-pairing collision remains)
- [x] **Tests**: `dotnet build -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS`)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation
