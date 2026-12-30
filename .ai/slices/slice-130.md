# Slice 130: Venue Timeline & Event Sheet Editor UI (Shared RCL)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(Shared RCL Razor/CSS/bUnit against the audited `IEventSheetService` contract; no new backend auth or schema changes)*
- **Owner / Stage**: Stage 2 (Gemini Medium) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (`qwen2.5-coder:7b`, `16384`) -> Stage 5 (`verify-slice.ps1` build/test/CSS gate) -> Stage 6 Pass-1 (`qwen3:8b` + `gemma4:e4b`, `16384`)
- **Requirements Source**: `.ai/requirements-event-sheet.md` (Section 2, Section 3, Section 4)
- **Visual Reference**: No Oasis reference counterpart for authenticated venue admin event sheets; existing Oasis storefront parity preserved untouched. Verified via `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-130.md -SkipVisual` (`dotnet build -warnaserror`, full `dotnet test`, deterministic CSS checks `ZC1001`–`ZC1005`).

---

## 1. Scope & Target Files

### In Scope
- Shared RCL admin page `VenueAdminEventSheet.razor` + code-behind `VenueAdminEventSheet.razor.cs` at `/admin/bookings/{ReservationId:guid}/event-sheet`, guarded by `[Authorize(Policy = AppPolicies.RequireVenueReadOnly)]` (so `ReadOnly` staff can view with `CanEdit == false`, while `Manager`/`Owner`/Platform Admin edit with `CanEdit == true`).
- Isolated mobile-first stylesheet `VenueAdminEventSheet.razor.css` using pure CSS Grid & Flexbox and `wwwroot/css/app.css` tokens only (zero inline styles `ZC1001`, zero hard-coded hex colors `ZC1002`, zero hard-coded `px` spacing/radii `ZC1003`, all `var(--...)` defined in `app.css` `ZC1004`, zero Bootstrap/Tailwind classes `ZC1005`, `min-height: 44px` touch targets for mobile/Android).
- Localized UI chrome throughout via `ServiceProvider.LocalizeUi(...)` / `ServiceProvider.LocalizeUiFormat(...)` using the `UiStringKeys.EventSheet*` keys added in Slice 129 (no hard-coded English labels for headings, categories, visibilities, states, or actions; user-entered titles/notes render verbatim).
- Core interactive sections wired to `IEventSheetService`:
  1. **Header & Status**: Booking summary (event date, customer name, package, venue timezone badge via `EventSheetVenueTimeLabelFormat`), state badge (`Draft` / `Finalized` / `Archived`), Finalize / Return to Draft toggle button (when `CanEdit`), read-only / archived notices.
  2. **Rental Window & All-Day Notes**: Edit `RentalStartLocal`, `RentalEndLocal`, and untimed `AllDayNotes` -> `UpdateHeaderAsync`.
  3. **Day-of Timeline**: Ordered list of timeline items showing venue-local start–end times, day offset badge (when `!= 0`), category badge, owner label, location/notes, `VenueOnly` badge, `Exclusive` badge; inline add/edit form + `Move Up` / `Move Down` / `Duplicate` / `Remove` actions -> `CreateTimelineItemAsync`, `UpdateTimelineItemAsync`, `ReorderTimelineItemAsync`, `DuplicateTimelineItemAsync`, `DeleteTimelineItemAsync`.
  4. **Final Guest Count**: Shows `BookedGuestCount` (read-only snapshot) alongside editable `FinalGuestCount` (+ last updated by/at metadata) -> `UpdateFinalGuestCountAsync`.
  5. **Layout Notes, Seating Counts & Diagrams**: Free-text layout notes, `TablesCount`, `TablesType`, `ChairsCount`, `HeadTableStageNotes` -> `UpdateLayoutAsync`; soft advisory banner (`role="status"`, `data-testid="eventsheet-chairs-warning"`) when `ChairsBelowFinalGuestCount` is true; diagram image upload (`InputFile`, max 10 MB) + primary & supplemental diagram thumbnails with remove buttons -> `UploadDiagramAsync` / `RemoveDiagramAsync`.
  6. **Key Day-of Contacts**: Ordered contacts list with role, name, phone, email, and visibility badge; add/remove contact form -> `UpsertContactAsync` / `DeleteContactAsync`.
- Add `@using ZeroCoolVenue.Shared.UI.Features.EventSheets` in `_Imports.razor`.
- Add localized `"Event Sheet"` navigation link (`/admin/bookings/{res.Id}/event-sheet`) on eligible reservation cards (`DateHeld`, `Contracted`, `Completed`, `Cancelled`) in `VenueAdminPipeline.razor`.
- `bUnit` tests in `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice130VenueEventSheetUiTests.cs`.

### Out of Scope
- Event-type templates UI (Slice 131), vendor arrival/teardown editing UI (Slice 132), full conflict-warning engine UI (Slice 133), couple/vendor views (Slice 134), share links UI (Slice 135), change log/notifications UI (Slice 136), print view (Slice 137).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice130VenueEventSheetUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/VenueAdminPipeline.razor`

---

## 2. Design Tokens & UI Contract

- **Route(s)**: `/admin/bookings/{ReservationId:guid}/event-sheet`
- **Tokens to use (from `wwwroot/css/app.css`)**: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--card-radius`, `--btn-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **Key `data-testid` hooks**:
  - `eventsheet-hero`, `eventsheet-state-badge`, `eventsheet-timezone-badge`, `eventsheet-finalize-btn`
  - `eventsheet-readonly-notice`, `eventsheet-archived-notice`, `eventsheet-status-banner`, `eventsheet-error-banner`
  - `eventsheet-header-form`, `eventsheet-timeline-list`, `eventsheet-timeline-form`, `eventsheet-timeline-item-{id}`
  - `eventsheet-guest-count-form`, `eventsheet-layout-form`, `eventsheet-chairs-warning`, `eventsheet-diagrams-grid`
  - `eventsheet-contacts-list`, `eventsheet-contact-form`
  - `booking-event-sheet-link-{reservationId}` (in `VenueAdminPipeline.razor`)

---

## 3. Behavior (Gherkin -> bUnit Tests)

```gherkin
Feature: Venue Event Sheet Admin Editor UI

  Scenario: Loaded sheet displays venue-local timezone label, state badge, timeline items, and soft chairs warning
    Given IEventSheetService returns an EventSheetDetailDto with VenueTimeZoneId = "America/Chicago", FinalGuestCount = 150, ChairsCount = 120, ChairsBelowFinalGuestCount = true, and 2 timeline items
    When VenueAdminEventSheet renders
    Then the timezone badge displays America/Chicago
    And both timeline items render in order with their start-end times and titles
    And the soft chairs warning banner is rendered with data-testid="eventsheet-chairs-warning"

  Scenario: Adding a timeline item and toggling finalize calls IEventSheetService and refreshes state
    Given IEventSheetService returns an editable Draft EventSheetDetailDto and succeeds on CreateTimelineItemAsync and SetFinalizedStateAsync
    When the venue manager submits a new timeline item and clicks Mark Finalized
    Then CreateTimelineItemAsync and SetFinalizedStateAsync(true) are invoked
    And the status badge updates to Finalized with a success banner

  Scenario: ReadOnly or Archived sheet hides edit controls and displays the appropriate notice
    Given IEventSheetService returns a Draft sheet with CanEdit = false (ReadOnly staff)
    When VenueAdminEventSheet renders
    Then the read-only notice is visible and the add-item / finalize controls are not rendered
    Given IEventSheetService returns an Archived sheet with CanEdit = false
    When VenueAdminEventSheet renders
    Then the archived notice is visible and mutation controls are not rendered

  Scenario: Service failure on load renders an error alert without throwing
    Given IEventSheetService.GetVenueSheetByReservationAsync returns 403 Forbidden
    When VenueAdminEventSheet renders
    Then an error alert with role="alert" displays the error message

  Scenario: VenueAdminPipeline renders Event Sheet links for confirmed bookings and hides them for PendingDeposit
    Given IPipelineService returns one DateHeld reservation and one PendingDeposit reservation
    When VenueAdminPipeline renders
    Then the DateHeld reservation card includes a link to /admin/bookings/{id}/event-sheet
    And the PendingDeposit reservation card does not render an Event Sheet link
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice 130 UI mini-spec created (`Type: UI`, `Risk: Low`)
- [x] **Stage 3 (Red)**: bUnit tests generated via local `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implemented `VenueAdminEventSheet.razor`, `.razor.cs`, `.razor.css`, `_Imports.razor`, and `VenueAdminPipeline.razor`
- [x] **Stage 5**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-130.md -SkipVisual` green (build, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6**: Pass-1 local multi-family diff reviews (`Review` `qwen3:8b`, `Review2` `gemma4:e4b` at `16384`) + commit + `update-repo-map.ps1`
