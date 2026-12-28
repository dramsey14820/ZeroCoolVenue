# Slice 108: Guided Venue Basics & Guided Photos Steps (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — *degraded to Gemini Neon Medium*) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High — *degraded to Gemini Neon Medium*) -> Stage 5 (`verify-slice.ps1` build + tests + CSS checks `ZC1001`–`ZC1005`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` Pass-1 local review)

---

## 1. Scope & Target Files

### In Scope
- Guided **Venue Basics** step (`/admin/setup/basics`) with plain-language form fields (`Name`, `ShortDescription`, `ContactEmail`, `ContactPhone`, `AddressLine`, `CityStateZip`, `TimeZoneId`, `MaxGuestCapacity`, `BusinessHoursSummary`) and incremental draft saving.
- Guided **Photos** step (`/admin/setup/photos`) covering **Main Hero Photo** (Required), **Photo Gallery** (Recommended, target from `SelfServeSetupPolicyOptions.RecommendedGalleryPhotoCount`), and **Venue Logo** (Optional).
- Plain-language upload guidance, automatic sensible alt-text default when blank, gallery photo reordering (Move Up / Move Down), sample/placeholder photo marking, and explicit conscious stock confirmation (`ConfirmStockPhotoAsync` recording `StockConfirmedAtUtc`, `StockConfirmedByUserId`, and `SetupAuditEntry`).
- Dedicated `ISetupGuidedMediaService` + minimal API endpoints (`/api/admin/setup/basics`, `/api/admin/setup/photos/*`) reusing `IGalleryMediaService` (magic-byte validation + configured storage provider) and updating `SetupStepCatalog` routes in `SetupChecklistModels.cs`.
- Unit, SQLite integration, and bUnit tests covering incremental save, alt-text defaults, sample/stock confirmation, reorder, tenant isolation, and `ReadOnly` guard.

### Out of Scope
- Starting Design / Starter Presets integration (Slice 109).
- Guided Packages, Pricing & Add-Ons (Slice 110).
- Schema changes / DDL (all `Tenant` and `GalleryMedia` columns were added in Slice 106).
- Playwright visual diff against `oasisgrandhall.com` (new `/admin/setup/*` routes have no Oasis reference counterpart; verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit).

### Target Files
> Only these files may be created or modified in this slice.
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs` *(update `SetupStepCatalog` routes for `venue-basics`, `photos-hero`, `photos-gallery`, `photos-logo`)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupGuidedBasicsPhotosModels.cs` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupBasics.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupBasics.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupPhotos.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupPhotos.razor.css` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/SetupGuidedMediaService.cs` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/SetupGuidedMediaEndpoints.cs` *(new)*
- `src/ZeroCoolVenue.Web/Program.cs` *(register `ISetupGuidedMediaService` and map `MapSetupGuidedMediaEndpoints`)*
- `tests/ZeroCoolVenue.Tests/Setup/Slice108SetupBasicsPhotosTests.cs` *(new)*

---

## 2. Reference, Routes & Design Tokens

- **Route(s)**: `/admin/setup/basics`, `/admin/setup/photos`
- **Reference counterpart**: None (internal guided onboarding UI; Oasis storefront routes untouched)
- **CSS Gate**: Deterministic checks `ZC1001`–`ZC1005` via `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-108.md -CssChecksOnly`
- **Tokens to use** (from `wwwroot/css/app.css`):
  - Colors/surfaces: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--section-about-bg`, `--surface-warm`
  - Spacing: `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`
  - Typography & shape: `--font-heading`, `--font-body`, `--card-radius`, `--btn-radius`, `--transition-smooth`

---

## 3. Contracts & API Endpoints

### Service Interface (`ISetupGuidedMediaService`)
- `Task<SetupResult<SetupVenueBasicsDto>> GetVenueBasicsAsync(CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupVenueBasicsDto>> SaveVenueBasicsAsync(UpdateSetupVenueBasicsRequest request, CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupPhotosSummaryDto>> GetPhotosSummaryAsync(CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupPhotoSlotItemDto>> UploadSetupPhotoAsync(UploadSetupPhotoRequest request, Stream content, CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupPhotoSlotItemDto>> UpdateSetupPhotoAsync(Guid mediaId, UpdateSetupPhotoMetadataRequest request, CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupPhotoSlotItemDto>> ConfirmStockPhotoAsync(Guid mediaId, CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupPhotosSummaryDto>> ReorderGalleryPhotosAsync(ReorderSetupPhotosRequest request, CancellationToken cancellationToken = default);`
- `Task<SetupResult<SetupPhotosSummaryDto>> DeleteSetupPhotoAsync(Guid mediaId, CancellationToken cancellationToken = default);`

### Endpoints (`SetupGuidedMediaEndpoints`)
- `GET /api/admin/setup/basics` (`RequireVenueReadOnly`)
- `PUT /api/admin/setup/basics` (`RequireVenueAdmin`)
- `GET /api/admin/setup/photos` (`RequireVenueReadOnly`)
- `POST /api/admin/setup/photos` (`RequireVenueAdmin`, multipart upload)
- `PUT /api/admin/setup/photos/{mediaId:guid}` (`RequireVenueAdmin`)
- `POST /api/admin/setup/photos/{mediaId:guid}/confirm-stock` (`RequireVenueAdmin`)
- `PUT /api/admin/setup/photos/reorder` (`RequireVenueAdmin`)
- `DELETE /api/admin/setup/photos/{mediaId:guid}` (`RequireVenueAdmin`)

---

## 4. Behavior (Gherkin Scenarios)

```gherkin
Feature: Guided Venue Basics & Guided Photos Setup Steps

  Scenario: Incremental save of Venue Basics updates progress without requiring all fields at once
    Given an authenticated Venue Manager on an unpublished venue tenant
    When they save Venue Basics with only Name and ContactEmail filled in
    Then the save succeeds with HTTP 200 and persists the partial draft
    And the setup checklist marks venue-basics as InProgress
    When they later fill in AddressLine, CityStateZip, and TimeZoneId and save again
    Then the setup checklist automatically marks venue-basics as Complete

  Scenario: Uploading a hero photo with blank alt text applies a plain default and enforces conscious stock confirmation
    Given an authenticated Venue Manager on an unpublished venue tenant
    When they upload a valid image to the Hero slot with blank AltText and IsSample set to true
    Then the uploaded photo receives a non-empty default AltText referencing the venue name
    And the setup checklist keeps photos-hero as InProgress because the sample photo is unconfirmed
    When they explicitly confirm the stock photo via ConfirmStockPhotoAsync
    Then StockConfirmedAtUtc and StockConfirmedByUserId are recorded with a SetupAuditEntry
    And the setup checklist automatically marks photos-hero as Complete

  Scenario: Reordering gallery photos persists sequential sort order and enforces tenant isolation
    Given an unpublished venue tenant with three gallery photos
    When an authenticated Venue Manager reorders the photos via ReorderGalleryPhotosAsync
    Then their SortOrder values are updated sequentially to match the requested order
    And any photo ID belonging to another tenant is rejected with 404 Not Found

  Scenario: Read-only venue members can view basics and photos but cannot mutate them
    Given an authenticated ReadOnly member of a venue tenant
    When they call SaveVenueBasicsAsync or ConfirmStockPhotoAsync
    Then the service rejects the request with 403 Forbidden
    And VenueAdminSetupBasics renders disabled inputs with a read-only notice

  Scenario: Guided Photos UI surfaces stock confirmation and reorder actions
    Given VenueAdminSetupPhotos renders with an unconfirmed sample hero photo and two gallery photos
    Then it displays the explicit Confirm Stock Photo action for the hero photo
    And it displays Move Up and Move Down controls for the gallery photos
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice spec finalized (`Type: UI`, `Risk: Low`, routes, contracts, tokens, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models, `SetupGuidedMediaService`, `SetupGuidedMediaEndpoints`, `VenueAdminSetupBasics`, `VenueAdminSetupPhotos`, and DI wiring
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -m:1 --no-restore -warnaserror`, `dotnet test`, and `verify-slice.ps1 -SlicePath .ai\slices\slice-108.md -CssChecksOnly` all green
- [x] **Stage 6 (Review & Commit)**: Pass-1 local diff review (`qwen3:8b` + `gemma4:e4b`), mark `Done`, commit, and run `.\.ai\update-repo-map.ps1`
