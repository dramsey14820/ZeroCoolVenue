# Slice 48: Thank You Page (/thank-you/) (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High) -> Stage 4/U3-U4 (`.\.ai\ui\ui-loop.ps1` or Claude Sonnet 5.5 High) -> Stage 5 (`verify-ui.ps1` / `verify-slice.ps1`, `qwen3.5:9b` max 3 retries + Expert Fix) -> Stage 6 (`qwen3:8b` `16384` + optional `Review2`)

---

## 1. Scope & Target Files

### In Scope
- Create the `/thank-you` storefront confirmation page and wire the full-bleed subpage layout offset (`is-thank-you`) in MainLayout during U2 prep so local ui-loop target files stay small and focused.
- Match both reference blocks on `/thank-you/` across all three viewports (from `.ai/ui/reference/outline.md`):
  - **mobile (375px)**: Hero `<div>` (`Thank You` / `Your request has been received`) `y=84 h=418` (block `3`), Content `<section>` (`What happens next`) `y=502 h=498` (block `4`)
  - **tablet (768px)**: Hero `<div>` (`Thank You` / `Your request has been received`) `y=118 h=447` (block `3`), Content `<section>` (`What happens next`) `y=565 h=392` (block `4`)
  - **desktop (1280px)**: Hero `<div>` (`Thank You` / `Your request has been received`) `y=118 h=616` (block `2`), Content `<section>` (`What happens next`) `y=734 h=257` (block `3`)
- Include `<StorefrontSeoHead>` (`CanonicalPath="/thank-you"`, `IncludeEventVenueJsonLd="true"`) and graceful error state (`role="alert"`) using `IStorefrontCatalogService`.

### Out of Scope
- Site header, site footer, Home, other storefront routes (`/about`, `/gallery`, `/book-a-tour`, `/weddings-events`, `/payment`, `/pay-retainer`, `/weddings`, `/private-events`, `/faq`), and backend services or DTOs.

### Target Files
> The local ui-loop may write ONLY these files (MainLayout route class wiring is completed in U2 prep).
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/ThankYou.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/ThankYou.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/thank-you/`
- **Scope blocks**: `2,3` (desktop; blocks `3,4` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from ui.config.json)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Subtasks

- [x] **U2 / Stage 2**: slice scoped (route `/thank-you/`, blocks `2,3` desktop / `3,4` mobile & tablet, target files), MainLayout `is-thank-you` route class wired, and minimal compiling stubs seeded
- [x] **U3/U4**: run `.\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-48.md -Routes /thank-you/ -Scope "2,3"` and verify both `-Scope "2,3"` (desktop) and `-Scope "3,4"` (mobile/tablet) via `.\.ai\ui\verify-ui.ps1` (resolved via T2 escalation; 0 in-scope divergences across all 3 viewports)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` green (175/175 passed)
- [x] **Pass-1 review**: `.\.ai\run-stage.ps1 -Stage Review -SlicePath .ai\slices\slice-48.md -IncludeUiRules` (`num_ctx: 16384` auto; 0 High findings)
- [x] **Lessons**: `.ai/lessons.md` updated if the loop escalated

## 4. Budget

- Local iterations <= 5; stalled -> Expert Fix (`qwen3-coder:30b` Q2_K) or escalate once to T2 (`escalation-brief` skill).
