# Slice 131: Event-Type Templates (Seeds, Service, Venue Manager & Apply Flow)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(Builds on Slice 128–130 `EventSheetTemplate` / `EventSheetTemplateItem` tables and established venue RBAC; no new auth policies, payment flows, or public storefront routes)*
- **Owner / Stage**: Stage 2 (Gemini Medium) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (`qwen2.5-coder:7b`, `16384`) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 Pass-1 (`qwen3:8b` + `gemma4:e4b`, `16384`)
- **Requirements Source**: `.ai/requirements-event-sheet.md` (Section 2.2, Section 2.7, Section 3.5, Section 4)
- **Visual Reference**: No Oasis reference counterpart for authenticated venue admin event template manager or apply-template controls; existing Oasis storefront parity preserved untouched. Verified via `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-131.md -SkipVisual` (`dotnet build -warnaserror`, full `dotnet test`, deterministic CSS checks `ZC1001`–`ZC1005`).

---

## 1. Scope & Target Files

### In Scope
1. **Platform Seed Provider & Idempotent Seeder**:
   - `IEventSheetTemplateSeedProvider` seam + `DefaultEventSheetTemplateSeedProvider` providing 5 platform seed templates (`Wedding`, `Quinceanera`, `Corporate`, `Party`, `Blank`) with deterministic GUIDs, `IsPlatformSeed = true`, `TenantId = null`, localized template name keys and item title keys (`en-US`, `es-US`, `bn`, `ne`), and anchor-relative offsets (`RentalStart`, `EventStart`, `RentalEnd`).
   - `EventSheetTemplateSeeder.SeedPlatformTemplatesAsync(...)` wired into `DatabaseInitializer.InitializeAsync` — idempotent across restarts (never duplicates seeds, never modifies venue templates).
2. **Event-Type Template Contracts, Service & Minimal API Endpoints**:
   - `EventSheetTemplateModels.cs` in `ZeroCoolVenue.Shared.UI/Features/EventSheets/` defining `EventSheetTemplateApplyModes`, DTOs (`EventSheetTemplateSummaryDto`, `EventSheetTemplateDetailDto`, `EventSheetTemplateItemDto`), request records (`UpsertEventSheetTemplateRequest`, `UpsertEventSheetTemplateItemRequest`, `ApplyEventSheetTemplateRequest`), and `IEventSheetTemplateService`.
   - `EventSheetTemplateService.cs` in `ZeroCoolVenue.Web/Features/EventSheets/`:
     - `GetTemplatesAsync` / `GetTemplateAsync`: returns active platform seeds + current tenant's active venue templates (`ReadOnly` and above).
     - `CreateVenueTemplateAsync` / `UpdateVenueTemplateAsync` / `DeleteVenueTemplateAsync`: `Manager`/`Owner`/Platform Admin only; strictly rejects mutating or deleting platform seeds (`403 Forbidden`) or another tenant's template (`404 NotFound`); never mutates existing event sheets.
     - `CopyTemplateToVenueAsync`: `Manager`/`Owner`/Platform Admin only; copies any visible platform seed or venue template into a new venue-owned template (`TenantId = currentTenant`, `IsPlatformSeed = false`), leaving the source untouched.
     - `ApplyTemplateToSheetAsync`: `Manager`/`Owner`/Platform Admin only; rejects `Archived` sheets (`409 Conflict`); resolves `RentalStart`, `EventStart`, and `RentalEnd` anchor offsets into venue-local `StartTimeLocal` + `DayOffset`; **never silently deletes hand-entered items** (when sheet has active timeline items and `Mode == Replace` without `ConfirmReplaceExistingItems == true`, returns `409 Conflict`; `Append` preserves existing items; `Replace` with `ConfirmReplaceExistingItems == true` soft-deletes existing non-vendor-generated items and inserts template items); fills `LayoutNotes` only if currently blank; sets `AppliedTemplateId` + `AppliedTemplateNameSnapshot`; records `EventSheetChangeTypes.TemplateApplied` change log entry; returns refreshed `EventSheetDetailDto`.
   - `EventSheetTemplateEndpoints.cs` mapped in `Program.cs`:
     - `GET /api/admin/event-templates`, `GET /api/admin/event-templates/{templateId:guid}` (`RequireVenueReadOnly`)
     - `POST /api/admin/event-templates`, `PUT /api/admin/event-templates/{templateId:guid}`, `POST /api/admin/event-templates/{templateId:guid}/copy`, `DELETE /api/admin/event-templates/{templateId:guid}` (`RequireVenueAdmin`)
     - `POST /api/admin/bookings/{reservationId:guid}/event-sheet/apply-template` (`RequireVenueAdmin`)
3. **Localization Keys (`en-US`, `es-US`, `bn`, `ne`)**:
   - Add `UiStringKeys.EventSheetTemplate*` keys in `UiStringModels.cs` and translations in `UiStringDefaults.cs` for template UI chrome, the 5 platform seed template names, and platform seed timeline item titles. Custom venue template names and custom item titles render verbatim untranslated.
4. **Shared RCL UI**:
   - New page `VenueAdminEventTemplates.razor` + `.razor.cs` + `.razor.css` at `/admin/event-templates` (`[Authorize(Policy = AppPolicies.RequireVenueReadOnly)]`) using pure CSS Grid/Flexbox and `app.css` tokens only (`ZC1001`–`ZC1005` clean): lists platform seeds (with `Copy to Venue` button) and venue templates (with `Edit`, `Duplicate`, `Delete` buttons), plus a create/edit template form with relative timeline items.
   - Enhance `VenueAdminEventSheet.razor` + `.razor.cs` with an **Apply Template** panel (when `CanEdit` and `IEventSheetTemplateService` is registered): choose template, set `Event Start` anchor time, select `Append` or `Replace`, require explicit confirmation checkbox when replacing existing items, and localize template-sourced item titles via `TitleLocalizationKey` when present.
   - Add conditional `Event Templates` link in `VenueAdminNav.razor` (rendered when `IEventSheetTemplateService` is registered).
5. **Tests**:
   - `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice131EventSheetTemplatesTests.cs` (xUnit service/seeder tests + bUnit UI tests).

### Out of Scope
- Vendor entries & auto-generated load-in/teardown timeline items (Slice 132).
- Conflict warnings engine (Slice 133).
- Couple/vendor/share views (Slices 134–135).
- Starter Presets system (only the `IEventSheetTemplateSeedProvider` seam is added here).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetTemplateModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/EventSheetTemplateSeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetTemplateService.cs`
  - `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetTemplateEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventTemplates.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventTemplates.razor.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventTemplates.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice131EventSheetTemplatesTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts, Interfaces & Design Tokens

### Required Namespaces
- `ZeroCoolVenue.Shared.UI.Features.Auth`
- `ZeroCoolVenue.Shared.UI.Features.EventSheets`
- `ZeroCoolVenue.Shared.UI.Features.Localization`
- `ZeroCoolVenue.Web.Infrastructure.Persistence`
- `ZeroCoolVenue.Web.Infrastructure.Persistence.Entities`
- `ZeroCoolVenue.Web.Infrastructure.Tenancy`

### DTOs & Service Interface (`EventSheetTemplateModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public static class EventSheetTemplateApplyModes
{
    public const string Append = "Append";
    public const string Replace = "Replace";

    public static readonly IReadOnlyList<string> All = [Append, Replace];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public sealed record EventSheetTemplateItemDto(
    Guid Id,
    string AnchorType,
    int OffsetMinutes,
    int DurationMinutes,
    string Title,
    string? TitleLocalizationKey,
    string Category,
    string DefaultOwnerType,
    bool IsExclusive,
    string Visibility,
    int SortOrder);

public sealed record EventSheetTemplateSummaryDto(
    Guid Id,
    bool IsPlatformSeed,
    string Name,
    string? NameLocalizationKey,
    string EventType,
    Guid? DefaultPackageId,
    string? DefaultLayoutNotes,
    int ItemCount,
    bool CanEdit,
    DateTimeOffset UpdatedAtUtc);

public sealed record EventSheetTemplateDetailDto(
    Guid Id,
    bool IsPlatformSeed,
    string Name,
    string? NameLocalizationKey,
    string EventType,
    Guid? DefaultPackageId,
    string? DefaultLayoutNotes,
    bool CanEdit,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<EventSheetTemplateItemDto> Items);

public sealed record UpsertEventSheetTemplateItemRequest(
    string AnchorType,
    int OffsetMinutes,
    int DurationMinutes,
    string Title,
    string Category,
    string DefaultOwnerType,
    bool IsExclusive,
    string Visibility,
    int SortOrder);

public sealed record UpsertEventSheetTemplateRequest(
    string Name,
    string EventType,
    Guid? DefaultPackageId,
    string? DefaultLayoutNotes,
    IReadOnlyList<UpsertEventSheetTemplateItemRequest> Items);

public sealed record CopyEventSheetTemplateRequest(string? NewName = null);

public sealed record ApplyEventSheetTemplateRequest(
    Guid TemplateId,
    TimeOnly? EventStartLocal = null,
    string Mode = EventSheetTemplateApplyModes.Append,
    bool ConfirmReplaceExistingItems = false);

public interface IEventSheetTemplateService
{
    Task<EventSheetResult<IReadOnlyList<EventSheetTemplateSummaryDto>>> GetTemplatesAsync(
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTemplateDetailDto>> GetTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTemplateDetailDto>> CreateVenueTemplateAsync(
        UpsertEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTemplateDetailDto>> UpdateVenueTemplateAsync(
        Guid templateId,
        UpsertEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetTemplateDetailDto>> CopyTemplateToVenueAsync(
        Guid sourceTemplateId,
        CopyEventSheetTemplateRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult> DeleteVenueTemplateAsync(
        Guid templateId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetDetailDto>> ApplyTemplateToSheetAsync(
        Guid reservationId,
        ApplyEventSheetTemplateRequest request,
        CancellationToken cancellationToken = default);
}
```

### Seeder Seam (`EventSheetTemplateSeeder.cs`)
```csharp
public sealed record EventSheetTemplateSeedItemDefinition(
    string AnchorType,
    int OffsetMinutes,
    int DurationMinutes,
    string Title,
    string TitleLocalizationKey,
    string Category,
    string DefaultOwnerType,
    bool IsExclusive,
    string Visibility);

public sealed record EventSheetTemplateSeedDefinition(
    Guid Id,
    string EventType,
    string Name,
    string NameLocalizationKey,
    string? DefaultLayoutNotes,
    IReadOnlyList<EventSheetTemplateSeedItemDefinition> Items);

public interface IEventSheetTemplateSeedProvider
{
    IReadOnlyList<EventSheetTemplateSeedDefinition> GetPlatformSeeds();
}
```

### Design Tokens & `data-testid` Hooks
- **Route(s)**: `/admin/event-templates`, `/admin/bookings/{ReservationId:guid}/event-sheet`
- **Tokens to use (from `wwwroot/css/app.css`)**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--card-radius`, `--btn-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **Key `data-testid` hooks**:
  - `event-templates-nav-link` (in `VenueAdminNav.razor`)
  - `event-templates-hero`, `event-templates-seed-list`, `event-templates-venue-list`, `event-templates-editor-form`
  - `event-template-copy-btn-{id}`, `event-template-edit-btn-{id}`, `event-template-delete-btn-{id}`
  - `eventsheet-template-panel`, `eventsheet-template-select`, `eventsheet-template-mode-select`, `eventsheet-template-confirm-replace`, `eventsheet-template-apply-btn`

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Event-Type Templates for Day-of Event Sheets

  Scenario: Platform seed templates seed idempotently with localized keys
    Given an empty database
    When EventSheetTemplateSeeder.SeedPlatformTemplatesAsync runs twice
    Then exactly 5 platform seed templates exist (Wedding, Quinceanera, Corporate, Party, Blank) with IsPlatformSeed = true and TenantId = null
    And every platform seed name and timeline item title has a localization key with defaults in en-US, es-US, bn, and ne

  Scenario: Venue manager copies a platform seed and edits the venue copy without altering the seed or other venues
    Given platform seed templates exist and Tenant A has a VenueAdmin Manager
    When the manager copies the Wedding seed to Tenant A and edits the venue copy name and items
    Then the Wedding platform seed remains completely unchanged
    And Tenant B cannot see or edit Tenant A's venue template
    And direct update or delete of a platform seed returns 403 Forbidden

  Scenario: Applying a template to an empty event sheet computes anchor-relative venue-local times
    Given a Draft event sheet with RentalStartLocal = 10:00, RentalEndLocal = 22:00, and no timeline items
    When the manager applies the Wedding template with EventStartLocal = 16:00
    Then timeline items are created with Source = Template anchored to RentalStart, EventStart, and RentalEnd
    And EventSheet.AppliedTemplateId is set and a TemplateApplied change log entry is written

  Scenario: Applying a template over existing timeline items never silently deletes hand-entered items
    Given a Draft event sheet with 1 existing Manual timeline item
    When the manager requests ApplyTemplateToSheetAsync with Mode = Replace and ConfirmReplaceExistingItems = false
    Then the service returns 409 Conflict and the existing Manual item remains active
    When the manager requests Mode = Append
    Then the existing Manual item remains active alongside the newly added Template items
    When the manager requests Mode = Replace with ConfirmReplaceExistingItems = true
    Then the prior Manual item is soft-deleted and replaced by the template items

  Scenario: ReadOnly venue staff can browse templates but cannot mutate or apply them
    Given a venue user with ReadOnly membership
    When they call GetTemplatesAsync they receive 200 OK with CanEdit = false
    When they call CreateVenueTemplateAsync, CopyTemplateToVenueAsync, or ApplyTemplateToSheetAsync
    Then the service returns 403 Forbidden

  Scenario: VenueAdminEventTemplates and VenueAdminEventSheet UI render template controls and confirmation gate
    Given IEventSheetTemplateService returns platform seeds and venue templates
    When VenueAdminEventTemplates renders for a Manager it displays seed and venue lists with Copy/Create actions
    When VenueAdminEventSheet renders with existing timeline items and Replace mode selected
    Then the explicit confirmation checkbox is rendered before applying over existing items
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 131 mini-spec created (`Type: UI`, `Risk: Low`)
- [x] **Stage 3 (Red)**: Generate xUnit + bUnit tests via local `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement seeder, service, endpoints, localization keys, `VenueAdminEventTemplates` UI, and `VenueAdminEventSheet` apply-template UI
- [x] **Stage 5**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-131.md -SkipVisual` (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6**: Run Pass-1 local multi-family diff reviews (`Review` `qwen3:8b`, `Review2` `gemma4:e4b` at `16384`) + finalize
