# Slice 129: Venue Event Sheet Service, Endpoints, Final-Count & Diagram Integration, and Localized UI Chrome

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(new `IEventSheetService` contract, server-side per-venue RBAC `ReadOnly` vs `Manager`/`Owner`, final guest count delegation into `IVendorSettlementService`, `IGalleryMediaService` diagram uploads, and 4-language UI chrome localization)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stages 3–5 (Local Ollama) -> Stage 6 (Pass-1 Local Review -> Pass-2 Gemini High Audit)
- **Requirements Source**: `.ai/requirements-event-sheet.md` (Section 2, Section 3, Section 4)

---

## 1. Scope & Target Files

### In Scope
- `EventSheetModels.cs` (`ZeroCoolVenue.Shared.UI.Features.EventSheets`): detail DTOs (`EventSheetDetailDto`, `EventSheetTimelineItemDto`, `EventSheetContactDto`, `EventSheetVendorEntrySummaryDto`, `EventSheetDiagramDto`), request DTOs (`UpdateEventSheetHeaderRequest`, `UpdateEventSheetLayoutRequest`, `UpdateEventSheetFinalGuestCountRequest`, `UpsertTimelineItemRequest`, `ReorderTimelineItemRequest`, `UpsertSheetContactRequest`, `UploadSheetDiagramRequest`), and `IEventSheetService`.
- `EventSheetService.cs` (`ZeroCoolVenue.Web.Features.EventSheets`):
  - Server-side per-venue authorization using `ITenantContext`, `ICurrentUserService`, and `IVenueMembershipService`:
    - Read (`GetVenueSheetByReservationAsync`): `AppRoles.Administrator` (no `tenant_id` claim) OR active venue member (`VenueMembershipRoles.ReadOnly`+). Returns `CanEdit = isManagerOrHigher && state != Archived`. Auto-creates sheet via `IEventSheetLifecycleService.EnsureSheetForReservationAsync` when the booking is confirmed (`DateHeld`/`Contracted`/`Completed`) and no sheet exists yet.
    - Write (all mutation methods): `AppRoles.Administrator` (no `tenant_id` claim) OR `VenueMembershipRoles.Manager` (`Manager`/`Owner`). Rejects `ReadOnly`, `Vendor`, `VenueCustomer`, and non-members with `403 Forbidden`. Rejects mutations on `Archived` sheets with `409 Conflict`.
  - Header & all-day notes (`UpdateHeaderAsync`): validates `RentalEndLocal > RentalStartLocal`, updates rental window + `AllDayNotes`, logs `RentalWindowChanged` / `LayoutUpdated`.
  - Timeline CRUD (`CreateTimelineItemAsync`, `UpdateTimelineItemAsync`, `DuplicateTimelineItemAsync`, `ReorderTimelineItemAsync`, `DeleteTimelineItemAsync`):
    - Validates `Title` (1..200), `DurationMinutes` (5..1440), `DayOffset` (-7..7), `Category`, `OwnerType`, `Visibility`; computes `EndTimeLocal` on read; sorts by `(DayOffset, StartTimeLocal, SortOrder, CreatedAtUtc)`.
    - `ReorderTimelineItemAsync` swaps `SortOrder` with the adjacent non-deleted item sharing the same `(DayOffset, StartTimeLocal)` (`"Up"` / `"Down"`).
    - `DeleteTimelineItemAsync` soft-deletes (`IsDeleted = true`, `DeletedAtUtc`, `DeletedByUserId`) and writes `EventSheetChangeLog` (`TimelineItemDeleted`) with item title/time.
  - Layout notes, counts & diagrams (`UpdateLayoutAsync`, `UploadDiagramAsync`, `RemoveDiagramAsync`):
    - Validates non-negative `TablesCount`/`ChairsCount`; sets `ChairsBelowFinalGuestCount = ChairsCount.HasValue && FinalGuestCount.HasValue && ChairsCount.Value < FinalGuestCount.Value` (never blocks saving!).
    - `UploadDiagramAsync` delegates to `IGalleryMediaService.UploadMediaAsync` with `UsageScope = MediaUsageScopes.EventSheet`, `IsPublished = false`, `Category = "EventSheet"`. Supports 1 primary diagram (`DiagramMediaId` + `DiagramCaption`) plus up to `EventSheetPolicyOptions.MaxAdditionalDiagrams` (default `3`) entries stored in `AdditionalDiagramsJson`.
    - `RemoveDiagramAsync` unlinks the diagram from primary or `AdditionalDiagramsJson` and deletes the blob/record via `IGalleryMediaService.DeleteMediaAsync`.
  - Final guest count (`UpdateFinalGuestCountAsync`):
    - Validates `1..10000`.
    - If the reservation has any active per-guest `ReservationVendorLeg` (`PricingModelSnapshot == PerGuest` and `LegStatus` in `Confirmed`/`PendingVendorConfirmation`), delegates to `IVendorSettlementService.AdjustFinalGuestCountAsAdminAsync` so leg recalculation, refunds/balance, and `EventReservation.GuestCount` remain **one source of truth**. Otherwise updates `EventReservation.GuestCount` directly.
    - Updates `EventSheet.FinalGuestCount`, `FinalGuestCountUpdatedByUserId`, `FinalGuestCountUpdatedByLabel`, `FinalGuestCountUpdatedAtUtc`, and logs `FinalGuestCountChanged` (`OldValue` -> `NewValue`).
  - Contacts CRUD (`UpsertContactAsync`, `DeleteContactAsync`): validates `Name`, `RoleLabel`, `OwnerType`, `Visibility` (`SheetContactVisibilities.IsValid`); writes `ContactUpdated` change log.
  - Finalize / Un-finalize (`SetFinalizedStateAsync`): toggles `Draft` <-> `Finalized` (never locks editing per Defaults!), sets/clears `FinalizedAtUtc`/`FinalizedByUserId`, writes `SheetFinalized`/`SheetUnfinalized` change log.
- `EventSheetEndpoints.cs` (`ZeroCoolVenue.Web.Features.EventSheets`):
  - `GET /api/admin/bookings/{reservationId:guid}/event-sheet` under `AppPolicies.RequireVenueReadOnly`.
  - Write routes under `/api/admin/bookings/{reservationId:guid}/event-sheet` (`AppPolicies.RequireVenueAdmin`): `PUT /header`, `PUT /layout`, `PUT /final-guest-count`, `POST /finalize`, `POST /unfinalize`, `POST /timeline`, `PUT /timeline/{itemId:guid}`, `POST /timeline/{itemId:guid}/duplicate`, `POST /timeline/{itemId:guid}/reorder`, `DELETE /timeline/{itemId:guid}`, `POST /contacts`, `PUT /contacts/{contactId:guid}`, `DELETE /contacts/{contactId:guid}`, `POST /diagrams` (multipart capped at 12 MB), `DELETE /diagrams/{mediaId:guid}`.
- `UiStringKeys.cs` & `UiStringDefaults.cs`: add localized Event Sheet UI chrome keys (headings, states, timeline categories, owner types, visibilities, contact visibilities, form labels, actions, soft chair warning) across `en-US`, `es-US`, `bn`, and `ne` with English fallback.
- Register `IEventSheetService` -> `EventSheetService` and call `app.MapEventSheetEndpoints()` in `Program.cs`.

### Out of Scope
- Shared RCL Razor editor page `VenueAdminEventSheet.razor` (Slice 130), templates (Slice 131), vendor timing sync (Slice 132), conflict warning engine (Slice 133), couple/vendor views (Slice 134), read-only share links (Slice 135), digest notifications (Slice 136), print view (Slice 137).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetModels.cs`
  - `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetService.cs`
  - `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetService.ItemsAndMedia.cs`
  - `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice129EventSheetVenueServiceTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts / Interfaces

### Required Namespaces
- `ZeroCoolVenue.Shared.UI.Features.Auth` (`AppRoles`, `AppPolicies`, `VenueMembershipRoles`, `ICurrentUserService`, `IVenueMembershipService`)
- `ZeroCoolVenue.Shared.UI.Features.EventSheets` (`EventSheetConstants`, `EventSheetResult`, `IEventSheetLifecycleService`)
- `ZeroCoolVenue.Shared.UI.Features.Gallery` (`IGalleryMediaService`, `MediaUsageScopes`, `UploadGalleryMediaRequest`)
- `ZeroCoolVenue.Shared.UI.Features.Vendors` (`IVendorSettlementService`, `UpdateFinalGuestCountRequest`, `VendorPricingModels`, `VendorLegStatuses`)
- `ZeroCoolVenue.Web.Infrastructure.Persistence` (`AppDbContext`, `EventSheetBackfiller`)
- `ZeroCoolVenue.Web.Infrastructure.Tenancy` (`ITenantContext`)

### Core Service Contract (`EventSheetModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public sealed record EventSheetDiagramDto(
    Guid MediaId,
    string PublicUrl,
    string? Caption,
    bool IsPrimary);

public sealed record EventSheetTimelineItemDto(
    Guid Id,
    int DayOffset,
    TimeOnly StartTimeLocal,
    TimeOnly EndTimeLocal,
    int DurationMinutes,
    string Title,
    string? TitleLocalizationKey,
    string Category,
    string OwnerType,
    Guid? OwnerVendorEntryId,
    string? OwnerLabel,
    string? Location,
    string? Notes,
    string Visibility,
    bool IsExclusive,
    int SortOrder,
    string Source,
    Guid? LinkedVendorEntryId,
    string? LinkedVendorTimeRole,
    DateTimeOffset UpdatedAtUtc);

public sealed record EventSheetContactDto(
    Guid Id,
    string OwnerType,
    string RoleLabel,
    string Name,
    string? Phone,
    string? Email,
    string Visibility,
    int SortOrder);

public sealed record EventSheetVendorEntrySummaryDto(
    Guid Id,
    Guid? ReservationVendorLegId,
    string VendorNameSnapshot,
    string CategorySnapshot,
    string? OfferingNameSnapshot,
    string? LegStatusSnapshot,
    bool IsDeparted,
    TimeOnly? ArrivalLocal,
    TimeOnly? SetupReadyLocal,
    TimeOnly? TeardownStartLocal,
    TimeOnly? DepartureLocal,
    string? LoadInNotes);

public sealed record EventSheetDetailDto(
    Guid Id,
    Guid ReservationId,
    Guid TenantId,
    string State,
    DateOnly EventDate,
    TimeOnly RentalStartLocal,
    TimeOnly RentalEndLocal,
    string VenueTimeZoneId,
    string PackageNameSnapshot,
    string CustomerName,
    int? BookedGuestCount,
    int? FinalGuestCount,
    string? FinalGuestCountUpdatedByLabel,
    DateTimeOffset? FinalGuestCountUpdatedAtUtc,
    string? AllDayNotes,
    string? LayoutNotes,
    int? TablesCount,
    string? TablesType,
    int? ChairsCount,
    string? HeadTableStageNotes,
    bool ChairsBelowFinalGuestCount,
    EventSheetDiagramDto? PrimaryDiagram,
    IReadOnlyList<EventSheetDiagramDto> AdditionalDiagrams,
    Guid? AppliedTemplateId,
    string? AppliedTemplateNameSnapshot,
    bool CanEdit,
    DateTimeOffset? FinalizedAtUtc,
    DateTimeOffset? ArchivedAtUtc,
    string? ArchivedReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyList<EventSheetTimelineItemDto> TimelineItems,
    IReadOnlyList<EventSheetContactDto> Contacts,
    IReadOnlyList<EventSheetVendorEntrySummaryDto> VendorEntries);

public sealed record UpdateEventSheetHeaderRequest(
    TimeOnly RentalStartLocal,
    TimeOnly RentalEndLocal,
    string? AllDayNotes);

public sealed record UpdateEventSheetLayoutRequest(
    string? LayoutNotes,
    int? TablesCount,
    string? TablesType,
    int? ChairsCount,
    string? HeadTableStageNotes,
    string? PrimaryDiagramCaption);

public sealed record UpdateEventSheetFinalGuestCountRequest(
    int FinalGuestCount,
    string? Reason = null);

public sealed record UpsertTimelineItemRequest(
    int DayOffset,
    TimeOnly StartTimeLocal,
    int DurationMinutes,
    string Title,
    string Category,
    string OwnerType,
    Guid? OwnerVendorEntryId,
    string? OwnerLabel,
    string? Location,
    string? Notes,
    string Visibility,
    bool IsExclusive);

public sealed record ReorderTimelineItemRequest(string Direction);

public sealed record UpsertSheetContactRequest(
    string OwnerType,
    string RoleLabel,
    string Name,
    string? Phone,
    string? Email,
    string Visibility,
    int SortOrder);

public sealed record UploadSheetDiagramRequest(
    string FileName,
    string ContentType,
    long FileSizeBytes,
    string? Caption,
    bool IsPrimary = true);

public interface IEventSheetService
{
    Task<EventSheetResult<EventSheetDetailDto>> GetVenueSheetByReservationAsync(Guid reservationId, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetDetailDto>> UpdateHeaderAsync(Guid reservationId, UpdateEventSheetHeaderRequest request, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetDetailDto>> UpdateLayoutAsync(Guid reservationId, UpdateEventSheetLayoutRequest request, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetDetailDto>> UpdateFinalGuestCountAsync(Guid reservationId, UpdateEventSheetFinalGuestCountRequest request, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetTimelineItemDto>> CreateTimelineItemAsync(Guid reservationId, UpsertTimelineItemRequest request, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetTimelineItemDto>> UpdateTimelineItemAsync(Guid reservationId, Guid itemId, UpsertTimelineItemRequest request, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetTimelineItemDto>> DuplicateTimelineItemAsync(Guid reservationId, Guid itemId, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetDetailDto>> ReorderTimelineItemAsync(Guid reservationId, Guid itemId, ReorderTimelineItemRequest request, CancellationToken cancellationToken = default);
    Task<EventSheetResult> DeleteTimelineItemAsync(Guid reservationId, Guid itemId, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetContactDto>> UpsertContactAsync(Guid reservationId, Guid? contactId, UpsertSheetContactRequest request, CancellationToken cancellationToken = default);
    Task<EventSheetResult> DeleteContactAsync(Guid reservationId, Guid contactId, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetDetailDto>> UploadDiagramAsync(Guid reservationId, UploadSheetDiagramRequest request, Stream content, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetDetailDto>> RemoveDiagramAsync(Guid reservationId, Guid mediaId, CancellationToken cancellationToken = default);
    Task<EventSheetResult<EventSheetDetailDto>> SetFinalizedStateAsync(Guid reservationId, bool finalized, CancellationToken cancellationToken = default);
}
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Venue Event Sheet Service, Authorization, Timeline CRUD, Final Guest Count & Diagrams

  Scenario: Venue Manager creates, updates, reorders, duplicates, and soft-deletes timeline items with stable sorting
    Given a DateHeld reservation for Venue A with an EventSheet
    When a Venue Manager adds two items at 16:00 (SortOrder 0 and 1), reorders the second item Up, duplicates an item, and deletes one item
    Then GetVenueSheetByReservationAsync returns only non-deleted items sorted by DayOffset, StartTimeLocal, and SortOrder
    And the deleted item remains persisted with IsDeleted = true and an EventSheetChangeLog entry is recorded

  Scenario: Final guest count delegates to IVendorSettlementService when active per-guest vendor legs exist
    Given a Venue A booking with an active Confirmed PerGuest vendor leg and FinalGuestCount = 100
    When UpdateFinalGuestCountAsync is called with FinalGuestCount = 125
    Then IVendorSettlementService.AdjustFinalGuestCountAsAdminAsync is invoked once with 125
    And EventSheet.FinalGuestCount updates to 125 with FinalGuestCountUpdatedByLabel, timestamp, and old-to-new change log

  Scenario: Layout counts save without blocking even when chairs are below final guest count, and diagrams reuse IGalleryMediaService
    Given a Venue A EventSheet with FinalGuestCount = 150
    When UpdateLayoutAsync saves ChairsCount = 120 and UploadDiagramAsync uploads a primary image plus 1 supplemental image
    Then saving succeeds (warn, never block) with ChairsBelowFinalGuestCount = true
    And IGalleryMediaService.UploadMediaAsync is called with UsageScope = EventSheet and IsPublished = false
    And uploading beyond MaxAdditionalDiagrams (3) returns 400 Bad Request

  Scenario: Finalizing toggles state without hard-locking edits, while Archived sheets block all mutations
    Given a Venue A Draft EventSheet
    When SetFinalizedStateAsync(true) is called
    Then State becomes Finalized and subsequent timeline/layout edits still succeed
    When the sheet State is Archived
    Then all mutation calls return 409 Conflict without changing data

  Scenario: Per-venue authorization restricts ReadOnly staff to read-only and denies Vendors, Customers, and cross-venue Managers
    Given Venue A has an EventSheet
    When a Venue A ReadOnly member calls GetVenueSheetByReservationAsync, it returns 200 with CanEdit = false
    When that ReadOnly member, a Vendor, a VenueCustomer, or a Venue B Manager attempts any mutation
    Then each receives 403 Forbidden (or 404 Not Found for cross-venue reservation lookup)

  Scenario: Event Sheet UI chrome strings are localized across en-US, es-US, bn, and ne with English fallback
    Given all EventSheet* keys in UiStringKeys
    When UiStringDefaults.TryGetBuiltIn is queried for en-US, es-US, bn, and ne
    Then every key resolves to a non-empty localized string in all four locales
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute tests in `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice129EventSheetVenueServiceTests.cs` (`qwen2.5-coder:7b`, `8192`)
- [x] **Green**: Implement `EventSheetModels.cs`, `EventSheetService.cs`, `EventSheetEndpoints.cs`, `UiStringKeys`/`UiStringDefaults`, and `Program.cs` via local Ollama (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-129.md -SkipVisual` (local fixes via `qwen3:8b`, max 2 retries + 1 expert)
- [x] **Pass-1 Review**: Run local `Review`, `Review2`, `Review3` on `git diff --staged`
- [x] **Pass-2 Audit**: Gemini High architectural & security sign-off (`Risk: High`)
- [ ] **Commit & Index**: Mark `Status: Done`, commit, refresh repo map & semantic index
