# ZeroCoolVenue — Day-of Timeline / Event Sheet Per Booking Requirements Brief (Stage 1)

- **Status**: `Approved` *(Approved by user; proceeding to Stage 2 / `slice-128.md`)*
- **Feature**: Day-of Timeline / Event Sheet Per Booking
- **Reference Website**: `https://oasisgrandhall.com/` *(existing Oasis storefront routes preserve 100% visual parity; new event sheet admin, couple, vendor, share-link, and print views have no Oasis reference counterpart and are verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Starting Slice**: `slice-128.md` *(following `slice-127.md` `Done`)*
- **Model Routing Note**: No Claude tokens available — frontier stages use **Gemini** (`High` for high-risk architecture/specs/audits, `Medium` for routine specs/UI) paired with local Ollama models (`qwen2.5-coder:7b`, `qwen3:8b`, `qwen3.5:9b`, `gemma4:e4b`, `llama3.1:8b`) for tests, implementation, fixes, and Pass-1 reviews.

---

## 1. Business Goal & Non-Negotiable Scope Guardrails

- **Core Problem**: Day-of event plans currently live outside ZeroCoolVenue (texts, emails, spreadsheets, or the venue manager's head). The couple, caterer, DJ, and venue staff each hold different versions of load-in times, ceremony start, table/chair counts, day-of contacts, and teardown deadlines.
- **Goal**: Every confirmed booking automatically gets **one shared, printable day-of event sheet** — timeline of the day, vendor arrival/setup/teardown times, layout notes + diagram upload, final guest count, and visibility-scoped key contacts — initialized from a venue-editable event-type template, checked by non-blocking conflict warnings, and kept current with change logging and quiet-hours-aware notifications.
- **Explicitly Out of Scope**:
  - Floor-plan designer, canvas editor, drag-and-drop tables, seating charts, or guest-to-table assignments (layout is free-text notes, table/chair counts, and uploaded diagram image(s) only).
  - Chat/messaging, comment threads, or `@mentions` (change log + notifications only).
  - Payments, pricing, contracts/e-signature, or booking mutations initiated from the sheet (final guest count delegates to existing `IVendorSettlementService` so one source of truth governs per-guest vendor legs without inventing new payment flows).
  - Vendor discovery, self-registration, or new marketplace features.
  - Calendar sync/iCal export, SMS/push alerts, real-time collaborative presence/OT/CRDT (last-save-wins with change log).
  - Automated timeline optimization, weather feeds, staff shift scheduling, or machine translation of user-entered content.
  - Adding a PDF library (browser `@media print` CSS print view only; no PDF library exists in the repo).
- **Operational Disclaimer**: ZeroCoolVenue collects only its software/SaaS fee; nothing in this feature moves money or certifies legal/insurance compliance. Conflict warnings are operational reminders only.

---

## 2. Inspect-First Findings & Flagged Tradeoffs (Codebase Audit Before Slice 128)

### 2.1 Booking Model (`EventReservation`, `Lead`, `EventPackage`, `PipelineService`, `PaymentService`)
- **What exists (Durable Booking Model Confirmed)**:
  - `EventReservation : ITenantEntity` (`event_reservations` table) has stable primary key `Id`, `TenantId`, `LeadId`, nullable `CustomerUserId`, `EventDate` (`DateOnly`), `GuestCount` (`int?`), `EventDurationHours` (`decimal?`), `SelectedSpaceIdsJson`, `PackageId`, `PackageName`, `SelectedOptionsJson`, `Status`, `BookingLocale`, `CreatedAtUtc`, and `VendorLegs` (`ICollection<ReservationVendorLeg>`).
  - `ReservationStatuses`: `PendingDeposit`, `DateHeld`, `Contracted`, `Completed`, `Cancelled`, `NoShow`.
  - **Confirmed / "Real" Booking Trigger**: `DateHeld` and `Contracted` (plus `Completed` for historical backfill). Checkout creates `PendingDeposit`; Stripe webhook success (`PaymentService.ProcessStripeWebhookAsync`) transitions to `DateHeld`; admin pipeline (`PipelineService.CreateReservationAsync` / `UpdateReservationStatusAsync`) can create directly in or transition to `DateHeld`/`Contracted`, or mark `Cancelled`/`NoShow`.
- **Flagged Gaps & Tradeoffs**:
  1. **No Rental Start/End Time-of-Day on `EventReservation` Today**: `EventReservation` stores `EventDate` (`DateOnly`) and optional `EventDurationHours` (`decimal?`), not a start/end wall-clock window. (`Tenant.BookingRulesJson` only holds tour hours; `EventPackage.DurationLabel` is display text.)
     - *Plan*: `EventSheet` snapshots `EventDate` + `RentalStartLocal` / `RentalEndLocal` (`TimeOnly`, initialized from configurable venue/policy defaults such as `10:00`–`22:00`, or `RentalStartLocal + EventDurationHours` when `EventDurationHours` is present, and editable by venue staff on the sheet) so template anchoring and rental-window conflict checks have exact venue-local bounds.
  2. **No Existing Reschedule Endpoint**: Neither `PipelineService` nor `CustomerPortalService` currently has a method to change `EventReservation.EventDate`. (`CustomerPortalService.UpdateReservationOptionsAsync` updates package/spaces/options.)
     - *Plan*: Add a venue-admin reschedule method (`RescheduleReservationAsync` on `IPipelineService`) that updates `EventReservation.EventDate` (enforcing date-conflict checks), moves the existing `EventSheet`'s `EventDate` in place (never creates a second sheet), re-evaluates conflict warnings, and writes a logged + notified change entry. Also wire `PaymentService.ProcessStripeWebhookAsync`, `PipelineService.CreateReservationAsync`/`UpdateReservationStatusAsync`, and `CustomerPortalService.UpdateReservationOptionsAsync` so booking confirmation auto-creates the sheet, cancellation/no-show archives/locks it read-only, and package/date/guest-count updates flow into the sheet automatically.
  3. **Booked vs. Final Guest Count**: `EventReservation.GuestCount` is a single mutable `int?` updated in place by `VendorSettlementService`.
     - *Plan*: `EventSheet` snapshots `BookedGuestCount` at sheet creation and maintains `FinalGuestCount` + audit (`FinalGuestCountUpdatedByUserId`, `FinalGuestCountUpdatedByLabel`, `FinalGuestCountUpdatedAtUtc`). When a booking has active per-guest vendor legs, changing `FinalGuestCount` on the sheet delegates to `IVendorSettlementService.AdjustFinalGuestCountAsCustomerAsync` / `AdjustFinalGuestCountAsAdminAsync` (preserving deadline enforcement and leg recalculation as **one source of truth**); when no per-guest legs exist, updating `FinalGuestCount` updates both `EventSheet.FinalGuestCount` and `EventReservation.GuestCount` directly and logs/notifies.

### 2.2 Dependency Features Status
| Dependency | Status | Integration Strategy |
| :--- | :--- | :--- |
| **Multiple Locations** | **BUILT** (Slices 83–92) | Each location is its own `Tenant` (`TenantId`), governed per-venue by `UserVenueMembership` (`Owner`, `Manager`, `ReadOnly`) and `VenueRoleAuthorizationHandler`. All event sheet entities implement `ITenantEntity` with global `TenantId` query filters. `Owner`/`Manager` edit sheets; `ReadOnly` staff can view/print (including venue-only items) without edit rights. |
| **Curated Vendor Marketplace** | **BUILT** (Slices 75–82, 87, 100–103) | `ReservationVendorLeg`, `VenueVendor`, `VendorAccount`, `VendorOffering`, `VendorRosterPerson`, `IVendorSettlementService.GetEventDayRostersAsync`, and `/vendor/requests` (`IVendorCatalogService.GetMyVendorBookingLegsAsync`) all exist. Pull vendor entries from legs + support manual vendors (`ReservationVendorLegId == null`). Do NOT build new marketplace features. |
| **Starter Presets** | **NOT BUILT YET** | Only `UnavailableSetupPresetProvider` exists. Seed event-type templates (`Wedding`, `Quinceañera`, `Corporate`, `Party`, `Blank`) via an idempotent `EventSheetTemplateSeeder` behind a clean `IEventSheetTemplateSeedProvider` seam so Starter Presets can plug in later without a competing preset system. |

### 2.3 Actors, Roles & Couple Access Model
- **Existing Actors**:
  - **Platform Admin**: `AppRoles.Administrator` (no `tenant_id` claim; cross-venue support access).
  - **Venue Owner / Staff**: `AppRoles.VenueAdmin` with per-venue `UserVenueMembership` (`Owner` / `Manager` = full edit; `ReadOnly` = read/print only).
  - **Vendor**: `AppRoles.Vendor` (`AppPolicies.RequireVendor` / `RequireVendorAccount`, `TenantId = null`), mapped via `VendorAccount.UserId` → `VenueVendor` → `ReservationVendorLeg`.
  - **Customer / Couple**: `AppRoles.VenueCustomer` (`AppPolicies.RequireVenueCustomer`, `/portal` via `CustomerPortal.razor`).
- **Important Hybrid Finding (Couple Access)**:
  - Customer accounts **do exist** (`VenueCustomer`), **HOWEVER `EventReservation.CustomerUserId` is nullable** because guest deposit checkout (`PaymentService`) and admin-created reservations from unauthenticated leads (`PipelineService`) allow bookings without a customer login.
  - **Smallest Honest Design (Matches Defaults)**:
    1. Authenticated `VenueCustomer` opens their event sheet directly from `/portal` (server-enforced `reservation.CustomerUserId == currentUserId` + tenant match).
    2. For guest-checkout bookings (`CustomerUserId == null`) or emailed couple access, venue staff can generate a **signed, expiring, revocable `CoupleEdit` link** (`SheetShareLink.Scope = "CoupleEdit"`, default expiry **30 days after event date**, SHA-256 `TokenHash` only), kept strictly separate in scope, route (`/event-sheet/couple/{token}` vs `/event-sheet/share/{token}`), authorization logic, and UI labeling from the **read-only share link** (`Scope = "ReadOnly"`, default expiry **7 days after event date**). No new customer-account system built.

### 2.4 Add-On Legs & Vendor Timing Source of Truth
- **What exists**: `ReservationVendorLeg` tracks `VendorNameSnapshot`, `CategorySnapshot`, `OfferingNameSnapshot`, `PricingModelSnapshot`, `Quantity`, `GuestCountSnapshot`, `DurationHoursSnapshot`, `LegStatus`, `FinalCountDeadlineDate`, `AssignedRosterPersonId`. `VenueVendor` stores default `LoadInNotes`; `VendorAccount` stores `ContactName`, `Email`, `Phone`.
- **What is missing**: Neither `ReservationVendorLeg` nor `VendorOffering` stores arrival, setup-ready, teardown-start, or departure times.
- **Zero-Drift Architecture**:
  - `SheetVendorEntry` (`event_sheet_vendor_entries`, linked via nullable unique `ReservationVendorLegId`) is the **single source of truth** for per-event vendor timing (`ArrivalLocal`, `SetupReadyLocal`, `TeardownStartLocal`, `DepartureLocal`, per-event `LoadInNotes` override, per-event `DayOfContactName`/`Phone`/`Email` snapshot/override — never mutating `VendorAccount`!).
  - `IVendorSettlementService.GetEventDayRostersAsync` (`EventDayVendorRosterItemDto`) reads those timing fields + per-event load-in notes from `SheetVendorEntry` so the event-day vendor roster and the event sheet never drift.
  - Auto-generated timeline items (Load-in / Setup and Teardown, linked via `VendorEntryId` + `Source = VendorTimeGenerated`) stay bidirectionally synchronized with `SheetVendorEntry` (editing either updates the other with zero duplicate entries).
  - Leg status changes (`Declined`, `Expired`, `CancelledByCustomer`, `CancelledByVenue`, `Replaced`) in `VendorBookingRequestService` mark the `SheetVendorEntry` as departed/struck-through and soft-remove its active generated timeline items.
- **Pre-existing Privacy Observation (Flagged for Slice 10 Audit)**: `VendorCatalogModels.VendorBookingLegDto` currently exposes `CustomerEmail` and `CustomerPhone` to vendors on `/vendor/requests`. The Event Sheet will **never** expose the couple's personal phone/email to vendors unless explicitly marked visible to vendors, and we will report this pre-existing scoping observation in the Slice 10 audit report.

### 2.5 Media / Uploads (`IGalleryMediaService`)
- **What exists**: `GalleryMediaService` (`LocalDisk` / Azure Blob / S3 / R2 via `IMediaStorageProviderFactory`), `MediaFileSignatureValidator` magic-byte checks, `MaxImageBytes = 10 MB`, allowed image types (`.jpg`, `.jpeg`, `.png`, `.webp`, `.avif`), strict `TenantId` scoping via `GalleryMedia : ITenantEntity`.
- **Reuse Plan**: Add `MediaUsageScopes.EventSheetDiagram = "EventSheetDiagram"` and upload diagrams through `IGalleryMediaService` (`IsPublished = false`, `UsageScope = EventSheetDiagram`) so diagrams reuse existing validation, limits, storage providers, and tenant scoping without appearing in the public gallery. Support **1 primary diagram + up to 3 supplemental images** (with captions) since `IGalleryMediaService` makes multi-image reuse cheap.
- **Flagged Tradeoff**: `GalleryMediaService` stores uploaded assets under the tenant's public media prefix (`wwwroot/uploads/tenants/{slug}/...` with unguessable GUID filenames, matching CMS assets) rather than private authenticated blob streaming (used for legal contracts/COIs). Since layout diagrams are room sketches/floor plans (not PII/legal docs), reusing `IGalleryMediaService` directly is fast and clean; if private authenticated diagram streaming is ever desired, it can be swapped behind a dedicated download endpoint later.

### 2.6 Notifications & Background Jobs
- **What exists**: `INotificationService` (`MailDev` / `ACS` / `Stub`, `NotificationTemplateRenderer`, `NotificationLog`, `SendTemplatedEmailForTenantAsync`), localized email rendering via `IUiStringLocalizer` (established in `ReviewDispatchService`), and `BackgroundService` + `PeriodicTimer` + `IServiceScopeFactory` workers (4 already running).
- **Reuse Plan**: Add `NotificationTemplates.EventSheetUpdate` and `NotificationTemplates.EventSheetDigest` rendered with localized tokens via `IUiStringLocalizer` (recipient locale with `en-US` fallback). Add `EventSheetNotificationBackgroundService` (15-minute `PeriodicTimer`, same pattern as existing workers) to flush queued digests while respecting venue-local quiet hours (`22:00–07:00`) and cadence rules. Include lightweight per-actor `LastSeenAtUtc` tracking (`EventSheetActorPreference`) for in-app "what changed since you last looked".

### 2.7 Localization Pattern (`IUiStringLocalizer`)
- **What exists**: `UiStringKeys` + `UiStringDefaults` (`en-US`, `es-US`, `bn`, `ne`) + `LocalizationFallbackResolver` + `UiStringTranslation` DB overrides.
- **Plan**: Localize **all** Event Sheet UI chrome (labels, buttons, timeline categories, conflict warnings, print headings, notification subjects/bodies) AND platform seed template item title keys in `UiStringKeys`/`UiStringDefaults` across `en-US`, `es-US`, `bn`, and `ne` with English fallback. User-entered content (custom item titles, notes, layout text, custom owner/location text, custom venue template item titles) renders verbatim untranslated in every language. Format dates/times/numbers per viewer `CultureInfo` while keeping wall-clock time strictly venue-local.

### 2.8 Shared RCL / MAUI / Print
- **What exists**: `ZeroCoolVenue.Shared.UI` (Shared RCL) hosted by `ZeroCoolVenue.Web` (Blazor Server) and wrapped by `ZeroCoolVenue.Android` (minimal MAUI Android WebView shell). No Windows/WiX desktop target. **No PDF library exists** in any `.csproj`.
- **Plan**: All Event Sheet UI components (venue editor, templates manager, couple view, vendor view, read-only share view, printable view) live in `ZeroCoolVenue.Shared.UI` using pure CSS Grid/Flexbox + `app.css` tokens — zero client forks. Print uses clean black-and-white-friendly `@media print` CSS + browser print (`window.print()`) with no new PDF library.

### 2.9 Timezone Handling (Venue-Local Wall Time)
- **What exists**: `Tenant.TimeZoneId` (default `"America/Chicago"`, editable via `VenueAdminSettings` + `TimeZoneCatalog` + `TimeZoneSelect.razor`, resolved via `TourSlotEngine.ResolveTimeZone`).
- **Storage Representation**: Store timeline items and vendor times as **explicit venue-local wall-clock fields**:
  - `DayOffset` (`int`, default `0`; supports `-1` rehearsal evening before or `+1` morning-after teardown; single-day `0` is the clean default view)
  - `StartTimeLocal` (`TimeOnly`, e.g., `16:00`) + `DurationMinutes` (`int`, computing end time on display)
  - `EventSheet.VenueTimeZoneId` (snapshotted from `Tenant.TimeZoneId`, displayed alongside times)
- **Why**: Guarantees exact round-trips across DST spring-forward / fall-back transitions and identical wall-clock display regardless of viewer browser timezone, while supporting exact UTC conversion via `TimeZoneInfo` for quiet hours, 48-hour immediate threshold, and day-of "now/next" highlighting.

---

## 3. Configurable Policy Defaults (`EventSheetPolicyOptions`)

All 6 policy defaults from the spec live behind `EventSheetPolicyOptions` (bound from `EventSheets` configuration section) so changing any policy is a config change rather than a rewrite:

1. **Who Can Edit What**:
   - Venue (`Owner` / `Manager`): edits everything (timeline, layout, counts, contacts, vendor times, templates, share links, finalize/un-finalize, archive). `ReadOnly` staff: read + print only.
   - Couple (`VenueCustomer` owner or valid `CoupleEdit` link): edits timeline items owned by `Couple`, couple/designee contacts, layout notes/wishes, and final guest count (subject to vendor final-count deadline rules). Read-only on Venue/Vendor items; never sees `VenueOnly` items, private contacts, other bookings, or money/settlement data.
   - Vendor (`AppRoles.Vendor` on an active leg): views shared timeline + shareable/vendor-visible contacts + own vendor entry; edits only own arrival/setup-ready/teardown-start/departure times, own load-in notes, and own per-event day-of contact override. Never sees other vendors' legs/pricing, couple private contacts, `VenueOnly` items, or money data.
   - Finalizing (`State = Finalized`) is a readiness signal + switches notifications to immediate — **not** a hard edit lock; venue can un-finalize. Configurable `CoupleEditFreezeHoursBeforeEvent` seam included, **default `0` (off)**.
2. **Couple Access Model**: Authenticated `VenueCustomer` on `/portal` when `CustomerUserId` is linked, **plus** distinct signed `CoupleEdit` link (`Scope = "CoupleEdit"`) for guest-checkout bookings or emailed access.
3. **Share-Link Expiry**:
   - `ReadOnlyLinkExpiryDaysAfterEvent = 7` (revocable/regenerable anytime by venue, or by couple for read-only links they created).
   - `CoupleEditLinkExpiryDaysAfterEvent = 30` (revocable/regenerable by venue).
   - Stored as SHA-256 `TokenHash` only; per-sheet strictly; never cross-booking or per-venue.
4. **Notification Defaults**:
   - `DigestFarThresholdDays = 7` (>7 days out: max twice-daily digest at venue-local `09:00` and `18:00`).
   - `ImmediateThresholdHours = 48` (inside 7 days down to 48h: daily digest at `09:00`; inside 48h, on event day, or when `State == Finalized`: immediate).
   - `QuietHoursStartLocal = 22:00`, `QuietHoursEndLocal = 07:00` venue-local (suppresses non-urgent overnight email; **exception**: event-day changes affecting the recipient's own times notify immediately).
   - Per-actor per-sheet mode override (`Default` / `Immediate` / `DigestOnly` / `Muted` where allowed); venue "Notify now" force-immediate flag on save; final-count and vendor-time changes always notify affected parties at the next digest at latest.
   - Affected-party filtering: venue always; couple on venue/vendor/booking changes; vendor **only** on changes affecting their own entry/times, shared timeline moves shifting their window, or final guest count if per-guest.
5. **Template Seed List**: Platform seeds (`TenantId = null`) for `Wedding`, `Quinceañera`, `Corporate`, `Party`, and `Blank`, using anchor-relative offsets (`EventStart`, `RentalStart`, `RentalEnd`) and localized title keys (`en-US`, `es-US`, `bn`, `ne`). Venue copies/edits never alter platform seeds, other venues, or existing sheets.
6. **Print Defaults**: `IncludeVenueOnlyItemsDefaultForVenue = true` (explicit toggle for venue actors only; unavailable to couple/vendor/share-link). Unacknowledged warnings print in a compact check box for venue prints only (`ShowUnacknowledgedWarningsOnVenuePrint = true`), never on couple/vendor/share-link prints.
7. **Default Rental Window Fallback**: `DefaultRentalStartLocal = "10:00"`, `DefaultRentalEndLocal = "22:00"` (used when a booking has no explicit rental window; adjusted by `EventDurationHours` if set, always venue-editable).

---

## 4. Proposed Vertical-Slice Roadmap (`slice-128.md` – `slice-138.md`)

All schema changes follow the repository's idempotent additive PostgreSQL DDL pattern in `DatabaseInitializer.cs` + `AppDbContext.cs` global `ITenantEntity` query filters.

| Slice | Type | Risk | Capability |
| :--- | :--- | :--- | :--- |
| `slice-128.md` | `Logic` | `High` | **Data Model, Lifecycle Hooks & Idempotent Backfill** *(Done)*: 10 entities, `EventSheetPolicyOptions`, `MediaUsageScopes.EventSheet`, EF config + global `TenantId` filters, idempotent DDL in `DatabaseInitializer.cs`, idempotent backfill, auto-create on confirmation (`PaymentService` + `PipelineService`), archive on cancellation, venue reschedule (`RescheduleReservationAsync`) + package sync hook. |
| `slice-129.md` | `Logic` | `High` | **Venue Event Sheet Service, Endpoints, Final-Count & Diagram Integration, & Localized Chrome**: `IEventSheetService` + `EventSheetService` + `EventSheetEndpoints` (per-venue RBAC `ReadOnly` vs `Manager`/`Owner`, timeline CRUD/duplicate/reorder/soft-delete, rental window & all-day notes, layout notes/counts, diagram upload via `IGalleryMediaService`, final guest count delegated through `IVendorSettlementService` when per-guest legs exist, contacts CRUD with visibility rules, finalize/un-finalize, change logging) + Event Sheet `UiStringKeys` / `UiStringDefaults` (`en-US`, `es-US`, `bn`, `ne`). |
| `slice-130.md` | `UI` | `Low` | **Venue Timeline & Sheet Editor UI (Shared RCL)**: Shared RCL page `VenueAdminEventSheet.razor` (`/admin/bookings/{reservationId:guid}/event-sheet`) + code-behind + pure CSS Grid/Flexbox `.razor.css` using `app.css` tokens, localized chrome via `IUiStringLocalizer`, venue-local time display/editing with timezone label, link from `VenueAdminPipeline.razor`, and bUnit tests. |
| `slice-131.md` | `UI` | `Low` | **Event-Type Templates**: Platform seed templates (`Wedding`, `Quinceañera`, `Corporate`, `Party`, `Blank`) via `IEventSheetTemplateSeedProvider` + `EventSheetTemplateSeeder` with localized item title keys (`en-US`, `es-US`, `bn`, `ne`) and anchor-relative offsets (`RentalStart`, `EventStart`, `RentalEnd`); apply-to-empty-sheet flow + confirmation gate when applying over existing items (never silently deletes hand-entered items); venue template manager (`/admin/event-templates`) to copy, edit, create, and duplicate venue templates. |
| `slice-132.md` | `UI` | `High` | **Vendor Entries, Linked Timeline Items & Roster Sync**: Manual vendor entries (`ReservationVendorLegId == null`) + marketplace leg-linked entries (`ReservationVendorLegId != null`) with arrival/setup-ready/teardown-start/departure times, load-in notes, and per-event day-of contact override (never mutates `VendorAccount`); bidirectional sync with auto-generated load-in/teardown timeline items (no duplicates); update `IVendorSettlementService.GetEventDayRostersAsync` to read timing/notes from `SheetVendorEntry` (single source of truth); sync declined/expired/cancelled/replaced legs in `VendorBookingRequestService`. |
| `slice-133.md` | `UI` | `Low` | **Conflict Warnings (Warn, Never Block)**: Deterministic `EventSheetConflictEvaluator` checking vendor arrival after ceremony/event start, vendor setup-ready after served item, teardown before event end or past rental window, load-in before rental window opens, overlapping exclusive items in same location/space, timeline items outside rental window, chairs < final guest count, and required-category vendor missing arrival time; dismiss/acknowledge-with-reason (logged in `EventSheetWarningAck` & change log); automatic re-evaluation on edits/reschedule returning warnings if underlying times/counts change; proven warn-never-block tests. |
| `slice-134.md` | `UI` | `High` | **Couple & Vendor Shared Views + Per-Actor Authorization**: Role-shaped server-side projections and write authorization; Couple view from `/portal` (authenticated `VenueCustomer`) and `/event-sheet/couple/{token}` (signed `CoupleEdit` link, 30-day post-event expiry, distinct scope/UI); Vendor view from `/vendor/requests` → `/vendor/events/{reservationId}/event-sheet` (edit own vendor entry times/notes/day-of contact override only, view shared timeline & vendor-visible contacts); strict cross-booking, cross-venue, and cross-role denial tests per actor (including `VenueOnly` item & private contact leak tests). |
| `slice-135.md` | `UI` | `High` | **Read-Only Share Link**: Signed, expiring (7 days post-event default), revocable/regenerable read-only link (`/event-sheet/share/{token}`), SHA-256 `TokenHash` storage, venue + couple generation/revocation (for links they created), strict shared-view-only projection (no `VenueOnly` items, only `ShareLink`-visible contacts, no money, no edits, no existence leak), distinct UI labeling from `CoupleEdit` links. |
| `slice-136.md` | `UI` | `High` | **Change Log, "What Changed" & Quiet-Hours Digest Notifications**: Structured old → new change log recording across all sheet mutations + booking sync; per-actor `LastSeenAtUtc` ("what changed since you last looked" banner/highlights) + per-sheet notification preferences; `EventSheetNotificationService` + `EventSheetNotificationBackgroundService` implementing >7d twice-daily digest, <=7d daily digest, <=48h/event-day/finalized immediate, venue-local quiet hours (`22:00–07:00` w/ event-day own-time exception), venue "notify now" force-immediate option, affected-party-only vendor filtering, role-filtered payloads (zero data leaks), and localized email templates (`en-US`, `es-US`, `bn`, `ne`). |
| `slice-137.md` | `UI` | `Low` | **Printable View & Day-of Responsive Polish**: Clean 1–2 page `@media print` view (`/event-sheet/print/...` / printable mode from venue, couple, vendor, and read-only views) with black-and-white-friendly layout, printed-at & last-updated timestamps, visibility-filtered contacts, venue-only toggle (default on for venue, unavailable to others), unacknowledged warnings check box (venue prints only), layout counts + diagram image; day-of venue-local "Now / Next" timeline highlight on live mobile/MAUI/desktop views. |
| `slice-138.md` | `Logic` | `High` | **Localization Completeness, DST Hardening & Security Audit Pass**: Complete verification of `es-US`, `bn`, `ne` UI chrome, categories, warnings, notifications, print headings, and seed template labels with `en-US` fallback; viewer-locale date/time/number formatting with venue-local wall-clock preservation; DST spring-forward / fall-back round-trip tests (`America/Chicago`, `America/New_York`, cross-timezone viewing); backfill re-run idempotency test; full authorization & privacy audit across every new endpoint/page/service (plus documenting any pre-existing scoping observations found). |
