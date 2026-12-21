# Slice 66: Site-Wide Design & Style Studio (`/admin/design`) & SuperAdmin Cross-Tenant CMS Management (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(extends `IHomePageService`, `ICmsService`, `IGalleryMediaService`, `PlatformAdminEndpoints`, `HomePageEndpoints`, `TenantThemeConfig`/`TenantThemeSnapshot`, and cross-tenant `IgnoreQueryFilters()` backend methods with `AppPolicies.RequireAdministrator` authorization)*
- **Track**: Hybrid UI pipeline — `/` locked Oasis header parity verified via `.\.ai\ui\verify-ui.ps1 -SkipBuild -Routes /` (`regressions=0`, stylelint clean); `/admin/design` and `/superadmin/tenants/{TenantId:guid}` CMS panels have **no reference site** and are verified via xUnit + bUnit + integration tests + deterministic CSS checks (`verify-slice.ps1 -SlicePath .ai\slices\slice-66.md -SkipVisual`).
- **Owner / Stage**: Stage 2 (Gemini Neon XHigh — user override for Opus) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini Neon XHigh — user override for Sonnet) -> Stage 5 (`verify-slice.ps1 -SkipVisual` + `verify-ui.ps1 -SkipBuild -Routes /`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384` Pass-1 -> Gemini Neon XHigh Pass-2 audit)

---

## 1. Scope & Target Files

### In Scope
- **Expanded `ThemeJson` Style Tokens & Chrome Variants (`HeaderVariants`, `FooterVariants`)**:
  - Add `HeaderVariants` (`floating`, `solid`, `centered`) and `FooterVariants` (`classic`, `compact`, `centered`) in `TenantThemeSnapshot.cs` with optional defaulted properties `HeaderVariant = HeaderVariants.Floating` and `FooterVariant = FooterVariants.Classic` on `TenantThemeSnapshot`, `TenantThemeConfig`, `HomePageStyleDto`, and `HomePageStyleEditorModel`.
  - Expand `HomePageEditorPresets` with 5 curated Google Font pairings (using fonts already preloaded in App layout), descriptor lists for `ButtonShapeOptions`, `HeaderVariantOptions`, and `FooterVariantOptions`, and reset `HeaderVariant`/`FooterVariant` in `ApplyOasisStylePreset`.
  - Add `HomePageStyleEditorModel.FromDto` / `ToDto` helpers.
  - Wire `HeaderVariant` and `FooterVariant` through `TenantResolver`, `MainLayout`, `SiteHeader`, `SiteFooter`, and token-driven variant rules in the global stylesheet while keeping default `floating` / `classic` classes and styles 100% identical to Oasis Grand Hall (`regressions=0`).
  - Preserve extended `TenantThemeConfig` fields (`HeaderByline`, `SurfaceWarmColor`, `ErrorColor`, `ButtonShape`, `EnableAnimations`, overlay opacities, section backgrounds, `HeaderVariant`, `FooterVariant`) when `VenueAdminService.UpdateSettingsAsync` updates core branding settings.
- **Dedicated Site-Wide Design & Style Backend & Endpoints**:
  - Extend `IHomePageService` + `HomePageService` with `GetAdminStyleAsync`, `UpdateAdminStyleAsync`, `GetTenantStyleAsync(Guid tenantId)`, and `UpdateTenantStyleAsync(Guid tenantId, HomePageStyleDto style)` so design updates validate hex colors, fonts, button shape, header/footer variants, overlay opacities, and safe URLs, update `ThemeJson` + `Tenant.Name` without modifying `HomePageConfigJson`, and evict `ITenantResolver` slug and host caches.
  - Map `GET/PUT /api/admin/design` (`AppPolicies.RequireVenueAdmin`) in `HomePageEndpoints` and `GET/PUT /api/superadmin/tenants/{tenantId:guid}/design` (`AppPolicies.RequireAdministrator`) in `PlatformAdminEndpoints`.
- **Cross-Tenant SuperAdmin CMS & Tenant-Scoped Media Backend**:
  - Extend `ICmsService` + `CmsService` with tenant-scoped methods (`GetTenantPagesAsync`, `GetTenantPageByIdAsync`, `CreateTenantPageAsync`, `SaveTenantPageDraftAsync`, `PublishTenantPageAsync`, `UnpublishTenantPageAsync`, `DeleteTenantPageAsync`, `GetTenantNavigationAsync`, `SaveTenantNavigationDraftAsync`, `PublishTenantNavigationAsync`). All queries verify target tenant existence (`404` when missing) and use `.IgnoreQueryFilters()` paired with explicit `p.TenantId == tenantId` filtering on every read/write/delete to prevent cross-tenant IDOR.
  - Extend `IGalleryMediaService` + `GalleryMediaService` with `QueryTenantMediaAsync`, `UploadTenantMediaWithPosterAsync`, and `CreateTenantVideoEmbedAsync` (all strictly scoped to `tenantId` with `IgnoreQueryFilters()` + tenant storage prefix `tenants/{slug}/...`).
  - Expose cross-tenant SuperAdmin CMS & media endpoints under `/api/superadmin/tenants/{tenantId:guid}/cms/*`, `/design`, `/media` (optional query filters), and `/media/embed` in `PlatformAdminEndpoints`, strictly protected by `AppPolicies.RequireAdministrator` (and root-domain middleware lockdown).
  - Add optional `[Parameter] public Guid? TenantId { get; set; }` to `MediaPickerModal` so it queries/uploads/embeds for the specified tenant when used in SuperAdmin portals while keeping existing VenueAdmin behavior unchanged.
- **VenueAdmin Site-Wide Design & Style Studio (`/admin/design`)**:
  - Reusable `SiteStyleStudioPanel` providing brand & section colors, curated Google Font pairings, heading/body font controls, button shapes (`pill`/`rounded`/`square`), header variants (`floating`/`solid`/`centered`), footer variants (`classic`/`compact`/`centered`), motion/animation toggle, overlay opacities, logo & favicon pickers wired to `MediaPickerModal`, dynamic live preview swatch (`data-testid="design-live-preview"`), reset-to-defaults, and save controls.
  - Dedicated `VenueAdminDesignStudio` page at `@page "/admin/design"` (`AppPolicies.RequireVenueAdmin`, `InteractiveServer`) with editorial hero, `<VenueAdminNav />`, and `<SiteStyleStudioPanel />`.
  - Add `<NavLink href="/admin/design">Design &amp; Style</NavLink>` to `VenueAdminNav` (12 links total) and update all 11 existing VenueAdmin UI test nav count assertions from `11` to `12`.
- **SuperAdmin Cross-Tenant CMS Management Panel (`/superadmin/tenants/{TenantId:guid}` & `/superadmin/tenants/{TenantId:guid}/cms`)**:
  - `SuperAdminTenantCmsPanel` (`AppPolicies.RequireAdministrator`, `InteractiveServer`) embedded in `SuperAdminTenantDetail` (mirroring the SuperAdmin tenant homepage panel pattern) with three tabs:
    1. **CMS Pages** (`SuperAdminTenantPagesEditor`): list pages, create custom page, toggle enabled/sitemap, delete custom page, and inline structured block builder (reusing `CmsBlockEditorCard` + tenant-scoped `MediaPickerModal`) with Save Draft, Publish, and Unpublish.
    2. **Navigation** (`SuperAdminTenantNavigationEditor`): edit header links, primary CTA, utility links, and footer columns with Save Draft, Publish Navigation, and Reset to Defaults.
    3. **Design & Style**: embeds `SiteStyleStudioPanel` scoped to `TenantId` with tenant-scoped `MediaPickerModal`.

### Out of Scope
- Database schema / EF Core migrations (all new style fields serialize inside existing `Tenant.ThemeJson` `jsonb` column).
- Changes to Oasis Grand Hall reference storefront content or locked header/footer CSS rules in `SiteHeader` / `SiteFooter` isolated stylesheets.
- Post-v1 roadmap items (SaaS subscription billing, ACME TLS provisioning, digital contracts).

### Target Files
> Edit or create ONLY these files:
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/SiteStyleStudioPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/SiteStyleStudioPanel.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/VenueAdminDesignStudio.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/VenueAdminDesignStudio.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantCmsPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantCmsPanel.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantPagesEditor.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantPagesEditor.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantNavigationEditor.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantNavigationEditor.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Theming/VenueAdminDesignStudioTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminTenantCmsPanelTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminCmsEndpointsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/TenantThemeSnapshot.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/GalleryModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/MediaPickerModal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/SiteHeader.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/SiteFooter.razor`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/css/app.css`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolver.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageService.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Cms/CmsService.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryMediaService.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminService.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminTenantDetailTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Calendar/VenueAdminCalendarTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/VenueAdminNavigationTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/VenueAdminPagesTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Gallery/VenueAdminGalleryTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Homepage/VenueAdminHomepageTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Notifications/VenueAdminNotificationsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/VenueAdminCatalogTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Tours/BookTourUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/VenueAdminDashboardTests.cs`

---

## 2. Contracts & Authorization Surface

- **Platform Admin Policy**: `AppPolicies.RequireAdministrator` (requires `AppRoles.Administrator` + `SameTenantRequirement`, combined with `TenantResolutionMiddleware` blocking `/superadmin` and `/api/superadmin` with `404` on non-localhost tenant hosts).
- **VenueAdmin Policy**: `AppPolicies.RequireVenueAdmin` (requires `VenueAdmin` or `Administrator` + `SameTenantRequirement`).
- **New `IHomePageService` methods**:
  - `GetAdminStyleAsync(CancellationToken)`
  - `UpdateAdminStyleAsync(HomePageStyleDto style, CancellationToken)`
  - `GetTenantStyleAsync(Guid tenantId, CancellationToken)`
  - `UpdateTenantStyleAsync(Guid tenantId, HomePageStyleDto style, CancellationToken)`
- **New `ICmsService` cross-tenant methods**:
  - `GetTenantPagesAsync(Guid tenantId, CancellationToken)`
  - `GetTenantPageByIdAsync(Guid tenantId, Guid pageId, CancellationToken)`
  - `CreateTenantPageAsync(Guid tenantId, CreateCmsPageRequest request, CancellationToken)`
  - `SaveTenantPageDraftAsync(Guid tenantId, Guid pageId, SaveCmsPageDraftRequest request, CancellationToken)`
  - `PublishTenantPageAsync(Guid tenantId, Guid pageId, CancellationToken)`
  - `UnpublishTenantPageAsync(Guid tenantId, Guid pageId, CancellationToken)`
  - `DeleteTenantPageAsync(Guid tenantId, Guid pageId, CancellationToken)`
  - `GetTenantNavigationAsync(Guid tenantId, CancellationToken)`
  - `SaveTenantNavigationDraftAsync(Guid tenantId, UpdateSiteNavigationRequest request, CancellationToken)`
  - `PublishTenantNavigationAsync(Guid tenantId, CancellationToken)`
- **New `IGalleryMediaService` cross-tenant methods**:
  - `QueryTenantMediaAsync(Guid tenantId, MediaLibraryFilter? filter = null, CancellationToken)`
  - `UploadTenantMediaWithPosterAsync(Guid tenantId, UploadGalleryMediaRequest request, Stream content, UploadMediaPosterRequest? posterRequest, Stream? posterContent, CancellationToken)`
  - `CreateTenantVideoEmbedAsync(Guid tenantId, CreateVideoEmbedRequest request, CancellationToken)`

---

## 3. Reference, Tokens & CSS Gate

- **Route(s)**: `/` (locked Oasis header regression check via `verify-ui.ps1 -SkipBuild -Routes /`), `/admin/design` and `/superadmin/tenants/{TenantId:guid}` (admin routes without reference site -> `-SkipVisual` on `verify-slice.ps1`).
- **Viewports** (mobile-first): 375 / 768 / 1280.
- **Allowed design tokens (ZC1004)**:
  - `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--section-footer-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth` (plus local custom properties).
- **Gate rules**: ZC1001 (no inline styles; `zc-allow-inline-style` permitted only on dynamic CSS-variable preview container mirroring `MainLayout`), ZC1002 (no hard-coded hex colors in component stylesheets), ZC1003 (no hard-coded px spacing/radius in component stylesheets), ZC1004 (defined vars only), ZC1005 (no Bootstrap/Tailwind classes), stylelint clean, `min-height: 44px` touch targets, visible `:focus-visible`.

---

## 4. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Site-Wide Design & Style Studio and SuperAdmin Cross-Tenant CMS Management

  Scenario: VenueAdminDesignStudio renders style controls, updates live preview, picks logo/favicon via MediaPickerModal, resets defaults, and saves
    Given IHomePageService.GetAdminStyleAsync returns the venue's current HomePageStyleDto
    And IGalleryMediaService.QueryAdminMediaAsync returns venue image assets
    When VenueAdminDesignStudio renders at /admin/design
    Then VenueAdminNav renders 12 navigation links including "/admin/design"
    And the live preview swatch reflects the current brand colors, fonts, button shape, header/footer variants, and animations state
    When the admin picks a logo and favicon through MediaPickerModal, selects a Google Font pairing, sets HeaderVariant "solid", FooterVariant "compact", ButtonShape "rounded", disables animations, and submits
    Then IHomePageService.UpdateAdminStyleAsync is invoked with the updated HomePageStyleDto and "[role='status']" confirms save
    When the admin clicks Reset to Defaults
    Then Oasis default colors, fonts, pill button shape, floating header, classic footer, and animations enabled are restored in the studio

  Scenario: MainLayout applies header and footer chrome variants while preserving default Oasis classes
    Given TenantThemeSnapshot uses default HeaderVariant "floating" and FooterVariant "classic"
    When MainLayout renders on "/"
    Then SiteHeader renders class "site-header" without variant modifiers and SiteFooter renders class "site-footer"
    When TenantThemeSnapshot sets HeaderVariant "solid" and FooterVariant "centered"
    Then SiteHeader includes "site-header--solid" and SiteFooter includes "site-footer--centered"

  Scenario: SuperAdminTenantCmsPanel manages a target tenant's CMS pages, navigation, and site-wide style from /superadmin/tenants/{TenantId}
    Given ICmsService, IHomePageService, and IGalleryMediaService return data for target TenantId
    When SuperAdminTenantCmsPanel renders for TenantId
    Then the CMS Pages tab lists pages, creates custom pages, edits blocks with tenant-scoped MediaPickerModal, saves draft, publishes, unpublishes, and deletes custom pages using TenantId
    When the SuperAdmin switches to the Navigation tab and saves and publishes navigation
    Then ICmsService.SaveTenantNavigationDraftAsync and PublishTenantNavigationAsync are called with TenantId
    When the SuperAdmin switches to the Design & Style tab and saves style changes
    Then IHomePageService.UpdateTenantStyleAsync is called with TenantId and the updated HomePageStyleDto

  Scenario: SuperAdmin cross-tenant CMS and Design APIs enforce Administrator auth, root-domain isolation, and strict tenant scoping
    Given Oasis Grand Hall and Grandview Manor exist with separate CMS pages and navigation
    When an authenticated Administrator on the root domain manages Grandview's design, CMS pages, navigation, and media embeds
    Then Grandview's ThemeJson, CmsPages, and SiteNavigationJson update without modifying Oasis or Grandview's HomePageConfigJson
    And attempting to read, edit, publish, or delete an Oasis page via Grandview's tenant route returns 404 Not Found
    And anonymous callers receive 401 Unauthorized, VenueAdmin callers on root domain receive 403 Forbidden, and tenant-domain calls to /api/superadmin receive 404 Not Found
```

---

## 5. Subtasks

- [x] **Stage 2 (Spec)**: Authored `.ai/slices/slice-66.md` (`Type: UI`, `Risk: High`) with target files, contracts, security invariants, tokens, and Gherkin scenarios (Gemini Neon XHigh override logged)
- [x] **Stage 3 (Red)**: Ran local `qwen2.5-coder:7b` (`num_ctx: 8192`) + bUnit/integration test alignment (`VenueAdminDesignStudioTests`, `SuperAdminTenantCmsPanelTests`, `SuperAdminCmsEndpointsTests`, `MainLayoutTests`); confirmed Red phase (`CS0103`)
- [x] **Stage 4 (Green)**: Implemented expanded `ThemeJson` style studio backend (`HeaderVariant`/`FooterVariant`, `GetAdminStyleAsync`/`UpdateAdminStyleAsync`/`GetTenantStyleAsync`/`UpdateTenantStyleAsync`, `/api/admin/design`, `/api/superadmin/tenants/{tenantId}/design`, settings preservation), cross-tenant SuperAdmin CMS & media methods/endpoints (`IgnoreQueryFilters()` + `TenantId` guards + `AppPolicies.RequireAdministrator`), `SiteStyleStudioPanel`, `VenueAdminDesignStudio`, `SuperAdminTenantCmsPanel` (Pages/Navigation/Design), tenant-scoped `MediaPickerModal`, `VenueAdminNav` link (`11` -> `12`), and test updates (Gemini Neon XHigh override logged)
- [x] **Stage 5 (Verify)**: Passed `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-66.md -SkipVisual` (`dotnet build -warnaserror`, full `dotnet test` 289/289, ZC1001–ZC1005 on 17 files) and `.\.ai\ui\verify-ui.ps1 -SkipBuild -Routes /` (stylelint clean on 68 CSS files, locked Oasis `/` header `regressions=0`)
- [x] **Stage 6 Pass-1**: Ran local `qwen3:8b` (`-Stage Review`) + `gemma4:e4b` (`-Stage Review2`, `PASS` across all 6 batches) at `num_ctx: 16384`
- [x] **Stage 6 Pass-2**: Architectural, multi-tenant isolation, accessibility, and security audit on `git diff --staged` (Gemini Neon XHigh override logged) — **PASS** *(hardened live-preview CSS font/variant/opacity sanitization with bUnit coverage, backfilled `MediaAlt` on video/item picks, added quick Sitemap toggle in SuperAdmin pages editor, verified IDOR `404` & root-domain lockdown; re-verified `verify-slice.ps1` + `verify-ui.ps1` 100% green)*
- [x] **Finalize**: Marked `slice-66.md` `Done`, refreshed `.ai/repo-map.md`, committed, and pushed `content-management-system` to `origin`

## 6. Budget

- Local iterations <= 2 (admin routes have no visual gate; `/` verified via `verify-ui.ps1 -SkipBuild -Routes /`); stalled -> Expert Fix (`qwen3-coder:30b` Q2_K, memory-checked) -> one frontier escalation if still red, then `lessons.md` entry.
