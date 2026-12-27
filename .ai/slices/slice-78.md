# Slice 78: Public Approved Catalog & Checkout Line Items (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(modifies `PaymentService.CreateCheckoutSessionAsync`, `IPaymentProvider` / `StripePaymentProvider` itemized line items, `ReservationVendorLeg` price-snapshot creation, and `/payment` checkout UI while preserving 100% unchanged checkout for venues with zero approved vendors)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Public Venue-Scoped Approved Catalog (`IVendorCatalogService`, `VendorCatalogService`, `VendorCatalogEndpoints`)**:
  - `GET /api/vendors/catalog` (`AllowAnonymous`): returns ONLY active, storefront-visible offerings from `Approved`, storefront-visible vendors of the resolved venue (localized via `ILocalizationService` with English fallback), plus the venue's active `VendorCancellationPolicyTemplate` and `VendorConfirmationHoldHours` (from `Tenant.VendorPolicyJson` or `VendorMarketplacePolicyOptions`).
  - Role-scoped line-item breakdown endpoints:
    - Customer (`RequireVenueCustomer`): `GET /api/portal/reservations/{reservationId:guid}/legs` — only own reservation legs.
    - Venue Admin (`RequireVenueAdmin`): `GET /api/admin/reservations/{reservationId:guid}/legs` — all legs for a venue reservation.
    - Vendor (`RequireVendor`): `GET /api/vendor/bookings` — strictly own `VenueVendorId` legs; omits customer contact info (`CustomerName`, `CustomerEmail`, `CustomerPhone`) until `LegStatus == Confirmed`.
- **Itemized Single-Charge Stripe Checkout (`PaymentModels.cs`, `PaymentContracts.cs`, `StripePaymentProvider.cs`, `PaymentService.cs`)**:
  - Extend `CreateCheckoutRequest` with backward-compatible optional parameters: `Guid? PackageId = null`, `int? GuestCount = null`, `decimal? EventDurationHours = null`, `IReadOnlyList<CheckoutVendorAddOnInput>? VendorAddOns = null`.
  - Extend `CheckoutSessionResponse` with backward-compatible optional `IReadOnlyList<CheckoutLineItemDto>? LineItems = null`.
  - Extend `ProviderCheckoutRequest` with optional `IReadOnlyList<ProviderCheckoutLineItem>? LineItems = null`; `StripePaymentProvider` emits `line_items[0..N]` when present, or the existing single `line_items[0]` when omitted.
  - **Zero-add-on preservation**: When `VendorAddOns` is null/empty, checkout behaves **100% identically** to today (flat deposit or remaining balance, zero legs created).
  - **Add-on checkout**:
    - Validates every requested `VendorOfferingId` is active, storefront-visible, belongs to an `Approved` storefront-visible vendor at the resolved venue, satisfies `LeadTimeDays` against `EventDate` in venue timezone, and respects `MaxQuantity`.
    - Supports multiple add-ons in one checkout, including multiple caterers.
    - Computes each leg subtotal via `VendorOfferingPricingCalculator` (`Flat`, `PerHour`, `PerGuest` respecting `MinimumGuestCount`/`MinimumChargeCents`, `Quantity`).
    - Charges **package price + sum of add-on legs** in ONE Stripe Checkout session to the venue's existing Stripe account (falling back to deposit + add-ons if the selected package has no `PriceCents`).
    - Persists `ReservationVendorLeg` rows with immutable price/input snapshots, `LegStatus = PendingVendorConfirmation`, `HoldExpiresAtUtc = now + VendorConfirmationHoldHours`, and `FinalCountDeadlineDate` for `PerGuest` offerings.
- **Public Checkout UI (`PaymentVendorAddOnsSection.razor/.css`, `PaymentPage.razor`, `PaymentPage.razor.cs`)**:
  - Resolves `IVendorCatalogService` optionally so venues with zero approved vendor offerings render **100% unchanged markup** (and existing `PaymentUiTests` stay green untouched).
  - When approved vendor offerings exist, renders `PaymentVendorAddOnsSection`: package selector, guest count & event duration inputs, multi-select vendor add-on cards (with category, pricing details, minimums, lead time, quantity input), live estimated breakdown, request-to-book notice (never claiming instant confirmation), and the venue's per-leg cancellation policy before payment.

### Out of Scope
- Vendor accept/decline flows, 48h expiry worker, and Stripe refunds (Slice 79), requirements rules engine & hard-block enforcement (Slice 80), document uploads & bartender license checks (Slice 81), final-count adjustments & settlement ledger (Slice 82).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorCatalogModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorCatalogService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorCatalogEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentVendorAddOnsSection.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentVendorAddOnsSection.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice78PublicCatalogAndCheckoutTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/PaymentContracts.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/StripePaymentProvider.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/payment` *(unchanged when venue has 0 approved vendors; conditional `PaymentVendorAddOnsSection` uses pure CSS Grid/Flexbox + `app.css` tokens, ZC1001–ZC1005 compliant)*
- **Scope blocks**: Conditional vendor add-on picker section in checkout
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--card-radius`, `--btn-radius`.

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Public Approved Vendor Catalog and Itemized Checkout Line Items

  Scenario: Public catalog returns only approved visible offerings for the resolved venue and hides unapproved or other-venue vendors
    Given Venue A has an Approved visible offering, a hidden offering, and a PendingSetup vendor offering, and Venue B has an Approved visible offering
    When GET /api/vendors/catalog is requested on Venue A
    Then only Venue A's Approved visible offering is returned along with the venue's per-leg cancellation policy
    And Venue B's offering never appears on Venue A

  Scenario: Customer books a package plus two caterers and a bartender in one checkout with immutable price snapshots
    Given Venue A has a $3,000 package and approved visible offerings for two caterers (PerGuest with minimums) and one bartender (PerHour)
    When a customer submits POST /api/payments/checkout with the package, 80 guests, 5 hours, and all three add-ons
    Then one single Payment is created for package price + sum of all three add-ons
    And three ReservationVendorLeg rows are persisted as PendingVendorConfirmation with immutable snapshots and 48h HoldExpiresAtUtc
    And later edits to the vendor offering price do not rewrite the existing leg snapshots

  Scenario: Lead time, unapproved offerings, and Stripe itemized line-item encoding are enforced
    Given an offering with LeadTimeDays = 14 and a hidden offering
    When checkout is attempted for an event date 5 days away or referencing the hidden offering
    Then checkout fails with 400 Bad Request and creates no reservation or legs
    And StripePaymentProvider encodes multiple line_items[0..N] in the Stripe Checkout Sessions form payload

  Scenario: Role-scoped leg breakdowns protect vendor privacy and zero-vendor checkout UI stays unchanged
    Given a reservation with legs for Vendor 1 (PendingVendorConfirmation) and Vendor 2 (Confirmed)
    When Vendor 1 and Vendor 2 call GET /api/vendor/bookings
    Then Vendor 1 sees only Vendor 1's leg with customer contact omitted while pending, and Vendor 2 sees only Vendor 2's leg with customer contact visible once confirmed
    And PaymentPage renders zero add-on markup when a venue has no approved vendors, and renders PaymentVendorAddOnsSection with cancellation policy when approved offerings exist
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 78 scoped (`slice-78.md`, `Type: UI`, `Risk: High`, public catalog, itemized checkout, role-scoped leg breakdowns, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement catalog service/endpoints, itemized Stripe checkout, `PaymentService` leg creation, and `PaymentVendorAddOnsSection` UI
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-78.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` `16384` + `gemma4:e4b`), Pass-2 audit (`Risk: High`), commit `slice-78`, and refresh `.ai/repo-map.md`
