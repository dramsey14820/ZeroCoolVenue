# Slice 112: Guided Languages & Translation-Needed Setup Step (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `ISetupLanguagesService`, API endpoints, updates localization config preservation, checklist evaluation, and root `dir` attribute)*
- **Owner / Stage**: Stage 2 -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1` CSS checks + build + tests) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + `llama3.1:8b` -> Pass-2 audit)

---

## 1. Scope & Target Files

### In Scope
- Guided Venue Setup **Languages & Translations** step at `/admin/setup/languages` (linking from the Setup Checklist `languages` step).
- Enable/disable active platform languages for the venue (English `en-US` is always enabled as the canonical default source language, reusing `ILocalizationService` and `Tenant.LocalizationConfigJson`).
- Explicit single-language attestation (`ConfirmSingleLanguageAsync`) so English-only venues can complete the step cleanly without skipping.
- Per-area translation status inventory across Homepage, Site Navigation, active Event Packages, active Venue Spaces, and enabled CMS Pages for every enabled non-default language.
- Countable `"translation needed"` flags per area + culture with owner workflow choices (`OwnerSelf` = "I'll do it" vs. `NeedsHelp` = "Needs help" with optional note), persisted inside `Tenant.LocalizationConfigJson` without losing flags when toggling enabled languages.
- Placeholder copy warnings scanned identically across English source copy and all enabled non-default language translations (warn-only by default, never blocking unless `SelfServeSetupPolicyOptions.BlockGoLiveOnMissingTranslations` is enabled; English `en-US` fallback prevents blank storefront sections).
- Side-by-side English source vs. target language translation editor right inside `/admin/setup/languages` (saving draft or saving & publishing directly through `ILocalizationService` using existing sparse translation payloads).
- RTL-safe CSS logical properties (`padding-inline`, `padding-block`, `margin-inline`, `margin-block`, `border-inline-start`, `text-align: start`) on the setup languages page, plus a shared `LocalizationDirectionHelper` setting `dir="rtl"` for RTL cultures (such as Arabic `ar`, Hebrew `he`, Persian `fa`, Urdu `ur`) in the translation editor inputs and the root HTML element.
- Role guards (`RequireVenueReadOnly` for reads, `RequireVenueAdmin` for writes), strict `TenantId` isolation (returning `404` for cross-tenant entities), and `SetupAuditEntry` logging on every mutation.

### Out of Scope
- Machine translation APIs or automated third-party translation vendors.
- Adding new platform-wide languages (already managed by Platform Admin on `/superadmin/languages`).
- Go-Live Review Gate queue UI (Slice 115) or Done-For-You queue workflow (Slice 116).

### Target Files
> Write ONLY these files.
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/LocalizationModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/LanguageRoutingModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupLanguagesModels.cs`
- `src/ZeroCoolVenue.Web/Features/Localization/LocalizationService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupChecklistService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupLanguagesService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupLanguagesService.EditorMapping.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupLanguagesEndpoints.cs`
- `src/ZeroCoolVenue.Web/Components/App.razor`
- `src/ZeroCoolVenue.Web/Program.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupLanguages.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupLanguages.razor.css`
- `tests/ZeroCoolVenue.Tests/Setup/Slice112SetupLanguagesTests.cs`

---

## 2. Reference & Styling

- **Route(s)**: `/admin/setup/languages`
- **Reference Site**: None (internal guided venue setup route; verified via deterministic CSS checks `ZC1001`–`ZC1005`, `dotnet build -warnaserror`, xUnit SQLite integration tests, and bUnit component tests).
- **Layout & Accessibility**: Pure CSS Grid & Flexbox, mobile-first (`min-height: 2.75rem` touch targets), RTL-safe CSS logical properties (`padding-inline`, `padding-block`, `margin-inline`, `margin-block`, `border-inline-start`, `text-align: start`), using only design tokens defined in app.css (`--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--surface-warm`, `--section-about-bg`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--card-radius`, `--btn-radius`, `--transition-smooth`). Zero inline styles, zero hex literals, zero physical `px` margins/padding/gaps, zero Bootstrap/Tailwind classes.

---

## 3. Contracts & Behavior

### Key Contracts
- `TranslationFlagConfigDto(string EntityType, Guid EntityId, string CultureCode, string WorkflowMode, string? Note = null, DateTimeOffset? UpdatedAtUtc = null)` added to `LocalizationModels.cs`; `TenantLocalizationConfigDto` gains optional `IReadOnlyList<TranslationFlagConfigDto>? TranslationFlags = null`.
- `LocalizationDirectionHelper` in `LanguageRoutingModels.cs` with `IsRightToLeft(string? cultureCode)` and `GetDirection(string? cultureCode)`.
- `TranslationWorkflowModes` (`OwnerSelf`, `NeedsHelp`), `SetupTranslationAreaStatuses` (`Translated`, `TranslatedWithPlaceholder`, `DraftOnly`, `NeedsRefresh`, `TranslationNeeded`), `TranslationPlaceholderDetector`, DTOs (`SetupLanguageOptionDto`, `SetupLanguageWarningDto`, `SetupTranslationAreaLanguageDto`, `SetupTranslationAreaDto`, `SetupLanguagesOverviewDto`, `SetupTranslationFieldDto`, `SetupTranslationEditorDto`, `UpdateSetupLanguagesRequest`, `ConfirmSingleLanguageRequest`, `UpdateTranslationFlagRequest`, `SaveSetupAreaTranslationRequest`), and `ISetupLanguagesService` in `SetupLanguagesModels.cs`.
- Endpoints mapped under `/api/admin/setup/languages`:
  - `GET /api/admin/setup/languages` (`RequireVenueReadOnly`)
  - `GET /api/admin/setup/languages/editor` (`RequireVenueReadOnly`)
  - `PUT /api/admin/setup/languages/enabled` (`RequireVenueAdmin`)
  - `POST /api/admin/setup/languages/single-language` (`RequireVenueAdmin`)
  - `PUT /api/admin/setup/languages/flags` (`RequireVenueAdmin`)
  - `PUT /api/admin/setup/languages/editor` (`RequireVenueAdmin`)

### Gherkin Acceptance Scenarios

```gherkin
Feature: Guided Languages & Translation-Needed Setup Step

  Scenario: Owner enables additional platform languages and views countable per-area translation status
    Given an authenticated Venue Owner for a venue with a Homepage, Site Navigation, an active Event Package, an active Venue Space, and an enabled CMS Page
    And platform languages include English (en-US) and Spanish (es-US)
    When the owner enables Spanish via UpdateEnabledLanguagesAsync
    Then the overview lists Spanish as enabled alongside English
    And every localizable area reports TranslationNeeded for es-US
    And TotalTranslationNeededCount equals the number of untranslated area-language pairs
    And TotalOwnerTodoCount matches TotalTranslationNeededCount with default workflow mode OwnerSelf
    And a LanguagesUpdated SetupAuditEntry is recorded

  Scenario: Owner flags an area as Needs help and switches another to I'll do it without losing flags on language toggle
    Given a venue with Spanish (es-US) enabled and an active Event Package
    When the owner marks the Event Package for es-US as NeedsHelp with a note via UpdateTranslationFlagAsync
    Then TotalNeedsHelpCount increments to 1 and the area-language status records WorkflowMode NeedsHelp and the note
    When the owner toggles enabled languages to include Bengali (bn) while keeping Spanish (es-US)
    Then the existing Spanish NeedsHelp flag is preserved
    When the owner switches that Event Package back to OwnerSelf
    Then TotalNeedsHelpCount decrements to 0 and TranslationFlagUpdated audit entries are recorded

  Scenario: Side-by-side English source translation saves and publishes cleanly and clears TranslationNeeded
    Given a venue with Spanish (es-US) enabled and an active Event Package named "Grand Ballroom"
    When the owner loads GetAreaTranslationEditorAsync for that Event Package and es-US
    Then the editor returns English source fields alongside empty Spanish target fields and Direction "ltr"
    When the owner saves and publishes translated fields via SaveAreaTranslationAsync
    Then the Event Package status for es-US becomes Translated
    And TotalTranslatedCount increments and TotalTranslationNeededCount decrements
    And ILocalizationService.ResolveEventPackageAsync returns the translated Spanish name while keeping English fallback for blank fields

  Scenario: Placeholder copy in an enabled non-default language warns identically to English
    Given a venue with Spanish (es-US) enabled and an active Event Package whose Spanish translation contains "[placeholder] Paquete de prueba"
    When the owner loads GetOverviewAsync
    Then PlaceholderCopyWarningCount is at least 1
    And PlaceholderWarnings includes a warning for es-US on that Event Package
    And the area-language status reports TranslatedWithPlaceholder

  Scenario: Single-language venue completes the Languages step via explicit attestation and respects role & tenant boundaries
    Given a venue with only English (en-US) enabled
    When the Venue Owner calls ConfirmSingleLanguageAsync
    Then SingleLanguageConfirmed is true and the Setup Checklist marks the languages step Complete with ManualAttestation
    When a ReadOnly venue member attempts to update enabled languages or translation flags
    Then the service returns 403 Forbidden
    When a Venue Owner requests the translation editor for an Event Package belonging to another tenant
    Then the service returns 404 NotFound

  Scenario: Guided Languages UI renders language toggles, countable flags, side-by-side RTL-aware editor, and preserves venue query parameter
    Given the VenueAdminSetupLanguages component rendered at /admin/setup/languages?venue=alpha-hall
    And an enabled RTL language Arabic (ar) alongside English (en-US) with one NeedsHelp area
    When the component initializes and loads the side-by-side editor for Arabic
    Then the page displays enabled language toggles, countable translation-needed and needs-help totals, fallback policy notice, and multi-venue navigation links with ?venue=alpha-hall
    And the side-by-side editor renders English source text next to target inputs with dir="rtl"
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice 112 mini-spec finalized
- [x] **Stage 3 (Red)**: Failing xUnit/bUnit tests generated (`qwen2.5-coder:7b`, `num_ctx: 8192`) and aligned
- [x] **Stage 4 (Green)**: Models, `LocalizationDirectionHelper`, `SetupLanguagesService`, endpoints, `SetupChecklistService` refinement, `App.razor` `dir`, and RTL-safe `VenueAdminSetupLanguages` UI implemented
- [x] **Stage 5 (Verify)**: `dotnet build -warnaserror`, full `dotnet test`, and `verify-slice.ps1 -CssChecksOnly` green
- [x] **Stage 6 (Review & Commit)**: Pass-1 multi-family local review (`Review`, `Review2`, `Review3`) + Pass-2 audit, ledger updated, committed, and repo-map refreshed
