# Slice 102: Vendor Availability Calendar Engine & Package Modeler / Checkout Integration (Logic)

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` (new cross-venue `vendor_weekly_availability` & `vendor_availability_overrides` tables, cross-tenant `ReservationVendorLegs` conflict detection with `IgnoreQueryFilters()`, Package Modeler & Checkout availability gating preventing double-booked or blacked-out vendors)
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (`qwen2.5-coder:7b` / Gemini High) -> Stage 5 (`dotnet build -warnaserror` + `dotnet test`) -> Stage 6 (`qwen3:8b` -> Gemini High Pass-2 Security Audit)

---

## 1. Scope & Target Files

### In Scope
1. **Cross-Venue Availability Persistence (`VendorWeeklyAvailability` & `VendorAvailabilityOverride`)**:
   - Both entities are platform-level and keyed by `VendorAccountId` (NOT `ITenantEntity`) so a vendor's schedule and blackout dates apply across **all** venues they serve:
     - `VendorWeeklyAvailability` (`vendor_weekly_availability`): `Id`, `VendorAccountId` (FK -> `vendor_accounts.id` cascade), `DayOfWeek` (`0..6`), `IsAvailable` (default `true`), `StartTime` (optional `"HH:mm"`), `EndTime` (optional `"HH:mm"`), `MaxEventsPerDay` (`1..20`, default `1`), `UpdatedAtUtc`; unique index `(vendor_account_id, day_of_week)`.
     - `VendorAvailabilityOverride` (`vendor_availability_overrides`): `Id`, `VendorAccountId` (FK -> `vendor_accounts.id` cascade), `Date` (`DateOnly`), `Status` (`Available` | `Unavailable` | `Booked`), `MaxEventsOverride` (optional `1..20`), `Note` (max 300), `CreatedAtUtc`, `UpdatedAtUtc`; unique index `(vendor_account_id, date)`.
   - Configure both in `AppDbContext.cs` and add idempotent `NpgsqlVendorAvailabilitySchemaStatements` in `DatabaseInitializer.cs`.
2. **Cross-Venue Availability Engine (`IVendorAvailabilityService`, `VendorAvailabilityService`, `VendorAvailabilityEndpoints`)**:
   - **Vendor Self-Management (`RequireVendorAccount`, Platform Root & Tenant Hosts)**:
     - `GET /api/marketplace/me/availability`: returns normalized 7-day weekly schedule (defaulting unconfigured days to `IsAvailable = true, MaxEventsPerDay = 1`) + date overrides ordered by `Date`.
     - `PUT /api/marketplace/me/availability/weekly`: upserts weekly schedule rules (`DayOfWeek 0..6`, optional `HH:mm` start/end with `StartTime < EndTime`, `MaxEventsPerDay 1..20`).
     - `PUT /api/marketplace/me/availability/overrides`: upserts a specific date override (`Available`, `Unavailable`, or `Booked`, optional `MaxEventsOverride 1..20`, optional `Note <= 300`).
     - `DELETE /api/marketplace/me/availability/overrides/{date}`: removes a date override for the authenticated vendor only (`404` if not found).
     - `GET /api/marketplace/me/availability/calendar?year=YYYY&month=M`: returns day-by-day calendar availability for the requested month (`year 2000..2100`, `month 1..12`), combining weekly rules, date overrides, and active cross-venue bookings (`ReservationVendorLegs` across all tenants with `IgnoreQueryFilters()`).
   - **Cross-Venue Conflict Evaluation (`EvaluateForDateAsync(IReadOnlyCollection<Guid> vendorAccountIds, DateOnly eventDate)`)**:
     - Precedence:
       1. Date override `Unavailable` -> unavailable (`BlackoutDate`).
       2. Date override `Booked` -> unavailable (`ManuallyBlocked`).
       3. Date override `Available` -> overrides closed day-of-week (`effectiveMax = MaxEventsOverride ?? weekly.MaxEventsPerDay ?? 1`).
       4. Weekly rule for `eventDate.DayOfWeek`: if `IsAvailable == false` -> unavailable (`ClosedDayOfWeek`); else `effectiveMax = weekly?.MaxEventsPerDay ?? 1`.
       5. Active cross-venue bookings on `eventDate`: counts distinct non-cancelled reservations across ALL tenants where `VenueVendor.VendorAccountId == id` and (`LegStatus == Confirmed` OR (`LegStatus == PendingVendorConfirmation` AND `HoldExpiresAtUtc > now`)). If `bookedCount >= effectiveMax` -> unavailable (`AlreadyBooked`).
       6. Otherwise -> available (`Available`).
     - Default for vendors with no weekly rows: open every day with `MaxEventsPerDay = 1` (100% backward-compatible with existing venue-managed vendors & tests).
3. **Public Catalog, Package Modeler & Checkout Integration**:
   - `PublicVendorCatalogOfferingDto`: add optional trailing defaults (`IsAvailableForDate = true`, `AvailabilityReason = null`, `AvailabilityMessage = null`).
   - `IVendorCatalogService`: keep `GetPublicCatalogAsync(CancellationToken)` intact and add `GetPublicCatalogForDateAsync(DateOnly? eventDate, CancellationToken)`; `GET /api/vendors/catalog?eventDate=YYYY-MM-DD` populates per-offering availability for the requested date.
   - `PackageModelerService`: inject optional `IVendorAvailabilityService?`; when `SaveModelAsync` includes `EventDate` and `VendorAddOns`, reject unavailable vendors with `409 Conflict`.
   - `PaymentService`: inject optional `IVendorAvailabilityService?`; during `CreateCheckoutSessionAsync` with `VendorAddOns`, reject any vendor unavailable on `EventDate` (blackout, closed day-of-week, or already booked at another venue) with `409 Conflict`.

### Out of Scope
- Blazor UI for Vendor Availability Calendar & Dashboard (Slice 103).
- External iCal / Google Calendar sync for vendors (future enhancement).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorAvailabilityModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorWeeklyAvailability.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorAvailabilityOverride.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorAvailabilityService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorAvailabilityEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice102VendorAvailabilityCalendarTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorCatalogModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorCatalogService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorCatalogEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/PackageModeler/PackageModelerService.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Key Contracts (`ZeroCoolVenue.Shared.UI.Features.Vendors`)
- `VendorAvailabilityOverrideStatuses`: `Available`, `Unavailable`, `Booked`
- `VendorAvailabilityReasons`: `Available`, `ClosedDayOfWeek`, `BlackoutDate`, `ManuallyBlocked`, `AlreadyBooked`
- `IVendorAvailabilityService`:
  - `GetMyScheduleAsync(CancellationToken)`
  - `UpdateMyWeeklyScheduleAsync(UpdateVendorWeeklyAvailabilityRequest, CancellationToken)`
  - `UpsertMyOverrideAsync(UpsertVendorAvailabilityOverrideRequest, CancellationToken)`
  - `DeleteMyOverrideAsync(DateOnly date, CancellationToken)`
  - `GetMyCalendarMonthAsync(int year, int month, CancellationToken)`
  - `EvaluateForDateAsync(IReadOnlyCollection<Guid> vendorAccountIds, DateOnly eventDate, CancellationToken)`

### SQL Schema
```sql
CREATE TABLE IF NOT EXISTS vendor_weekly_availability (
    id uuid NOT NULL PRIMARY KEY,
    vendor_account_id uuid NOT NULL REFERENCES vendor_accounts(id) ON DELETE CASCADE,
    day_of_week integer NOT NULL,
    is_available boolean NOT NULL DEFAULT TRUE,
    start_time character varying(5) NULL,
    end_time character varying(5) NULL,
    max_events_per_day integer NOT NULL DEFAULT 1,
    updated_at_utc timestamp with time zone NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_vendor_weekly_availability_account_dow
    ON vendor_weekly_availability (vendor_account_id, day_of_week);

CREATE TABLE IF NOT EXISTS vendor_availability_overrides (
    id uuid NOT NULL PRIMARY KEY,
    vendor_account_id uuid NOT NULL REFERENCES vendor_accounts(id) ON DELETE CASCADE,
    date date NOT NULL,
    status character varying(20) NOT NULL,
    max_events_override integer NULL,
    note character varying(300) NULL,
    created_at_utc timestamp with time zone NOT NULL,
    updated_at_utc timestamp with time zone NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_vendor_availability_overrides_account_date
    ON vendor_availability_overrides (vendor_account_id, date);
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Vendor Availability Calendar Engine & Cross-Venue Conflict Protection

  Scenario: Vendor configures weekly schedule and blackout override dates and views their calendar month
    Given a self-registered marketplace vendor on the platform root
    When the vendor disables Mondays via "PUT /api/marketplace/me/availability/weekly"
    And blacks out a Saturday via "PUT /api/marketplace/me/availability/overrides" with Status = Unavailable
    And opens a specific Monday via "PUT /api/marketplace/me/availability/overrides" with Status = Available
    Then "GET /api/marketplace/me/availability/calendar" marks regular Mondays ClosedDayOfWeek, the blacked-out Saturday BlackoutDate, and the overridden Monday Available

  Scenario: Public vendor catalog reflects date-specific vendor availability
    Given an approved storefront-visible vendor at Oasis Grand Hall has blacked out 2027-06-12
    When a customer calls "GET /api/vendors/catalog?eventDate=2027-06-12"
    Then the vendor's offering is returned with IsAvailableForDate = false and AvailabilityReason = BlackoutDate
    And calling "GET /api/vendors/catalog?eventDate=2027-06-19" returns IsAvailableForDate = true

  Scenario: Cross-venue confirmed booking prevents double-booking the same vendor at a second venue
    Given a marketplace vendor with MaxEventsPerDay = 1 is approved at both Oasis Grand Hall and Grandview Ballroom
    And the vendor has a Confirmed reservation leg at Grandview Ballroom on 2027-07-10
    When a customer at Oasis Grand Hall checks "GET /api/vendors/catalog?eventDate=2027-07-10"
    Then the vendor's offering shows IsAvailableForDate = false with AvailabilityReason = AlreadyBooked
    And attempting checkout at Oasis Grand Hall with that vendor on 2027-07-10 returns 409 Conflict
    And when the vendor raises MaxEventsPerDay to 2 for Saturdays, checkout on 2027-07-10 succeeds

  Scenario: Package Modeler rejects saving a model with an unavailable vendor on the chosen event date
    Given a logged-in customer at Oasis Grand Hall selects a vendor offering whose vendor is closed on Mondays
    When the customer calls "POST /api/portal/package-models" for a Monday event date with that offering
    Then the server rejects the request with 409 Conflict
    And saving the same model for an available Saturday succeeds with 201 Created

  Scenario: Validation and vendor isolation protect availability endpoints
    Given Vendor A and Vendor B are registered marketplace vendors
    When Vendor A submits invalid hours (StartTime >= EndTime) or MaxEventsPerDay = 0
    Then the server returns 400 Bad Request
    And Vendor B cannot delete Vendor A's blackout override ("DELETE /api/marketplace/me/availability/overrides/{date}" returns 404)
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 102 technical mini-spec written (`Type: Logic`, `Risk: High`)
- [x] **Stage 3 (Red)**: Generate failing xUnit integration tests via local Ollama (`qwen2.5-coder:7b`, `8192`)
- [x] **Stage 4 (Green)**: Implement availability schema, `VendorAvailabilityService`, `VendorAvailabilityEndpoints`, and catalog/modeler/checkout integration
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -warnaserror` + full `dotnet test` (577/577) green
- [x] **Stage 6 (Review)**: Pass-1 local diff review (`qwen3:8b`, `16384`) + Pass-2 Gemini High security/privacy audit (removed vendor private blackout `Note` from public catalog/checkout `AvailabilityMessage`, bounded weekly payload size `<= 7`, validated override year `2000..2100`, handled concurrent override upsert `DbUpdateException` -> `409 Conflict`, excluded unpaid `PendingDeposit` holds from blocking other venues)
- [x] **Post-Commit**: Commit slice and run `.\.ai\update-repo-map.ps1`
