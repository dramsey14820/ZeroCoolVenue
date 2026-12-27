# Slice 73: Platform-Admin Language Management & UI String Overrides (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `IPlatformLanguageService` contract, `/api/superadmin/languages/*` endpoints under `AppPolicies.RequireAdministrator`, cross-tenant `IgnoreQueryFilters()` content-usage checks before language deletion, and `/superadmin/languages` UI)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — substituted with Gemini Neon High per user preference) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High — or Gemini substitute) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` -> Pass-2 security/architectural audit)

---

## 1. Scope & Target Files

### In Scope
- **Platform Language Service Contract (`PlatformLanguageModels.cs`) & Implementation (`PlatformLanguageService.cs`)**:
  - `GetLanguagesAsync()`: lists all `SupportedLanguages` (active + inactive) ordered by `SortOrder` / `CultureCode` with cross-tenant `ContentTranslationCount` (`IgnoreQueryFilters()`) and `UiStringOverrideCount`.
  - `CreateLanguageAsync(CreateSupportedLanguageRequest)`:
    - Validates BCP 47 culture code (`^[a-z]{2,3}(?:-[A-Za-z0-9]{2,8}){0,3}$`, case-insensitive uniqueness), English & Native display names, URL prefix (`^[a-z0-9]+(?:-[a-z0-9]+)*$`, max 32 chars, unique, rejects collisions with reserved app/storefront routes like `admin`, `superadmin`, `portal`, `login`, `register`, `logout`, `api`, `about`, `faq`, `weddings`, `private-events`, `thank-you`, `weddings-events`, `pricing`, `gallery`, `book-a-tour`, `availability`, `payment`, `pay-retainer`, `uploads`, `css`, `sitemap.xml`, `robots.txt`).
    - Validates optional `ParentCultureCode` exists in `SupportedLanguages` (active) and cannot self-reference or form a cycle.
    - Persists `SupportedLanguage` with `IsActive = true`, `IsDefault = false`, immediately invalidates `IUiStringLocalizer` cache so regional fallback chains (e.g., `es-HN -> es-US -> en-US`) take effect with zero code change or redeploy.
  - `SetLanguageStatusAsync(Guid languageId, SetLanguageStatusRequest)`:
    - Activates or deactivates a non-default language (`en-US` / `IsDefault == true` cannot be deactivated -> `400 Bad Request`).
    - Deactivation preserves all existing `ContentTranslations` and `UiStringTranslations` while hiding the language from venues, dropdowns, and public prefix routing. Invalidates `IUiStringLocalizer` cache.
  - `DeleteLanguageAsync(Guid languageId)`:
    - Rejects default language (`400 Bad Request`).
    - Rejects hard-delete with `409 Conflict` when any `ContentTranslation` (checked cross-tenant via `IgnoreQueryFilters()`) or `UiStringTranslation` exists for that culture, advising deactivation instead.
    - Deletes the language only when it has zero content variants and zero UI string overrides; invalidates `IUiStringLocalizer` cache.
- **SuperAdmin HTTP API Endpoints (`PlatformAdminEndpoints.cs`)**:
  - Mapped inside existing `/api/superadmin` group (`AppPolicies.RequireAdministrator`, root-domain locked):
    - `GET /api/superadmin/languages`
    - `POST /api/superadmin/languages`
    - `PATCH /api/superadmin/languages/{languageId:guid}/status`
    - `DELETE /api/superadmin/languages/{languageId:guid}`
    - `GET /api/superadmin/languages/{cultureCode}/strings`
    - `PUT /api/superadmin/languages/{cultureCode}/strings`
- **SuperAdmin Languages Page (`SuperAdminLanguages.razor` & `SuperAdminLanguages.razor.css`)**:
  - Route `@page "/superadmin/languages"`, `@attribute [Authorize(Policy = AppPolicies.RequireAdministrator)]`, `@rendermode InteractiveServer`.
  - Lists all platform languages with BCP 47 code, URL prefix, parent fallback chain display (`es-HN → es-US → en-US`), active/inactive status badge, content/UI-override counts, Activate/Deactivate toggle, guarded Delete button (disabled when default or content exists), and **"Manage UI Strings"** button.
  - **"Add Supported Language"** form (BCP 47 code, optional Parent Fallback dropdown, English name, Native name, URL prefix, Sort order).
  - **"UI Chrome String Overrides"** workspace for the selected language (category/text filter, shows English default + effective value + `ResolvedFromCulture` badge, inline input + Save / Clear Override via `IUiStringLocalizer.UpsertUiStringAsync`).
  - Navigation link from `SuperAdminDashboard.razor` to `/superadmin/languages` without altering existing `a.btn-luxury.btn-luxury--outline` tenant links.
- **Unit, Integration & bUnit Tests**:
  - Full end-to-end Acceptance Criterion #6 flow: SuperAdmin adds `es-HN` (parent `es-US`, prefix `es-hn`), venue enables it, public `/es-hn/...` renders `es-HN` overrides -> `es-US` fallback -> `en-US` fallback for both CMS content and UI chrome strings; hard-delete blocked with `409 Conflict` while content exists; deactivation preserves content and returns `404` on `/es-hn/...`; non-admin requests to `/api/superadmin/languages` return `401`/`403`.

### Out of Scope
- Bengali/Devanagari web fonts and Spanish layout polish (Slice 74).
- Machine or AI translation of any kind.
- Translating the SuperAdmin or VenueAdmin editor UI itself (remains English).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/PlatformLanguageModels.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformLanguageService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminLanguages.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminLanguages.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/PlatformLanguageServiceAndEndpointTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminLanguagesUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/superadmin/languages`, `/superadmin` *(platform-admin portal — verified via deterministic CSS checks ZC1001–ZC1005 and bUnit tests)*
- **Scope blocks**: SuperAdmin languages management page & dashboard link only (public tenant storefronts unaffected).
- **Viewports**: mobile 375, tablet 768, desktop 1280 (mobile-first CSS Grid & Flexbox, >= 2.75rem touch targets).
- **Tokens to use** (strictly defined in `wwwroot/css/app.css` for ZC1001–ZC1005):
  - Colors: `var(--brand-primary)`, `var(--brand-secondary)`, `var(--brand-accent)`, `var(--brand-accent-dark)`, `var(--brand-text)`, `var(--brand-text-soft)`, `var(--surface-warm)`, `var(--brand-error)`, `color-mix(...)`, `currentColor`, `transparent`
  - Spacing & Radii: `var(--space-xs)`, `var(--space-sm)`, `var(--space-md)`, `var(--space-lg)`, `var(--space-xl)`, `var(--btn-radius)`, `var(--card-radius)`
  - Typography & Motion: `var(--font-heading)`, `var(--font-body)`, `var(--transition-smooth)`
  - Class prefix: `salang-` (avoid Bootstrap/Tailwind utility names).

### Contracts (`src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/PlatformLanguageModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public sealed record PlatformLanguageSummaryDto(
    Guid Id,
    string CultureCode,
    string? ParentCultureCode,
    string EnglishName,
    string NativeName,
    string UrlPrefix,
    bool IsDefault,
    bool IsActive,
    int SortOrder,
    int ContentTranslationCount,
    int UiStringOverrideCount,
    DateTimeOffset CreatedAtUtc);

public sealed record CreateSupportedLanguageRequest(
    string CultureCode,
    string? ParentCultureCode,
    string EnglishName,
    string NativeName,
    string UrlPrefix,
    int? SortOrder = null);

public sealed record SetLanguageStatusRequest(bool IsActive);

public interface IPlatformLanguageService
{
    Task<PlatformResult<IReadOnlyList<PlatformLanguageSummaryDto>>> GetLanguagesAsync(
        CancellationToken cancellationToken = default);

    Task<PlatformResult<PlatformLanguageSummaryDto>> CreateLanguageAsync(
        CreateSupportedLanguageRequest request,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<PlatformLanguageSummaryDto>> SetLanguageStatusAsync(
        Guid languageId,
        SetLanguageStatusRequest request,
        CancellationToken cancellationToken = default);

    Task<PlatformResult> DeleteLanguageAsync(
        Guid languageId,
        CancellationToken cancellationToken = default);
}
```

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Platform-Admin Language Management and UI String Overrides

  Scenario: Platform admin adds Honduran Spanish and a venue immediately renders es-HN -> es-US -> en-US
    Given a platform administrator signed in on the ZeroCoolVenue root domain
    When the administrator creates es-HN (ParentCultureCode = es-US, EnglishName = "Spanish (Honduras)", NativeName = "Español (Honduras)", UrlPrefix = "es-hn")
    Then es-HN is persisted as active with no code change or redeploy
    And a venue tenant can enable es-HN in its enabled languages
    And public requests to /es-hn/... render es-HN variants where present, es-US where absent, and en-US last for both venue content and UI chrome strings

  Scenario: Validation blocks duplicate culture codes, reserved URL prefixes, and invalid parents
    Given existing active languages en-US, es-US, bn, and ne
    When the administrator attempts to create a language with UrlPrefix "admin" or "about" or duplicate CultureCode "es-US" or non-existent ParentCultureCode "zz-ZZ"
    Then CreateLanguageAsync returns 400 Bad Request or 409 Conflict with a clear validation message and persists nothing

  Scenario: Deactivating a language hides it while preserving existing translations, and hard-delete is blocked when content exists
    Given an active language es-HN that has at least one ContentTranslation row on a tenant
    When the administrator attempts to delete es-HN via DeleteLanguageAsync
    Then the request fails with 409 Conflict and the language and translations remain intact
    When the administrator deactivates es-HN via SetLanguageStatusAsync(IsActive = false)
    Then es-HN becomes inactive, its ContentTranslation rows are preserved in PostgreSQL, and public /es-hn/... requests return 404 Not Found
    And deactivating or deleting the default en-US language is rejected with 400 Bad Request

  Scenario: SuperAdmin UI manages languages and per-language UI chrome string overrides
    Given a SuperAdmin opens /superadmin/languages
    When the admin adds a new language, toggles status, and saves a UI string override for es-HN
    Then the language table updates with fallback chain display and content counts
    And IUiStringLocalizer.UpsertUiStringAsync persists the override and updates effective resolution immediately

  Scenario: Non-administrator callers cannot access /api/superadmin/languages
    Given an anonymous user or a VenueAdmin user
    When they call GET or POST /api/superadmin/languages
    Then the API rejects the request with 401 Unauthorized or 403 Forbidden
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice 73 scoped (`slice-73.md`, `Type: UI`, `Risk: High`, contracts, validation & security guardrails, `app.css` tokens, Gherkin scenarios)
- [x] **Stage 3 (Red)**: Generate failing xUnit + integration + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement `PlatformLanguageModels.cs`, `PlatformLanguageService.cs`, `/api/superadmin/languages/*` endpoints, `SuperAdminLanguages.razor` + `.razor.css`, DI registration, and `SuperAdminDashboard.razor` link
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-73.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Two-Tier Review)**: Pass-1 local reviews (`Review` `qwen3:8b` + `Review2` `gemma4:e4b` at `16384`) + required `Risk: High` Pass-2 security/architectural audit, commit `slice-73`, and refresh `.ai/repo-map.md`
