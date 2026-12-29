# Slice 109: Starting Design Step & ISetupPresetProvider Seam (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — *degraded to Gemini Neon Medium*) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High — *degraded to Gemini Neon Medium*) -> Stage 5 (`verify-slice.ps1` build + tests + CSS checks `ZC1001`–`ZC1005`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` Pass-1 local review)

---

## 1. Scope & Target Files

### In Scope
- Introduce the **`ISetupPresetProvider`** seam (`SetupPresetCatalogDto`, `SetupPresetSummaryDto`) with a default `UnavailableSetupPresetProvider` that reports starter presets as not available yet so the Starting Design step degrades cleanly without blocking go-live, while allowing the future Starter Presets feature to plug in via DI with zero UI/service rewrite.
- Dedicated **`ISetupDesignService`** + **`SetupDesignService`** + minimal API endpoints (`/api/admin/setup/design`, `/confirm-blank`, `/apply-preset`, `/brand-style`) integrating with `IHomePageService` (`Tenant.ThemeJson`), `VenueSetupStepState`, and `SetupAuditEntry`.
- Guided **Starting Design** page (`/admin/setup/design`, `VenueAdminSetupDesign.razor` + `.razor.css`):
  - Starter Preset gallery section: shows a plain-language "coming soon / not available yet" notice + **Confirm Clean Blank Start** action when presets are unavailable, or selectable preset cards when an `ISetupPresetProvider` supplies them.
  - Quick **Brand Colors & Fonts** form (primary, secondary, accent colors, curated heading/body font pairings, button shape) backed by `IHomePageService.UpdateAdminStyleAsync` (no custom CSS or code).
  - **Unified Placeholder & Sample Content Summary** showing counts of unconfirmed sample photos, sample/draft packages, and sample/draft add-ons with plain warnings and direct links.
  - Read-only enforcement for `ReadOnly` venue members (can view, cannot mutate).
- Update `SetupStepCatalog` in `SetupChecklistModels.cs` so `starting-design` routes to `/admin/setup/design`.
- xUnit + SQLite integration tests and bUnit component tests.

### Out of Scope
- Building the ~12 full-site Starter Presets library (separate feature; plugs into `ISetupPresetProvider` later).
- Guided Packages, Pricing & Add-Ons (Slice 110).
- Schema changes / DDL (all setup tables and `Tenant.ThemeJson` already exist).
- Playwright visual diff against `oasisgrandhall.com` (internal `/admin/setup/design` route has no Oasis counterpart; verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit).

### Target Files
> Only these files may be created or modified in this slice.
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs` *(update `SetupStepCatalog` route for `starting-design` -> `/admin/setup/design`)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupDesignModels.cs` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupDesign.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupDesign.razor.css` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/UnavailableSetupPresetProvider.cs` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/SetupDesignService.cs` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/SetupDesignEndpoints.cs` *(new)*
- `src/ZeroCoolVenue.Web/Program.cs` *(register `ISetupPresetProvider`, `ISetupDesignService`, and map `MapSetupDesignEndpoints`)*
- `tests/ZeroCoolVenue.Tests/Setup/Slice109SetupDesignTests.cs` *(new)*

---

## 2. Reference, Routes & Design Tokens

- **Route(s)**: `/admin/setup/design`
- **Reference counterpart**: None (internal guided onboarding UI; Oasis storefront routes untouched)
- **CSS Gate**: Deterministic checks `ZC1001`–`ZC1005` via `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-109.md -CssChecksOnly`
- **Tokens to use** (from `wwwroot/css/app.css`):
  - Colors/surfaces: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--section-about-bg`, `--surface-warm`
  - Spacing: `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`
  - Typography & shape: `--font-heading`, `--font-body`, `--card-radius`, `--btn-radius`, `--transition-smooth`

---

## 3. Contracts & API Endpoints

### Preset Seam (`ISetupPresetProvider`)
- `Task<SetupPresetCatalogDto> GetAvailablePresetsAsync(CancellationToken cancellationToken = default);`
- `Task<SetupPresetSummaryDto?> GetPresetByKeyAsync(string presetKey, CancellationToken cancellationToken = default);`

### Service Interface (`ISetupDesignService`)
- `Task<SetupResult<SetupDesignOverviewDto>> GetDesignOverviewAsync(CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupDesignOverviewDto>> ConfirmBlankStartAsync(ConfirmBlankDesignRequest? request = null, CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupDesignOverviewDto>> ApplyPresetAsync(ApplySetupPresetRequest request, CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupDesignOverviewDto>> SaveQuickBrandStyleAsync(UpdateSetupBrandStyleRequest request, CancellationToken cancellationToken = default);`

### Endpoints (`SetupDesignEndpoints`)
- `GET /api/admin/setup/design` (`RequireVenueReadOnly`)
- `POST /api/admin/setup/design/confirm-blank` (`RequireVenueAdmin`)
- `POST /api/admin/setup/design/apply-preset` (`RequireVenueAdmin`)
- `PUT /api/admin/setup/design/brand-style` (`RequireVenueAdmin`)

---

## 4. Behavior (Gherkin Scenarios)

```gherkin
Feature: Starting Design Setup Step & ISetupPresetProvider Seam

  Scenario: Default UnavailableSetupPresetProvider degrades cleanly and allows confirming blank start
    Given an unpublished venue tenant with no Starter Presets registered
    When an authenticated Venue Manager loads the Starting Design overview
    Then PresetCatalog.IsAvailable is false with a plain-language unavailable notice
    When they call ConfirmBlankStartAsync
    Then the starting-design step state is persisted as Complete with ManualAttestation
    And a SetupAuditEntry is recorded for StartingDesignBlankConfirmed

  Scenario: Applying a preset when a provider supplies presets updates brand style and completes the step
    Given an ISetupPresetProvider returning a preset with key "warm-editorial"
    When an authenticated Venue Manager calls ApplyPresetAsync with key "warm-editorial"
    Then IHomePageService.UpdateAdminStyleAsync is called with the preset's colors and fonts
    And the starting-design step is marked Complete with a SetupAuditEntry

  Scenario: Saving quick brand colors and fonts validates inputs and updates Tenant style
    Given an authenticated Venue Manager on an unpublished venue tenant
    When they call SaveQuickBrandStyleAsync with valid hex colors, curated fonts, and button shape
    Then IHomePageService.UpdateAdminStyleAsync persists the updated style
    And an invalid hex color is rejected with 400 Bad Request

  Scenario: Unified placeholder summary accurately counts sample media, packages, and add-ons
    Given a venue tenant with 1 unconfirmed sample photo, 1 sample package, and 1 draft add-on
    When GetDesignOverviewAsync is called
    Then Placeholders.TotalPlaceholderCount is 3 with plain-language warnings listed
    And items belonging to another tenant are excluded

  Scenario: Read-only venue members can view design overview but cannot mutate it
    Given an authenticated ReadOnly member of a venue tenant
    When they call ConfirmBlankStartAsync or SaveQuickBrandStyleAsync
    Then the service rejects the request with 403 Forbidden
    And VenueAdminSetupDesign renders disabled controls with a read-only notice

  Scenario: Starting Design UI renders unavailable preset notice or preset cards cleanly
    Given VenueAdminSetupDesign renders when PresetCatalog.IsAvailable is false
    Then it shows the starter-presets unavailable notice and the Confirm Clean Blank Start button
    And it displays the unified placeholder summary warnings
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice spec finalized (`Type: UI`, `Risk: Low`, routes, `ISetupPresetProvider` seam, contracts, tokens, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models, `UnavailableSetupPresetProvider`, `SetupDesignService`, `SetupDesignEndpoints`, `VenueAdminSetupDesign`, and DI wiring
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -m:1 --no-restore -warnaserror`, `dotnet test`, and `verify-slice.ps1 -SlicePath .ai\slices\slice-109.md -CssChecksOnly` all green
- [x] **Stage 6 (Review & Commit)**: Pass-1 local diff review (`qwen3:8b` + `gemma4:e4b`), mark `Done`, commit, and run `.\.ai\update-repo-map.ps1`
