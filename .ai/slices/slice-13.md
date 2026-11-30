# Slice 13: VenueCustomer Self-Service Portal (`/portal`)

- **Status**: `Done`
- **Risk**: `High` *(Adds authenticated customer self-service APIs `/api/portal/*`, strict per-user `CustomerUserId` ownership enforcement across Leads, TourBookings, EventReservations, and Payments, notice-window cancellation checks, contract-lock guards on reservation option edits, checkout initiation, and `/portal` Razor UI -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Implementation & Verification) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Define `ICustomerPortalService` and customer portal DTOs in `src/ZeroCoolVenue.Shared.UI/Features/Portal/CustomerPortalModels.cs`.
- Implement `CustomerPortalService` scoped strictly to `_tenantContext.TenantId` AND `_currentUserService.UserId` (`AppRoles.VenueCustomer`):
  - `GetOverviewAsync(CancellationToken)`: returns customer's own leads/requests, tour bookings (with `CanCancel` evaluated against tenant `MinLeadHours`), event reservations (with `CanEditOptions` locked for `Contracted`/`Cancelled` and `RemainingBalanceCents`), payment history/receipts, plus active tenant spaces/packages for option selection (`AsNoTracking()`).
  - `UpdateRequestAsync(Guid leadId, UpdateCustomerRequestInput, CancellationToken)`: updates `EventType`, `PreferredEventDate`, `GuestCountRange`, and `Notes` strictly on a `Lead` owned by `currentUserId`.
  - `CancelTourAsync(Guid bookingId, CancellationToken)`: enforces ownership, `Status == Confirmed`, and `TourStartUtc >= nowUtc.AddHours(rules.MinLeadHours)` (`400 Bad Request` inside notice window), transitions to `Cancelled`, and removes synced external calendar event via `ICalendarSyncService`.
  - `UpdateReservationOptionsAsync(Guid reservationId, UpdateReservationOptionsRequest, CancellationToken)`: enforces ownership and lock rule (`409 Conflict` when `Contracted` or `Cancelled`), validates selected `VenueSpace` IDs and `EventPackage` ID belong to the current tenant, and updates `SelectedSpaceIdsJson`, `PackageId`, `PackageName`, `SelectedOptionsJson`, and `TotalContractCents`.
  - `InitiateReservationPaymentAsync(Guid reservationId, CustomerInitiatePaymentRequest, CancellationToken)`: verifies ownership and delegates to `IPaymentService.CreateCheckoutSessionAsync` for `Deposit` or `Balance`.
- Expose `CustomerPortalEndpoints` (`/api/portal`, `AppPolicies.RequireVenueCustomer`):
  - `GET /api/portal/overview`
  - `PUT /api/portal/requests/{id:guid}`
  - `POST /api/portal/tours/{id:guid}/cancel`
  - `PUT /api/portal/reservations/{id:guid}/options`
  - `POST /api/portal/reservations/{id:guid}/pay`
- Build Shared UI page `CustomerPortal.razor` & `CustomerPortal.razor.css` (`/portal`, `[Authorize(Policy = AppPolicies.RequireVenueCustomer)]`, pure CSS Grid/Flexbox, mobile-first, `min-height: 44px`, `ICustomerPortalService` injection only).

### Out of Scope
- Digital contracts / e-signatures and recurring payment plans (post-v1).
- Linking historical anonymous inquiries to a newly registered account by email (handled via explicit customer registration or future account-claim flow).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Portal/CustomerPortalModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Portal/CustomerPortal.razor` & `CustomerPortal.razor.css`
  - `src/ZeroCoolVenue.Web/Features/Portal/CustomerPortalService.cs`
  - `src/ZeroCoolVenue.Web/Features/Portal/CustomerPortalEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Portal/CustomerPortalEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Portal/CustomerPortalUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Portal`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `ICustomerPortalService`, call `app.MapCustomerPortalEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: VenueCustomer Self-Service Portal

  Scenario: VenueCustomer sees only their own requests, tours, reservations, and payments on their tenant
    Given Customer A and Customer B both registered on Oasis Grand Hall with their own inquiries, tours, and reservations
    When Customer A calls GET "/api/portal/overview"
    Then the response contains only Customer A's records and excludes Customer B's records
    When Customer A attempts to update Customer B's request or reservation by ID
    Then the response is 404 Not Found and Customer B's records remain unchanged

  Scenario: VenueCustomer updates own venue request details
    Given Customer A owns a Lead on Oasis Grand Hall
    When Customer A sends PUT "/api/portal/requests/{leadId}" with updated EventType, GuestCountRange, and Notes
    Then the response is 200 OK with the updated fields persisted

  Scenario: VenueCustomer cancels own tour outside MinLeadHours but is blocked inside MinLeadHours
    Given Customer A has a Confirmed tour 72 hours away and another Confirmed tour 12 hours away (Oasis MinLeadHours = 48)
    When Customer A posts to "/api/portal/tours/{nearTourId}/cancel"
    Then the response is 400 Bad Request
    When Customer A posts to "/api/portal/tours/{farTourId}/cancel"
    Then the response is 200 OK with Status = "Cancelled"

  Scenario: VenueCustomer updates reservation package/options when DateHeld, initiates balance payment, and is blocked when Contracted
    Given Customer A has a DateHeld reservation on Oasis Grand Hall
    When Customer A sends PUT "/api/portal/reservations/{id}/options" selecting a valid Oasis EventPackage and VenueSpace
    Then the reservation updates PackageId, PackageName, SelectedSpaceIds, and TotalContractCents
    When Customer A sends POST "/api/portal/reservations/{id}/pay" for PaymentType = "Balance" with AcceptedNonRefundableTerms = true
    Then a 201 Created checkout session is returned for the remaining balance
    When the reservation is marked Contracted and Customer A attempts to edit options again
    Then the response is 409 Conflict

  Scenario: Anonymous, VenueAdmin, and cross-tenant VenueCustomer callers are blocked from /api/portal
    Given an anonymous client, an Oasis VenueAdmin, and a Grandview Manor VenueCustomer
    When each calls GET "/api/portal/overview" on host "oasisgrandhall.com"
    Then the anonymous client receives 401 Unauthorized and both the VenueAdmin and Grandview Manor VenueCustomer receive 403 Forbidden

  Scenario: CustomerPortal renders requests, tours, reservations, and payments via ICustomerPortalService
    Given ICustomerPortalService returns an overview with 1 request, 1 tour, 1 reservation, and 1 payment
    When CustomerPortal is rendered in bUnit
    Then it renders the customer's request, tour, reservation with remaining balance, and payment receipt row
```

---

## 4. Implementation Subtasks

- [x] **Contracts & Service**: Implement `CustomerPortalModels` and `CustomerPortalService` with strict `CustomerUserId` + `TenantId` ownership guards
- [x] **Endpoints & Wiring**: Implement `CustomerPortalEndpoints` and register in `Program.cs`
- [x] **UI**: Build `CustomerPortal.razor` & `CustomerPortal.razor.css` and update `_Imports.razor`
- [x] **Tests**: Add `CustomerPortalEndpointsTests` and `CustomerPortalUiTests` covering all 6 Gherkin scenarios
- [x] **Verify & Audit**: Pass `dotnet build -warnaserror` (0 warnings/0 errors), `dotnet test` (96/96 passing), Stage 6 audit (**PASS**), mark Slice 13 `Done`, and refresh `.ai/repo-map.md`
