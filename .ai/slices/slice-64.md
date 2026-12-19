# Slice 64: Reusable CMS Block Components, Dynamic `/{Slug}` Renderer & Migrated Built-In Pages (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(reusable UI block components, dynamic storefront slug page, and migration of 5 built-in storefront pages to existing `ICmsService`; enforces fail-closed `AppPolicies.RequireVenueAdmin` preview authorization and preserves Oasis visual parity)*
- **Owner / Stage**: Stage 2 (Gemini Neon XHigh — user override for Opus) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini Neon XHigh — user override for Sonnet) -> Stage 5 (`verify-slice.ps1` + Playwright visual check) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384` -> Gemini Neon XHigh Pass-2 audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared CMS Render Helpers (`CmsRenderHelpers.cs`)**:
  - Safe URL validation (`IsSafeHref`, `IsExternalUrl`) delegating to `SiteNavigationDefaults.IsSafeHref` (rejects `javascript:`, `data:`, `http://`, protocol-relative `//`, credentials, and control chars).
  - Safe YouTube/Vimeo embed validation (`TryResolveVideoEmbed`) delegating to `VideoEmbedUrlParser.TryParse` (only canonical `youtube-nocookie.com` / `player.vimeo.com` URLs ever render into `<iframe>`).
  - Safe structured text parsing (`SplitParagraphs`, `ParseRichTextSegments` for paragraphs + `- `/` * ` bullet lists — never `MarkupString` / raw HTML).
  - Safe `?preview=true` query parsing (`IsPreviewRequested`) and `IsSingleSegmentCmsPath` helper for full-bleed layout framing of custom `/{Slug}` pages in `MainLayout`.
- **8 Reusable, Token-Driven CMS Block Components** (pure CSS Grid & Flexbox, zero inline styles, zero hard-coded hex/px spacing, mobile-first):
  - `CmsPageHeroBlock` (`PageHero`): eyebrow, `<h1>` (supports `Variant: "about"` multi-line heading without 12ch cap), intro copy, optional primary & secondary CTA buttons.
  - `CmsSplitTextMediaBlock` (`SplitTextMedia`): two-column editorial text card + visual media (`aspect-ratio: 566 / 713`), supports `Variant: "reverse"` and optional CTA.
  - `CmsFeatureCardsBlock` (`FeatureCards`): responsive 3-column card grid (`1fr` at `<=1024px`), supports standard white editorial cards, `Variant: "about"` warm gradient pillar cards, `Variant: "reviews"` guest-reviews showcase (rating summary + quote cards + external review CTA), and dynamic tenant contact interpolation on built-in `thank-you` Reference card.
  - `CmsFaqAccordionBlock` (`FaqAccordion`): responsive editorial FAQ cards matching Oasis `/faq/` parity by default, plus native accessible `<details>`/`<summary>` interactive accordion when `Variant: "accordion"`.
  - `CmsVideoShowcaseBlock` (`VideoShowcase`): renders validated YouTube/Vimeo `<iframe>` embeds (`loading="lazy"`, `referrerpolicy="strict-origin-when-cross-origin"`) OR direct uploaded MP4/WebM `<video controls preload="metadata" poster="...">` when `MediaUrl` is provided.
  - `CmsGalleryStripBlock` (`GalleryStrip`): responsive CSS Grid photo strip with figures, captions, and optional links.
  - `CmsCtaBannerBlock` (`CtaBanner`): luxury centered editorial CTA banner with primary & optional secondary CTA buttons.
  - `CmsRichTextBlock` (`RichText`): XSS-safe structured paragraphs & bullet lists with optional CTA (never raw HTML).
- **Block Orchestrator, CMS Page Host & Dynamic `/{Slug}` Route**:
  - `CmsBlockRenderer`: sorts blocks by `SortOrder` and dispatches each `CmsBlockDto` to its typed component, grouping body blocks on `about`-variant pages into a single editorial `<section>` stack to match Oasis `/about` DOM structure.
  - `CmsPageView`: injects `ICmsService`, `IStorefrontCatalogService`, `ITenantThemeService`, `IAuthorizationService`, and `NavigationManager` (`I*Service` only). Enforces Platform Root guard (`IsPlatformRoot` -> `<PageNotFound />`), fail-closed `AppPolicies.RequireVenueAdmin` gate for `?preview=true`, `<StorefrontSeoHead>` metadata + canonical URL + optional `EventVenue` JSON-LD, `[data-testid="cms-page-preview-banner"]` when previewing drafts, and `<PageNotFound />` when a page is missing, unpublished, or disabled. Reloads cleanly in `OnParametersSetAsync` when `Slug` or `?preview=true` changes.
  - `DynamicCmsPage` (`@page "/{Slug}"`): renders any tenant-created published custom CMS page (or authorized draft preview) and falls back to `<PageNotFound />` for unknown/draft/disabled slugs.
- **Migrate All 5 Built-In Storefront Pages (Oasis Visual Parity Preserved)**:
  - Migrate `About`, `Faq`, `Weddings`, `PrivateEvents`, and `ThankYou` to render via `<CmsPageView>` backed by `ICmsService` (preserving `StorefrontSeoHead`, Oasis `/about` Google Reviews & `sr-only` venue details aside, and `/thank-you` dynamic tenant contact details).
  - Add Oasis Google Reviews `FeatureCards` (`Variant: "reviews"`) block to `CmsDefaults.CreateOasisBuiltInPages` for fresh seeds and keep seamless fallback for existing seeded databases.
  - Update `MainLayout` + its scoped stylesheet to apply full-bleed `is-cms-page` main framing to custom single-segment `/{Slug}` storefront pages.
  - Remove the 5 obsolete hardcoded legacy stylesheets for the migrated built-in pages.

### Out of Scope
- VenueAdmin Page & Block Builder UI (`/admin/pages`, `/admin/pages/{Id}`) and Media Picker modal (Slice 65).
- Site-Wide Style Studio (`/admin/design`) and SuperAdmin cross-tenant CMS management UI (Slice 66).
- Changes to `Home`, `WeddingsEvents`, `PublicGallery`, `BookTour`, `Availability`, or `PaymentPage`.

### Target Files
> Write ONLY these files (plus delete the 5 obsolete legacy stylesheets of the migrated built-in pages):
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsRenderHelpers.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsPageHeroBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsPageHeroBlock.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsSplitTextMediaBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsSplitTextMediaBlock.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsFeatureCardsBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsFeatureCardsBlock.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsFaqAccordionBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsFaqAccordionBlock.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsVideoShowcaseBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsVideoShowcaseBlock.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsGalleryStripBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsGalleryStripBlock.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsCtaBannerBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsCtaBannerBlock.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsRichTextBlock.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsRichTextBlock.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsBlockRenderer.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsBlockRenderer.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsPageView.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsPageView.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/DynamicCmsPage.razor`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/CmsPageRendererTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/About.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Faq.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Weddings.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/PrivateEvents.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/ThankYou.razor`
  - `src/ZeroCoolVenue.Web/Features/Cms/CmsDefaults.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/StorefrontPagesTests.cs`

---

## 2. Reference & Scope

- **Route(s)**: `/about`, `/faq/`, `/weddings/`, `/private-events/`, `/thank-you/` *(plus `/` locked header regression check)*
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tokens to use**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--btn-radius`, `--card-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth` (plus local `--cms-*` variables in each block stylesheet).

---

## 3. Behavior (Gherkin — tested with bUnit)

```gherkin
Feature: Dynamic CMS page rendering, reusable block components, preview authorization, and built-in page migration

  Scenario: DynamicCmsPage renders all 8 typed CMS blocks safely on a custom slug
    Given a resolved tenant and a published CMS page for slug "corporate-retreats" containing PageHero, SplitTextMedia, FeatureCards, FaqAccordion, VideoShowcase (YouTube embed + direct MP4), GalleryStrip, CtaBanner, and RichText blocks
    When DynamicCmsPage renders with Slug "corporate-retreats"
    Then all 8 blocks render their headings, text, safe links, normalized YouTube nocookie iframe, HTML5 video element with poster, gallery figures, and structured bullet list
    And unsafe javascript: hrefs, non-YouTube/Vimeo embed URLs, and script tags in RichText are never rendered as active links, iframes, or raw HTML

  Scenario: DynamicCmsPage renders PageNotFound for missing, disabled, unpublished, or Platform Root requests
    Given ICmsService returns 404 Not Found for slug "missing-page"
    When DynamicCmsPage renders with Slug "missing-page"
    Then PageNotFound is rendered with data-testid "not-found-hero"
    When ITenantThemeService indicates Platform Root (IsPlatformRoot = true)
    Then DynamicCmsPage skips ICmsService and renders PageNotFound

  Scenario: Fail-closed preview mode loads draft page only for authorized VenueAdmin
    Given a VenueAdmin visits /corporate-retreats?preview=true and IAuthorizationService succeeds for AppPolicies.RequireVenueAdmin
    When DynamicCmsPage renders
    Then ICmsService.GetPublicPageBySlugAsync is called with includeDraftPreview = true
    And the draft preview banner (data-testid "cms-page-preview-banner") is rendered with an Edit Page link and Exit Preview link
    When an anonymous visitor or unauthorized user visits /corporate-retreats?preview=true
    Then ICmsService.GetPublicPageBySlugAsync is called with includeDraftPreview = false and no preview banner is rendered

  Scenario: Migrated built-in pages (/about, /faq, /weddings, /private-events, /thank-you) load from ICmsService
    Given ICmsService returns published CMS pages for "about", "faq", "weddings", "private-events", and "thank-you"
    When each built-in page component renders
    Then it requests its corresponding slug from ICmsService and renders the dynamic CMS headings and blocks
    And About renders the sr-only venue details aside and ThankYou interpolates tenant ContactEmail and ContactPhone
```

---

## 4. Subtasks

- [x] **U2 / Stage 2**: Slice 64 mini-spec authored (routes, blocks, files, tokens, Gherkin; Gemini Neon XHigh override logged)
- [x] **Stage 3 (Red)**: Generated bUnit tests in `tests/ZeroCoolVenue.Tests/Features/Cms/CmsPageRendererTests.cs` (`qwen2.5-coder:7b`, `8192` + bUnit harness alignment; Red confirmed `CS0246`)
- [x] **Stage 4 (Green)**: Implemented 8 reusable CMS block components, `CmsBlockRenderer`, `CmsPageView`, `DynamicCmsPage`, built-in page migrations, and `MainLayout` CMS framing (Gemini Neon XHigh override logged)
- [x] **Stage 5 (Verify)**: Passed `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-64.md -SkipVisual` (`dotnet build -warnaserror`, full `dotnet test`, ZC1001–ZC1005 CSS checks across all 29 files) AND Playwright `verify-ui.ps1` across `/about`, `/faq/`, `/weddings/`, `/private-events/`, `/thank-you/` (`divergences=23`, `missing=5`, `regressions=0`, `pixelBandsOver=91` — zero new content divergences vs pre-migration baseline; stylelint green on 59 CSS files)
- [x] **Stage 6 Pass-1 Review**: Ran local `qwen3:8b` (`-Stage Review`, `0 High` across all batches) + `gemma4:e4b` (`-Stage Review2`, `PASS` across all batches) at `num_ctx: 16384`
- [x] **Stage 6 Pass-2 Audit**: Architectural & security audit on `git diff --staged` (Gemini Neon XHigh) — **PASS** *(hardened unique hero heading IDs when multiple `PageHero` blocks appear on a page; `verify-slice.ps1` re-verified 100% green)*
- [x] **Commit & Map**: Marked `slice-64.md` `Done`, refreshed `.ai/repo-map.md`, and committed
