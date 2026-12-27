# Slice 80: Requirements Rules Engine & Logged Waivers (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(enforces checkout hard-block compliance rules in `PaymentService`, persists versioned rule acknowledgments at booking, re-evaluates compliance on order/leg/guest-count changes, logs audited venue admin waivers, and encodes Oklahoma Marissa Murrow Act alcohol seed template with non-legal-certification copy)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Rules Models & Pure Evaluator (`VendorRequirementRuleModels.cs`)**:
  - DTOs: `VenueRequirementRuleDto`, `UpsertVenueRequirementRuleRequest`, `EvaluateRulesInput`, `EvaluatedRuleItemDto`, `RulesEvaluationResponse`, `ReservationRequirementWaiverDto`, `WaiveRequirementRequest`, `ReservationComplianceReportDto`.
  - Pure deterministic `VenueRequirementRuleEvaluator.Evaluate(...)`:
    - Evaluates `CategorySelected` (including `IncludesAlcoholService` triggering `Bartending` rules), `GuestCountExceeds`, and `Always` triggers.
    - Evaluates `RequireCategory` with quantity formulas (`Math.Max(MinimumQuantity, (int)Math.Ceiling(guestCount / (double)QuantityPerGuests))`), `RequireDocument` (checking verified documents whose `ExpiresOn == null || ExpiresOn >= eventDate`), and `RequireAttestation`.
    - Distinguishes `HardBlock` (blocks checkout when unsatisfied and unwaived) vs `Deadline` (produces `DeadlineDate = eventDate.AddDays(-DeadlineDaysBeforeEvent)` and `ActionRequired` status).
    - Respects logged waivers (`Waived` status when waived).
- **Rules Engine & Waiver Service (`VenueRequirementRuleService.cs`, `VenueRequirementRuleEndpoints.cs`)**:
  - Admin CRUD (`/api/admin/vendor-rules`, `RequireVenueAdmin`): list, create, update (increments `RuleVersion`), toggle active/archive, and one-click `POST /seed-alcohol-template` (idempotent seed of Oklahoma alcohol template: Licensed Bartender `HardBlock` + Security `HardBlock` with `1 per 75 guests` formula + COI `Deadline` T-14 days, clearly noting software does not certify legal compliance).
  - Public checkout preview (`POST /api/vendors/rules/evaluate`, `AllowAnonymous`): evaluates candidate checkout cart before payment.
  - Reservation compliance evaluation & logged waivers (`GET /api/admin/reservations/{id}/compliance`, `POST /api/admin/reservations/{id}/waivers`, `RequireVenueAdmin`): logs `WaivedByUserId`, `WaivedByName`, `Reason`, `WaivedAtUtc`, and immediately re-evaluates reservation compliance.
- **Checkout & Request-to-Book Integration (`PaymentModels.cs`, `PaymentService.cs`, `VendorBookingRequestService.cs`)**:
  - Extend `CreateCheckoutRequest` with optional `bool IncludesAlcoholService = false` and `IReadOnlyList<Guid>? AcceptedAttestationRuleIds = null`.
  - In `PaymentService.CreateCheckoutSessionAsync`, evaluate active venue rules before creating the reservation/Stripe session:
    - If any triggered `HardBlock` rule is unsatisfied, fail with `400 Bad Request` listing all blocking requirements (creating zero reservation/legs/payment).
    - Persist `AcceptedRuleSetVersion`, `RuleAcknowledgmentsJson` (storing alcohol flag + accepted attestation rule IDs & timestamps), `ComplianceStatus`, and `ComplianceSummary` on `EventReservation`.
  - Update `VendorBookingRequestService` to call `IVenueRequirementRuleService.EvaluateReservationAsync` on vendor decline, expiry, customer cancel, and substitute assignment so compliance re-evaluation stays 100% unified (including quantity formulas & waivers).
- **Shared Razor UI (`VenueAdminVendorRules.razor/.css`, `VenueAdminVendors.razor`, `PaymentVendorAddOnsSection.razor`, `PaymentPage.razor.cs`)**:
  - `VenueAdminVendorRules.razor` + `.razor.css` (`@page "/admin/vendors/rules"`, `RequireVenueAdmin`): prominent non-legal-certification disclaimer (flagged for attorney/insurance review), one-click Oklahoma alcohol seed template button, rule creation form, and rule list with version/severity/quantity formula display and enable/disable controls.
  - Link `/admin/vendors/rules` from `VenueAdminVendors.razor`.
  - Add optional `IncludesAlcoholService` checkbox in `PaymentVendorAddOnsSection.razor` (still zero markup on zero-vendor venues).

### Out of Scope
- Compliance document upload/storage, named-individual bartender license roster CRUD, and T-45/30/14/7 reminders (Slice 81); per-guest final-count adjustments and settlement export (Slice 82).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorRequirementRuleModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VenueRequirementRuleService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VenueRequirementRuleEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorRules.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorRules.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice80RequirementsRulesEngineTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorBookingRequestService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentVendorAddOnsSection.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin/vendors/rules`, `/payment` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit; existing Oasis storefront routes untouched)*
- **Scope blocks**: Venue Admin requirement rules page, checkout alcohol service checkbox
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--container-max`, `--card-radius`, `--btn-radius`.

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Data-Driven Venue Requirement Rules Engine and Logged Waivers

  Scenario: Seed Oklahoma alcohol rule hard-blocks checkout with alcohol service and no bartender or security
    Given Venue A adopts the Oklahoma alcohol seed template via POST /api/admin/vendor-rules/seed-alcohol-template
    When a customer attempts checkout with IncludesAlcoholService = true and zero bartender/security add-ons
    Then checkout fails with 400 Bad Request listing the missing Bartending and Security hard-block requirements and creates no reservation
    And when the customer adds a bartender and enough security officers for 150 guests (2 officers per 1-per-75 formula), checkout succeeds and records AcceptedRuleSetVersion and RuleAcknowledgmentsJson

  Scenario: Quantity formula, deadline severity, and re-evaluation on order changes work accurately
    Given an active rule requiring 1 Security officer per 75 guests (HardBlock) and COI on file by T-14 days (Deadline)
    When evaluated for 160 guests with 1 security officer and no COI
    Then Security requires 3 officers (HardBlock unsatisfied) while COI is Deadline severity (ActionRequired, does not hard-block checkout)
    And when a sole bartender leg later declines, the reservation re-evaluates to NonCompliant

  Scenario: Venue admin waives a requirement with logged reason and re-evaluates compliance
    Given a NonCompliant reservation missing a required category
    When a VenueAdmin submits POST /api/admin/reservations/{id}/waivers with a reason
    Then a ReservationRequirementWaiver is persisted with WaivedByUserId, WaivedByName, Reason, and WaivedAtUtc
    And the reservation compliance status re-evaluates to Waived

  Scenario: VenueAdminVendorRules UI renders non-legal-advice notice, seed template action, and rule list
    Given VenueAdminVendorRules rendered with bUnit
    Then it displays the venue admin nav (13 links), the non-legal-compliance-certification notice, the Oklahoma alcohol seed button, and configured rules
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 80 scoped (`slice-80.md`, `Type: UI`, `Risk: High`, evaluator, seed alcohol template, checkout hard-block, waivers, UI, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement rules evaluator, service, endpoints, checkout & booking-request integration, and `/admin/vendors/rules` UI
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-80.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` `16384` + `gemma4:e4b`), Pass-2 audit (`Risk: High`), commit `slice-80`, and refresh `.ai/repo-map.md`
