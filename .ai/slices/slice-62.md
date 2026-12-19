# Slice 62: Dynamic SiteHeader/SiteFooter & VenueAdmin Navigation Editor (`/admin/navigation`)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(consumes existing `ICmsService` contracts from Slice 61; zero backend, DB, SQL, endpoint, or host changes; preserves locked Oasis Grand Hall storefront header/footer parity)*
- **Track**: Hybrid UI pipeline — `/` header/footer parity verified via `.ai\ui\verify-ui.ps1 -SkipBuild -Routes /` (locked Oasis elements must have `regressions=0`); `/admin/navigation` has **no reference site** and is verified via bUnit + deterministic CSS checks (`verify-slice.ps1 -SlicePath .ai\slices\slice-62.md -SkipVisual`).
- **Owner / Stage**: Stage 2 (Gemini Neon per user override) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`, bUnit) -> Stage 4 Green (Gemini Neon per user override) -> Stage 5 (`verify-slice.ps1 -SkipVisual` + `verify-ui.ps1 -SkipBuild -Routes /`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384` Pass-1; Pass-2 sanity audit per `Risk: Low`)

---

## 1. Scope & Target Files

### In Scope
- **Shared Navigation Defaults & Editor Models (`SiteNavigationEditorModels.cs`)**:
  - `SiteNavigationDefaults`:
    - `MaxHeaderLinks = 7`, `MaxUtilityLinks = 6`, `MaxFooterColumns = 4`, `MaxLinksPerFooterColumn = 10`, `MaxLabelLength = 80`, `MaxUrlLength = 1000`.
    - `StandardRoutes`: built-in storefront route suggestions (`/`, `/weddings-events`, `/gallery`, `/book-a-tour`, `/availability`, `/payment`, `/about`, `/faq`, `/weddings`, `/private-events`, `/portal`, `/login`).
    - `CreateDefault()`: returns the exact Oasis Grand Hall default `SiteNavigationConfigDto` (`Home`, `Weddings & Events`, `Gallery`, `Payment`, `About`; CTA `Book a Tour` -> `/book-a-tour`; Utility `Availability`, `Portal`, `Sign In`; Footer column `Company` -> `Home`, `Gallery`, `Pricing` `/weddings-events`, `Book a Tour`, `About`).
    - `IsSafeHref(string? href)`: defense-in-depth link guard allowing only safe relative paths starting with `/` (excluding `//` and control characters) or `https://` absolute URIs without embedded credentials (`UserInfo`), rejecting `javascript:`, `data:`, `http://`, and protocol-relative `//`.
  - Mutable form models (`SiteNavLinkEditorModel`, `SiteFooterColumnEditorModel`, `SiteNavigationEditorModel`) with `FromConfig(SiteNavigationConfigDto)`, `ToRequest()` (re-indexing `SortOrder` sequentially `0..n-1`), and `MatchesConfig(SiteNavigationConfigDto)` for unsaved-change detection.
- **Dynamic Storefront Header & Footer (`SiteHeader.razor`, `SiteFooter.razor`)**:
  - `SiteHeader.razor`:
    - Add `[Parameter] public SiteNavigationConfigDto? Navigation { get; set; }`.
    - Render visible, safe-URL `HeaderLinks` ordered by `SortOrder` inside `<nav class="site-nav" aria-label="Primary navigation">` with zero whitespace between `<a>` elements so locked Oasis textContent pairing stays identical.
    - Render `PrimaryCta` (`<a class="site-cta btn-luxury">`) only when `IsVisible` and safe URL.
    - Render `<details class="site-utility">` only when at least one visible, safe-URL utility link exists.
    - Apply `target="_blank" rel="noopener noreferrer"` when `OpenInNewTab == true`, omitting both attributes otherwise.
    - Fall back seamlessly to `SiteNavigationDefaults.CreateDefault()` when `Navigation` is null.
  - `SiteFooter.razor`:
    - Add `[Parameter] public IReadOnlyList<SiteFooterColumnDto>? FooterColumns { get; set; }`.
    - Render each column ordered by `SortOrder` that has a non-empty `Heading` and at least one visible safe-URL link (links ordered by `SortOrder`), applying `target="_blank" rel="noopener noreferrer"` when `OpenInNewTab == true`.
    - Fall back seamlessly to `SiteNavigationDefaults.CreateDefault().FooterColumns` when `FooterColumns` is null.
    - Preserve existing brand lockup, `Contact Us` column (Google Maps, tel, mailto), and bottom copyright/attribution unchanged.
- **Dynamic Layout Wiring & Authorized Draft Preview (`MainLayout.razor`, `MainLayout.razor.css`)**:
  - Add `@using ZeroCoolVenue.Shared.UI.Features.Cms` in `_Imports.razor`.
  - Inject `ICmsService CmsService` and `IAuthorizationService AuthorizationService` in `MainLayout.razor`.
  - On `IsPlatformRoot == true`: skip `HomePageService`, `CmsService`, and preview authorization completely.
  - On tenant hosts:
    - Detect `?preview=true` from `NavigationManager.Uri`.
    - Enforce strict fail-closed preview authorization: only request `includeDraftPreview: true` when `AuthenticationStateTask` yields an authenticated user AND `AuthorizationService.AuthorizeAsync(user, resource: null, policyName: AppPolicies.RequireVenueAdmin)` succeeds; otherwise always load published navigation (`includeDraftPreview: false`).
    - Pass `_navigation` to `SiteHeader` (`Navigation="_navigation"`), `SiteFooter` (`FooterColumns="_navigation?.FooterColumns"`), and render the mobile slide-in drawer (`#site-mobile-drawer`) from the same visible header links, utility links, and primary CTA.
    - When `_isPreviewMode == true`, display a compact, token-styled banner `[data-testid="nav-preview-banner"]` (`role="status"`) indicating unpublished navigation draft preview with links to `/admin/navigation` and `/` (exit preview).
- **VenueAdmin Navigation Menu Link (`VenueAdminNav.razor`)**:
  - Add `<NavLink href="/admin/navigation">Navigation</NavLink>` to `VenueAdminNav.razor`.
- **VenueAdmin Navigation & Menu Editor (`/admin/navigation`, `VenueAdminNavigation.razor`, `VenueAdminNavigation.razor.css`)**:
  - `@page "/admin/navigation"`, `@attribute [Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, `@rendermode Microsoft.AspNetCore.Components.Web.RenderMode.InteractiveServer`, `@inject ICmsService CmsService`.
  - Loads admin navigation (`GetAdminNavigationAsync`) and optional page route suggestions (`GetAdminPagesAsync`) on initialization.
  - Header hero (`[data-testid="venue-admin-navigation-hero"]`) with draft/published badge (`[data-testid="nav-publish-status"]`), UTC timestamps, `Preview Draft` link (`/?preview=true`, `target="_blank" rel="noopener noreferrer"`, `[data-testid="preview-nav-link"]`), and `Back to Admin` link (`/admin`), followed by `<VenueAdminNav />`.
  - Live inline navigation bar preview (`[data-testid="nav-live-preview"]`) reflecting currently visible header links and primary CTA.
  - Four structured editor sections with Add / Remove / Move Up / Move Down, `Visible` and `Open in new tab` toggles, route `<datalist>` suggestions, and disabled Add buttons at layout-safe caps (`7` header links, `6` utility links, `4` footer columns, `10` links per column):
    1. Header Links (`[data-testid="header-links-section"]`)
    2. Primary CTA Button (`[data-testid="primary-cta-section"]`)
    3. Utility / Account Menu Links (`[data-testid="utility-links-section"]`)
    4. Footer Columns (`[data-testid="footer-columns-section"]`)
  - Action bar (`[data-testid="nav-editor-actions"]`):
    - **Save Draft** (`[data-testid="save-draft-btn"]`): invokes `CmsService.SaveNavigationDraftAsync(...)` and displays `[role="status"]` or `[role="alert"]`.
    - **Publish Navigation** (`[data-testid="publish-nav-btn"]`): saves pending local form edits first (if any, aborting publish on validation error), then invokes `CmsService.PublishNavigationAsync(...)`, updates status badge to published, and displays `[role="status"]` or `[role="alert"]`.
    - **Reset to Defaults** (`[data-testid="reset-defaults-btn"]`): resets editor form to `SiteNavigationDefaults.CreateDefault()`.
- **Tests**:
  - Create `VenueAdminNavigationTests.cs` covering all Gherkin scenarios for `/admin/navigation`.
  - Update `MainLayoutTests.cs` and `PlatformLandingTests.cs` for `ICmsService` + `IAuthorizationService` DI and add dynamic header/footer/drawer and authorized vs unauthorized `?preview=true` bUnit coverage.
  - Update the 9 existing VenueAdmin bUnit tests asserting `venue-admin-nav` link count from `9` to `10`.

### Out of Scope
- Changes to `ICmsService`, `CmsService`, `CmsEndpoints`, EF Core entities, SQL schema, or Oasis seed data (completed in Slice 61).
- Changes to global stylesheets or legacy reference-matched header/footer CSS rules.
- CMS page/block editor (`/admin/pages`), block renderer components, media library `UsageScope`, or Style Studio (`/admin/design`) (Slices 63–66).

### Target Files
> Edit or create ONLY these files:
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/SiteNavigationEditorModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminNavigation.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminNavigation.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/VenueAdminNavigationTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/SiteHeader.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/SiteFooter.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Platform/PlatformLandingTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/VenueAdminDashboardTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Homepage/VenueAdminHomepageTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/VenueAdminCatalogTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Gallery/VenueAdminGalleryTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Tours/BookTourUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Calendar/VenueAdminCalendarTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Notifications/VenueAdminNotificationsTests.cs`

---

## 2. Existing Contracts Consumed (Read-Only)

All contracts already exist in `ZeroCoolVenue.Shared.UI.Features.Cms` (no contract changes):
- `SiteNavLinkDto(string Label, string Href, bool IsVisible = true, int SortOrder = 0, bool OpenInNewTab = false)`
- `SiteFooterColumnDto(string Heading, IReadOnlyList<SiteNavLinkDto> Links, int SortOrder = 0)`
- `SiteNavigationConfigDto(IReadOnlyList<SiteNavLinkDto> HeaderLinks, SiteNavLinkDto PrimaryCta, IReadOnlyList<SiteNavLinkDto> UtilityLinks, IReadOnlyList<SiteFooterColumnDto> FooterColumns)`
- `SiteNavigationResponse(SiteNavigationConfigDto Draft, SiteNavigationConfigDto Published, bool HasUnpublishedChanges, DateTimeOffset? UpdatedAtUtc, DateTimeOffset? PublishedAtUtc)`
- `UpdateSiteNavigationRequest(IReadOnlyList<SiteNavLinkDto> HeaderLinks, SiteNavLinkDto PrimaryCta, IReadOnlyList<SiteNavLinkDto> UtilityLinks, IReadOnlyList<SiteFooterColumnDto> FooterColumns)`
- `CmsPageSummaryResponse(Guid Id, string Slug, string Title, string? MetaDescription, bool IsBuiltIn, bool IsEnabled, bool IncludeInSitemap, string Status, bool HasUnpublishedChanges, int SortOrder, DateTimeOffset UpdatedAtUtc, DateTimeOffset? PublishedAtUtc)`
- `CmsResult.Ok(value)` / `CmsResult.Fail<T>(statusCode, message)`
- `ICmsService`:
  - `GetPublicNavigationAsync(bool includeDraftPreview = false, CancellationToken cancellationToken = default)`
  - `GetAdminNavigationAsync(CancellationToken cancellationToken = default)`
  - `SaveNavigationDraftAsync(UpdateSiteNavigationRequest request, CancellationToken cancellationToken = default)`
  - `PublishNavigationAsync(CancellationToken cancellationToken = default)`
  - `GetAdminPagesAsync(CancellationToken cancellationToken = default)`

---

## 3. Reference, Tokens & CSS Gate

- **Route(s)**: `/` (Oasis reference regression check via `verify-ui.ps1 -SkipBuild -Routes /`), `/admin/navigation` (no reference capture -> `-SkipVisual` on `verify-slice.ps1`).
- **Viewports** (mobile-first): 375 / 768 / 1280.
- **Allowed design tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`
  - Typography: `--font-heading`, `--font-body`
  - Layout & radii: `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared utilities: `.btn-luxury`, `.btn-luxury--outline`
- **Gate rules**:
  - ZC1001: zero inline `style="..."` attributes (except existing `zc-allow-inline-style` shell variables on `MainLayout.razor`).
  - ZC1002: zero hard-coded hex colors in component stylesheets.
  - ZC1003: zero hard-coded `px` values on `margin`/`padding`/`gap`/`inset`/`border-radius` in component stylesheets.
  - ZC1004: only use tokens defined in global design tokens or local custom properties.
  - ZC1005: zero Bootstrap/Tailwind classes.
  - Mobile & a11y: pure CSS Grid/Flexbox, `min-height: 44px` on interactive controls, visible `:focus-visible`, zero horizontal overflow on 375px viewports.

---

## 4. Behavioral Acceptance Criteria (Gherkin for bUnit)

```gherkin
Feature: Dynamic SiteHeader/SiteFooter navigation and VenueAdmin navigation editor

  Scenario: MainLayout wires tenant published navigation into SiteHeader, mobile drawer, and SiteFooter
    Given ICmsService.GetPublicNavigationAsync(false) returns custom header links (including one hidden link and one external new-tab link), custom primary CTA, utility links, and two footer columns
    When MainLayout renders on a tenant host
    Then SiteHeader nav and the mobile drawer render only visible header links in SortOrder with rel="noopener noreferrer" on new-tab links
    And SiteHeader renders the custom primary CTA and visible utility links
    And SiteFooter renders both custom footer columns in SortOrder before the Contact Us column

  Scenario: MainLayout enforces VenueAdmin authorization before loading draft preview navigation
    Given a user navigates to "/?preview=true" on a tenant host
    When the user is anonymous or fails AppPolicies.RequireVenueAdmin authorization
    Then MainLayout calls ICmsService.GetPublicNavigationAsync(false) and does not render "[data-testid='nav-preview-banner']"
    When the user is authenticated and passes AppPolicies.RequireVenueAdmin authorization
    Then MainLayout calls ICmsService.GetPublicNavigationAsync(true) and renders "[data-testid='nav-preview-banner']" with the draft links

  Scenario: SiteHeader and SiteFooter reject unsafe javascript URLs and fall back safely when CMS service fails
    Given ICmsService.GetPublicNavigationAsync returns a failure result or a link with "javascript:alert(1)"
    When MainLayout renders
    Then unsafe javascript links are never rendered into anchor href attributes
    And when navigation fails to load, SiteHeader and SiteFooter render the Oasis default navigation links

  Scenario: VenueAdminNavigation loads draft navigation, edits links and footer columns, and saves draft
    Given ICmsService.GetAdminNavigationAsync returns the seeded Oasis navigation with HasUnpublishedChanges = false
    When VenueAdminNavigation renders at /admin/navigation
    Then it displays the editorial hero, VenueAdminNav (10 links), Preview Draft link to "/?preview=true", and editable header, CTA, utility, and footer sections
    When the admin adds a header link ("Corporate Events" -> "/corporate-events"), reorders links, and clicks "[data-testid='save-draft-btn']"
    Then ICmsService.SaveNavigationDraftAsync is invoked with sequential SortOrder values including "Corporate Events"
    And "[role='status']" confirms the draft was saved and "[data-testid='nav-publish-status']" shows unpublished changes

  Scenario: VenueAdminNavigation enforces layout-safe caps and publishes draft navigation
    Given VenueAdminNavigation has loaded navigation with HasUnpublishedChanges = true
    When the admin adds header links up to the cap of 7
    Then "[data-testid='add-header-link-btn']" becomes disabled at 7 links
    When the admin clicks "[data-testid='publish-nav-btn']"
    Then ICmsService.PublishNavigationAsync is invoked
    And "[data-testid='nav-publish-status']" updates to published and "[role='status']" confirms publication

  Scenario: VenueAdminNavigation surfaces load, save, and publish errors via alert banners
    Given ICmsService.GetAdminNavigationAsync fails with 500 "Unable to load navigation."
    When VenueAdminNavigation renders
    Then "[role='alert']" displays "Unable to load navigation."
    And when SaveNavigationDraftAsync returns 400 "HeaderLinks cannot contain more than 7 items."
    Then "[role='alert']" displays "HeaderLinks cannot contain more than 7 items." and PublishNavigationAsync is not called
```

---

## 5. Subtasks

- [x] **Stage 2 (Spec)**: Slice 62 scoped (dynamic `SiteHeader`/`SiteFooter`/`MainLayout` + `/admin/navigation`, tokens, 6 bUnit Gherkin scenarios)
- [x] **Stage 3 (Red)**: Run local `qwen2.5-coder:7b` (`num_ctx: 8192`) to generate failing bUnit tests in `VenueAdminNavigationTests.cs`; confirm Red phase *(local 7B run + bUnit/CmsResult alignment; Red confirmed 7x `CS0246`)*
- [x] **Stage 4 (Green)**: Implement `SiteNavigationEditorModels.cs`, `VenueAdminNavigation.razor`, `VenueAdminNavigation.razor.css`, dynamic `SiteHeader`/`SiteFooter`/`MainLayout`, `VenueAdminNav.razor`, and update existing tests
- [x] **Stage 5 (Verify & Repair)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-62.md -SkipVisual` (build `-warnaserror`, tests, ZC1001–ZC1005) and `.\.ai\ui\verify-ui.ps1 -SkipBuild -Routes /` (stylelint 54 files green, footer `<ul>` paired cleanly, `regressions=0` on locked Oasis header/footer)
- [x] **Stage 6 Pass-1**: Run local `qwen3:8b` (`-Stage Review`, `16384`, 0 High across all 3 production batches) + `gemma4:e4b` (`-Stage Review2`, `16384`, `PASS` across all 3 production batches) with `-IncludeUiRules` on staged production diffs
- [x] **Stage 6 Pass-2**: Gemini Neon sanity & security audit (`Risk: Low`, zero Stage 5 escalations; hardened `MainLayout.IsPreviewRequested` against malformed percent-encoding and re-verified `verify-slice.ps1 -SkipVisual` 100% green)
- [x] **Commit & Map**: Commit Slice 62 and run `.\.ai\update-repo-map.ps1`

## 6. Budget

- Local iterations <= 2 (admin route has no visual gate; `/` verified via `verify-ui.ps1 -SkipBuild -Routes /`); stalled -> Expert Fix (`qwen3-coder:30b` Q2_K, memory-checked) -> one frontier escalation if still red, then `lessons.md` entry.
