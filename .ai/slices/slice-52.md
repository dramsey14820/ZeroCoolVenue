# Slice 52: Venue Admin Dashboard & Navigation Shell (`/admin` + `/admin/*` Nav Shell) (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: Standard UI pipeline (non-reference authenticated venue admin routes — no Oasis Grand Hall reference capture). Stage 5 gate = `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-52.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, and deterministic CSS checks ZC1001–ZC1005).
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (bUnit) -> Stage 4 Green (`.razor` + `.razor.css`) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (Pass-1 local diff review + repo-map refresh)

---

## 1. Scope & Target Files

### In Scope
- **Shared Venue Admin Navigation Shell (`VenueAdminNav.razor` & `VenueAdminNav.razor.css`)**:
  - Create a reusable `<VenueAdminNav />` component in `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/` rendering a responsive `<nav class="venue-admin-nav" aria-label="Venue admin sections" data-testid="venue-admin-nav">` with `<NavLink>` pills for all 9 Venue Admin routes:
    - `/admin` (`NavLinkMatch.All` — `Settings & Team`)
    - `/admin/homepage` (`Homepage & Style`)
    - `/admin/catalog` (`Spaces & Packages`)
    - `/admin/gallery` (`Gallery`)
    - `/admin/tours` (`Tours`)
    - `/admin/pipeline` (`Leads & Pipeline`)
    - `/admin/payments` (`Payments`)
    - `/admin/calendar` (`Calendar Sync`)
    - `/admin/notifications` (`Email & SMS`)
  - Style `<NavLink>` pills via `::deep a` and `::deep a.active` using `app.css` tokens (`--brand-primary`, `--brand-secondary`, `--brand-accent`, `--surface-warm`, `--section-about-bg`, `--btn-radius`, `--card-radius`, `--space-*`, `--transition-smooth`), with `min-height: 44px` touch targets and accessible `:focus-visible` outlines.
- **Venue Admin Dashboard (`/admin` — `VenueAdminDashboard.razor` & `VenueAdminDashboard.razor.css`)**:
  - Add `<PageTitle>Venue Admin | @(_settings?.Name ?? "Administration")</PageTitle>`.
  - Upgrade `.venue-admin-header` to match the Oasis Grand Hall editorial hero card (`--surface-warm`, `--card-radius`, editorial eyebrow `Venue Administration`, `--font-heading` display `<h1>`, and `.seat-pill` badge styled with `--section-about-bg` and `--brand-accent` border).
  - Replace the inline `.admin-quick-nav` with `<VenueAdminNav />`.
  - Group settings inputs cleanly, style Blazor `<InputText>`, `<InputNumber>`, `<InputCheckbox>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` ring), and replace legacy `.btn-primary` / `.btn-secondary` with `.btn-luxury` / `.btn-luxury--outline`.
  - Remove all hard-coded hex colors (`#F8F5F0`, `#e6f4ea`, `#137333`, `#a8dab5`, `#fce8e6`, `#c5221f`, `#f6aea9`, `#ffffff`, `#1B365D`, etc.) and hard-coded `px` padding/margin/gap; derive banner, badge, and card tints with `color-mix()` against `app.css` tokens.
  - Preserve all `IVenueAdminService` calls, `EditForm` `FormName` values (`venue-settings`, `add-venue-admin`), `@formname` toggle forms, `<AntiforgeryToken />`, and `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`.
- **Mount `<VenueAdminNav />` across all 8 `/admin/*` subpages**:
  - Add `<VenueAdminNav />` immediately after the page `<header>` on:
    - `VenueAdminHomepage.razor` (`/admin/homepage`)
    - `VenueAdminCatalog.razor` (`/admin/catalog`)
    - `VenueAdminGallery.razor` (`/admin/gallery`)
    - `VenueAdminTours.razor` (`/admin/tours`)
    - `VenueAdminPipeline.razor` (`/admin/pipeline`)
    - `VenueAdminPayments.razor` (`/admin/payments`)
    - `VenueAdminCalendar.razor` (`/admin/calendar`)
    - `VenueAdminNotifications.razor` (`/admin/notifications`)
- **bUnit Coverage (`VenueAdminDashboardTests.cs`)**:
  - Keep existing test verifying branding, seat quota, and team members.
  - Add bUnit tests verifying:
    - `VenueAdminDashboard` renders `<VenueAdminNav />` (`[data-testid='venue-admin-nav']`) with all 9 admin section links, editorial hero eyebrow, and `.btn-luxury` buttons (`Save Settings`, `Add Venue Admin`, and `.btn-luxury--outline` member toggle buttons).
    - `VenueAdminNav` marks the current route active with `aria-current="page"` when rendered at `/admin` vs `/admin/catalog`.

### Out of Scope
- Any backend, `IVenueAdminService`, DTO, endpoint, database, or authorization-policy changes.
- Deep CSS rewrite of the 8 `/admin/*` subpage `.razor.css` files (scheduled for subsequent slices so each slice stays focused and reviewable).
- Changes to `MainLayout.razor`, `SiteHeader.razor`, `SiteFooter.razor`, or `wwwroot/css/app.css`.
- SuperAdmin routes (`/superadmin/*`).

### Target Files
> Edit or create ONLY these files:
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Homepage/VenueAdminHomepage.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/VenueAdminCatalog.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Gallery/VenueAdminGallery.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/VenueAdminTours.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/VenueAdminPipeline.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/VenueAdminPayments.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Calendar/VenueAdminCalendar.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Notifications/VenueAdminNotifications.razor`
- `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/VenueAdminDashboardTests.cs`

---

## 2. Design Tokens & CSS Gate Rules

- **Non-Reference Routes**: `/admin`, `/admin/*` *(no reference capture; run `verify-slice.ps1 -SkipVisual`)*
- **Allowed `app.css` Tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`
  - Typography: `--font-heading`, `--font-body`
  - Layout & Radii: `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared button utilities from `app.css`: `.btn-luxury`, `.btn-luxury--gold`, `.btn-luxury--outline`
- **Deterministic CSS Gate Requirements**:
  - **ZC1001**: No inline `style="..."` attributes in `.razor` files.
  - **ZC1002**: No hard-coded hex colors (`#...`) in `.razor.css` files; use `var(--...)` or `color-mix(in srgb, var(--...) X%, transparent)`.
  - **ZC1003**: No hard-coded `px` values for `padding`, `margin`, or `gap`; use `var(--space-*)` or `rem`.
  - **ZC1004**: Every `var(--...)` must be defined in `wwwroot/css/app.css`.
  - **ZC1005**: No Bootstrap or Tailwind utility class names.
  - **Touch Targets & A11y**: All interactive controls `min-height: 44px`; visible `:focus-visible` outlines; `aria-current="page"` on active nav item.

---

## 3. Behavior (Gherkin for bUnit)

```gherkin
Feature: Venue Admin Dashboard polish and shared navigation shell

  Scenario: VenueAdminDashboard renders editorial hero, shared nav shell, and luxury buttons
    Given IVenueAdminService returns venue settings and team data
    When VenueAdminDashboard renders
    Then it renders the editorial eyebrow, venue heading, seat quota badge, and "[data-testid='venue-admin-nav']" with all 9 admin section links
    And primary submit actions use ".btn-luxury" while member status toggles use ".btn-luxury.btn-luxury--outline"

  Scenario: VenueAdminNav highlights the active admin route with aria-current
    Given NavigationManager is navigated to "/admin/catalog"
    When VenueAdminNav renders
    Then the "/admin/catalog" link has aria-current="page"
    And the "/admin" link does not have aria-current="page"
```

---

## 4. Subtasks

- [x] **Stage 2 (Spec)**: Scope `VenueAdminNav`, `VenueAdminDashboard` polish, `/admin/*` shell integration, and bUnit scenarios
- [x] **Stage 3 (Red)**: Add bUnit tests in `VenueAdminDashboardTests.cs`
- [x] **Stage 4 (Green)**: Implement `VenueAdminNav`, polish `VenueAdminDashboard`, and mount `<VenueAdminNav />` across all `/admin/*` subpages
- [x] **Stage 5 (Verify & Repair)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-52.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, ZC1001–ZC1005: 100% green)
- [x] **Stage 6 (Review & Commit)**: Run Pass-1 local diff review (`qwen3:8b` `16384`: 0 High findings), mark `Done`, commit, and refresh `.ai/repo-map.md`
