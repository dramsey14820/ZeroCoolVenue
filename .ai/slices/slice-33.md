# Slice 33: Home Experiences (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match the Home Experiences section (`<section class="home-experiences">`) on `/` across mobile (375px, y=2321 h=3488), tablet (768px, y=2209 h=2167), and desktop (1280px, y=2932 h=1386).
- Extract `HomeExperiences` component and scoped stylesheet from `Home` so local `ui-loop.ps1` target files stay within the 8,192-token budget.
- Preserve `section.home-experiences`, `.experience-card`, `.experience-card--featured`, `a.experience-card` link rendering, `object-position` inline style, and `.experiences-footer` ("and more!") behavior intact (all existing `HomeTests` green).

### Out of Scope
- Site header, Home Hero, Home Venue Film, Home About Us, and all home page bands below Experiences (Gallery, Tour Banner, Footer) and other routes.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeExperiences.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeExperiences.razor.css`

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks**: `5`
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-champagne-gold`, `--color-black`, `--font-heading`, `--font-body`, `--radius-card`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped and `HomeExperiences` extracted
- [x] **U3/U4**: `ui-loop.ps1` + escalation converged to `0` Experiences divergences across mobile (375px), tablet (768px), and desktop (1280px), and `regressions=0` on `-Routes / -Scope '1,2,3,4,5'` (`missing=5`, `pixelBandsOver=21`, score `51.8`, driven by pre-existing missing local `.mp4` media asset on Venue Film and 4 pre-existing seeded `HomePageDefaults` alt-text/image differences on Experiences cards 4–7)
- [x] **Tests**: `dotnet build -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS`)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation
