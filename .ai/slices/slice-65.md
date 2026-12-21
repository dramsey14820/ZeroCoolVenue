# Slice 65: VenueAdmin Page & Block Builder (`/admin/pages`, `/admin/pages/{Id}`) & Reusable Media Picker Modal (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(consumes existing `ICmsService` and `IGalleryMediaService` contracts from Slices 61 & 63; zero backend, DB, SQL, endpoint, or host changes; preserves locked Oasis Grand Hall storefront header/footer parity)*
- **Track**: Hybrid UI pipeline — `/` locked Oasis header parity verified via `.ai\ui\verify-ui.ps1 -SkipBuild -Routes /` (`regressions=0`, stylelint green); `/admin/pages`, `/admin/pages/{Id}`, and `MediaPickerModal` have **no reference site** and are verified via bUnit + deterministic CSS checks (`verify-slice.ps1 -SlicePath .ai\slices\slice-65.md -SkipVisual`).
- **Owner / Stage**: Stage 2 (Gemini Neon XHigh — user override for Opus) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini Neon XHigh — user override for Sonnet) -> Stage 5 (`verify-slice.ps1 -SkipVisual` + `verify-ui.ps1 -SkipBuild -Routes /`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384` Pass-1 -> Gemini Neon XHigh Pass-2 audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared CMS Page Editor Models & Upload Validation (`CmsPageEditorModels.cs`)**:
  - `CmsPageEditorLimits`:
    - `MaxSlugLength = 100`, `MaxTitleLength = 200`, `MaxMetaDescriptionLength = 500`, `MaxBlocksPerPage = 30`, `MaxItemsPerBlock = 30`, `MaxImageUploadBytes = 10 * 1024 * 1024`, `MaxVideoUploadBytes = 50 * 1024 * 1024`.
    - `BlockTypeOptions`: metadata descriptors (`Type`, `Label`, `Description`) for all 8 `CmsBlockTypes` (`PageHero`, `SplitTextMedia`, `FeatureCards`, `FaqAccordion`, `VideoShowcase`, `GalleryStrip`, `CtaBanner`, `RichText`).
    - `GetVariantOptions(string blockType)` for `PageHero`, `SplitTextMedia`, `FeatureCards`, and `FaqAccordion`.
    - `NormalizeSlugDraft(string? raw)` to suggest URL-safe lowercase hyphenated slugs from a page title.
    - `ValidateMediaUpload(string? fileName, string? contentType, long sizeBytes, bool allowVideo)` and `ValidatePosterUpload(string? fileName, string? contentType, long sizeBytes)` enforcing JPEG/PNG/WebP/AVIF (10 MB) and MP4/WebM (50 MB) limits aligned with `GalleryMediaService`.
  - Mutable editor models (`CmsBlockItemEditorModel`, `CmsBlockEditorModel`, `CmsPageEditorModel`) with `FromDetail(CmsPageDetailResponse)`, `CreateDefault(string blockType, int index)`, `ToSaveDraftRequest()` (sequentially re-indexing `SortOrder` `0..n-1`), and `MatchesDetail(CmsPageDetailResponse)` for unsaved-change detection.
- **Reusable Image/Video Media Picker Modal (`MediaPickerModal.razor`, `MediaPickerModal.razor.css`)**:
  - Placed in `ZeroCoolVenue.Shared.UI.Features.Gallery` so CMS pages, Homepage, Gallery, and future Style Studio (Slice 66) can reuse it seamlessly.
  - Injects `IGalleryMediaService` only (`I*Service` boundary).
  - Accessible modal (`role="dialog"`, `aria-modal="true"`, `data-testid="media-picker-modal"`, Escape-key & close-button dismissal).
  - Three tabs:
    1. **Library** (`data-testid="media-picker-tab-library"`): queries `IGalleryMediaService.QueryAdminMediaAsync` with `UsageScope` (`""` All, `CmsAsset`, `Gallery`, `Both`), `MediaType` (`""` All, `Image`, `Video`), and search input; renders responsive preview cards (`data-testid="media-picker-item"`) with safe URL checks, provider/scope chips, and `Select` (`data-testid="media-picker-select-btn"`).
    2. **Upload** (`data-testid="media-picker-tab-upload"`): uploads image (`JPEG`/`PNG`/`WebP`/`AVIF`) or video (`MP4`/`WebM`) with Title, Category, Alt Text, `UsageScope` (default `CmsAsset`), and optional poster thumbnail `<InputFile>`; calls `UploadMediaWithPosterAsync` when a poster is attached or `UploadMediaAsync` otherwise, and selects the uploaded item immediately on success.
    3. **Video Embed** (`data-testid="media-picker-tab-embed"`): validates YouTube/Vimeo URLs via `VideoEmbedUrlParser.TryParse`, calls `CreateVideoEmbedAsync` (with `UsageScope`, default `CmsAsset`, optional custom thumbnail URL), and selects the created embed item immediately on success.
- **VenueAdmin CMS Pages List (`/admin/pages`, `VenueAdminPages.razor`, `VenueAdminPages.razor.css`)**:
  - `@page "/admin/pages"`, `@attribute [Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, `@rendermode Microsoft.AspNetCore.Components.Web.RenderMode.InteractiveServer`, `@inject ICmsService CmsService`.
  - Editorial hero (`data-testid="venue-admin-pages-hero"`), `<VenueAdminNav />`, status (`role="status"`) and error (`role="alert"`) banners.
  - Create Custom Page form (`data-testid="create-page-form"`) with Title, Slug (auto-suggested from Title unless manually edited), Meta Description, Enabled & Include in Sitemap checkboxes, invoking `CmsService.CreatePageAsync` with an initial `PageHero` starter block.
  - Page list (`data-testid="cms-pages-list"`) showing built-in and custom pages (`data-testid="cms-page-row"`) with `Built-in`/`Custom` badges, `Published`/`Draft`/`Unpublished Changes`/`Disabled` status badges, quick **Enable/Disable** and **Sitemap** toggle buttons (invoking `SavePageDraftAsync` with `Blocks: null` to preserve draft blocks), **Edit Blocks** (`/admin/pages/{Id}`), **Preview** (`/{Slug}?preview=true`, `target="_blank" rel="noopener noreferrer"`), and **Delete** button rendered only for non-built-in pages (`DeletePageAsync`).
- **VenueAdmin Page & Block Builder (`/admin/pages/{Id:guid}`, `VenueAdminPageEditor.razor`, `VenueAdminPageEditor.razor.css`, `CmsBlockEditorCard.razor`, `CmsBlockEditorCard.razor.css`)**:
  - `@page "/admin/pages/{Id:guid}"`, `@attribute [Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, `@rendermode Microsoft.AspNetCore.Components.Web.RenderMode.InteractiveServer`, `@inject ICmsService CmsService`.
  - Editorial hero (`data-testid="venue-admin-page-editor-hero"`) showing status badge (`data-testid="page-editor-status"`), UTC timestamps, **Preview** link (`/{slug}?preview=true`, `data-testid="preview-page-link"`), and **Back to Pages** (`/admin/pages`), followed by `<VenueAdminNav />`.
  - Page metadata section (Title, Slug locked for built-in pages, Meta Description, Sort Order, Enabled, Include in Sitemap).
  - Structured Block List Editor (`data-testid="page-blocks-section"`) supporting all 8 `CmsBlockTypes`:
    - Add block selector (`data-testid="new-block-type-select"`) + Add Block button (`data-testid="add-block-btn"`, capped at 30 blocks).
    - Reorder Up/Down and Remove controls for every block.
    - Tailored fields per block type (`PageHero`, `SplitTextMedia`, `FeatureCards`, `FaqAccordion`, `VideoShowcase`, `GalleryStrip`, `CtaBanner`, `RichText`) including Variant dropdowns, route `<datalist>` suggestions, nested Item add/remove/reorder controls (capped at 30 items), and **Pick Media** / **Pick Video** / **Pick Poster** buttons wired to `<MediaPickerModal />`.
  - Action bar (`data-testid="page-editor-actions"`):
    - **Save Draft** (`data-testid="save-draft-btn"`): calls `CmsService.SavePageDraftAsync`.
    - **Publish** (`data-testid="publish-page-btn"`): saves pending local edits first if dirty (aborting publish on save error), then calls `CmsService.PublishPageAsync`.
    - **Unpublish** (`data-testid="unpublish-page-btn"`): visible when status is `Published`; calls `CmsService.UnpublishPageAsync`.
- **VenueAdmin Navigation Link & Existing Test Alignment (`VenueAdminNav.razor`)**:
  - Add `<NavLink href="/admin/pages">Pages</NavLink>` to `VenueAdminNav.razor` (11 links total).
  - Update the 10 existing VenueAdmin bUnit tests asserting `venue-admin-nav` link count from `10` to `11`.

### Out of Scope
- Backend changes to `ICmsService`, `CmsService`, `CmsEndpoints`, `IGalleryMediaService`, `GalleryMediaService`, EF Core entities, or SQL schema.
- Site-Wide Style Studio (`/admin/design`) and SuperAdmin cross-tenant CMS management UI (Slice 66).
- Changes to storefront pages or `SiteHeader`/`SiteFooter`/`MainLayout`.

### Target Files
> Edit or create ONLY these files:
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsPageEditorModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/MediaPickerModal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/MediaPickerModal.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsBlockEditorCard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsBlockEditorCard.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminPages.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminPages.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminPageEditor.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminPageEditor.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/VenueAdminPagesTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `tests/ZeroCoolVenue.Tests/Features/Calendar/VenueAdminCalendarTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/VenueAdminNavigationTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Gallery/VenueAdminGalleryTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Homepage/VenueAdminHomepageTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Notifications/VenueAdminNotificationsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/VenueAdminCatalogTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Tours/BookTourUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/VenueAdminDashboardTests.cs`

---

## 2. Existing Contracts Consumed (Read-Only)

- `ICmsService`:
  - `GetAdminPagesAsync(CancellationToken)`
  - `GetAdminPageByIdAsync(Guid pageId, CancellationToken)`
  - `CreatePageAsync(CreateCmsPageRequest request, CancellationToken)`
  - `SavePageDraftAsync(Guid pageId, SaveCmsPageDraftRequest request, CancellationToken)`
  - `PublishPageAsync(Guid pageId, CancellationToken)`
  - `UnpublishPageAsync(Guid pageId, CancellationToken)`
  - `DeletePageAsync(Guid pageId, CancellationToken)`
- `IGalleryMediaService`:
  - `QueryAdminMediaAsync(MediaLibraryFilter? filter = null, CancellationToken)`
  - `UploadMediaAsync(UploadGalleryMediaRequest request, Stream content, CancellationToken)`
  - `UploadMediaWithPosterAsync(UploadGalleryMediaRequest request, Stream content, UploadMediaPosterRequest? posterRequest, Stream? posterContent, CancellationToken)`
  - `CreateVideoEmbedAsync(CreateVideoEmbedRequest request, CancellationToken)`
- `VideoEmbedUrlParser.TryParse(string? rawUrl, out ParsedVideoEmbed? parsed, out string? errorMessage)`
- `CmsRenderHelpers.IsSafeHref(string? href)` and `SiteNavigationDefaults.StandardRoutes`

---

## 3. Reference, Tokens & CSS Gate

- **Route(s)**: `/` (locked Oasis header regression check via `verify-ui.ps1 -SkipBuild -Routes /`), `/admin/pages` & `/admin/pages/{Id}` (admin routes without reference site -> `-SkipVisual` on `verify-slice.ps1`).
- **Viewports** (mobile-first): 375 / 768 / 1280.
- **Allowed design tokens (ZC1004)**:
  - `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth` (plus local custom properties).
- **Gate rules**: ZC1001 (no inline styles), ZC1002 (no hard-coded hex colors), ZC1003 (no hard-coded px spacing/radius), ZC1004 (defined vars only), ZC1005 (no Bootstrap/Tailwind classes), stylelint clean, `min-height: 44px` touch targets, visible `:focus-visible`.

---

## 4. Behavioral Acceptance Criteria (Gherkin for bUnit)

```gherkin
Feature: VenueAdmin CMS Page & Block Builder and Reusable Image/Video Media Picker Modal

  Scenario: VenueAdminPages displays page list with status badges, creates a custom page, toggles enabled/sitemap, and deletes non-built-in pages
    Given ICmsService.GetAdminPagesAsync returns a built-in Published page "about" and a custom Draft page "corporate-events"
    When VenueAdminPages renders at /admin/pages
    Then VenueAdminNav renders 11 navigation links including "/admin/pages"
    And the page list shows "about" (Built-in, Published, no delete button) and "corporate-events" (Custom, Draft, delete button visible) with preview links "/{slug}?preview=true"
    When the admin submits the Create Custom Page form for title "Rehearsal Dinners" and slug "rehearsal-dinners"
    Then ICmsService.CreatePageAsync is invoked with slug "rehearsal-dinners" and title "Rehearsal Dinners" and "[role='status']" confirms creation
    When the admin toggles Enable/Disable and Sitemap on "corporate-events"
    Then ICmsService.SavePageDraftAsync is invoked with updated IsEnabled / IncludeInSitemap and Blocks = null
    When the admin deletes "corporate-events"
    Then ICmsService.DeletePageAsync is invoked and "corporate-events" is removed from the rendered list

  Scenario: VenueAdminPageEditor manages metadata and all 8 CmsBlockTypes, reorders blocks and items, and saves draft
    Given ICmsService.GetAdminPageByIdAsync returns a custom page with a PageHero block and a FeatureCards block
    When VenueAdminPageEditor renders at /admin/pages/{Id}
    Then the new block type selector lists all 8 CmsBlockTypes
    And the Preview link points to "/{slug}?preview=true"
    When the admin updates the page title, adds a FaqAccordion block, adds an item to FeatureCards, reorders blocks, and clicks "[data-testid='save-draft-btn']"
    Then ICmsService.SavePageDraftAsync is invoked with sequentially ordered DraftBlocks including the new FaqAccordion block and updated items
    And "[role='status']" confirms the draft was saved

  Scenario: VenueAdminPageEditor publishes pending edits, unpublishes live pages, and surfaces service errors
    Given VenueAdminPageEditor has loaded a Draft page with local unsaved title edits
    When the admin clicks "[data-testid='publish-page-btn']"
    Then ICmsService.SavePageDraftAsync is called before ICmsService.PublishPageAsync
    And "[data-testid='page-editor-status']" shows Published and "[data-testid='unpublish-page-btn']" becomes visible
    When the admin clicks "[data-testid='unpublish-page-btn']"
    Then ICmsService.UnpublishPageAsync is invoked and status returns to Draft
    When ICmsService.SavePageDraftAsync returns a 400 validation error
    Then "[role='alert']" displays the error message and PublishPageAsync is not called

  Scenario: MediaPickerModal queries by UsageScope and MediaType, selects media, uploads with optional poster, and creates YouTube/Vimeo embeds
    Given IGalleryMediaService.QueryAdminMediaAsync returns CMS images and videos
    When MediaPickerModal opens and the admin changes UsageScope to "CmsAsset" and MediaType to "Video"
    Then IGalleryMediaService.QueryAdminMediaAsync is invoked with UsageScope "CmsAsset" and MediaType "Video"
    When the admin selects an item from the library grid
    Then OnSelected emits the selected GalleryMediaItemResponse
    When the admin switches to the Upload tab, attaches an MP4 video and an optional JPEG poster image, and submits
    Then IGalleryMediaService.UploadMediaWithPosterAsync is invoked with UsageScope "CmsAsset" and OnSelected emits the uploaded item
    When the admin switches to the Video Embed tab and submits a valid YouTube URL
    Then IGalleryMediaService.CreateVideoEmbedAsync is invoked and OnSelected emits the created video embed
```

---

## 5. Subtasks

- [x] **Stage 2 (Spec)**: Authored `.ai/slices/slice-65.md` with target files, tokens, contracts, and Gherkin scenarios (Gemini Neon XHigh override logged)
- [x] **Stage 3 (Red)**: Ran local `qwen2.5-coder:7b` (`num_ctx: 8192`) + bUnit/`CmsResult`/`GalleryResult` alignment in `tests/ZeroCoolVenue.Tests/Features/Cms/VenueAdminPagesTests.cs`; confirmed Red phase (`CS0246`)
- [x] **Stage 4 (Green)**: Implemented `CmsPageEditorModels.cs`, `MediaPickerModal`, `CmsBlockEditorCard`, `VenueAdminPages`, `VenueAdminPageEditor`, `VenueAdminNav` `Pages` link, and updated all 10 existing `venue-admin-nav` count assertions (`10` -> `11`) (Gemini Neon XHigh override logged)
- [x] **Stage 5 (Verify)**: Passed `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-65.md -SkipVisual` (`dotnet build -warnaserror`, full `dotnet test`, ZC1001–ZC1005 on all 9 files) and `.\.ai\ui\verify-ui.ps1 -SkipBuild -Routes /` (stylelint clean on 63 CSS files, locked Oasis `/` header `regressions=0`)
- [x] **Stage 6 Pass-1**: Ran local `qwen3:8b` (`-Stage Review`, `0 High` across all 6 batches) + `gemma4:e4b` (`-Stage Review2`, `PASS` across all batches) at `num_ctx: 16384`
- [x] **Stage 6 Pass-2**: Architectural, accessibility, and security audit on `git diff --staged` (Gemini Neon XHigh override logged) — **PASS** *(added modal form `aria-label`s, `tabindex="-1"`, `IOException` upload-stream handling, video-only poster guard, `Uri.EscapeDataString` on preview slugs, and `:focus:not(:focus-visible)` on hero `<h1>`; re-verified `verify-slice.ps1` + `verify-ui.ps1` 100% green)*
- [x] **Finalize**: Marked `slice-65.md` `Done`, refreshed `.ai/repo-map.md`, committed, and pushed `content-management-system` to `origin`

## 6. Budget

- Local iterations <= 2 (admin routes have no visual gate; `/` verified via `verify-ui.ps1 -SkipBuild -Routes /`); stalled -> Expert Fix (`qwen3-coder:30b` Q2_K, memory-checked) -> one frontier escalation if still red, then `lessons.md` entry.
