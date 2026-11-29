# Slice 09: Private Tour Slot Engine & Atomic Booking

- **Status**: `Done`
- **Risk**: `High` *(Adds `Lead` and `TourBooking` `ITenantEntity` tables with unique filtered index on `(tenant_id, tour_start_utc) WHERE status = 'Confirmed'`, transactional atomic booking with `409 Conflict` race protection, IANA timezone + DST slot evaluation, `ITourBookingService` contract, public `/api/tours/*` & admin `/api/admin/tours/*` endpoints, and `/book-a-tour` + `/admin/tours` pages -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Implementation & Verification) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Add `Lead` (`leads`) and `TourBooking` (`tour_bookings`) `ITenantEntity` entities and EF Core mappings in `AppDbContext` with automatic global `TenantId` query filters and a unique filtered index `ux_tour_bookings_tenant_start_confirmed` on `(tenant_id, tour_start_utc) WHERE status = 'Confirmed'`.
- Implement deterministic `ITourSlotEngine` / `TourSlotEngine`:
  - Evaluates per-tenant `TenantBookingRules` (`AllowedDaysOfWeek`, `StartHourLocal`, `EndHourLocal`, `SlotDurationMinutes`, `MinLeadHours`) in the tenant's IANA timezone (`Tenant.TimeZoneId`, e.g., `America/Chicago`) using injected `TimeProvider`.
  - Handles closed days (e.g., Sundays for Oasis Grand Hall), DST spring-forward invalid times (skips invalid local times), and enforces `MinLeadHours` (e.g., 48-hour minimum advance notice).
  - Generates slot start times from `StartHourLocal:00` through `EndHourLocal:00` inclusive stepping by `SlotDurationMinutes` (Oasis Grand Hall: 11:00 AM–7:00 PM hourly, 60-minute slots) and marks slots overlapping already-confirmed `TourBookings` as unavailable.
- Implement `ITourBookingService` / `TourBookingService` scoped strictly to `_tenantContext.TenantId`:
  - `GetAvailableSlotsAsync(DateOnly date, CancellationToken)`: returns `TourDaySlotsResponse` with availability status for each slot on `date` (`AsNoTracking()`).
  - `BookTourAsync(BookTourRequest request, CancellationToken)`: validates guest contact fields, verifies slot compliance against tenant booking rules and `MinLeadHours` inside an explicit database transaction, checks for an existing `Confirmed` booking on `(TenantId, TourStartUtc)`, inserts `Lead` (`Source = "TourBooking"`, `Status = "TourScheduled"`) and `TourBooking` (`Status = "Confirmed"`), links `CustomerUserId` if an authenticated `VenueCustomer` of the current tenant is signed in, catches unique constraint `DbUpdateException` (PostgreSQL `23505` / SQLite `19`) to return `409 Conflict` atomically, and dispatches Email (+ optional E.164 SMS) confirmation via `INotificationService` (`NotificationTemplates.TourConfirmation`) post-commit without rolling back on notification failure.
  - `GetAdminToursAsync(string? status, CancellationToken)`: returns tenant-scoped tour bookings ordered by `TourStartUtc` (`AsNoTracking()`).
  - `CancelTourAsync(Guid bookingId, CancellationToken)`: transitions a `Confirmed` tour to `Cancelled` (returning `404` if missing or `409` if already cancelled/completed), immediately freeing the slot for re-booking.
- Expose `TourEndpoints`:
  - Public (`AllowAnonymous`): `GET /api/tours/slots?date=YYYY-MM-DD`, `POST /api/tours/book` (`201 Created` / `400` / `404` / `409`).
  - Admin (`AppPolicies.RequireVenueAdmin`): `GET /api/admin/tours?status=...`, `POST /api/admin/tours/{id:guid}/cancel`.
- Build Shared UI pages (pure CSS Grid/Flexbox, mobile-first, `min-height: 44px` touch targets, `I*Service` injection only):
  - `BookTour.razor` & `BookTour.razor.css` (`/book-a-tour`) with `StorefrontSeoHead`, date selector, available slot picker, guest booking form, confirmation panel, and conflict/validation banners.
  - `VenueAdminTours.razor` & `VenueAdminTours.razor.css` (`/admin/tours`, `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`) listing upcoming/recent tour bookings with status badges and cancel action.

### Out of Scope
- External calendar busy-slot sync / Google Calendar & Microsoft Graph event creation (Slice 10).
- Event date availability checker, standalone lead inquiries, and CRM lead pipeline (Slice 11).
- Customer self-service tour rescheduling/cancellation in `/portal` (Slice 13).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Tours/TourModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor` & `BookTour.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Tours/VenueAdminTours.razor` & `VenueAdminTours.razor.css`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Lead.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/TourBooking.cs`
  - `src/ZeroCoolVenue.Web/Features/Tours/TourSlotEngine.cs`
  - `src/ZeroCoolVenue.Web/Features/Tours/TourBookingService.cs`
  - `src/ZeroCoolVenue.Web/Features/Tours/TourEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Tours/TourSlotEngineTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Tours/TourEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Tours/BookTourUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs` *(add `DbSet<Lead> Leads`, `DbSet<TourBooking> TourBookings`, entity configs, and unique filtered index)*
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Tours`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `ITourSlotEngine`, `ITourBookingService`, call `app.MapTourEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- Built-in .NET 10 + existing EF Core 10 / Npgsql / SQLite / ASP.NET Core packages (no new NuGet packages).
- Namespaces: `Microsoft.EntityFrameworkCore`, `Npgsql`, `Microsoft.Data.Sqlite`, `System.ComponentModel.DataAnnotations`, `System.Globalization`, `System.Net.Mail`, `System.Text.Json`, `System.Text.RegularExpressions`.

### Shared UI Contracts (`ZeroCoolVenue.Shared.UI.Features.Tours`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Tours;

public static class TourBookingStatuses
{
    public const string Confirmed = "Confirmed";
    public const string Cancelled = "Cancelled";
    public const string Completed = "Completed";
    public const string NoShow = "NoShow";
}

public static class LeadSources
{
    public const string TourBooking = "TourBooking";
    public const string Inquiry = "Inquiry";
    public const string CustomerRegistration = "CustomerRegistration";
}

public static class LeadStatuses
{
    public const string New = "New";
    public const string TourScheduled = "TourScheduled";
    public const string ProposalSent = "ProposalSent";
    public const string Booked = "Booked";
    public const string Closed = "Closed";
}

public sealed record TourSlotResponse(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string LocalStartLabel,
    string LocalEndLabel,
    bool IsAvailable,
    string? UnavailableReason = null);

public sealed record TourDaySlotsResponse(
    DateOnly Date,
    string TimeZoneId,
    int SlotDurationMinutes,
    int MinLeadHours,
    bool IsClosedDay,
    IReadOnlyList<TourSlotResponse> Slots);

public sealed record BookTourRequest(
    DateTimeOffset TourStartUtc,
    string FullName,
    string Email,
    string? Phone,
    string? EventType,
    DateOnly? PreferredEventDate,
    string? GuestCountRange,
    string? Notes);

public sealed record TourBookingResponse(
    Guid BookingId,
    Guid LeadId,
    DateTimeOffset TourStartUtc,
    DateTimeOffset TourEndUtc,
    string LocalTourLabel,
    string TimeZoneId,
    string Status,
    string FullName,
    string Email,
    string? Phone,
    bool EmailConfirmationSent,
    bool SmsConfirmationSent,
    DateTimeOffset CreatedAtUtc);

public sealed record AdminTourBookingResponse(
    Guid BookingId,
    Guid LeadId,
    Guid? CustomerUserId,
    DateTimeOffset TourStartUtc,
    DateTimeOffset TourEndUtc,
    string LocalTourLabel,
    string Status,
    string FullName,
    string Email,
    string? Phone,
    string? EventType,
    DateOnly? PreferredEventDate,
    string? GuestCountRange,
    string? Notes,
    DateTimeOffset CreatedAtUtc);

public sealed record TourResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static TourResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static TourResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static TourResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static TourResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record TourResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ITourBookingService
{
    Task<TourResult<TourDaySlotsResponse>> GetAvailableSlotsAsync(DateOnly date, CancellationToken cancellationToken = default);
    Task<TourResult<TourBookingResponse>> BookTourAsync(BookTourRequest request, CancellationToken cancellationToken = default);
    Task<TourResult<IReadOnlyList<AdminTourBookingResponse>>> GetAdminToursAsync(string? status = null, CancellationToken cancellationToken = default);
    Task<TourResult<AdminTourBookingResponse>> CancelTourAsync(Guid bookingId, CancellationToken cancellationToken = default);
}
```

### Slot Engine Contract (`ZeroCoolVenue.Web.Features.Tours`)
```csharp
namespace ZeroCoolVenue.Web.Features.Tours;

public interface ITourSlotEngine
{
    TourDaySlotsResponse GenerateDaySlots(
        DateOnly date,
        string timeZoneId,
        TenantBookingRules rules,
        DateTimeOffset utcNow,
        IReadOnlySet<DateTimeOffset> confirmedStartTimesUtc);

    bool IsValidSlotStart(
        DateTimeOffset candidateStartUtc,
        string timeZoneId,
        TenantBookingRules rules,
        DateTimeOffset utcNow,
        out DateTimeOffset slotEndUtc,
        out string? validationError);

    string FormatLocalTourLabel(DateTimeOffset startUtc, DateTimeOffset endUtc, string timeZoneId);
}
```

### SQL Schema & Validation Rules
```sql
CREATE TABLE leads (
    id                   uuid PRIMARY KEY,
    tenant_id            uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    customer_user_id     uuid NULL REFERENCES users(id) ON DELETE SET NULL,
    full_name            varchar(150) NOT NULL,
    email                varchar(254) NOT NULL,
    phone                varchar(40)  NULL,
    event_type           varchar(80)  NULL,
    preferred_event_date date         NULL,
    guest_count_range    varchar(60)  NULL,
    notes                varchar(2000) NULL,
    source               varchar(40)  NOT NULL,
    status               varchar(40)  NOT NULL,
    created_at_utc       timestamptz  NOT NULL
);
CREATE INDEX ix_leads_tenant_created ON leads (tenant_id, created_at_utc DESC);

CREATE TABLE tour_bookings (
    id                         uuid PRIMARY KEY,
    tenant_id                  uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    lead_id                    uuid NOT NULL REFERENCES leads(id) ON DELETE CASCADE,
    customer_user_id           uuid NULL REFERENCES users(id) ON DELETE SET NULL,
    tour_start_utc             timestamptz NOT NULL,
    tour_end_utc               timestamptz NOT NULL,
    status                     varchar(20) NOT NULL,
    external_calendar_event_id varchar(200) NULL,
    created_at_utc             timestamptz NOT NULL
);
CREATE UNIQUE INDEX ux_tour_bookings_tenant_start_confirmed
    ON tour_bookings (tenant_id, tour_start_utc)
    WHERE status = 'Confirmed';
CREATE INDEX ix_tour_bookings_tenant_start ON tour_bookings (tenant_id, tour_start_utc);
```
- **Validation**:
  - `FullName`: required, trimmed, 2–150 chars.
  - `Email`: required, trimmed, valid `MailAddress.TryCreate` (max 254 chars, no CR/LF).
  - `Phone`: optional, max 40 chars; if valid E.164 (`^\+[1-9]\d{7,14}$`), also dispatches SMS confirmation.
  - `TourStartUtc`: normalized to UTC (`ToUniversalTime()`), must match a valid slot generated by `TenantBookingRules` in `Tenant.TimeZoneId`, on an allowed day of week, and `>= utcNow.AddHours(rules.MinLeadHours)`.
  - Unique constraint conflict on `(TenantId, TourStartUtc) WHERE status = 'Confirmed'` always maps to `409 Conflict`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Private Tour Slot Engine and Atomic Booking

  Scenario: Oasis Grand Hall slot generation respects timezone, allowed days, operating hours, and 48-hour lead time
    Given Oasis Grand Hall configured with TimeZoneId "America/Chicago", Mon-Sat (1..6), 11:00-19:00, 60-minute slots, and 48-hour minimum lead time
    When slots are requested for a Sunday, a weekday within 48 hours, and a weekday more than 48 hours ahead
    Then Sunday returns IsClosedDay = true with 0 slots
    And slots earlier than now + 48 hours are marked IsAvailable = false with UnavailableReason "NoticeRequired"
    And the weekday beyond 48 hours returns 9 available hourly slots from 11:00 AM to 7:00 PM local time

  Scenario: Atomic tour booking creates Lead and Confirmed TourBooking and sends TourConfirmation notifications
    Given an active tenant "Oasis Grand Hall" with Stub Email/SMS providers and an open valid slot beyond 48 hours
    When an anonymous visitor sends POST "/api/tours/book" with valid FullName, Email, E.164 Phone, and TourStartUtc
    Then the response is 201 Created with Status = "Confirmed", EmailConfirmationSent = true, and SmsConfirmationSent = true
    And the slot is subsequently marked IsAvailable = false in GET "/api/tours/slots"
    And a TourConfirmation delivery log is recorded for Oasis Grand Hall

  Scenario: Double-booking the same slot returns 409 Conflict (including concurrent race requests)
    Given an open valid tour slot for Oasis Grand Hall
    When two booking requests target the exact same TourStartUtc (sequentially or concurrently)
    Then exactly one request succeeds with 201 Created
    And the second request returns 409 Conflict without creating a duplicate Confirmed TourBooking

  Scenario: Cancelling a confirmed tour frees the slot for re-booking and enforces tenant & role isolation
    Given a Confirmed tour booking on Oasis Grand Hall and a VenueAdmin of Grandview Manor
    When the Grandview Manor VenueAdmin calls GET "/api/admin/tours" on host "oasisgrandhall.com"
    Then the response is 403 Forbidden
    When the Oasis Grand Hall VenueAdmin calls POST "/api/admin/tours/{id}/cancel"
    Then the booking transitions to Status = "Cancelled"
    And the same TourStartUtc can be booked again with 201 Created

  Scenario: Booking on a closed day, outside hours, within MinLeadHours, or with invalid email returns 400 Bad Request
    Given an active tenant "Oasis Grand Hall"
    When a visitor posts to "/api/tours/book" for a Sunday, a slot within 48 hours, an off-hour time, or an invalid email
    Then each request returns 400 Bad Request and creates no Lead or TourBooking

  Scenario: BookTour and VenueAdminTours render slots, booking confirmation, and admin bookings via ITourBookingService
    Given ITourBookingService returns available slots for BookTour and 1 confirmed booking for VenueAdminTours
    When BookTour and VenueAdminTours are rendered in bUnit
    Then BookTour renders the available slot time options and booking form
    And VenueAdminTours renders the guest name, local tour time, Confirmed badge, and Cancel button
```

---

## 4. Implementation Subtasks

- [x] **Red**: Create unit (`TourSlotEngineTests`), integration/concurrency (`TourEndpointsTests`), and bUnit (`BookTourUiTests`) tests covering all 6 Gherkin scenarios
- [x] **Green**: Implement `Lead`, `TourBooking`, `AppDbContext` mappings + unique filtered index, `TourModels`, `TourSlotEngine`, `TourBookingService`, `TourEndpoints`, `BookTour.razor`, `VenueAdminTours.razor`, `_Imports.razor`, and `Program.cs` wiring
- [x] **Verify**: Pass `dotnet build -warnaserror` (0 warnings/0 errors) and `dotnet test` (72/72 passing)
- [x] **Pass-1 / Pass-2 Audit**: Reviewed against C# standards, concurrency safety, and tenant isolation — **PASS**
- [x] **Post-Commit**: Marked Slice 09 `Done` and refreshed `.ai/repo-map.md`
