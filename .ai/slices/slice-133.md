# Slice 133: Conflict Warnings — Warn, Never Block

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(adds deterministic `EventSheetConflictEvaluator`, `IEventSheetConflictService` + `EventSheetConflictService` + `EventSheetConflictEndpoints` using existing `EventSheetWarningAck` table, attaches live warnings to `EventSheetDetailDto`, and adds Conflict Warnings UI panel to `VenueAdminEventSheet`)*
- **Owner / Stage**: Stage 2 (Gemini Medium) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini / local) -> Stage 5 (`verify-slice.ps1 -SkipVisual`, build + tests + CSS `ZC1001`–`ZC1005`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384`)

---

## 1. Scope & Target Files

### In Scope
- **Deterministic Conflict Evaluator (`EventSheetConflictEvaluator`)**:
  - Pure, stateless, deterministic evaluator producing ordered `EventSheetConflictWarningDto` items with stable SHA-256 `Fingerprint` values (derived from `Code` + canonical subject ID(s) + exact underlying times/counts/locations) so any change to underlying values produces a new fingerprint and automatically re-surfaces previously acknowledged warnings.
  - Checks all 8 required rules:
    1. `VENDOR_ARRIVAL_AFTER_EVENT_START`: Active (`!IsDeparted`) vendor has `ArrivalLocal` strictly after the event-start anchor (earliest active `Ceremony` or `Reception` item; fallback to earliest active non-`LoadIn`/non-`Setup`/non-`Teardown` item).
    2. `VENDOR_SETUP_READY_AFTER_SERVED_ITEM`: Active vendor has `SetupReadyLocal` strictly after a served item's start — either an active non-`LoadIn`/non-`Setup`/non-`Teardown` item owned by that vendor (`OwnerVendorEntryId == vendor.Id`), or for `Catering`/`Bartending` vendors the earliest active `MealService` item.
    3. `TEARDOWN_BEFORE_EVENT_END`: Active vendor's `TeardownStartLocal` (or an active manual/template `Teardown` timeline item) starts strictly before the event-end anchor (latest end time among active `Ceremony`, `Reception`, `MealService`, `Entertainment` items).
    4. `TEARDOWN_PAST_RENTAL_WINDOW`: Active vendor's `DepartureLocal` (or `TeardownStartLocal` if `DepartureLocal` is null) extends strictly past the rental window end (`DayOffset == 0`, `RentalEndLocal`).
    5. `LOAD_IN_BEFORE_RENTAL_OPENS`: Active vendor's `ArrivalLocal` is strictly before the rental window start (`DayOffset == 0`, `RentalStartLocal`).
    6. `OVERLAPPING_EXCLUSIVE_ITEMS`: Two distinct active timeline items both have `IsExclusive == true`, share the same normalized location (case-insensitive trimmed `Location`, treating null/whitespace as the same default main space), and have overlapping `[start, end)` minute intervals (canonicalized by sorted item IDs so each pair emits once).
    7. `TIMELINE_ITEM_OUTSIDE_RENTAL_WINDOW`: Active non-`VendorTimeGenerated` timeline item starts before `RentalStartLocal` (day 0) or ends after `RentalEndLocal` (day 0) — including items on day offsets != 0.
    8. `CHAIRS_BELOW_FINAL_GUEST_COUNT`: `ChairsCount.HasValue && FinalGuestCount.HasValue && ChairsCount.Value < FinalGuestCount.Value`.
    9. `REQUIRED_VENDOR_MISSING_ARRIVAL_TIME`: Active (`!IsDeparted`) vendor whose `CategorySnapshot` is in required arrival categories (`EventSheetPolicyOptions.RequiredArrivalVendorCategories`, defaulting to `Catering`, `Bartending`, `Security`, `Decorating`, `Rentals`) has `ArrivalLocal == null`.
  - Matches active `EventSheetWarningAck` rows by exact `(WarningCode, WarningFingerprint)` and `IsActive == true` to set `IsAcknowledged`, `AcknowledgedReason`, `AcknowledgedByLabel`, `AcknowledgedAtUtc`.
- **Warn, Never Block**:
  - Conflict warnings NEVER prevent saving rental windows, timeline items, layout/chair counts, final guest counts, vendor timings, template application, or finalizing the sheet.
  - `EventSheetDetailDto` exposes an optional trailing `IReadOnlyList<EventSheetConflictWarningDto>? Warnings = null` populated live by `EventSheetService.LoadDetailDtoAsync` (loading `WarningAcks` and evaluating via `EventSheetConflictEvaluator`).
- **Warning Query & Acknowledge-With-Reason Service & Endpoints**:
  - `IEventSheetConflictService` + `EventSheetConflictService` + `EventSheetConflictEndpoints` under `/api/admin/bookings/{reservationId:guid}/event-sheet/warnings`:
    - `GET /api/admin/bookings/{reservationId:guid}/event-sheet/warnings` (`RequireVenueReadOnly`): returns live evaluated warnings (both unacknowledged and acknowledged).
    - `POST /api/admin/bookings/{reservationId:guid}/event-sheet/warnings/acknowledge` (`RequireVenueAdmin`, `Owner`/`Manager` only; `ReadOnly` gets `403`, archived sheet gets `409`): requires non-empty `Reason` (max 500 chars), verifies the `(WarningCode, WarningFingerprint)` exists in current live warnings (`404` otherwise), deactivates any prior active ack for that code+fingerprint, persists `EventSheetWarningAck`, logs `EventSheetChangeTypes.WarningAcknowledged` in `EventSheetChangeLogs`, and returns the acknowledged `EventSheetConflictWarningDto`.
- **Venue Event Sheet UI (`ZeroCoolVenue.Shared.UI`)**:
  - Add Conflict Warnings panel (`data-testid="eventsheet-warnings-panel"`) to `VenueAdminEventSheet.razor`, `.razor.cs`, and `.razor.css` using `app.css` tokens only (zero inline styles, zero hard-coded hex/px spacing):
    - Displays unacknowledged warnings with count badge, non-blocking disclaimer, and (for editors when `IEventSheetConflictService` is registered) an inline acknowledge-with-reason form (`data-testid="eventsheet-warning-ack-form"` / `eventsheet-warning-ack-btn`).
    - Displays acknowledged warnings in a muted list with the recorded reason and actor label.
    - Preserves `data-testid="eventsheet-chairs-warning"` for backward compatibility with existing tests.
  - Localize all new conflict warning UI labels in `UiStringModels.cs` and `UiStringDefaults.cs` (`en-US`, `es-US`, `bn`, `ne`).

### Out of Scope
- Couple / Vendor / Read-Only share views (`slice-134.md`, `slice-135.md`).
- Email/digest notifications (`slice-136.md`).
- Printable view warnings check box (`slice-137.md`).

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetConstants.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetConflictModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetConflictEvaluator.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetConflictService.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetConflictEndpoints.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetService.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice133ConflictWarningsTests.cs`

---

## 2. Contracts & Endpoints

### `EventSheetConflictModels.cs`
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public static class EventSheetWarningCodes
{
    public const string VendorArrivalAfterEventStart = "VENDOR_ARRIVAL_AFTER_EVENT_START";
    public const string VendorSetupReadyAfterServedItem = "VENDOR_SETUP_READY_AFTER_SERVED_ITEM";
    public const string TeardownBeforeEventEnd = "TEARDOWN_BEFORE_EVENT_END";
    public const string TeardownPastRentalWindow = "TEARDOWN_PAST_RENTAL_WINDOW";
    public const string LoadInBeforeRentalOpens = "LOAD_IN_BEFORE_RENTAL_OPENS";
    public const string OverlappingExclusiveItems = "OVERLAPPING_EXCLUSIVE_ITEMS";
    public const string TimelineItemOutsideRentalWindow = "TIMELINE_ITEM_OUTSIDE_RENTAL_WINDOW";
    public const string ChairsBelowFinalGuestCount = "CHAIRS_BELOW_FINAL_GUEST_COUNT";
    public const string RequiredVendorMissingArrivalTime = "REQUIRED_VENDOR_MISSING_ARRIVAL_TIME";
}

public sealed record EventSheetConflictWarningDto(
    string Code,
    string Fingerprint,
    string Severity,
    string Summary,
    Guid? RelatedItemId,
    Guid? RelatedVendorEntryId,
    bool IsAcknowledged,
    string? AcknowledgedReason,
    string? AcknowledgedByLabel,
    DateTimeOffset? AcknowledgedAtUtc);

public sealed record AcknowledgeWarningRequest(
    string WarningCode,
    string WarningFingerprint,
    string Reason);

public interface IEventSheetConflictService
{
    Task<EventSheetResult<IReadOnlyList<EventSheetConflictWarningDto>>> GetWarningsAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetConflictWarningDto>> AcknowledgeWarningAsync(
        Guid reservationId,
        AcknowledgeWarningRequest request,
        CancellationToken cancellationToken = default);
}
```

### Minimal API Routes (`EventSheetConflictEndpoints.cs`)
- `GET /api/admin/bookings/{reservationId:guid}/event-sheet/warnings` (`RequireVenueReadOnly`) -> `200 OK`
- `POST /api/admin/bookings/{reservationId:guid}/event-sheet/warnings/acknowledge` (`RequireVenueAdmin`) -> `200 OK`

### Reference & Visual Gate
- Authenticated admin routes have no Oasis storefront counterpart; verify with `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-133.md -SkipVisual` (`dotnet build -warnaserror`, full `dotnet test`, and CSS checks `ZC1001`–`ZC1005`).

---

## 3. Gherkin Acceptance Criteria

```gherkin
Feature: Event Sheet Conflict Warnings (Warn, Never Block)

  Scenario: Evaluator detects all timing, overlap, capacity, and missing-arrival conflicts deterministically
    Given an event sheet with rental window 10:00-22:00, final guest count 150, chairs count 120
    And a Ceremony at 16:00-17:00 (exclusive, Main Hall), an overlapping Reception at 16:30-18:00 (exclusive, Main Hall), a MealService at 18:00-19:00, and an Afterparty at 22:15-23:00
    And an active Catering vendor arriving at 16:30, setup ready at 18:30, teardown at 17:30, departure at 23:00
    And an active Security vendor arriving at 09:00
    And an active Decorating vendor with no arrival time
    When EventSheetConflictEvaluator evaluates the sheet
    Then it emits warnings for VENDOR_ARRIVAL_AFTER_EVENT_START, VENDOR_SETUP_READY_AFTER_SERVED_ITEM, TEARDOWN_BEFORE_EVENT_END, TEARDOWN_PAST_RENTAL_WINDOW, LOAD_IN_BEFORE_RENTAL_OPENS, OVERLAPPING_EXCLUSIVE_ITEMS, TIMELINE_ITEM_OUTSIDE_RENTAL_WINDOW, CHAIRS_BELOW_FINAL_GUEST_COUNT, and REQUIRED_VENDOR_MISSING_ARRIVAL_TIME

  Scenario: Saving conflicting times, counts, or finalizing is never blocked by warnings
    Given a confirmed reservation with an event sheet
    When a Venue Manager saves chairs 80 for 150 guests, adds overlapping exclusive timeline items outside the rental window, and finalizes the sheet
    Then every save and finalize operation succeeds
    And GetVenueSheetByReservationAsync returns the live conflict warnings on EventSheetDetailDto

  Scenario: Acknowledging a warning with a reason persists EventSheetWarningAck and logs a change entry
    Given an event sheet with an unacknowledged CHAIRS_BELOW_FINAL_GUEST_COUNT warning
    When a Venue Manager acknowledges the warning with reason "Couple bringing 30 extra folding chairs"
    Then an active EventSheetWarningAck row is persisted and a WarningAcknowledged EventSheetChangeLog entry is recorded
    And GetWarningsAsync returns that warning with IsAcknowledged true and the recorded reason

  Scenario: Editing underlying times, counts, or rescheduling invalidates acknowledgments and re-surfaces warnings
    Given an event sheet where CHAIRS_BELOW_FINAL_GUEST_COUNT (120 < 150) was acknowledged
    When the Venue Manager updates chairs to 110 (still below 150) or reschedules the booking
    Then the prior acknowledgment is invalidated and CHAIRS_BELOW_FINAL_GUEST_COUNT returns with IsAcknowledged false

  Scenario: ReadOnly venue staff cannot acknowledge warnings and blank reasons are rejected
    Given an event sheet with an active warning
    When a ReadOnly venue staff member attempts to acknowledge the warning
    Then the service returns 403 Forbidden
    When a Venue Manager attempts to acknowledge with an empty reason
    Then the service returns 400 Bad Request

  Scenario: VenueAdminEventSheet renders conflict warnings and submits acknowledgment with reason
    Given VenueAdminEventSheet rendered via bUnit with an unacknowledged conflict warning and mocked IEventSheetConflictService
    When a Venue Manager enters a reason and clicks Acknowledge
    Then IEventSheetConflictService.AcknowledgeWarningAsync is invoked with the warning code, fingerprint, and reason
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice mini-spec scoped (`slice-133.md`)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models, `EventSheetConflictEvaluator`, `EventSheetConflictService`, `EventSheetConflictEndpoints`, `EventSheetService` wiring, localization keys, and `VenueAdminEventSheet` UI
- [x] **Stage 5 (Gate)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-133.md -SkipVisual` (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6 (Review)**: Run Pass-1 multi-family local reviews (`qwen3:8b` + `gemma4:e4b`, `num_ctx: 16384`)
- [x] **Handoff**: Mark `Status: Done`, run `.\.ai\update-repo-map.ps1`, stage slice files + `.ai/repo-map.md` + `.ai/ledger.csv`, `git commit`, and `git push`
