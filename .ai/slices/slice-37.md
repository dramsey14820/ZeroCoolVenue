# Slice 37: About Page (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match the `/about` page sections (`About` Hero and `Our Story`) across mobile (375px, Hero y=84 h=584, Our Story y=668 h=3905), tablet (768px, Hero y=118 h=447, Our Story y=565 h=3384), and desktop (1280px, Hero y=118 h=616, Our Story y=734 h=2195).
- Keep target files scoped to the About component and its isolated stylesheet so local `ui-loop.ps1` calls stay well within the 8,192-token budget.
- Preserve existing `<StorefrontSeoHead>` (`CanonicalPath="/about"`, `IncludeEventVenueJsonLd="true"`), graceful error state (`role="alert"`), and `StorefrontPagesTests` expectations (`AddressLine`, `CityStateZip`, `ContactPhone`, `ContactEmail`, `TourHoursSummary`).

### Out of Scope
- Site header (`SiteHeader`), site footer (`SiteFooter`), Home (`/`), other storefront routes (`/gallery`, `/book-a-tour`, `/weddings-events`, `/payment`), and backend services or DTOs.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/About.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/About.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`

## 2. Reference & Scope

- **Route(s)**: `/about`
- **Scope blocks**: `2,3` (desktop; blocks `3,4` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped (route `/about`, blocks `2,3` desktop / `3,4` mobile & tablet, target files)
- [x] **U3/U4**: `ui-loop.ps1` + T2 escalation converged to `0` About-page divergences across mobile (375px), tablet (768px), and desktop (1280px) with `regressions=0` on `-Routes /about -Scope '2,3'` (`score=46.8`, `missing=0`) and `-Routes /about -Scope '3,4'` (`score=143.7`; only out-of-scope `SiteHeader`, `<main>` fixed-header offset margin, and the off-screen mobile drawer `Book a Tour` text-pairing collision remain)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS` on Razor/Layout diff and `About.razor.css` diff)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation

## 4. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
