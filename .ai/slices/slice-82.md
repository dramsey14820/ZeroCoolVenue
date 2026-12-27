# Slice 82: Per-Guest Final Count Adjustments, Settlement Ledger & Event-Day Roster (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(recalculates per-guest vendor leg amounts with partial Stripe refunds for downward counts and balance-adjustment + Stripe Checkout delta links for upward counts, re-evaluates requirement rules on guest-count changes, tracks offline venue-to-vendor settlement ledger with persistent paid/unpaid marking and CSV-injection-safe export, and renders the event-day vendor roster)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Settlement, Final-Count & Event-Day Roster Models (`VendorSettlementModels.cs`)**:
  - DTOs: `UpdateFinalGuestCountRequest`, `FinalCountLegAdjustmentDto`, `FinalCountAdjustmentResponse`, `SettlementLedgerEntryDto`, `VendorEventSettlementRowDto`, `SettlementSummaryResponse`, `MarkSettlementPaidRequest`, `EventDayVendorRosterItemDto`, `EventDayRosterDto`, `FinalCountReminderSweepResult`.
  - Pure `SettlementCsvFormatter.BuildCsv(rows)` helper with RFC 4180 quoting and spreadsheet formula-injection neutralization (prefixes `=`, `+`, `-`, `@`, `\t`, `\r` cell starts with `'`).
- **Final-Count Adjustment, Settlement Ledger & Roster Service (`VendorSettlementService.cs`, `VendorSettlementEndpoints.cs`)**:
  - **Per-guest final-count adjustment**:
    - `POST /api/portal/reservations/{reservationId}/final-count` (`RequireVenueCustomer`, owning customer only, strictly enforces `FinalCountDeadlineDate`).
    - `POST /api/admin/reservations/{reservationId}/final-count` (`RequireVenueAdmin`, allows venue override after deadline when needed).
    - Recalculates every active `PerGuest` leg using `VendorOfferingPricingCalculator` respecting `MinimumGuestCountSnapshot` and `MinimumChargeCentsSnapshot`.
    - Downward delta (`delta < 0`): issues partial refund via `IPaymentProvider.CreateRefundAsync` (venue's Stripe account) and inserts negative `FinalCountAdjustment` ledger entry.
    - Upward delta (`delta > 0`): records positive `FinalCountAdjustment` ledger entry, increases `EventReservation.TotalContractCents`, creates a pending `Balance` `Payment`, and generates a venue Stripe Checkout delta payment link (`BalanceCheckoutUrl`).
    - Immediately re-evaluates reservation compliance via `IVenueRequirementRuleService.EvaluateReservationAsync` (catching guest-count thresholds like 1 security officer per 75 guests).
  - **Final-count deadline approaching reminders**:
    - `POST /api/admin/vendors/settlement/send-final-count-reminders` (`RequireVenueAdmin`): idempotently notifies customer and venue via `NotificationTemplates.FinalCountDeadlineReminder` when `FinalCountDeadlineDate` is within 0–3 days.
  - **Settlement ledger & CSV export (records only — no money moves through ZeroCoolVenue)**:
    - `GET /api/admin/vendors/settlement` (`RequireVenueAdmin`): per-event & per-vendor rollup (`CollectedCents`, `RefundsCents`, `AdjustmentsCents`, `NetOwedCents`, `PaidCents`, `UnpaidCents`, `IsFullyPaid`, plus entries).
    - `POST /api/admin/vendors/settlement/mark-paid` (`RequireVenueAdmin`): marks entries paid/unpaid with persisted `PaymentReference`, `PaidAtUtc`, and `MarkedPaidByUserId`.
    - `GET /api/admin/vendors/settlement/export.csv` (`RequireVenueAdmin`): downloadable CSV (`text/csv; charset=utf-8`, `Content-Disposition: attachment`).
  - **Event-day vendor roster**:
    - `GET /api/admin/vendors/roster/event-day` (`RequireVenueAdmin`): upcoming events with confirmed/pending vendor legs, category, contact info, load-in notes, assigned rostered individual/license, and event-date document verification status.
- **Notifications (`NotificationModels.cs`, `NotificationService.cs`, `NotificationTemplateRenderer.cs`)**:
  - Add `NotificationTemplates.FinalCountDeadlineReminder`.
- **Shared Razor UI (`VenueAdminVendorSettlement.razor/.css`, `VenueAdminVendors.razor`)**:
  - `VenueAdminVendorSettlement.razor` + `.razor.css` (`@page "/admin/vendors/settlement"`, `RequireVenueAdmin`): records-only merchant-of-record notice, CSV export button, per-event/per-vendor settlement ledger with persistent Mark Paid/Unpaid forms, and printable Event-Day Vendor Roster.
  - Link `/admin/vendors/settlement` from `VenueAdminVendors.razor` (keeping `VenueAdminNav` at 13 links).

### Out of Scope
- Stripe Connect split payouts, platform commissions, vendor KYC/1099s, or moving vendor funds through ZeroCoolVenue (strictly records-only offline settlement).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorSettlementModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorSettlementService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorSettlementEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorSettlement.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorSettlement.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice82FinalCountAndSettlementTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin/vendors/settlement` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit; existing Oasis storefront routes untouched)*
- **Scope blocks**: Venue Admin offline settlement ledger, CSV export, and printable event-day vendor roster
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--container-max`, `--card-radius`, `--btn-radius`.

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Per-Guest Final Count Adjustments, Offline Settlement Ledger, and Event-Day Vendor Roster

  Scenario: Per-guest final count adjustment before deadline respects minimums, handles upward/downward deltas, and re-evaluates rules
    Given a paid reservation for 100 guests with a per-guest caterer ($45/guest, minimum 60 guests, deadline T-14 days)
    When the customer increases the final guest count to 120 before the deadline
    Then the caterer leg recalculates to $5,400 (+$900 delta), records a +$900 FinalCountAdjustment entry, updates TotalContractCents, and returns a Stripe Checkout delta payment link
    And when the customer later reduces the final guest count to 50 before the deadline
    Then the minimum of 60 guests ($2,700) is enforced, a partial refund is issued for the difference, and a negative FinalCountAdjustment entry is recorded
    And attempting a customer adjustment after the deadline fails with 409 Conflict

  Scenario: Settlement ledger reflects decline refunds, persists paid marking, and exports formula-safe CSV
    Given an event with two vendor legs where Vendor A confirms ($2,000) and Vendor B declines (refunded -$1,000)
    When Venue Admin fetches GET /api/admin/vendors/settlement and marks Vendor A paid with reference "CHK-4021"
    Then Vendor A shows NetOwedCents = 200000 and IsFullyPaid = true (persisted across reloads)
    And Vendor B shows CollectedCents = 100000, RefundsCents = -100000, and NetOwedCents = 0
    And GET /api/admin/vendors/settlement/export.csv returns downloadable CSV with accurate net owed totals

  Scenario: Event-day vendor roster returns contacts, load-in notes, assigned roster personnel, and document status
    Given an upcoming event with a confirmed vendor having load-in notes and a verified COI
    When Venue Admin requests GET /api/admin/vendors/roster/event-day
    Then the event-day roster includes vendor contact details, load-in notes, assigned personnel, and document status

  Scenario: VenueAdminVendorSettlement UI renders admin nav, records-only notice, ledger, and roster via bUnit
    Given VenueAdminVendorSettlement rendered with bUnit
    Then it renders VenueAdminNav (13 links), the records-only merchant-of-record notice, the settlement ledger rows, and the event-day roster
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 82 scoped (`slice-82.md`, `Type: UI`, `Risk: High`, final-count adjustment, settlement ledger + CSV export, event-day roster, UI, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement settlement/final-count/roster models, service, endpoints, notification template, and `/admin/vendors/settlement` UI
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-82.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` `16384` + `gemma4:e4b`), Pass-2 audit (`Risk: High`), commit `slice-82`, and refresh `.ai/repo-map.md`
