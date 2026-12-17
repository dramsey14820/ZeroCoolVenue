# Slice 53: Venue Admin Operations Subpages UI Polish (`/admin/tours`, `/admin/pipeline`, `/admin/catalog`, `/admin/gallery`) (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: Standard UI pipeline (non-reference authenticated venue admin routes — no Oasis Grand Hall reference capture). Stage 5 gate = `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-53.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, and deterministic CSS checks ZC1001–ZC1005).
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (bUnit) -> Stage 4 Green (`.razor` + `.razor.css`) -> Stage 5 (`verify-slice.ps1 -SkipVisual`)

---

## 1. Scope & Target Files

### In Scope
- **Private Tour Bookings (`/admin/tours` — `VenueAdminTours.razor` & `VenueAdminTours.razor.css`)**:
  - Add `<PageTitle>Venue Admin | Private Tour Bookings</PageTitle>`.
  - Upgrade `.tours-admin-header` to the editorial warm hero card (`--surface-warm`, `--card-radius`, `.eyebrow` `Venue Administration`, `--font-heading` display `<h1>`, `--brand-text-soft` subtitle).
  - Replace `.btn-secondary` with `.btn-luxury.btn-luxury--outline` and `.btn-danger` with `.btn-luxury.btn-luxury--outline.btn-luxury--danger`.
  - Replace all hard-coded hex colors and `px` spacing/radii with `app.css` tokens and `color-mix()` status tints; ensure `min-height: 44px` touch targets and `:focus-visible` outlines.
- **Leads & Event Reservations Pipeline (`/admin/pipeline` — `VenueAdminPipeline.razor` & `VenueAdminPipeline.razor.css`)**:
  - Add `<PageTitle>Venue Admin | Leads &amp; Pipeline</PageTitle>`.
  - Upgrade `.pipeline-header` to the editorial warm hero card with `.eyebrow` `Venue Administration`.
  - Replace `.btn-secondary` and `.btn-small` / `.btn-small--muted` with `.btn-luxury` and `.btn-luxury.btn-luxury--outline`; standardize status chips on `.status-badge` using token-derived `color-mix()` palettes.
  - Replace all hard-coded hex colors and `px` spacing/radii with `app.css` tokens.
- **Spaces & Packages Catalog (`/admin/catalog` — `VenueAdminCatalog.razor` & `VenueAdminCatalog.razor.css`)**:
  - Add `<PageTitle>Venue Admin | Spaces &amp; Packages</PageTitle>`.
  - Upgrade `.catalog-admin-header` to the editorial warm hero card with `.eyebrow` `Venue Administration`.
  - Replace `.btn-primary` / `.btn-secondary` with `.btn-luxury` / `.btn-luxury.btn-luxury--outline`.
  - Style Blazor `<InputText>`, `<InputNumber>`, `<InputTextArea>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` outline) using `app.css` tokens.
- **Gallery & Media Storage (`/admin/gallery` — `VenueAdminGallery.razor` & `VenueAdminGallery.razor.css`)**:
  - Add `<PageTitle>Venue Admin | Gallery &amp; Media Storage</PageTitle>`.
  - Upgrade `.gallery-admin-header` to the editorial warm hero card with `.eyebrow` `Venue Administration` and refined `.provider-badge` matching `.seat-pill`.
  - Replace `.btn-primary` with `.btn-luxury`.
  - Style Blazor `<InputText>`, `<InputSelect>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` outline) and remove all hard-coded hex colors and `px` spacing/radii.
- **bUnit Coverage**:
  - Extend `BookTourUiTests.cs`, `PipelineUiTests.cs`, and `VenueAdminGalleryTests.cs`, and add `VenueAdminCatalogTests.cs`, verifying editorial eyebrow, `<VenueAdminNav />` (`[data-testid='venue-admin-nav']`), and `.btn-luxury` action controls on all four subpages.

### Out of Scope
- Any backend, service interface, DTO, endpoint, database, or authorization-policy changes.
- Other `/admin/*` subpages (`/admin/homepage`, `/admin/payments`, `/admin/calendar`, `/admin/notifications`) — handled in subsequent slices.
- Changes to `wwwroot/css/app.css`, `VenueAdminNav.razor`, or `MainLayout.razor`.

### Target Files
> Edit or create ONLY these files:
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/VenueAdminTours.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/VenueAdminTours.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/VenueAdminPipeline.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/VenueAdminPipeline.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/VenueAdminCatalog.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/VenueAdminCatalog.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Gallery/VenueAdminGallery.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Gallery/VenueAdminGallery.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/Tours/BookTourUiTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineUiTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Storefront/VenueAdminCatalogTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Gallery/VenueAdminGalleryTests.cs`

---

## 2. Design Tokens & CSS Gate Rules

- **Non-Reference Routes**: `/admin/tours`, `/admin/pipeline`, `/admin/catalog`, `/admin/gallery` *(no reference capture; run `verify-slice.ps1 -SkipVisual`)*
- **Allowed `app.css` Tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`
  - Typography: `--font-heading`, `--font-body`
  - Layout & Radii: `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared button utilities from `app.css`: `.btn-luxury`, `.btn-luxury--gold`, `.btn-luxury--outline`
- **Deterministic CSS Gate Requirements**:
  - **ZC1001**: No inline `style="..."` attributes in `.razor` files.
  - **ZC1002**: No hard-coded hex colors (`#...`) in `.razor.css` files; use `var(--...)` or `color-mix(in srgb, var(--...) X%, transparent)`.
  - **ZC1003**: No hard-coded `px` values for `padding`, `margin`, `gap`, `inset`, or `border-radius`; use `var(--space-*)`, `var(--card-radius)`, `var(--btn-radius)`, or `rem`.
  - **ZC1004**: Every `var(--...)` must be defined in `wwwroot/css/app.css` (or locally in the same `.razor.css`).
  - **ZC1005**: No Bootstrap or Tailwind utility class names.
  - **Touch Targets & A11y**: All interactive controls `min-height: 44px`; visible `:focus-visible` outlines.

---

## 3. Behavior (Gherkin for bUnit)

```gherkin
Feature: Venue Admin operations subpages UI polish

  Scenario: VenueAdminTours renders editorial hero, shared nav, and luxury buttons
    Given ITourBookingService returns a confirmed tour booking
    When VenueAdminTours renders
    Then it renders the editorial eyebrow, "[data-testid='venue-admin-nav']", a ".btn-luxury.btn-luxury--outline" link to "/admin", and a ".btn-luxury" Cancel Tour submit button

  Scenario: VenueAdminPipeline renders editorial hero, shared nav, and luxury lead actions
    Given IPipelineService returns leads and event reservations
    When VenueAdminPipeline renders
    Then it renders the editorial eyebrow, "[data-testid='venue-admin-nav']", a ".btn-luxury.btn-luxury--outline" link to "/admin", a ".btn-luxury" Mark Proposal Sent button, and a ".btn-luxury.btn-luxury--outline" Close button

  Scenario: VenueAdminCatalog renders editorial hero, shared nav, and luxury catalog actions
    Given IStorefrontCatalogService returns spaces and packages
    When VenueAdminCatalog renders
    Then it renders the editorial eyebrow, "[data-testid='venue-admin-nav']", a ".btn-luxury.btn-luxury--outline" storefront link, and ".btn-luxury" submit buttons for Add Space and Add Package

  Scenario: VenueAdminGallery renders editorial hero, shared nav, and luxury storage submit
    Given IGalleryMediaService returns storage config and gallery items
    When VenueAdminGallery renders
    Then it renders the editorial eyebrow, "[data-testid='venue-admin-nav']", the storage provider badge, and a ".btn-luxury" Save Storage Settings submit button
```

---

## 4. Subtasks

- [x] **Stage 2 (Spec)**: Scope `/admin/tours`, `/admin/pipeline`, `/admin/catalog`, and `/admin/gallery` UI polish and bUnit scenarios
- [x] **Stage 3 (Red)**: Add bUnit assertions for all four operations subpages
- [x] **Stage 4 (Green)**: Upgrade `.razor` and `.razor.css` for all four operations subpages to `app.css` tokens, `.btn-luxury` buttons, and ZC1001–ZC1005 compliance
- [x] **Stage 5 (Verify & Repair)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-53.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, ZC1001–ZC1005: 100% green)
