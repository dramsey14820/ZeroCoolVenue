# Slice 11: Event Date Availability Checker, Inquiries & Venue Admin Pipeline

- **Status**: `Done`
- **Risk**: `High` *(Adds `EventReservation` `ITenantEntity` table with unique filtered index on `(tenant_id, event_date) WHERE status IN ('DateHeld', 'Contracted')`, public `/api/availability` & `/api/inquiries` endpoints, `IPipelineService` contract, `/api/admin/pipeline/*` RBAC endpoints, and `/availability` + `/admin/pipeline` UI pages -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Implementation & Verification) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Add `EventReservation` (`event_reservations`) `ITenantEntity` entity and EF Core mapping in `AppDbContext` with automatic global `TenantId` query filter, `jsonb` columns on PostgreSQL for `selected_space_ids_json` and `selected_options_json`, and unique filtered index `ux_event_reservations_tenant_date_held` on `(tenant_id, event_date) WHERE status IN ('DateHeld', 'Contracted')`.
- Implement `IPipelineService` / `PipelineService` scoped strictly to `_tenantContext.TenantId`:
  - `CheckDateAvailabilityAsync(DateOnly date, CancellationToken)`: checks past-date rule in tenant timezone, `EventReservations` (`DateHeld` or `Contracted`), and external calendar busy events (`ICalendarSyncService.GetBusySlotsAsync`). When unavailable, returns up to 6 `NearbyAvailableDates` within +/- 14 days (skipping past dates, held/contracted reservations, and external busy dates).
  - `SubmitInquiryAsync(SubmitInquiryRequest request, CancellationToken)`: validates guest contact fields, creates a tenant-scoped `Lead` (`Source = "Inquiry"`, `Status = "New"`), links `CustomerUserId` if an authenticated `VenueCustomer` of the same tenant is signed in, and returns `201 Created`.
  - `GetLeadsAsync(string? status, CancellationToken)` & `UpdateLeadStatusAsync(Guid leadId, UpdateLeadStatusRequest request, CancellationToken)`: tenant-scoped lead pipeline management with strict status allowlist validation (`New`, `TourScheduled`, `ProposalSent`, `Booked`, `Closed`).
  - `GetReservationsAsync(string? status, CancellationToken)`, `CreateReservationAsync(CreateReservationRequest request, CancellationToken)`, and `UpdateReservationStatusAsync(Guid reservationId, UpdateReservationStatusRequest request, CancellationToken)`: tenant-scoped event reservation management enforcing unique held/contracted dates (`409 Conflict` on double-hold), calculating `BalanceDueDate = EventDate.AddDays(-BalanceDueDaysBeforeEvent)` from `Tenant.PaymentRulesJson`, and advancing `Lead.Status = "Booked"` when held/contracted.
- Expose `PipelineEndpoints`:
  - Public (`AllowAnonymous`): `GET /api/availability?date=YYYY-MM-DD`, `POST /api/inquiries` (`201 Created` / `400` / `404`).
  - Admin (`AppPolicies.RequireVenueAdmin`): `GET /api/admin/pipeline/leads`, `PUT /api/admin/pipeline/leads/{id:guid}/status`, `GET /api/admin/pipeline/reservations`, `POST /api/admin/pipeline/reservations`, `PUT /api/admin/pipeline/reservations/{id:guid}/status`.
- Build Shared UI pages (pure CSS Grid/Flexbox, mobile-first, `min-height: 44px`, `I*Service` injection only):
  - `Availability.razor` & `Availability.razor.css` (`/availability`) with `StorefrontSeoHead`, date checker, availability status card, nearby available date links, Book a Tour / Hold Date CTAs, and inline venue inquiry form.
  - `VenueAdminPipeline.razor` & `VenueAdminPipeline.razor.css` (`/admin/pipeline`, `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`) displaying leads with status transition controls and event reservations.
  - Add `/availability` link to `MainLayout.razor` primary navigation.

### Out of Scope
- Stripe checkout session creation and webhook payment processing (Slice 12).
- Customer self-service portal `/portal` for viewing/updating own requests and reservations (Slice 13).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/PipelineModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/Availability.razor` & `Availability.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/VenueAdminPipeline.razor` & `VenueAdminPipeline.razor.css`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventReservation.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineService.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs` *(add `DbSet<EventReservation> EventReservations` and mapping + unique filtered index)*
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Pipeline`)*
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor` *(add `/availability` link)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `IPipelineService`, call `app.MapPipelineEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Shared UI Contracts (`ZeroCoolVenue.Shared.UI.Features.Pipeline`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Pipeline;

public static class ReservationStatuses
{
    public const string PendingDeposit = "PendingDeposit";
    public const string DateHeld = "DateHeld";
    public const string Contracted = "Contracted";
    public const string Cancelled = "Cancelled";
}

public static class DateUnavailableReasons
{
    public const string PastDate = "PastDate";
    public const string Reserved = "Reserved";
    public const string ExternalCalendarBusy = "ExternalCalendarBusy";
}
```
*(Full DTOs and `IPipelineService` defined in `PipelineModels.cs`.)*

### SQL Schema
```sql
CREATE TABLE event_reservations (
    id                         uuid PRIMARY KEY,
    tenant_id                  uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    lead_id                    uuid NOT NULL REFERENCES leads(id) ON DELETE CASCADE,
    customer_user_id           uuid NULL REFERENCES users(id) ON DELETE SET NULL,
    event_date                 date NOT NULL,
    selected_space_ids_json    jsonb NOT NULL,
    package_id                 uuid NULL REFERENCES event_packages(id) ON DELETE SET NULL,
    package_name               varchar(150) NOT NULL,
    selected_options_json      jsonb NOT NULL,
    status                     varchar(20) NOT NULL,
    total_contract_cents       int NOT NULL DEFAULT 0,
    deposit_paid_cents         int NOT NULL DEFAULT 0,
    balance_due_date           date NULL,
    external_calendar_event_id varchar(200) NULL,
    created_at_utc             timestamptz NOT NULL
);
CREATE UNIQUE INDEX ux_event_reservations_tenant_date_held
    ON event_reservations (tenant_id, event_date)
    WHERE status IN ('DateHeld', 'Contracted');
CREATE INDEX ix_event_reservations_tenant_date ON event_reservations (tenant_id, event_date);
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Event Date Availability Checker, Inquiries, and Venue Admin Pipeline

  Scenario: Available event date returns IsAvailable = true, while DateHeld or external busy date returns IsAvailable = false with nearby alternatives
    Given an active tenant "Oasis Grand Hall" with a DateHeld reservation on 2027-06-19 and an external calendar busy block on 2027-06-20
    When GET "/api/availability?date=2027-06-18" is called
    Then IsAvailable is true
    When GET "/api/availability?date=2027-06-19" is called
    Then IsAvailable is false with UnavailableReason = "Reserved"
    And NearbyAvailableDates is non-empty and excludes 2027-06-19 and 2027-06-20
    When GET "/api/availability?date=2027-06-20" is called
    Then IsAvailable is false with UnavailableReason = "ExternalCalendarBusy"

  Scenario: Submitting a public venue inquiry creates a tenant-scoped Lead with Source = "Inquiry" and Status = "New"
    Given an active tenant "Oasis Grand Hall"
    When an anonymous visitor sends POST "/api/inquiries" with valid FullName, Email, EventType, and PreferredEventDate
    Then the response is 201 Created with Source = "Inquiry" and Status = "New"
    And the lead appears in GET "/api/admin/pipeline/leads" for Oasis Grand Hall but not for Grandview Manor

  Scenario: VenueAdmin creates a DateHeld reservation with calculated BalanceDueDate and double-holding the same date returns 409 Conflict
    Given a Lead on Oasis Grand Hall (BalanceDueDaysBeforeEvent = 30) and an authenticated VenueAdmin
    When the VenueAdmin posts to "/api/admin/pipeline/reservations" for 2027-07-10 with Status = "DateHeld"
    Then the response is 201 Created with BalanceDueDate = 2027-06-10 and the Lead status transitions to "Booked"
    When the VenueAdmin attempts to create a second DateHeld reservation on 2027-07-10
    Then the response is 409 Conflict

  Scenario: VenueAdmin updates Lead status and invalid status transitions return 400 Bad Request
    Given an existing Lead on Oasis Grand Hall
    When the VenueAdmin sends PUT "/api/admin/pipeline/leads/{id}/status" with Status = "ProposalSent"
    Then the response is 200 OK with Status = "ProposalSent"
    When the VenueAdmin sends an unsupported Status "UnknownStatus"
    Then the response is 400 Bad Request

  Scenario: Anonymous and cross-tenant VenueAdmin callers are blocked from /api/admin/pipeline
    Given an anonymous client and a VenueAdmin of Grandview Manor
    When each calls GET "/api/admin/pipeline/leads" on host "oasisgrandhall.com"
    Then the anonymous client receives 401 Unauthorized and the Grandview Manor VenueAdmin receives 403 Forbidden

  Scenario: Availability and VenueAdminPipeline render availability, nearby dates, inquiry form, leads, and reservations via IPipelineService
    Given mocked IPipelineService responses
    When Availability and VenueAdminPipeline are rendered in bUnit
    Then Availability displays unavailable status, nearby available date links, and the inquiry form
    And VenueAdminPipeline displays leads, status badges, and event reservations
```

---

## 4. Implementation Subtasks

- [x] **Schema**: Add `EventReservation` entity and `AppDbContext` mapping with unique filtered index
- [x] **Service & APIs**: Implement `PipelineModels`, `PipelineService`, `PipelineEndpoints`, and `Program.cs` wiring
- [x] **UI**: Build `Availability.razor`, `VenueAdminPipeline.razor`, and update `MainLayout.razor` & `_Imports.razor`
- [x] **Tests**: Add `PipelineEndpointsTests` and `PipelineUiTests` covering all 6 Gherkin scenarios
- [x] **Verify & Audit**: Pass `dotnet build -warnaserror` (0 warnings/0 errors), `dotnet test` (86/86 passing), Stage 6 audit (**PASS**), mark Slice 11 `Done`, and refresh `.ai/repo-map.md`
