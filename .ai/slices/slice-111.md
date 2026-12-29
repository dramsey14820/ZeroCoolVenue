# Slice 111: Contract Template Upload Step (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `ISetupContractService` contract, handles authenticated private file upload/download outside webroot with PDF/DOCX magic-byte & archive verification, enforces owner-only contract replacement, and updates setup deferral/audit state)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — *DEGRADED:claude-opus-5.5>gemini-high*) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High — *DEGRADED:claude-sonnet-5.5>gemini-high*) -> Stage 5 (`verify-slice.ps1` build + tests + CSS checks `ZC1001`–`ZC1005`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + `llama3.1:8b` -> Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Contract Template Setup Contracts & Validator** (`SetupContractModels.cs`):
  - `ISetupContractService` and DTOs: `SetupContractOverviewDto`, `ContractTemplateVersionDto`, `UploadContractTemplateRequest`, `DeferContractTemplateRequest`, `DownloadedContractTemplate`.
  - Pure file validation helper `ContractTemplateFileValidator` validating max size (10 MB), allowed extensions (`.pdf`, `.docx`), PDF magic bytes (`%PDF-`), and DOCX ZIP signature + OpenXML structure (`[Content_Types].xml` and `word/document.xml`), rejecting empty, oversized, spoofed, or arbitrary ZIP files.
  - Plain-language constants for the non-legal-advice disclaimer and the follow-up booking-attachment notice (`SetupContractCopy`).
  - Update `SetupStepCatalog` in `SetupChecklistModels.cs` so the `contract` step routes to `/admin/setup/contract`.
  - Add optional `PrivateContractRootPath` to `SelfServeSetupPolicyOptions` in `SelfServeSetupConstants.cs` (defaults to `<ContentRootPath>/App_Data/contract-templates`, never under `wwwroot`).
- **Private Versioned Contract Template Service & Endpoints** (`SetupContractService.cs`, `SetupContractEndpoints.cs`):
  - Read overview (`GET /api/admin/setup/contract`, `RequireVenueReadOnly`): returns current template, full version history (newest first, retaining superseded versions), deferral state (`IsDeferred`, `DeferredAtUtc`, `DeferredNote`), actor capabilities (`CanUploadInitial`, `CanReplaceContract`, `CanDefer`, `IsOwner`), and disclaimer/follow-up copy.
  - Upload / Replace (`POST /api/admin/setup/contract`, `RequireVenueAdmin`):
    - Validates file via `ContractTemplateFileValidator` and sanitizes filename.
    - Stores bytes strictly in private disk storage (`App_Data/contract-templates/{tenantId:N}/{templateId:N}{ext}`) with path-traversal protection (`ResolveSafePrivatePath`)—never under `wwwroot`.
    - When **no current template exists**: Venue `Manager`, `Owner`, or `Administrator` can upload Version 1 (`ReadOnly` -> `403 Forbidden`).
    - When a **current template already exists**: Replacing it is an **Owner-only commit** (`VenueMembershipRoles.IsOwner` or `Administrator`, unless `SelfServeSetupPolicyOptions.StaffCanCommitOwnerActions` is true). Venue `Manager` receives `403 Forbidden`.
    - Replacement creates `VersionNumber = currentMax + 1` with `IsCurrent = true`, marks prior current template `IsCurrent = false` and sets `SupersededByTemplateId = newTemplate.Id`, retains all prior DB rows and private files intact, clears `VenueSetupProgress.ContractDeferred`, and writes a `SetupAuditEntry`.
  - Explicit Deferral (`POST /api/admin/setup/contract/defer`, `DELETE /api/admin/setup/contract/defer`, `RequireVenueAdmin`):
    - Records explicit deferral on `VenueSetupProgress` (`ContractDeferred = true`, `ContractDeferredAtUtc`, `ContractDeferredByUserId`) and logs a `SetupAuditEntry` with optional note. Rejects deferral (`400 Bad Request`) if a current contract template is already uploaded.
    - Clearing deferral resets `ContractDeferred = false` (and clears any `Skipped` state on the `contract` step) and logs a `SetupAuditEntry`.
  - Authenticated Private Download (`GET /api/admin/setup/contract/{templateId:guid}/download`, `RequireVenueReadOnly`):
    - Strictly tenant-isolated (`IgnoreQueryFilters()` + `TenantId == tenantId`; returns `404 Not Found` across tenants).
    - Allows downloading both the current version and retained superseded versions with `X-Content-Type-Options: nosniff` and `Cache-Control: no-store`.
- **Guided Contract Template Upload UI** (`VenueAdminSetupContract.razor`, `VenueAdminSetupContract.razor.css`):
  - Mobile-first pure CSS Grid/Flexbox page at `/admin/setup/contract` using `app.css` tokens only (`ZC1001`–`ZC1005` clean).
  - Prominently renders the plain-language **Not Legal Advice Disclaimer** and booking-attachment follow-up note.
  - Displays current contract status (Ready / Deferred / Not Uploaded), `InputFile` upload/replace control (`.pdf,.docx`), owner-only replacement notice for non-owner staff when a template already exists, explicit "Defer Contract Until After Launch" button + clear-deferral button, and full retained version history list with private download links.
- **Automated Tests** (`Slice111SetupContractTests.cs`): xUnit + SQLite integration tests + bUnit UI tests covering every Gherkin scenario.

### Out of Scope
- Automatic attachment of contract templates to customer bookings or e-signature workflows (tracked as a post-onboarding follow-up).
- Schema changes / DDL (`ContractTemplate` table and `VenueSetupProgress.ContractDeferred` columns were created in Slice 106).
- Playwright visual diff against `oasisgrandhall.com` (new `/admin/setup/contract` route has no Oasis counterpart; verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit).

### Target Files
> Only these files may be created or modified in this slice.
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SelfServeSetupConstants.cs` *(add optional `PrivateContractRootPath` to `SelfServeSetupPolicyOptions`)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs` *(update `SetupStepCatalog` route for `contract` -> `/admin/setup/contract`)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupContractModels.cs` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupContract.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupContract.razor.css` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/SetupContractService.cs` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/SetupContractEndpoints.cs` *(new)*
- `src/ZeroCoolVenue.Web/Program.cs` *(register `ISetupContractService` and map `MapSetupContractEndpoints`)*
- `tests/ZeroCoolVenue.Tests/Setup/Slice111SetupContractTests.cs` *(new)*

---

## 2. Reference, Routes & Design Tokens

- **Route(s)**: `/admin/setup/contract`
- **Reference counterpart**: None (internal guided onboarding UI)
- **CSS Gate**: Deterministic checks `ZC1001`–`ZC1005` via `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-111.md -CssChecksOnly`
- **Tokens to use** (from `wwwroot/css/app.css`):
  - Colors/surfaces: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--section-about-bg`, `--surface-warm`
  - Spacing: `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`
  - Typography & shape: `--font-heading`, `--font-body`, `--card-radius`, `--btn-radius`, `--transition-smooth`

---

## 3. Contracts & API Endpoints

### Service Interface (`ISetupContractService`)
```csharp
public interface ISetupContractService
{
    Task<SetupResult<SetupContractOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<ContractTemplateVersionDto>> UploadContractTemplateAsync(
        UploadContractTemplateRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupContractOverviewDto>> DeferContractAsync(
        DeferContractTemplateRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupContractOverviewDto>> ClearDeferralAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<DownloadedContractTemplate>> DownloadVersionAsync(
        Guid templateId,
        CancellationToken cancellationToken = default);
}
```

### Endpoints (`SetupContractEndpoints`)
- `GET /api/admin/setup/contract` (`RequireVenueReadOnly`)
- `POST /api/admin/setup/contract` (`RequireVenueAdmin`, multipart/form-data `file`, `.DisableAntiforgery()`)
- `POST /api/admin/setup/contract/defer` (`RequireVenueAdmin`)
- `DELETE /api/admin/setup/contract/defer` (`RequireVenueAdmin`)
- `GET /api/admin/setup/contract/{templateId:guid}/download` (`RequireVenueReadOnly`)

---

## 4. Behavior (Gherkin Scenarios)

```gherkin
Feature: Contract Template Upload, Versioned Replacement, and Explicit Deferral

  Scenario: Uploading an initial PDF or DOCX contract stores it privately and completes the contract step
    Given an authenticated Venue Manager on an unpublished venue tenant with no contract uploaded
    When they upload a valid PDF contract template via UploadContractTemplateAsync
    Then Version 1 is persisted with IsCurrent true and its file is stored outside wwwroot in private storage
    And a SetupAuditEntry is recorded and the setup checklist marks the contract step as Complete
    And DownloadVersionAsync returns the stored PDF bytes for the same tenant

  Scenario: Replacing an existing contract is owner-only and retains all prior versions intact
    Given a venue tenant that already has a Version 1 current contract template
    When an authenticated Venue Manager calls UploadContractTemplateAsync with a valid DOCX file
    Then the service rejects the replacement with 403 Forbidden
    When an authenticated Venue Owner calls UploadContractTemplateAsync with a valid DOCX file
    Then Version 2 becomes IsCurrent true and Version 1 becomes IsCurrent false with SupersededByTemplateId pointing to Version 2
    And both Version 1 and Version 2 remain listed in GetOverviewAsync and downloadable via DownloadVersionAsync

  Scenario: Invalid, oversized, or spoofed contract files are rejected with 400 Bad Request
    Given an authenticated Venue Owner
    When they upload an empty file, a spoofed PDF without %PDF- magic bytes, or a ZIP archive renamed to .docx without OpenXML word/document.xml
    Then UploadContractTemplateAsync rejects the upload with 400 Bad Request and persists no file or database row

  Scenario: Explicit deferral records timestamp and actor, skips the contract step, and clears when a contract is uploaded
    Given an authenticated Venue Manager on a venue tenant with no contract template
    When they call DeferContractAsync with an optional note
    Then VenueSetupProgress records ContractDeferred true with ContractDeferredAtUtc and ContractDeferredByUserId and a SetupAuditEntry
    And the setup checklist marks the contract step as Skipped (addressed without blocking go-live)
    When they subsequently upload a valid PDF contract template
    Then ContractDeferred is cleared to false and the checklist marks the contract step as Complete

  Scenario: Cross-tenant downloads and ReadOnly mutations are strictly blocked
    Given Tenant A has a stored contract template and Tenant B is a different venue tenant
    When Tenant B calls DownloadVersionAsync with Tenant A's template ID
    Then the service returns 404 Not Found
    When a ReadOnly member of Tenant A calls UploadContractTemplateAsync or DeferContractAsync
    Then the service returns 403 Forbidden

  Scenario: Guided Contract UI renders non-legal-advice disclaimer, version history, and owner-only replace guidance
    Given VenueAdminSetupContract renders for a non-owner Manager with an existing Version 1 contract template
    Then it displays the plain-language non-legal-advice disclaimer and booking-attachment follow-up note
    And it displays Version 1 in the version history with a download link
    And it displays the owner-only replacement notice instead of enabling replacement upload
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice 111 spec finalized (`Type: UI`, `Risk: High`, routes, contracts, private versioned storage, owner-only replace, tokens, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models/validator, `SetupContractService`, `SetupContractEndpoints`, `VenueAdminSetupContract`, and DI wiring
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -m:1 --no-restore -warnaserror`, `dotnet test`, and `verify-slice.ps1 -SlicePath .ai\slices\slice-111.md -CssChecksOnly` all green
- [x] **Stage 6 (Review & Audit)**: Pass-1 local diff review (`qwen3:8b` `16384` + `gemma4:e4b` + `llama3.1:8b`) + Pass-2 architectural/security audit (`Risk: High`), mark `Done`, commit, and run `.\.ai\update-repo-map.ps1`
