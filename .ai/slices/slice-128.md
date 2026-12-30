# Slice 128: Event Sheet Data Model, Policy Options, Lifecycle Hooks & Idempotent Backfill

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(10 new entities, global `TenantId` query filters, idempotent PostgreSQL DDL, booking/payment/portal lifecycle hooks, venue reschedule endpoint, and backfill)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review -> Gemini High)
- **Requirements Source**: `.ai/requirements-event-sheet.md` (Section 2, Section 3, Section 4)

---

## 1. Scope & Target Files

### In Scope
- `EventSheetConstants.cs`: state/category/owner/visibility/source/share-scope/anchor/template-type/notification-mode/actor-role constants, visibility helper methods (`SheetContactVisibilities.IsVisibleToCouple`/`IsVisibleToVendor`/`IsVisibleToShareLink`), and `EventSheetPolicyOptions` (`SectionName = "EventSheets"`) encoding all approved policy defaults.
- `EventSheetLifecycleModels.cs`: `EventSheetResult` / `EventSheetResult<T>`, `EventSheetSummaryDto`, `EventSheetBackfillResult`, and `IEventSheetLifecycleService`.
- 10 new persistence entities:
  - 8 `ITenantEntity` entities (strictly venue-scoped via automatic global `TenantId` query filter): `EventSheet`, `EventSheetTimelineItem`, `EventSheetVendorEntry`, `EventSheetContact`, `EventSheetChangeLog`, `EventSheetShareLink`, `EventSheetActorPreference`, `EventSheetWarningAck`.
  - 2 platform-or-venue template entities (`Guid? TenantId`, explicit EF query filter `e.TenantId == null || (CurrentTenantId.HasValue && e.TenantId == CurrentTenantId.Value)` so platform seeds are visible to all venues while venue templates stay strictly isolated): `EventSheetTemplate`, `EventSheetTemplateItem`.
- `AppDbContext`: DbSets, fluent mappings, unique/partial-unique constraints (`ux_event_sheets_tenant_reservation`, `ux_event_sheet_vendor_entries_tenant_leg`, `ux_event_sheet_share_links_token_hash`, `ux_event_sheet_actor_prefs_sheet_actor`), and query filters.
- `DatabaseInitializer.NpgsqlEventSheetsSchemaStatements`: idempotent additive PostgreSQL DDL (`{}` escaped as `{{}}`) invoked inside `InitializeAsync`, plus `EventSheetBackfiller.BackfillConfirmedReservationsAsync` invoked at the end of `InitializeAsync`.
- `MediaUsageScopes.EventSheet = "EventSheet"` added to `GalleryModels.cs` and accepted in `GalleryMediaService.cs` & `SitePublishingService.cs` (so Slice 129 diagram uploads reuse `IGalleryMediaService` without appearing in public galleries).
- `EventSheetBackfiller` & `EventSheetLifecycleService`:
  - `EnsureSheetForReservationAsync`: idempotently creates one `EventSheet` per booking (`DateHeld` / `Contracted` / `Completed`), snapshotting `EventDate`, `RentalStartLocal`/`RentalEndLocal` (using `EventDurationHours` or `EventSheetPolicyOptions` fallback), `VenueTimeZoneId` (from `Tenant.TimeZoneId`), `PackageNameSnapshot`, `BookedGuestCount`, `FinalGuestCount`, initial `EventSheetVendorEntry` rows for active `ReservationVendorLeg`s (excluding declined/expired/cancelled/replaced), and initial venue day-of contact from `Tenant.ContactPhone`/`ContactEmail` if present. Never creates a duplicate sheet.
  - `ArchiveSheetForReservationAsync`: sets `State = Archived`, records `ArchivedAtUtc`/`ArchivedReason`, and logs an `EventSheetChangeLog` entry.
  - `SyncReservationDetailsToSheetAsync`: updates existing sheet `EventDate`, `PackageNameSnapshot`, and/or `FinalGuestCount` on booking edits/reschedule, records structured `OldValue` -> `NewValue` `EventSheetChangeLog` entries, and marks active `EventSheetWarningAck` rows stale (`IsActive = false`) on reschedule so warnings re-evaluate.
  - `BackfillConfirmedReservationsAsync`: idempotent cross-tenant backfill creating sheets + leg vendor entries for all existing `DateHeld` / `Contracted` / `Completed` reservations lacking a sheet; re-running creates zero duplicates.
- Venue admin booking reschedule + lifecycle hooks:
  - Add `RescheduleReservationRequest(DateOnly NewEventDate, string? Reason = null)` and `RescheduleReservationAsync` to `IPipelineService` / `PipelineService` / `PipelineEndpoints` (`PUT /api/admin/pipeline/reservations/{id:guid}/reschedule` under `RequireVenueAdmin`).
  - Wire optional `IEventSheetLifecycleService?` into `PipelineService` (`CreateReservationAsync`, `UpdateReservationStatusAsync`, `RescheduleReservationAsync`), `PaymentService` (`ProcessStripeWebhookAsync`), and `CustomerPortalService` (`UpdateReservationOptionsAsync`).
- Register `EventSheetPolicyOptions` and `IEventSheetLifecycleService` in `Program.cs`.

### Out of Scope
- Admin timeline/sheet UI editor & diagram upload UI (Slice 129), seed templates & template UI (Slice 130), vendor timing sync/roster update (Slice 131), conflict warning engine (Slice 132), couple/vendor views (Slice 133), share links UI/endpoints (Slice 134), digest email dispatch (Slice 135), print view (Slice 136), localization hardening (Slice 137).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetConstants.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetLifecycleModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheet.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetTimelineItem.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetVendorEntry.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetContact.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetChangeLog.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetShareLink.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetActorPreference.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetWarningAck.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetTemplate.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventSheetTemplateItem.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/EventSheetBackfiller.cs`
  - `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetLifecycleService.cs`
  - `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice128EventSheetDataModelAndLifecycleTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/GalleryModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/PipelineModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryMediaService.cs`
  - `src/ZeroCoolVenue.Web/Features/SitePublishing/SitePublishingService.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineService.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Web/Features/Portal/CustomerPortalService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Constants & Policy Options (`ZeroCoolVenue.Shared.UI.Features.EventSheets`)
- `EventSheetStates`: `Draft = "Draft"`, `Finalized = "Finalized"`, `Archived = "Archived"` (`All`, `IsValid`)
- `TimelineCategories`: `LoadIn`, `Setup`, `Ceremony`, `Reception`, `MealService`, `Entertainment`, `Teardown`, `Other` (`All`, `IsValid`, `DefaultExclusiveCategories = [Ceremony, Reception]`)
- `TimelineOwnerTypes`: `Venue`, `Couple`, `Vendor`, `Other` (`All`, `IsValid`)
- `TimelineVisibilities`: `Shared`, `VenueOnly` (`All`, `IsValid`)
- `TimelineItemSources`: `Manual`, `Template`, `VendorTimeGenerated` (`All`, `IsValid`)
- `SheetContactVisibilities`: `VenueOnly = "VenueOnly"`, `VenueAndCouple = "VenueAndCouple"`, `AllParticipants = "AllParticipants"`, `Shareable = "Shareable"` (`All`, `IsValid`, `IsVisibleToCouple(v)`, `IsVisibleToVendor(v)`, `IsVisibleToShareLink(v)`)
- `SheetShareLinkScopes`: `ReadOnly = "ReadOnly"`, `CoupleEdit = "CoupleEdit"` (`All`, `IsValid`)
- `TemplateAnchorTypes`: `RentalStart = "RentalStart"`, `EventStart = "EventStart"`, `RentalEnd = "RentalEnd"` (`All`, `IsValid`)
- `EventTemplateTypes`: `Wedding = "Wedding"`, `Quinceanera = "Quinceanera"`, `Corporate = "Corporate"`, `Party = "Party"`, `Blank = "Blank"`, `Custom = "Custom"` (`All`, `IsValid`)
- `SheetNotificationModes`: `Default = "Default"`, `Immediate = "Immediate"`, `DigestOnly = "DigestOnly"`, `Muted = "Muted"` (`All`, `IsValid`)
- `EventSheetActorRoles`: `PlatformAdmin`, `VenueOwner`, `VenueManager`, `VenueReadOnly`, `Couple`, `Vendor`, `System`
- `EventSheetChangeTypes`: `SheetCreated`, `BookingDateChanged`, `BookingPackageChanged`, `FinalGuestCountChanged`, `RentalWindowChanged`, `SheetFinalized`, `SheetUnfinalized`, `SheetArchived`, `TimelineItemAdded`, `TimelineItemUpdated`, `TimelineItemDeleted`, `VendorEntryUpdated`, `LayoutUpdated`, `ContactUpdated`, `TemplateApplied`, `WarningAcknowledged`
- `EventSheetPolicyOptions` (`SectionName = "EventSheets"`):
  - `DefaultRentalStartLocal = "10:00"`, `DefaultRentalEndLocal = "22:00"`
  - `CoupleEditFreezeHoursBeforeEvent = 0` *(default OFF; seam only)*
  - `ReadOnlyLinkExpiryDaysAfterEvent = 7`, `CoupleEditLinkExpiryDaysAfterEvent = 30`
  - `DigestFarThresholdDays = 7`, `ImmediateThresholdHours = 48`
  - `DigestMorningHourLocal = 9`, `DigestEveningHourLocal = 18`
  - `QuietHoursStartLocal = "22:00"`, `QuietHoursEndLocal = "07:00"`
  - `IncludeVenueOnlyItemsDefaultForVenue = true`, `ShowUnacknowledgedWarningsOnVenuePrint = true`
  - `MaxAdditionalDiagrams = 3`

### Lifecycle DTOs & Service (`EventSheetLifecycleModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public sealed record EventSheetResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static EventSheetResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static EventSheetResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static EventSheetResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static EventSheetResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record EventSheetResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public sealed record EventSheetSummaryDto(
    Guid Id,
    Guid ReservationId,
    Guid TenantId,
    string State,
    DateOnly EventDate,
    TimeOnly RentalStartLocal,
    TimeOnly RentalEndLocal,
    string VenueTimeZoneId,
    string PackageNameSnapshot,
    int? BookedGuestCount,
    int? FinalGuestCount,
    int VendorEntryCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record EventSheetBackfillResult(
    int ReservationsInspected,
    int SheetsCreated,
    int VendorEntriesCreated,
    int SheetsAlreadyExisted);

public interface IEventSheetLifecycleService
{
    Task<EventSheetResult<EventSheetSummaryDto>> EnsureSheetForReservationAsync(
        Guid reservationId,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetSummaryDto>> ArchiveSheetForReservationAsync(
        Guid reservationId,
        string reason,
        CancellationToken cancellationToken = default);

    Task<EventSheetResult<EventSheetSummaryDto>> SyncReservationDetailsToSheetAsync(
        Guid reservationId,
        DateOnly? previousEventDate = null,
        string? previousPackageName = null,
        int? previousGuestCount = null,
        string? changeSource = null,
        CancellationToken cancellationToken = default);

    Task<EventSheetBackfillResult> BackfillConfirmedReservationsAsync(
        CancellationToken cancellationToken = default);
}
```

### Entities & Tables (`ZeroCoolVenue.Web.Infrastructure.Persistence.Entities`)
- `EventSheet : ITenantEntity` -> `event_sheets`:
  - `Id`, `TenantId`, `ReservationId`, `State` (24, default `Draft`), `EventDate` (`date`), `RentalStartLocal` (`time without time zone`), `RentalEndLocal` (`time without time zone`), `VenueTimeZoneId` (100), `PackageNameSnapshot` (200), `BookedGuestCount` (int?), `FinalGuestCount` (int?), `FinalGuestCountUpdatedByUserId` (Guid?), `FinalGuestCountUpdatedByLabel` (150?), `FinalGuestCountUpdatedAtUtc` (timestamptz?), `AllDayNotes` (4000?), `LayoutNotes` (4000?), `TablesCount` (int?), `TablesType` (120?), `ChairsCount` (int?), `HeadTableStageNotes` (2000?), `DiagramMediaId` (Guid?), `DiagramCaption` (300?), `AdditionalDiagramsJson` (jsonb on Npgsql, default `"[]"`), `AppliedTemplateId` (Guid?), `AppliedTemplateNameSnapshot` (200?), `FinalizedAtUtc`, `FinalizedByUserId`, `ArchivedAtUtc`, `ArchivedReason` (300?), `CreatedAtUtc`, `UpdatedAtUtc`.
  - Unique `ux_event_sheets_tenant_reservation` on `(tenant_id, reservation_id)` and `ux_event_sheets_reservation` on `(reservation_id)`.
- `EventSheetTimelineItem : ITenantEntity` -> `event_sheet_timeline_items`:
  - `Id`, `TenantId`, `EventSheetId`, `DayOffset` (int, default 0), `StartTimeLocal` (`time without time zone`), `DurationMinutes` (int, default 30), `Title` (200), `TitleLocalizationKey` (120?), `Category` (32), `OwnerType` (24), `OwnerVendorEntryId` (Guid?), `OwnerLabel` (150?), `Location` (150?), `Notes` (2000?), `Visibility` (24, default `Shared`), `IsExclusive` (bool), `SortOrder` (int), `Source` (32, default `Manual`), `LinkedVendorEntryId` (Guid?), `LinkedVendorTimeRole` (24? — e.g. `LoadIn` / `Teardown`), `IsDeleted` (bool), `DeletedAtUtc`, `DeletedByUserId`, `CreatedByUserId`, `CreatedAtUtc`, `UpdatedAtUtc`.
  - Index `ix_event_sheet_timeline_items_sheet_order` on `(tenant_id, event_sheet_id, is_deleted, day_offset, start_time_local, sort_order)`.
- `EventSheetVendorEntry : ITenantEntity` -> `event_sheet_vendor_entries`:
  - `Id`, `TenantId`, `EventSheetId`, `ReservationVendorLegId` (Guid?, nullable for manual vendors), `VendorNameSnapshot` (200), `CategorySnapshot` (40), `OfferingNameSnapshot` (200?), `LegStatusSnapshot` (32?), `IsDeparted` (bool), `DayOfContactName` (150?), `DayOfContactPhone` (40?), `DayOfContactEmail` (254?), `ContactVisibility` (24, default `AllParticipants`), `ArrivalDayOffset` (int, default 0), `ArrivalLocal` (`time without time zone`?), `SetupReadyDayOffset` (int, default 0), `SetupReadyLocal` (`time without time zone`?), `TeardownStartDayOffset` (int, default 0), `TeardownStartLocal` (`time without time zone`?), `DepartureDayOffset` (int, default 0), `DepartureLocal` (`time without time zone`?), `LoadInNotes` (2000?), `CreatedAtUtc`, `UpdatedAtUtc`.
  - Filtered unique `ux_event_sheet_vendor_entries_tenant_leg` on `(tenant_id, reservation_vendor_leg_id) WHERE reservation_vendor_leg_id IS NOT NULL`.
- `EventSheetContact : ITenantEntity` -> `event_sheet_contacts`:
  - `Id`, `TenantId`, `EventSheetId`, `OwnerType` (24 — `Venue` / `Couple` / `Other`), `RoleLabel` (100), `Name` (150), `Phone` (40?), `Email` (254?), `Visibility` (24, default `VenueAndCouple`), `SortOrder` (int), `CreatedAtUtc`, `UpdatedAtUtc`.
- `EventSheetChangeLog : ITenantEntity` -> `event_sheet_change_logs`:
  - `Id`, `TenantId`, `EventSheetId`, `ActorUserId` (Guid?), `ActorRole` (32), `ActorDisplayName` (150), `ChangeType` (48), `EntityType` (48?), `EntityId` (Guid?), `Summary` (500), `OldValue` (500?), `NewValue` (500?), `TargetVisibility` (24, default `Shared`), `AffectedVendorEntryId` (Guid?), `ForceImmediateNotification` (bool), `CreatedAtUtc`.
  - Index `ix_event_sheet_change_logs_sheet_created` on `(tenant_id, event_sheet_id, created_at_utc)`.
- `EventSheetShareLink : ITenantEntity` -> `event_sheet_share_links`:
  - `Id`, `TenantId`, `EventSheetId`, `TokenHash` (64, unique `ux_event_sheet_share_links_token_hash`), `Scope` (24 — `ReadOnly` / `CoupleEdit`), `Label` (120?), `ExpiresAtUtc`, `RevokedAtUtc`, `CreatedByUserId`, `CreatedByRole` (32), `CreatedAtUtc`.
- `EventSheetActorPreference : ITenantEntity` -> `event_sheet_actor_preferences`:
  - `Id`, `TenantId`, `EventSheetId`, `ActorKey` (120 — unique per sheet `ux_event_sheet_actor_prefs_sheet_actor`), `ActorRole` (32), `RecipientEmail` (254?), `Locale` (20?), `NotificationMode` (24, default `Default`), `QuietHoursOverrideStartLocal` (`time without time zone`?), `QuietHoursOverrideEndLocal` (`time without time zone`?), `LastSeenAtUtc`, `LastDigestSentAtUtc`, `UpdatedAtUtc`.
- `EventSheetWarningAck : ITenantEntity` -> `event_sheet_warning_acks`:
  - `Id`, `TenantId`, `EventSheetId`, `WarningCode` (64), `WarningFingerprint` (128), `Reason` (500), `AcknowledgedByUserId`, `AcknowledgedByLabel` (150), `AcknowledgedAtUtc`, `IsActive` (bool, default true).
- `EventSheetTemplate` *(NOT `ITenantEntity`; custom query filter `TenantId == null || (CurrentTenantId.HasValue && TenantId == CurrentTenantId.Value)`)* -> `event_sheet_templates`:
  - `Id`, `TenantId` (Guid?, nullable for platform seeds), `IsPlatformSeed` (bool), `Name` (150), `NameLocalizationKey` (120?), `EventType` (32), `DefaultPackageId` (Guid?), `DefaultLayoutNotes` (2000?), `DefaultContactPromptsJson` (jsonb on Npgsql, default `"[]"`), `IsActive` (bool, default true), `CreatedAtUtc`, `UpdatedAtUtc`.
- `EventSheetTemplateItem` *(NOT `ITenantEntity`; custom query filter `TenantId == null || (CurrentTenantId.HasValue && TenantId == CurrentTenantId.Value)`)* -> `event_sheet_template_items`:
  - `Id`, `TenantId` (Guid?), `TemplateId` (FK -> `event_sheet_templates`), `AnchorType` (24), `OffsetMinutes` (int), `DurationMinutes` (int), `Title` (200), `TitleLocalizationKey` (120?), `Category` (32), `DefaultOwnerType` (24), `IsExclusive` (bool), `Visibility` (24, default `Shared`), `SortOrder` (int).

### Reschedule Contract (`PipelineModels.cs`)
- `public sealed record RescheduleReservationRequest(DateOnly NewEventDate, string? Reason = null);`
- Add `Task<PipelineResult<AdminReservationResponse>> RescheduleReservationAsync(Guid reservationId, RescheduleReservationRequest request, CancellationToken cancellationToken = default);` to `IPipelineService`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Event Sheet Data Model, Tenant Isolation, Lifecycle Hooks & Idempotent Backfill

  Scenario: Tenant query filters strictly isolate all 8 ITenantEntity event sheet DbSets and scope templates correctly
    Given Venue A and Venue B each have rows across all 8 event sheet DbSets plus a venue template, and a Platform Seed template exists with TenantId null
    When AppDbContext queries run under Venue A's TenantContext
    Then only Venue A's rows are returned across all 8 ITenantEntity DbSets, and templates return Venue A's template plus the Platform Seed (never Venue B's template)

  Scenario: Confirming a booking auto-creates exactly one event sheet with booking snapshot and active vendor legs
    Given a Venue A reservation with a Confirmed vendor leg and a Declined vendor leg
    When the reservation transitions to DateHeld (via PipelineService or PaymentService webhook)
    Then exactly one EventSheet exists for the reservation with matching EventDate, VenueTimeZoneId, PackageNameSnapshot, BookedGuestCount, and FinalGuestCount
    And one EventSheetVendorEntry is created for the Confirmed leg (and none for the Declined leg)
    And calling EnsureSheetForReservationAsync a second time returns the same sheet without creating duplicates

  Scenario: Idempotent backfill creates sheets for existing confirmed bookings without duplicating existing sheets or touching PendingDeposit/Cancelled bookings
    Given Venue A has one Contracted reservation without a sheet, one DateHeld reservation that already has a sheet, one PendingDeposit reservation, and one Cancelled reservation
    When EventSheetBackfiller.BackfillConfirmedReservationsAsync runs twice
    Then the first run creates 1 sheet and skips the existing, PendingDeposit, and Cancelled bookings
    And the second run creates 0 sheets and total sheet count remains unchanged

  Scenario: Cancelling a booking archives its event sheet read-only and logs the archive reason
    Given a DateHeld reservation with an active Draft EventSheet
    When PipelineService.UpdateReservationStatusAsync sets Status to Cancelled
    Then the EventSheet State becomes Archived with ArchivedAtUtc set and an EventSheetChangeLog entry recorded
    And no sheet row is deleted

  Scenario: Rescheduling a booking moves its existing event sheet date, invalidates active warning acks, and logs old-to-new date
    Given a DateHeld reservation for 2026-10-10 with an EventSheet and an active EventSheetWarningAck
    When PipelineService.RescheduleReservationAsync moves the reservation to 2026-10-17
    Then the same EventSheet (same Id) updates EventDate to 2026-10-17, invalidates the active warning ack, and records an EventSheetChangeLog entry with old and new dates
    And rescheduling to an already-held date fails with 409 Conflict without modifying the sheet

  Scenario: PostgreSQL event sheets DDL statements build cleanly and cover all 10 tables
    Given DatabaseInitializer.NpgsqlEventSheetsSchemaStatements
    When every statement is validated through EF Core IRawSqlCommandBuilder
    Then every statement builds without throwing FormatException and defines all 10 event sheet tables and required unique indexes
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute tests in `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice128EventSheetDataModelAndLifecycleTests.cs` (`qwen2.5-coder:7b`, `8192`)
- [x] **Green**: Implement constants/options, lifecycle models, 10 entities, `AppDbContext`, `DatabaseInitializer`, `EventSheetBackfiller`, `EventSheetLifecycleService`, `MediaUsageScopes.EventSheet`, and lifecycle hooks in `PipelineService`/`PipelineEndpoints`/`PaymentService`/`CustomerPortalService`/`Program.cs`
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-128.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks)
- [x] **Pass-1 Review**: Run local `Review`, `Review2`, `Review3` on `git diff --staged`
- [x] **Pass-2 Audit**: Gemini High architectural & security sign-off (`Risk: High`)
- [ ] **Commit & Index**: Mark `Status: Done`, commit, refresh repo map & semantic index
