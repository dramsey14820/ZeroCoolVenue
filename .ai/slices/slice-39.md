# Slice 39: Gallery Page (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

---

## 1. Scope & Target Files

### In Scope
- Match the `/gallery` page sections (`Gallery` Hero, `Reception glow` gallery grid, and `Plan Your Visit` CTA band) across:
  - **mobile (375px)**: Hero `y=84 h=422`, Gallery grid `y=506 h=796`, Plan Your Visit `y=1302 h=544`
  - **tablet (768px)**: Hero `y=118 h=375`, Gallery grid `y=493 h=984`, Plan Your Visit `y=1477 h=413`
  - **desktop (1280px)**: Hero `y=118 h=415`, Gallery grid `y=533 h=884`, Plan Your Visit `y=1417 h=464`
- Keep target files scoped to the Gallery component, its isolated stylesheet, and `MainLayout` subpage shell framing (`is-gallery` class for full-bleed subpage `.venue-main` offset) so local `ui-loop.ps1` calls stay well within the 8,192-token budget.
- Preserve existing `<StorefrontSeoHead>` (`CanonicalPath="/gallery"`, `IncludeEventVenueJsonLd="false"`), graceful error state (`role="alert"`), empty state, and all `StorefrontPagesTests` expectations:
  - Calls `GalleryMediaService.GetPublishedGalleryAsync(category, CancellationToken.None)` when `?category=` is supplied
  - Renders published media item `Title` and `AltText` (and supports `Image` and `Video` media types)
  - Preserves category filter links (`/gallery` and `/gallery?category=<Category>`)

### Out of Scope
- Site header (`SiteHeader`), site footer (`SiteFooter`), Home (`/`), other storefront routes (`/about`, `/book-a-tour`, `/weddings-events`, `/payment`), and backend services (`IGalleryMediaService`, `IStorefrontCatalogService`) or DTOs.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/PublicGallery.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/PublicGallery.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/gallery`
- **Scope blocks**: `2,3,4` (desktop; blocks `3,4,5` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Behavior *(preserved interactive bUnit scenario)*

```gherkin
Feature: Public Gallery Category Filtering
  Scenario: Category query parameter filters published gallery media
    Given published gallery items exist for category "Weddings"
    When the user visits /gallery?category=Weddings
    Then GalleryMediaService.GetPublishedGalleryAsync("Weddings") is called
    And the page renders the item title, alt text, and "/gallery?category=Weddings" filter link
```

---

## 4. Subtasks

- [x] **U2**: slice scoped (route `/gallery`, blocks `2,3,4` desktop / `3,4,5` mobile & tablet, target files)
- [x] **U3/U4**: `ui-loop.ps1` + T2 escalation brought `/gallery` (`-Scope '2,3,4'`) from `score=502.3` (`missing=67`) to `score=68` (`missing=0`, `regressions=0`, `stylelint` clean; 0 gallery divergences on desktop & tablet; full 11-slide interactive showcase + thumbnails + `Plan Your Visit` CTA matched)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS` on Razor/Layout diff and `PublicGallery.razor.css` diff)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation

## 5. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
