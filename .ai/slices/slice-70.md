# Slice 70: Public URL Prefix Routing, Variant Rendering, Language Dropdown & SEO (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `ILanguageContext` contract, request/circuit middleware, public service localization resolution, and public URL routing across all storefront pages)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — substituted with Gemini per user preference) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High — or Gemini substitute) -> Stage 5 (`verify-slice.ps1` CSS + visual parity gate, `qwen3.5:9b` max 3 retries) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` -> Pass-2 audit)

---

## 1. Scope & Target Files

### In Scope
- URL-prefix language routing with unprefixed canonical English (`en-US`, `UrlPrefix = ""`) and data-driven non-English prefixes (`/es`, `/es/about`, `/bn/...`, `/ne/...`, `/es-hn/...`) resolved strictly against the active tenant's enabled languages.
- `ILanguageContext` + `LanguageContext` (scoped) and `LocalizationPathHelper` (pure static prefix stripping, link prefixing, language switching preserving path + query + fragment, and `hreflang` alternate URL builder).
- `LanguageResolutionMiddleware` (after `TenantResolutionMiddleware`) and `TenantCircuitHandler` InteractiveServer circuit culture/language propagation, plus `CultureInfo.CurrentCulture` / `CurrentUICulture` setting.
- Public read-path variant resolution via `ILocalizationService` in `CmsService` (`GetPublicPageBySlugAsync`, `GetPublicNavigationAsync`), `HomePageService` (`GetPublicHomePageAsync`), and `StorefrontCatalogService` (`GetStorefrontSnapshotAsync`, `GetPublicSpacesAsync`, `GetPublicPackagesAsync`), leaving all admin read/write paths on canonical English.
- Prefixed Blazor routes (`/{LangPrefix}/...`) on all public storefront & CMS pages with `LocalizedPageGuard` returning 404 / `<PageNotFound />` for disabled or unknown language prefixes.
- Accessible desktop & mobile-drawer `LanguageSwitcher` component that renders **only** when the active tenant has more than one enabled language (English-only venues render zero dropdown DOM nodes and preserve exact Oasis visual parity).
- Preserving the active language prefix across internal header, footer, mobile drawer, and homepage links while keeping active-route CSS classes (`is-home`, `is-about`, `is-active`) computed from the prefix-stripped logical path.
- SEO basics: dynamic `<html lang="@LanguageContext.CurrentCultureCode">` in `App.razor`, localized `<link rel="canonical">`, and `<link rel="alternate" hreflang="...">` (+ `x-default`) in `StorefrontSeoHead.razor` when multiple languages are enabled.
- Unit, bUnit, and `WebApplicationFactory<Program>` integration tests covering URL routing, fallback chains (including `es-HN -> es-US -> en-US`), disabled-prefix 404s, dropdown visibility/switching, and SEO tags.

### Out of Scope
- CMS editor language tabs, venue language toggle settings UI, and wiring `MarkSourceUpdatedAsync` into admin edit endpoints (Slice 71).
- Fixed UI chrome string translations (menu boilerplate, buttons, form labels) (Slice 72).
- Platform SuperAdmin language management UI (`/superadmin/languages`) (Slice 73).
- Bengali & Devanagari web fonts and Spanish long-string layout polish (Slice 74).
- Editing `SiteHeader.razor.css` or `MainLayout.razor.css` (all new dropdown styles live strictly in isolated `LanguageSwitcher.razor.css`).

### Target Files
> New and modified files for Slice 70.
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/LanguageRoutingModels.cs` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/LocalizedPageGuard.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Layout/LanguageSwitcher.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Layout/LanguageSwitcher.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteHeader.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteFooter.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/StorefrontSeoHead.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeHero.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeVenueFilm.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeAboutUs.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeGalleryPreview.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/HomeTourBanner.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/About.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Faq.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Weddings.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/PrivateEvents.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/ThankYou.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/WeddingsEvents.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/PublicGallery.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/Availability.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Cms/DynamicCmsPage.razor`
- `src/ZeroCoolVenue.Shared.UI/wwwroot/js/site-chrome.js`
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/LanguageResolutionMiddleware.cs` *(new)*
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantCircuitHandler.cs`
- `src/ZeroCoolVenue.Web/Features/Cms/CmsService.cs`
- `src/ZeroCoolVenue.Web/Features/Homepage/HomePageService.cs`
- `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontCatalogService.cs`
- `src/ZeroCoolVenue.Web/Components/App.razor`
- `src/ZeroCoolVenue.Web/Program.cs`
- `tests/ZeroCoolVenue.Tests/Features/Localization/LanguageRoutingAndUiTests.cs` *(new)*
- `tests/ZeroCoolVenue.Tests/Features/Localization/LocalizedPublicRenderingIntegrationTests.cs` *(new)*

---

## 2. Reference, Contracts & Design Tokens

### Visual Reference & Oasis Parity
- **Route(s)**: `/` *(Oasis Grand Hall default tenant has only `en-US` enabled, so `/` must preserve exact existing Oasis visual parity with zero language dropdown rendered)*
- **Scope blocks**: `header` (`.site-header`, `.site-actions`) — untouched when `EnabledLanguages.Count <= 1`
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `.ai/ui/ui.config.json`)
- **Tokens to use** (strictly from `wwwroot/css/app.css` so ZC1001–ZC1005 pass cleanly):
  - Colors: `var(--brand-primary)`, `var(--brand-secondary)`, `var(--brand-accent)`, `var(--brand-accent-dark)`, `var(--brand-text)`, `var(--surface-warm)`, `currentColor`, `color-mix(...)`
  - Spacing & Radii: `var(--space-xs)`, `var(--space-sm)`, `var(--space-md)`, `var(--btn-radius)`, `var(--card-radius)`
  - Typography & Motion: `var(--font-body)`, `var(--transition-smooth)`
  - Touch target: `min-height: 44px` on interactive dropdown trigger and menu items (Android/mobile compliance; note `min-height` is not a spacing property flagged by ZC1003, or use `2.75rem`).

### Contracts (`src/ZeroCoolVenue.Shared.UI/Features/Localization/LanguageRoutingModels.cs`)
```csharp
public sealed record AlternateLanguageLink(string HrefLang, string Href);

public sealed record ParsedLocalizedPath(
    SupportedLanguageDto Language,
    string LogicalPath,
    bool HasPrefix);

public interface ILanguageContext
{
    SupportedLanguageDto CurrentLanguage { get; }
    string CurrentCultureCode { get; }
    string CurrentUrlPrefix { get; }
    bool IsDefaultLanguage { get; }
    IReadOnlyList<SupportedLanguageDto> EnabledLanguages { get; }
    bool IsInvalidLanguagePrefix { get; }

    void SetLanguage(
        SupportedLanguageDto currentLanguage,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages,
        bool isInvalidLanguagePrefix = false);
}

public sealed class LanguageContext : ILanguageContext
{
    public static SupportedLanguageDto DefaultEnglishLanguage { get; } = new(
        Id: Guid.Empty,
        CultureCode: LocalizationDefaults.DefaultCultureCode,
        ParentCultureCode: null,
        EnglishName: "English (US)",
        NativeName: "English",
        UrlPrefix: string.Empty,
        IsDefault: true,
        IsActive: true,
        SortOrder: 0);
    // Defaults to DefaultEnglishLanguage and [DefaultEnglishLanguage].
}

public static class LocalizationPathHelper
{
    public static ParsedLocalizedPath ParsePath(
        string? rawPath,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages);

    public static bool TryMatchEnabledNonDefaultPrefix(
        string? candidatePrefix,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages,
        out SupportedLanguageDto? matched);

    public static bool IsNonLocalizedAppPath(string path);

    public static string BuildLocalizedPath(
        string? href,
        string? urlPrefix);

    public static string BuildSwitchUrl(
        string currentRelativeUri,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages,
        SupportedLanguageDto targetLanguage);

    public static IReadOnlyList<AlternateLanguageLink> BuildAlternateLinks(
        string canonicalHost,
        string logicalPath,
        IReadOnlyList<SupportedLanguageDto> enabledLanguages);
}
```

### Key Architectural Invariants
1. **Backwards Compatibility for Existing Tests**:
   - Razor components resolve `ILanguageContext?` optionally via `@inject IServiceProvider ServiceProvider` (`ServiceProvider.GetService<ILanguageContext>()`) with safe English fallback so existing bUnit tests that do not register `ILanguageContext` continue passing unchanged.
   - `TenantCircuitHandler` takes `ILanguageContext? languageContext = null` and `ILocalizationService? localizationService = null` as optional trailing constructor parameters (DI injects them automatically at runtime; existing direct constructor calls in `Slice67AuthAndCircuitTenancyTests` stay green).
   - `CmsService`, `HomePageService`, and `StorefrontCatalogService` take `ILocalizationService? localizationService = null` and `ILanguageContext? languageContext = null` (DI injects both; safe default when omitted).
   - If `SupportedLanguages` is unseeded in an isolated test DB, `LanguageResolutionMiddleware` falls back cleanly to `[LanguageContext.DefaultEnglishLanguage]`.
2. **No Hardcoded Language Conditionals**:
   - Prefix matching, dropdown options, route resolution, and `hreflang` output are 100% data-driven from `EnabledLanguages` (`UrlPrefix`, `CultureCode`, `NativeName`, `IsDefault`).
3. **Full Document Navigation on Language Switch**:
   - Links inside `LanguageSwitcher` use `data-enhance-nav="false"` and `hreflang="@lang.CultureCode"` so `<html lang="...">`, server `CultureInfo`, and InteractiveServer circuits (e.g., `/book-a-tour` <-> `/es/book-a-tour`) cleanly switch without stale root attributes.
4. **Strict Separation of Admin vs Public**:
   - `/admin*`, `/superadmin*`, `/portal*`, `/login`, `/register`, `/logout`, `/access-denied`, `/api/admin/*`, `/api/superadmin/*`, `/api/auth/*`, `/api/payments/webhooks`, `/_framework/*`, `/_content/*`, `/_blazor*`, `/uploads/*` are never language-prefixed.
   - `/api/storefront/*` optionally honors `?lang=<cultureOrPrefix>` when matching an enabled tenant language, defaulting to `en-US`.

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Public URL-Prefix Localization, Variant Rendering, Switcher & SEO

  Scenario: English-only venue renders identically with no language dropdown
    Given a venue tenant with only "en-US" enabled
    When a visitor requests "/" and "/about"
    Then the HTML root element has lang="en-US"
    And no language switcher element is rendered in the header or mobile drawer
    And no hreflang alternate link tags are emitted

  Scenario: Multi-language venue renders Spanish variants with English fallback
    Given a venue tenant with "en-US" and "es-US" enabled
    And the "about" CMS page has a published "es-US" overlay translating the title and hero heading while leaving body empty
    When a visitor requests "/es/about"
    Then the HTML root element has lang="es-US"
    And the page renders the Spanish title and hero heading
    And the missing body falls back to the English body text
    And header and footer internal links carry the "/es" prefix
    And the language dropdown lists "English" ("/about") and "Español" ("/es/about" marked active)

  Scenario: Language switching preserves current page path and query string
    Given a venue tenant with "en-US", "es-US", and "bn" enabled
    When a visitor is on "/es/gallery?category=Weddings"
    Then the switcher link for "English" points to "/gallery?category=Weddings"
    And the switcher link for "বাংলা" points to "/bn/gallery?category=Weddings"
    And the switcher link for "Español" points to "/es/gallery?category=Weddings" with aria-current="true"

  Scenario: Regional variant falls back through parent language to English on public storefront
    Given a venue tenant with "en-US", "es-US", and "es-HN" (parent "es-US", prefix "es-hn") enabled
    And an "es-US" translation defines title and subheading while "es-HN" overrides only title
    When a visitor requests "/es-hn/about"
    Then the rendered page displays the "es-HN" title, the "es-US" subheading, and English for untranslated fields
    And the HTML root element has lang="es-HN"

  Scenario: Disabled or unknown language prefix returns 404
    Given a venue tenant with only "en-US" and "es-US" enabled ("bn" is disabled)
    When a visitor requests "/bn/about" or "/xx/weddings-events"
    Then the response status is 404 Not Found and translated content is not rendered

  Scenario: SEO head emits localized canonical URL and hreflang alternates for enabled languages
    Given a venue tenant with "en-US", "es-US", and "bn" enabled on primary host "oasisgrandhall.com"
    When StorefrontSeoHead renders on "/es/about"
    Then the canonical link href is "https://oasisgrandhall.com/es/about"
    And alternate links are emitted for hreflang="en-US" ("https://oasisgrandhall.com/about"), hreflang="es-US" ("https://oasisgrandhall.com/es/about"), hreflang="bn" ("https://oasisgrandhall.com/bn/about"), and hreflang="x-default" ("https://oasisgrandhall.com/about")
```

---

## 4. Subtasks

- [x] **U2 / Stage 2**: Slice 70 scoped (contracts, URL-prefix routing architecture, target files, `app.css` tokens, Gherkin scenarios)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit + integration tests (`qwen2.5-coder:7b`, `num_ctx: 8192`) in `LanguageRoutingAndUiTests.cs` and `LocalizedPublicRenderingIntegrationTests.cs`
- [x] **Stage 4 (Green)**: Implement shared routing models, middleware, circuit propagation, public service localization resolution, prefixed routes, `LanguageSwitcher`, `App.razor` `lang`, and `StorefrontSeoHead` `hreflang`
- [x] **Stage 5 (Verify)**: Run `.\.ai\verify-slice.ps1` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005, and Oasis `/` visual parity check); fix any issues within local retry cap
- [x] **Stage 6 (Pass-1 & Pass-2 Review)**: Run local `Review` (`qwen3:8b`, `16384`) + `Review2` (`gemma4:e4b`), then perform mandatory `Risk: High` Pass-2 architectural & security audit
- [x] **Commit & Repo Map**: Commit `feat(slice-70): ...` and run `.\.ai\update-repo-map.ps1`

## 5. Budget

- Local repair cap: max 3 local retries (UI with visual gate) + 1 expert retry (`retries-exhausted`) before frontier escalation.
- Frontier escalation cap: at most 1 escalation per slice; log all substitutions/escalations in `.ai/ledger.csv`.
