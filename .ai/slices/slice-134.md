# Slice 134: Couple & Vendor Shared Views + Per-Actor Authorization

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(new `IEventSheetCoupleService` and `IEventSheetVendorViewService`, role-shaped server-side projections, signed SHA-256 `CoupleEdit` links, per-actor write authorization, and cross-booking/cross-venue/cross-role leakage tests)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High / local) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384` -> Gemini High Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Role-Shaped Server-Side Projections (`EventSheetParticipantModels.cs`)**:
  - `CoupleEventSheetViewDto`: header, rental window, `VenueTimeZoneId`, `BookedGuestCount`, `FinalGuestCount` (+ audit), `AllDayNotes`, `LayoutNotes`, seating counts, diagrams, `CanEdit`, `EditLockedReason`, `AccessMode` (`AuthenticatedCustomer` | `CoupleEditLink`), shared `TimelineItems` (`CoupleTimelineItemDto` with `CanEdit`), couple-visible `Contacts` (`CoupleContactDto` with `CanEdit`), active `Vendors` (`CoupleVendorSummaryDto`). **Zero `VenueOnly` items, zero `VenueOnly` contacts, zero departed vendors, zero conflict warnings/acks, zero pricing/settlement data.** Vendor day-of contact fields populated only when `SheetContactVisibilities.IsVisibleToCouple(v.ContactVisibility)`.
  - `VendorEventSheetViewDto`: header, rental window, `VenueTimeZoneId`, `FinalGuestCount` (read-only), `AllDayNotes`, `LayoutNotes`, seating counts, diagrams, `CanEditOwnEntries`, shared `TimelineItems` (`VendorTimelineItemDto`, read-only), vendor-visible `Contacts` (`VendorContactDto`, strictly `AllParticipants` | `Shareable` — zero `VenueOnly`, zero `VenueAndCouple`), and strictly the vendor's own active `OwnVendorEntries` (`VendorOwnEntryDto`). **Zero other vendors, zero departed entries, zero conflict warnings/acks, zero pricing/settlement data.**
- **Couple Service, Signed `CoupleEdit` Links & Endpoints (`EventSheetCoupleService.cs`, `EventSheetCoupleEndpoints.cs`, `EventSheetTokenUtility.cs`)**:
  - Authenticated `VenueCustomer` (`/api/portal/bookings/{reservationId:guid}/event-sheet`, `RequireVenueCustomer`): enforces `AppRoles.VenueCustomer`, `tenant_id == _tenantContext.TenantId`, `reservation.CustomerUserId == currentUserId`. Auto-initializes sheet via `IEventSheetLifecycleService` for confirmed reservations. Denies other customers/cross-venue/vendors (`401`/`403`/`404`).
  - Signed `CoupleEdit` link (`/api/event-sheet/couple/{token}`, anonymous): 32-byte base64url token, stores **only** SHA-256 `TokenHash` in `EventSheetShareLinks` (`Scope = CoupleEdit`), default expiry `EventDate + EventSheetPolicyOptions.CoupleEditLinkExpiryDaysAfterEvent` (30d in venue timezone). Rejects `ReadOnly` scope, revoked, expired, unknown, or cross-tenant tokens with uniform `404 Not Found`. Venue `Owner`/`Manager` manages links via `/api/admin/bookings/{reservationId:guid}/event-sheet/couple-links` (`ReadOnly` gets `403`).
  - Couple writes (both paths): reject `Archived` (`409`) and enforce `EventSheetPolicyOptions.CoupleEditFreezeHoursBeforeEvent` (`409` inside freeze window; default 0 = off).
    - Timeline: create (`OwnerType = Couple`, `Visibility = Shared`, `Source = Manual`), update/soft-delete strictly `Couple` + `Shared` + non-`VendorTimeGenerated` items (`403` for Venue/Vendor/Other; `404` for `VenueOnly`).
    - Layout wishes: update `LayoutNotes` and `HeadTableStageNotes` only.
    - Final guest count (`1..10000`): delegates to `IVendorSettlementService.AdjustFinalGuestCountAsCustomerAsync` for authenticated customer when active `PerGuest` legs exist; for `CoupleEdit` token enforces the exact same per-guest leg final-count deadline (`409` past deadline) and delegates recalculation to `AdjustFinalGuestCountAsAdminAsync`; updates `EventSheet.FinalGuestCount` + `EventReservation.GuestCount` directly when no per-guest legs exist.
    - Contacts: create/update/delete strictly `Couple`-owned contacts (`Visibility` in `VenueAndCouple` | `AllParticipants` | `Shareable`; `400` for `VenueOnly`; `403`/`404` for non-couple).
- **Vendor View Service & Endpoints (`EventSheetVendorViewService.cs`, `EventSheetVendorViewEndpoints.cs`)**:
  - `/api/vendor/events/{reservationId:guid}/event-sheet` (`RequireVendor`): requires `AppRoles.Vendor` (`TenantId == null`), active `VenueVendor` in resolved tenant, active `Confirmed`/`PendingVendorConfirmation` `ReservationVendorLeg` on `reservationId`, and non-departed `EventSheetVendorEntry`. Rejects unassigned/departed/cross-venue vendors (`403`/`404`).
  - `PUT .../entries/{vendorEntryId:guid}`: edits **only** own active entry's timings (`Arrival`/`SetupReady`/`TeardownStart`/`Departure` + offsets), `LoadInNotes`, per-event day-of contact override, and `ContactVisibility` (`AllParticipants` | `Shareable`). Never mutates `VendorAccount`/`VenueVendor`. Syncs linked timeline items via `EventSheetVendorSync.SyncGeneratedTimelineItemsAsync`, invalidates warning acks, and logs `EventSheetChangeLog`.
- **Shared RCL UI & Localization**:
  - `PortalCoupleEventSheet.razor` (`/portal/bookings/{ReservationId:guid}/event-sheet`, `RequireVenueCustomer`), `TokenCoupleEventSheet.razor` (`/event-sheet/couple/{Token}` with distinct Couple Edit Link banner), `CoupleEventSheetView.razor`/`.cs`/`.css`.
  - `VendorEventSheet.razor`/`.cs`/`.css` (`/vendor/events/{ReservationId:guid}/event-sheet`, `RequireVendor`).
  - Links from `CustomerPortal.razor` and `VendorRequestsPortal.razor`; optional Couple Edit Link panel in `VenueAdminEventSheet.razor`/`.cs`.
  - Pure CSS Grid/Flexbox with `app.css` tokens (`ZC1001`–`ZC1005`), localized UI strings (`en-US`, `es-US`, `bn`, `ne`).

### Out of Scope
- Read-only share links `/event-sheet/share/{token}` (`slice-135.md`), digest notifications (`slice-136.md`), print view (`slice-137.md`).

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetConstants.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetParticipantModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetTokenUtility.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetCoupleService.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetCoupleService.Operations.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetCoupleEndpoints.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetVendorViewService.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetVendorViewEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/PortalCoupleEventSheet.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/TokenCoupleEventSheet.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/CoupleEventSheetView.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/CoupleEventSheetView.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/CoupleEventSheetView.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VendorEventSheet.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VendorEventSheet.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VendorEventSheet.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Portal/CustomerPortal.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorRequestsPortal.razor`
- `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice134CoupleAndVendorViewsTests.cs`

---

## 2. Contracts & Endpoints

- **`IEventSheetCoupleService`**:
  - Customer (`Guid reservationId`): `GetAsCustomerAsync`, `CreateTimelineItemAsCustomerAsync`, `UpdateTimelineItemAsCustomerAsync`, `DeleteTimelineItemAsCustomerAsync`, `UpdateLayoutNotesAsCustomerAsync`, `UpdateFinalGuestCountAsCustomerAsync`, `UpsertContactAsCustomerAsync`, `DeleteContactAsCustomerAsync`.
  - Token (`string token`): `GetByTokenAsync`, `CreateTimelineItemByTokenAsync`, `UpdateTimelineItemByTokenAsync`, `DeleteTimelineItemByTokenAsync`, `UpdateLayoutNotesByTokenAsync`, `UpdateFinalGuestCountByTokenAsync`, `UpsertContactByTokenAsync`, `DeleteContactByTokenAsync`.
  - Admin Couple-Edit Links (`Guid reservationId`): `GetCoupleEditLinksAsync`, `CreateCoupleEditLinkAsync`, `RevokeCoupleEditLinkAsync`.
- **`IEventSheetVendorViewService`**:
  - `GetVendorSheetAsync(Guid reservationId, CancellationToken)`
  - `UpdateOwnVendorEntryAsync(Guid reservationId, Guid vendorEntryId, VendorUpdateOwnEntryRequest request, CancellationToken)`
- **Verification**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-134.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, CSS checks `ZC1001`–`ZC1005`).

---

## 3. Gherkin Acceptance Criteria

```gherkin
Feature: Couple & Vendor Shared Views + Per-Actor Authorization

  Scenario: Authenticated VenueCustomer reads role-shaped sheet without VenueOnly leaks and edits only couple-owned data
    Given a confirmed reservation owned by Customer A with a Shared Venue item, a VenueOnly item, a VenueOnly contact, a VenueAndCouple contact, and an active Vendor entry
    When Customer A loads GetAsCustomerAsync
    Then the projection excludes VenueOnly items and VenueOnly contacts
    And Customer A can create/update/delete Couple timeline items, update layout notes, manage Couple contacts, and update FinalGuestCount (delegating to IVendorSettlementService for per-guest legs)
    And Customer A receives 403 Forbidden on Venue-owned items/contacts and 404 Not Found on VenueOnly items

  Scenario: Signed CoupleEdit link grants scoped couple editing while rejecting ReadOnly, revoked, expired, and cross-tenant tokens
    Given a venue manager creates a CoupleEdit link (SHA-256 TokenHash, 30-day post-event expiry) and a ReadOnly link exists on the same sheet
    When a guest uses the CoupleEdit token to read and edit couple items, notes, and final guest count
    Then edits succeed and enforce per-guest leg final-count deadlines identically to authenticated customers
    When a caller presents a ReadOnly token, revoked token, expired token, or cross-tenant token
    Then every request returns 404 Not Found without leaking existence

  Scenario: Vendor views shared timeline and vendor-visible contacts only, and edits strictly own entry
    Given a booking with active Vendor A and Vendor B, a VenueOnly item, a Shared item, a VenueAndCouple private contact, and an AllParticipants contact
    When Vendor A calls GetVendorSheetAsync
    Then Vendor A sees only Shared items, AllParticipants/Shareable contacts, and ONLY Vendor A's own entry (zero VenueOnly items, zero VenueAndCouple contacts, zero Vendor B entries, zero pricing/settlement)
    When Vendor A updates own arrival/setup/teardown/departure times, load-in notes, and per-event day-of contact override
    Then VendorTimeGenerated timeline items stay synced without mutating VendorAccount or VenueVendor
    When Vendor A attempts to update Vendor B's entry
    Then the service returns 403 Forbidden

  Scenario: Cross-booking, cross-venue, departed-vendor, and freeze-window rules are strictly enforced
    Given Customer B on another booking, departed Vendor C, unassigned Vendor D, and a CoupleEditFreezeHoursBeforeEvent window of 24h
    When unauthorized actors attempt to access Booking 1
    Then each receives 403 Forbidden or 404 Not Found
    When Customer A edits inside the 24h freeze window
    Then GetAsCustomerAsync returns CanEdit false and writes return 409 Conflict

  Scenario: Shared RCL CoupleEventSheetView, VendorEventSheet, CustomerPortal, and VendorRequestsPortal render and wire actions
    Given CoupleEventSheetView rendered via bUnit in CoupleEditLink mode and VendorEventSheet rendered via bUnit
    Then CoupleEventSheetView shows the Couple Edit Link banner and allows editing only Couple-owned items, VendorEventSheet edits only own vendor entry, and CustomerPortal/VendorRequestsPortal link to the new event sheet routes
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice mini-spec scoped (`slice-134.md`)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models, token utility, services, endpoints, `Program.cs`, localization keys, and Shared RCL views/links
- [x] **Stage 5 (Gate)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-134.md -SkipVisual`
- [x] **Stage 6 (Review)**: Pass-1 multi-family local reviews (`qwen3:8b` + `gemma4:e4b`, `16384`) + Pass-2 Gemini High Security Audit
- [x] **Handoff**: Mark `Status: Done`, run `.\.ai\update-repo-map.ps1`, stage slice files + `.ai/repo-map.md` + `.ai/ledger.csv`, `git commit`, and `git push`
