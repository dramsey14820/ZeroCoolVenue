# Slice 132: Vendor Entries, Linked Timeline Items & Roster Sync

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `IEventSheetVendorService`, mutates `EventSheetService`, `VendorSettlementService`, and `VendorBookingRequestService`, enforces per-venue RBAC & tenant isolation)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini / local) -> Stage 5 (`verify-slice.ps1 -SkipVisual`, build + tests + CSS `ZC1001`–`ZC1005`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384` -> Gemini High Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- `IEventSheetVendorService` + `EventSheetVendorService` + `EventSheetVendorEndpoints` under `/api/admin/bookings/{reservationId:guid}/event-sheet/vendors` for:
  - Creating manual vendor entries (`ReservationVendorLegId == null`) with vendor name, category, optional offering/service label, day-of contact info, contact visibility, arrival/setup-ready/teardown-start/departure times (with day offsets), and load-in notes.
  - Updating both manual and marketplace leg-linked (`ReservationVendorLegId != null`) vendor entries (timing, per-event load-in notes, per-event day-of contact override). Updating a leg-linked entry **never** mutates `VendorAccount` or `VenueVendor`, and preserves marketplace `VendorNameSnapshot` / `CategorySnapshot` / `OfferingNameSnapshot`.
  - Deleting manual vendor entries (soft-deletes linked `VendorTimeGenerated` timeline items). Rejects deleting leg-linked entries with `409 Conflict`.
  - Enforcing per-venue RBAC (`Owner`/`Manager` write; `ReadOnly` rejected with `403 Forbidden`) and archived-sheet read-only guard (`409 Conflict`).
- **Bidirectional Sync with Auto-Generated Timeline Items (Zero Duplicates)**:
  - Forward sync (`EventSheetVendorSync`): when an active (`!IsDeparted`) vendor entry has `ArrivalLocal`, upsert a single active `EventSheetTimelineItem` (`Source = VendorTimeGenerated`, `LinkedVendorEntryId = entry.Id`, `LinkedVendorTimeRole = LoadIn`, `Category = LoadIn`, `OwnerType = Vendor`, `Visibility = Shared`). When `TeardownStartLocal` is set, upsert a single active `EventSheetTimelineItem` (`LinkedVendorTimeRole = Teardown`, `Category = Teardown`). Clearing a time or marking `IsDeparted = true` soft-deletes the corresponding generated item.
  - Reverse sync (`EventSheetService.UpdateTimelineItemAsync` & `DeleteTimelineItemAsync`): editing the day/start/duration of a `VendorTimeGenerated` timeline item updates the linked `EventSheetVendorEntry`'s corresponding `Arrival`/`SetupReady` or `TeardownStart`/`Departure` fields; deleting a `VendorTimeGenerated` item clears the corresponding time pair on the linked `EventSheetVendorEntry`.
- **Event-Day Vendor Roster Single Source of Truth**:
  - Extend `EventDayVendorRosterItemDto` with optional trailing fields `ArrivalLocal`, `SetupReadyLocal`, `TeardownStartLocal`, `DepartureLocal`.
  - Update `VendorSettlementService.GetEventDayRostersAsync` to read timing, per-event `LoadInNotes`, and per-event `DayOfContactName`/`Email`/`Phone` from `EventSheetVendorEntry` (falling back to `VenueVendor`/`VendorAccount` when unset).
  - Display vendor timing in `VenueAdminVendorSettlement.razor`.
- **Marketplace Leg Status Sync (`VendorBookingRequestService`)**:
  - When a leg transitions to `Declined`, `Cancelled`, `Expired`, or is replaced (`ReplacedByLegId`), mark the matching `EventSheetVendorEntry` as `IsDeparted = true` with updated `LegStatusSnapshot`, soft-delete its active `VendorTimeGenerated` timeline items, and write a `VendorEntryUpdated` change log.
  - When a leg transitions to `Confirmed`, update `LegStatusSnapshot = Confirmed`, `IsDeparted = false`, and populate `DayOfContactName` from `AssignedRosterPerson` if unset.
  - When a substitute leg is created (`CreateSubstituteLegAsAdminAsync`), mark the failed leg's entry as departed (`LegStatusSnapshot = "Replaced"`) and create an active `EventSheetVendorEntry` for the substitute leg if an event sheet exists.
- **Venue Event Sheet Vendors UI (`ZeroCoolVenue.Shared.UI`)**:
  - Add Vendors section to `VenueAdminEventSheet.razor`, `.razor.cs`, and `.razor.css` using `app.css` tokens only (zero inline styles, zero hard-coded hex/px spacing): list active and departed (struck-through/badged) vendor entries, edit timing/notes/contact overrides inline, add manual vendors, delete manual vendors.
  - Localize all new vendor UI labels in `UiStringModels.cs` and `UiStringDefaults.cs` (`en-US`, `es-US`, `bn`, `ne`).

### Out of Scope
- Conflict warning evaluation (`slice-133.md`).
- Couple / Vendor / Read-Only share views (`slice-134.md`, `slice-135.md`).
- Email/digest notifications (`slice-136.md`).
- New marketplace features or changes to `VendorAccount` / `VenueVendor` master records.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetVendorModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorSettlementModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetVendorSync.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetVendorService.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetVendorEndpoints.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetService.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetService.ItemsAndMedia.cs`
- `src/ZeroCoolVenue.Web/Features/Vendors/VendorSettlementService.cs`
- `src/ZeroCoolVenue.Web/Features/Vendors/VendorBookingRequestService.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorSettlement.razor`
- `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice132VendorEntriesAndRosterSyncTests.cs`

---

## 2. Contracts & Endpoints

### `IEventSheetVendorService` (`EventSheetVendorModels.cs`)
- `Task<EventSheetResult<EventSheetVendorEntrySummaryDto>> CreateManualVendorEntryAsync(Guid reservationId, CreateManualVendorEntryRequest request, CancellationToken cancellationToken = default)`
- `Task<EventSheetResult<EventSheetVendorEntrySummaryDto>> UpdateVendorEntryAsync(Guid reservationId, Guid vendorEntryId, UpdateVendorEntryRequest request, CancellationToken cancellationToken = default)`
- `Task<EventSheetResult> DeleteManualVendorEntryAsync(Guid reservationId, Guid vendorEntryId, CancellationToken cancellationToken = default)`

### Minimal API Routes (`EventSheetVendorEndpoints.cs`)
- `POST /api/admin/bookings/{reservationId:guid}/event-sheet/vendors` (`RequireVenueAdmin`) -> `201 Created`
- `PUT /api/admin/bookings/{reservationId:guid}/event-sheet/vendors/{vendorEntryId:guid}` (`RequireVenueAdmin`) -> `200 OK`
- `DELETE /api/admin/bookings/{reservationId:guid}/event-sheet/vendors/{vendorEntryId:guid}` (`RequireVenueAdmin`) -> `204 No Content`

### Reference & Visual Gate
- Authenticated admin routes have no Oasis storefront counterpart; verify with `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-132.md -SkipVisual` (`dotnet build -warnaserror`, full `dotnet test`, and CSS checks `ZC1001`–`ZC1005`).

---

## 3. Gherkin Acceptance Criteria

```gherkin
Feature: Event Sheet Vendor Entries, Linked Timeline Items & Roster Sync

  Scenario: Manual vendor entry creates linked Load-in and Teardown timeline items without duplicates
    Given a confirmed reservation with an event sheet for a venue
    When a Venue Manager creates a manual vendor entry "Bloom Florals" with Arrival 12:00, SetupReady 13:30, TeardownStart 22:00, Departure 23:00
    Then a manual EventSheetVendorEntry is saved with ReservationVendorLegId null
    And exactly 2 VendorTimeGenerated timeline items exist for that vendor (LoadIn 12:00 for 90m and Teardown 22:00 for 60m)
    When the manager updates Arrival to 11:30 and SetupReady to 13:00
    Then the existing LoadIn timeline item is updated in place to 11:30 for 90m with zero duplicate items

  Scenario: Reverse sync updates vendor entry when a linked timeline item is edited or deleted
    Given a vendor entry with a linked LoadIn timeline item at 12:00 for 60m
    When a Venue Manager updates that timeline item to 13:00 for 90m via IEventSheetService.UpdateTimelineItemAsync
    Then the linked EventSheetVendorEntry ArrivalLocal becomes 13:00 and SetupReadyLocal becomes 14:30
    When the Venue Manager deletes that linked LoadIn timeline item
    Then the linked EventSheetVendorEntry ArrivalLocal and SetupReadyLocal are cleared

  Scenario: Per-event day-of contact override and timing flow to GetEventDayRostersAsync without mutating VendorAccount
    Given a confirmed reservation with a marketplace vendor leg and matching EventSheetVendorEntry
    When a Venue Manager sets Arrival 13:00, SetupReady 14:30, TeardownStart 22:30, Departure 23:30, LoadInNotes "Use south freight elevator", and DayOfContactName "Maria On-Site" / Phone "555-0199"
    Then IVendorSettlementService.GetEventDayRostersAsync returns those exact timing fields, LoadInNotes, and DayOfContactName/Phone
    And the vendor's VendorAccount ContactName/Phone and VenueVendor LoadInNotes remain completely unchanged

  Scenario: Declining, cancelling, expiring, or replacing a marketplace leg marks the vendor entry departed and removes generated items
    Given a confirmed reservation with a pending marketplace vendor leg that has linked LoadIn and Teardown timeline items
    When the vendor declines the leg via VendorBookingRequestService
    Then the EventSheetVendorEntry is marked IsDeparted true with LegStatusSnapshot "Declined"
    And its VendorTimeGenerated timeline items are soft-deleted
    When an admin creates a substitute leg via CreateSubstituteLegAsAdminAsync
    Then the declined entry is marked LegStatusSnapshot "Replaced" and a new active EventSheetVendorEntry is created for the substitute leg

  Scenario: ReadOnly venue staff cannot mutate vendor entries and leg-linked entries cannot be hard-deleted
    Given an event sheet with a marketplace leg-linked vendor entry
    When a ReadOnly venue staff member attempts to create or update a vendor entry
    Then the service returns 403 Forbidden
    When a Venue Manager attempts to delete the leg-linked vendor entry
    Then the service returns 409 Conflict

  Scenario: VenueAdminEventSheet renders active and departed vendors and supports adding a manual vendor
    Given VenueAdminEventSheet rendered via bUnit with an active marketplace vendor and a departed vendor
    When a Venue Manager submits the Add Manual Vendor form
    Then IEventSheetVendorService.CreateManualVendorEntryAsync is invoked and the active and departed vendor states render cleanly
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice mini-spec scoped (`slice-132.md`)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models, `EventSheetVendorSync`, `EventSheetVendorService`, `EventSheetVendorEndpoints`, `EventSheetService` reverse sync, `VendorSettlementService` roster sync, `VendorBookingRequestService` leg sync, localization keys, and `VenueAdminEventSheet` / `VenueAdminVendorSettlement` UI
- [x] **Stage 5 (Gate)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-132.md -SkipVisual` (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6 (Review)**: Run Pass-1 multi-family local reviews (`qwen3:8b` + `gemma4:e4b`, `num_ctx: 16384`) in context-sized batches + Pass-2 High-Risk Security/Architecture Audit
- [x] **Handoff**: Mark `Status: Done`, run `.\.ai\update-repo-map.ps1`, stage slice files + `.ai/repo-map.md` + `.ai/ledger.csv`, `git commit`, and `git push`
