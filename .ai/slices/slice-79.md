# Slice 79: Request-to-Book, 48h Hold Expiry & Partial-Failure Refunds (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds Stripe refund execution `POST /v1/refunds`, atomic idempotent vendor accept/decline via portal & signed email link, 48h expiry background worker, partial-failure full & tiered refunds, settlement ledger entries, substitute vendor flow, and non-compliant flagging)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Provider Refund Support (`PaymentContracts.cs`, `StripePaymentProvider.cs`, `StubPaymentProvider.cs`)**:
  - Add `ProviderRefundRequest`, `ProviderRefundResult`, and `IPaymentProvider.CreateRefundAsync`.
  - `StripePaymentProvider`: calls `POST refunds` with `payment_intent`, `amount`, `Idempotency-Key`, and optional `Stripe-Account`.
  - `StubPaymentProvider`: returns deterministic stub refund result.
- **Request-to-Book Notifications (`NotificationModels.cs`, `NotificationService.cs`, `NotificationTemplateRenderer.cs`)**:
  - Add `VendorBookingRequest`, `VendorLegAccepted`, `VendorLegDeclined`, and `VendorLegExpired` templates.
- **Request-to-Book, Expiry & Partial-Failure Service (`VendorBookingRequestModels.cs`, `VendorBookingRequestService.cs`, `VendorBookingRequestEndpoints.cs`, `VendorHoldExpiryBackgroundService.cs`)**:
  - Hooked into `PaymentService.ProcessStripeWebhookAsync`: on `checkout.session.completed`, dispatches `VendorBookingRequest` email with a signed, hashed single-leg response link (`/vendor/respond?token=...`) and records an idempotent `LegCharge` entry in `SettlementLedgerEntries` while keeping legs `PendingVendorConfirmation`.
  - **Idempotent Accept / Decline**:
    - Portal (`POST /api/vendor/bookings/{legId:guid}/respond`, `RequireVendor`) and signed email link (`GET /api/vendors/respond/preview?token=...`, `POST /api/vendors/respond`, `AllowAnonymous`).
    - Atomic guarded `PendingVendorConfirmation → Confirmed | Declined` transition via `ExecuteUpdateAsync`. Repeated same decision returns `200 OK` (`AlreadyProcessed = true`) with zero duplicate refunds/notifications; conflicting terminal decision returns `409 Conflict`.
    - Expired pending holds cannot be accepted; they transition to `Expired`.
  - **Partial-Failure Default (`VenueConfirmedVendorLegsPending`) & Refunds**:
    - On vendor decline or 48h expiry: refunds full leg amount via `IPaymentProvider.CreateRefundAsync` (deterministic `Idempotency-Key`), updates `RefundedCents`, records negative `LegRefund` in `SettlementLedgerEntries`, checks active `HardBlock` `RequireCategory` rules (flagging `EventReservation.ComplianceStatus = NonCompliant` if no remaining active leg or waiver satisfies that category), and immediately notifies customer + venue.
  - **48-Hour Expiry Worker**:
    - `ExpireOverdueLegsForCurrentTenantAsync` + `ExpireAllTenantsOverdueLegsAsync` + `VendorHoldExpiryBackgroundService` (`BackgroundService`, configurable poll interval).
  - **Customer-Initiated Per-Leg Cancellation (`POST /api/portal/legs/{legId:guid}/cancel`, `RequireVenueCustomer`)**:
    - Calculates refund percent from the venue's `VendorCancellationPolicyTemplate` (default: >30d = 100%, 14–30d = 50%, <14d = 0%), refunds via venue's Stripe flow when >0, records `LegRefund`, re-checks compliance, and notifies venue & vendor.
  - **Venue Substitute Vendor Flow (`POST /api/admin/legs/{failedLegId:guid}/substitute`, `RequireVenueAdmin`)**:
    - Creates a replacement `PendingVendorConfirmation` leg from an approved offering on the same reservation, links `failedLeg.ReplacedByLegId`, notifies the substitute vendor, and updates reservation compliance status.
- **Shared Razor UI Pages (pure CSS Grid/Flexbox + `app.css` tokens, ZC1001–ZC1005 compliant)**:
  - `VendorRequestsPortal.razor` + `.razor.css` (`@page "/vendor/requests"`, `RequireVendor`): vendor booking queue with Accept/Decline actions and confirmed-only customer contact display.
  - `VendorLegRespond.razor` + `.razor.css` (`@page "/vendor/respond"`, anonymous): signed email-link Accept/Decline page.
  - Wire `/vendor/requests` links in `VendorPortal.razor` and `VendorOfferingsPortal.razor`.

### Out of Scope
- Full requirements rules CRUD, quantity formulas, and checkout hard-block enforcement (Slice 80), document tracking & bartender license verification guard (Slice 81), final-count adjustments & settlement export UI (Slice 82).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorBookingRequestModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorBookingRequestService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorBookingRequestEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorHoldExpiryBackgroundService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorRequestsPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorRequestsPortal.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorLegRespond.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorLegRespond.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice79RequestToBookTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/PaymentContracts.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/StripePaymentProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/StubPaymentProvider.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorOfferingsPortal.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/vendor/requests`, `/vendor/respond` *(new marketplace routes; existing Oasis storefront routes untouched; verified via deterministic CSS checks ZC1001–ZC1005 + bUnit)*
- **Scope blocks**: Vendor booking requests portal, signed email-link leg response card
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--container-max`, `--card-radius`, `--btn-radius`.

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Request-to-Book Vendor Holds, 48h Expiry, and Partial-Failure Refunds

  Scenario: Checkout payment confirmation dispatches vendor booking requests and idempotent accept confirms the leg
    Given a customer completed checkout for a package plus a caterer leg and Stripe webhook fires checkout.session.completed
    When the webhook processes
    Then the reservation confirms (DateHeld), the leg stays PendingVendorConfirmation, a VendorBookingRequest email is logged, and a LegCharge settlement entry is recorded
    And when the vendor accepts via portal or signed email link (and submits the same accept twice)
    Then the first call transitions the leg to Confirmed and notifies customer + venue, and the second call returns 200 AlreadyProcessed with zero duplicate emails

  Scenario: Vendor decline or 48h hold expiry refunds the leg in full, logs settlement refund, and flags non-compliant when a hard requirement is lost
    Given a paid reservation with a sole bartender leg satisfying an active HardBlock RequireCategory rule for Bartending
    When the vendor declines (or the clock advances past 48h and ExpireOverdueLegsForCurrentTenantAsync runs)
    Then the leg transitions to Declined or Expired, RefundedCents equals SubtotalCents, a negative LegRefund settlement entry is recorded, and EventReservation.ComplianceStatus becomes NonCompliant
    And customer + venue are notified immediately

  Scenario: Customer-initiated per-leg cancellation applies tiered cancellation policy and venue can offer a substitute vendor
    Given a Confirmed leg on an event 20 days away (14-30d window = 50% refund) and a separate Declined leg
    When the customer cancels the Confirmed leg
    Then the leg transitions to Cancelled with RefundedCents equal to 50% of SubtotalCents
    And when the VenueAdmin substitutes an approved replacement offering for the Declined leg, a new PendingVendorConfirmation leg is created and linked via ReplacedByLegId

  Scenario: Stripe refund payload encoding and VendorRequestsPortal / VendorLegRespond UI render cleanly
    Given StripePaymentProvider.CreateRefundAsync is called with an ExternalPaymentId, AmountCents, and IdempotencyKey
    Then POST /v1/refunds includes payment_intent, amount, and Idempotency-Key header
    And VendorRequestsPortal and VendorLegRespond render with bUnit
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 79 scoped (`slice-79.md`, `Type: UI`, `Risk: High`, refunds, idempotent accept/decline, 48h expiry, substitute vendor, non-compliant flagging, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement provider refunds, request-to-book service/endpoints/worker, notifications, webhook hook, and Razor UI
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-79.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` `16384` + `gemma4:e4b`), Pass-2 audit (`Risk: High`), commit `slice-79`, and refresh `.ai/repo-map.md`
