# Slice 71: CMS Editor Language Tabs, Venue Language Settings, Completeness & Staleness UI (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(reuses existing `ILocalizationService` contract from Slice 69 without adding new auth policies, DB schema, or HTTP endpoints; wires `MarkSourceUpdatedAsync` into canonical English save paths and adds VenueAdmin localization UI)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — substituted with Gemini per user preference) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High — or Gemini substitute) -> Stage 5 (`verify-slice.ps1 -SkipVisual`, CSS + build + test gates) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b`)

---

## 1. Scope & Target Files

### In Scope
- **Per-Venue Language Settings UI**: Interactive `VenueLanguageSettingsPanel` embedded inside Venue Admin Settings (`/admin`) allowing a `VenueAdmin` to view all active platform languages, see English (`en-US`) locked on as the canonical source language, toggle additional languages (`es-US`, `bn`, `ne`, or any SuperAdmin-added language), save via `ILocalizationService.UpdateTenantEnabledLanguagesAsync`, and see whether the public language dropdown is active.
- **Reusable `TranslationLanguageTabs` Component**: Accessible tablist (`role="tablist"`, `role="tab"`, `aria-selected`) displayed across localizable VenueAdmin editors whenever the tenant has more than one enabled language (hidden on English-only venues so existing UX stays unchanged). Shows:
  - Per-language completeness pill (`Source`, `Translated`, `Draft`, `Fallback`)
  - In-memory unsaved-work badge (`Unsaved`) when the editor holds unsaved changes for a tab
  - Visible non-blocking staleness indicator (`Out of date`) on tabs where `IsStale == true`, plus an inline non-blocking warning banner when viewing a stale translation
  - Clear fallback hint explaining that blank fields automatically fall back to English (`en-US`) on the public site
- **Sparse Translation Editor Models (`TranslationEditorModels.cs`)**: Pure mutable editor models + sparse payload serializers for all 5 localizable entity types (`CmsPage`, `SiteNavigation`, `HomePage`, `VenueSpace`, `EventPackage`) where empty/whitespace fields serialize to `null` (falling back to parent/English) and dirty detection tracks unsaved edits per language tab.
- **Language Tabs Integrated Across All 5 VenueAdmin Editors**:
  - **CMS Pages** (`/admin/pages/{Id}`): Switch between English and enabled language tabs without losing unsaved edits in any tab; edit sparse `CmsPageTranslationPayload` alongside English source hints; Save Translation Draft, Save & Publish Translation, and Preview Localized Draft (`/{prefix}/{slug}?preview=true`).
  - **Navigation & Menus** (`/admin/navigation`): Switch between English and enabled language tabs without losing unsaved edits; edit sparse `SiteNavigationTranslationPayload` (header link labels, primary CTA label, utility link labels, footer column headings & link labels) alongside English source hints; Save Draft / Save & Publish Translation.
  - **Homepage Content** (`/admin/homepage`): Switch between English and enabled language tabs while keeping the English `HomePageEditorPanel` mounted so unsaved English changes are never lost; edit sparse `HomePageTranslationPayload` across all 7 homepage sections; Save Draft / Save & Publish Translation.
  - **Spaces & Packages Catalog** (`/admin/catalog`): Interactive `CatalogTranslationsPanel` (shown when >1 language is enabled) allowing VenueAdmins to pick any Venue Space or Event Package, switch language tabs without losing unsaved work, and save/publish sparse `VenueSpaceTranslationPayload` / `EventPackageTranslationPayload` overlays alongside English source text.
- **Canonical English Staleness Hooks**:
  - Wire `ILocalizationService.MarkSourceUpdatedAsync` (and cross-tenant SuperAdmin fallback) into canonical English write paths in `CmsService` (page draft/publish & navigation draft/publish), `HomePageService` (`UpdateTenantHomePageAsync`), and `StorefrontCatalogService` (`UpdateSpaceAsync` & `UpdatePackageAsync`).
  - Support `Guid.Empty` automatic tenant-singleton entity ID resolution for `HomePage` and `SiteNavigation` inside `LocalizationService` so editors without an explicit `TenantId` DTO property can load/save/publish navigation and homepage translations cleanly.
- **Unit, bUnit & Integration Tests**: Cover sparse editor model serialization, unsaved tab state preservation, non-mutation of English when saving translations, English edit flagging translations stale (`IsStale = true`), re-saving translation clearing staleness (`IsStale = false`), and VenueAdmin language toggle UI.

### Out of Scope
- Fixed public UI chrome string table (`en-US`, `es-US`, `bn`, `ne`) (Slice 72).
- Platform SuperAdmin language management UI (`/superadmin/languages`) (Slice 73).
- Bengali & Devanagari web fonts and Spanish long-string layout polish (Slice 74).
- Translating the CMS admin/editor interface itself (remains English per requirements).
- Adding new links to the 12-item admin navigation bar or modifying legacy `.razor.css` files.

### Target Files
> Only these files may be created or modified in Slice 71.
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/TranslationEditorModels.cs` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/TranslationLanguageTabs.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/TranslationLanguageTabs.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/VenueLanguageSettingsPanel.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/VenueLanguageSettingsPanel.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/CmsPageTranslationEditor.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/CmsPageTranslationEditor.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/SiteNavigationTranslationEditor.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/SiteNavigationTranslationEditor.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/HomePageTranslationEditor.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/HomePageTranslationEditor.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/CatalogTranslationsPanel.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/CatalogTranslationsPanel.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminPageEditor.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminNavigation.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Homepage/VenueAdminHomepage.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/VenueAdminCatalog.razor`
- `src/ZeroCoolVenue.Web/Features/Localization/LocalizationService.cs`
- `src/ZeroCoolVenue.Web/Features/Cms/CmsService.cs`
- `src/ZeroCoolVenue.Web/Features/Homepage/HomePageService.cs`
- `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontCatalogService.cs`
- `tests/ZeroCoolVenue.Tests/Features/Localization/LocalizationEditorModelsAndStalenessTests.cs` *(new)*
- `tests/ZeroCoolVenue.Tests/Features/Localization/LocalizationEditorUiTests.cs` *(new)*

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin`, `/admin/pages/{Id}`, `/admin/navigation`, `/admin/homepage`, `/admin/catalog` *(authenticated VenueAdmin portals — no public Astro reference layout; verified via deterministic CSS checks ZC1001–ZC1005 and bUnit tests)*
- **Scope blocks**: Admin panels & isolated localization components only (public storefront routes unaffected).
- **Viewports**: mobile 375, tablet 768, desktop 1280 (mobile-first pure CSS Grid & Flexbox, >= 2.75rem touch targets on tabs/buttons/checkbox rows).
- **Tokens to use** (strictly defined in `wwwroot/css/app.css` for ZC1001–ZC1005):
  - Colors: `var(--brand-primary)`, `var(--brand-secondary)`, `var(--brand-accent)`, `var(--brand-accent-dark)`, `var(--brand-text)`, `var(--brand-text-soft)`, `var(--surface-warm)`, `var(--brand-error)`, `color-mix(...)`, `currentColor`, `transparent`
  - Spacing & Radii: `var(--space-xs)`, `var(--space-sm)`, `var(--space-md)`, `var(--space-lg)`, `var(--space-xl)`, `var(--btn-radius)`, `var(--card-radius)` (no hard-coded `px` spacing or hex literals)
  - Typography & Motion: `var(--font-heading)`, `var(--font-body)`, `var(--transition-smooth)`
  - Class naming: prefix all new classes with `loc-` (avoid Bootstrap/Tailwind utility names).

### Contracts & Service Behavior
- **No changes to `ILocalizationService` interface signatures.**
- **`LocalizationService` singleton entity ID resolution**:
  - When `entityType` is `LocalizableEntityTypes.HomePage` or `LocalizableEntityTypes.SiteNavigation` and `entityId == Guid.Empty`, resolve `effectiveEntityId = _tenantContext.TenantId.Value` in `GetContentTranslationAsync`, `GetContentTranslationStatusesAsync`, `SaveDraftTranslationAsync`, `PublishTranslationAsync`, and `MarkSourceUpdatedAsync`.
- **Optional DI resolution in Razor**:
  - Existing VenueAdmin pages resolve `ILocalizationService` via `@inject IServiceProvider ServiceProvider` (`ServiceProvider.GetService(typeof(ILocalizationService)) as ILocalizationService`) so all existing bUnit tests that do not register `ILocalizationService` continue passing unchanged.
- **Canonical English write staleness triggers**:
  - `CmsService`: `SavePageDraftForTenantCoreAsync` and `PublishPageForTenantCoreAsync` mark `(CmsPage, pageId)` stale; `SaveTenantNavigationDraftAsync` and `PublishTenantNavigationAsync` mark `(SiteNavigation, tenantId)` stale.
  - `HomePageService`: `UpdateTenantHomePageAsync` marks `(HomePage, tenantId)` stale (`UpdateTenantStyleAsync` does not alter translatable text and does not mark translations stale).
  - `StorefrontCatalogService`: `UpdateSpaceAsync` marks `(VenueSpace, spaceId)` stale; `UpdatePackageAsync` marks `(EventPackage, packageId)` stale.
- **Sparse Translation Editor Models (`TranslationEditorModels.cs`)**:
  - `NormalizeOptional(string? value)`: trims and returns `null` when empty/whitespace.
  - `CmsPageTranslationEditorModel`, `HomePageTranslationEditorModel`, `SiteNavigationTranslationEditorModel`, `VenueSpaceTranslationEditorModel`, `EventPackageTranslationEditorModel`:
    - `FromPayload(TPayload? payload, TEnglishSource source)` initializes editable fields aligned to the English source structure (by `BlockId` for CMS blocks, by index for items/cards/slots/links/amenities/features).
    - `ToPayload()` emits a sparse payload DTO (omitting/nulling blank fields).
    - `ToJson()` serializes deterministically with `DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull`.
    - `MatchesSavedJson(string? savedJson)` compares canonicalized JSON to track per-tab unsaved edits accurately.

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: CMS Editor Language Tabs, Venue Language Settings & Staleness Tracking

  Scenario: Venue admin enables additional storefront languages while English stays locked on
    Given a venue tenant with active platform languages en-US, es-US, bn, and ne and only en-US currently enabled
    When the venue admin opens the language settings panel, checks es-US and bn, and clicks Save Languages
    Then en-US remains checked and disabled as the default source language
    And UpdateTenantEnabledLanguagesAsync is invoked with en-US, es-US, and bn
    And the panel confirms the storefront language dropdown is active

  Scenario: Switching language tabs preserves unsaved work and isolates English from translations
    Given a CMS page editor for a venue with en-US and es-US enabled
    When the venue admin edits the English title without saving, switches to the es-US tab, enters a Spanish title, switches back to en-US, and returns to es-US
    Then the unsaved English title is still intact on the en-US tab and marked Unsaved
    And the unsaved Spanish title is still intact on the es-US tab and marked Unsaved
    When the venue admin clicks Save & Publish Translation on the es-US tab
    Then ILocalizationService.SaveDraftTranslationAsync is called with PublishImmediately = true for es-US
    And ICmsService.SavePageDraftAsync is NOT called so the English variant remains unaltered

  Scenario: Language tabs display completeness statuses and non-blocking staleness indicator
    Given a content item for a venue with en-US, es-US (Published, IsStale = true), bn (Draft only), and ne (NotStarted)
    When the translation language tabs render
    Then en-US displays Source, es-US displays Translated and Out of date, bn displays Draft, and ne displays Fallback
    And selecting es-US shows a non-blocking staleness notice without disabling editing or saving

  Scenario: Editing English flags existing translations stale and re-saving a translation clears it
    Given a tenant with a saved es-US translation for a CMS page, navigation, homepage, venue space, and event package
    When the venue admin updates and saves the canonical English content for each entity
    Then every corresponding es-US ContentTranslation row is marked IsStale = true with SourceUpdatedAtUtc set
    When the venue admin re-saves the es-US translation
    Then IsStale is cleared back to false while canonical English content remains unchanged

  Scenario: Navigation, Homepage, and Catalog editors support multi-language tabs and hide them for English-only venues
    Given a venue admin opens Navigation, Homepage, and Catalog editors
    When only en-US is enabled for the venue
    Then no language tab bar is rendered and existing English editing works identically to today
    When es-US is also enabled
    Then each editor displays language tabs and saves sparse es-US overlays with blank fields omitted for English fallback
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice 71 scoped (`slice-71.md`, `Type: UI`, `Risk: Low`, target files, contracts, `app.css` tokens, Gherkin scenarios)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit + integration tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement sparse editor models, `TranslationLanguageTabs`, `VenueLanguageSettingsPanel`, 4 translation editor panels, 5 VenueAdmin page integrations, and backend staleness hooks
- [x] **Stage 5 (Verify)**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-71.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005) green
- [x] **Stage 6 (Review & Commit)**: Pass-1 local diff reviews (`Review` `qwen3:8b` + `Review2` `gemma4:e4b` at `16384`), commit `slice-71`, and refresh `.ai/repo-map.md`
