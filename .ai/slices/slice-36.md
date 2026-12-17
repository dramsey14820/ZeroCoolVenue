# Slice 36: Site Footer (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match the Site Footer (`<footer class="site-footer" id="contact">`) on `/` across mobile (375px, y=8186 h=925), tablet (768px, y=6606 h=820), and desktop (1280px, y=6241 h=407).
- Extract `SiteFooter` component and scoped stylesheet from `MainLayout` so local `ui-loop.ps1` target files stay comfortably within the 8,192-token budget.
- Preserve all existing footer behavior and `MainLayoutTests` expectations: brand lockup (`a.site-footer__brand-link`, `strong`, `small`), description, legacy name, `Company` and `Contact Us` (`h3.site-footer__heading`), company nav links (`Home`, `Gallery`, `Pricing` -> `/weddings-events`, `Book a Tour`, `About`), Google Maps link (`target="_blank"`, `rel="noopener noreferrer"`, `<br />`), `tel:` / `mailto:` links, copyright, and attribution text, plus graceful fallback to `TenantThemeSnapshot` when `HomePageService` fails.

### Out of Scope
- Site header, mobile drawer, all Home page `<section>` blocks (Hero, Venue Film, About Us, Experiences, Gallery Preview, Tour Banner), and other routes.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteFooter.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteFooter.razor.css`

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks**: `8` (desktop; block `9` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-champagne-gold`, `--color-black`, `--font-heading`, `--font-body`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped and `SiteFooter` extracted from `MainLayout`
- [x] **U3/U4**: `ui-loop.ps1` + T2 escalation converged to `0` Site Footer divergences across mobile (375px), tablet (768px), and desktop (1280px) with `regressions=0` on `-Routes / -Scope 8` (`score=101.1`) and `-Routes / -Scope 9` (`score=122.4`; only off-screen mobile drawer / tour banner text-pairing collisions remain)
- [x] **Tests**: `dotnet build -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS`)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation

## 4. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
