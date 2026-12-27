# Slice 77: Vendor Offerings Management (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(established CRUD pattern using Slice 75 schema & Slice 76 auth/policies, pure deterministic pricing calculator, zero changes to checkout/payments or existing storefront pages)*
- **Owner / Stage**: Stage 2 (Gemini override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (Pass-1 `qwen3:8b` `16384` + `gemma4:e4b`)

---

## 1. Scope & Target Files

### In Scope
- **Shared Offering Models & Pure Pricing Calculator (`VendorOfferingModels.cs`)**:
  - `VendorOfferingDto`, `UpsertVendorOfferingRequest`, `SetOfferingVisibilityRequest`, `OfferingPriceCalculationInput`, `OfferingPriceCalculationResult`, and `IVendorOfferingService`.
  - Pure `VendorOfferingPricingCalculator.Calculate(OfferingPriceCalculationInput)` supporting all four pricing models (`Flat`, `PerHour`, `PerGuest` respecting `MinimumGuestCount` and `MinimumChargeCents`, and `Quantity`).
- **Offerings Service & Minimal APIs (`VendorOfferingService.cs`, `VendorOfferingEndpoints.cs`)**:
  - **Vendor Self-Service** (`/api/vendor/offerings`, `RequireVendor`): list, create, update, and soft-archive own offerings at the resolved venue. New offerings always start with `IsVisibleOnStorefront = false`; vendors cannot self-enable storefront visibility or access/modify another vendor's offerings.
  - **Venue Admin On-Behalf & Visibility Control** (`/api/admin/vendor-offerings`, `RequireVenueAdmin`): list all venue offerings (optional `venueVendorId` filter), create/update/archive offerings on any vendor's behalf, and toggle `IsVisibleOnStorefront` (enforcing `409 Conflict` if vendor is not `Approved` or offering is archived/inactive).
- **Localization Interplay (`VendorOffering`)**:
  - Add `LocalizableEntityTypes.VendorOffering = "VendorOffering"`, `VendorOfferingTranslationPayload(string? Name, string? Description)`, `LocalizationContentMerger.MergeVendorOffering`, and `ILocalizationService.ResolveVendorOfferingAsync` with English fallback and `MarkSourceUpdatedAsync` on edits.
- **Shared Razor UI Pages (pure CSS Grid/Flexbox + `app.css` tokens, ZC1001–ZC1005 compliant)**:
  - `VendorOfferingsPortal.razor` + `.razor.css` (`@page "/vendor/offerings"`, `RequireVendor`): vendor offering creation, inline editing, archival, and read-only venue visibility status.
  - `VenueAdminVendorOfferings.razor` + `.razor.css` (`@page "/admin/vendors/offerings"`, `RequireVenueAdmin`): venue admin offering creation on vendor's behalf, visibility toggles, inline editing, and archival.
  - Wire `/vendor/offerings` link in `VendorPortal.razor` and `/admin/vendors/offerings` link in `VenueAdminVendors.razor`.

### Out of Scope
- Public storefront add-on catalog display & Stripe checkout line items (Slice 78), request-to-book holds (Slice 79), rules engine (Slice 80), documents (Slice 81), final-count adjustments & settlement ledger (Slice 82).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorOfferingModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorOfferingService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorOfferingEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorOfferingsPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorOfferingsPortal.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorOfferings.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorOfferings.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice77VendorOfferingsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/LocalizationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/LocalizationContentMerger.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/LocalizationService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/vendor/offerings`, `/admin/vendors/offerings` *(new marketplace routes not present on `oasisgrandhall.com`; existing Oasis storefront routes remain untouched; verified via deterministic CSS checks ZC1001–ZC1005 + bUnit)*
- **Scope blocks**: Vendor offerings management shell, Venue Admin offerings management shell
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--container-max`, `--card-radius`, `--btn-radius`.

### Service Contract (`VendorOfferingModels.cs`)
- `VendorOfferingPricingCalculator.Calculate(OfferingPriceCalculationInput input)`
- `IVendorOfferingService`:
  - `GetAdminOfferingsAsync(Guid? venueVendorId = null, bool includeInactive = true, CancellationToken cancellationToken = default)`
  - `CreateOfferingAsAdminAsync(Guid venueVendorId, UpsertVendorOfferingRequest request, bool visibleOnStorefront = false, CancellationToken cancellationToken = default)`
  - `UpdateOfferingAsAdminAsync(Guid offeringId, UpsertVendorOfferingRequest request, bool? visibleOnStorefront = null, CancellationToken cancellationToken = default)`
  - `SetOfferingVisibilityAsync(Guid offeringId, SetOfferingVisibilityRequest request, CancellationToken cancellationToken = default)`
  - `ArchiveOfferingAsAdminAsync(Guid offeringId, CancellationToken cancellationToken = default)`
  - `GetMyOfferingsAsync(bool includeInactive = true, CancellationToken cancellationToken = default)`
  - `CreateMyOfferingAsync(UpsertVendorOfferingRequest request, CancellationToken cancellationToken = default)`
  - `UpdateMyOfferingAsync(Guid offeringId, UpsertVendorOfferingRequest request, CancellationToken cancellationToken = default)`
  - `ArchiveMyOfferingAsync(Guid offeringId, CancellationToken cancellationToken = default)`

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Vendor Offerings Management and Deterministic Pricing

  Scenario: Pricing calculator computes Flat, PerHour, PerGuest with minimums, and Quantity totals accurately
    Given offerings priced as Flat, PerHour, PerGuest (with MinimumGuestCount and MinimumChargeCents), and Quantity
    When VendorOfferingPricingCalculator.Calculate is called with event guest counts, durations, and quantities
    Then PerGuest enforces both MinimumGuestCount and MinimumChargeCents floors
    And Flat, PerHour, and Quantity compute exact cent totals without rounding errors

  Scenario: Approved vendor creates and edits offerings that stay hidden until the venue enables storefront visibility
    Given an Approved Vendor signed in on Venue A
    When the vendor creates a PerGuest catering offering via POST /api/vendor/offerings
    Then the offering is created with IsVisibleOnStorefront = false
    And when the VenueAdmin toggles visibility on via PUT /api/admin/vendor-offerings/{id}/visibility, IsVisibleOnStorefront becomes true
    And toggling visibility on for an unapproved PendingSetup vendor fails with 409 Conflict

  Scenario: Venue admin creates, edits, and archives offerings on a vendor's behalf while vendor isolation blocks cross-vendor edits
    Given two vendors (Vendor 1 and Vendor 2) at Venue A and a separate Venue B
    When the VenueAdmin creates and updates an offering on behalf of Vendor 1
    Then Vendor 1 sees it in GET /api/vendor/offerings while Vendor 2 cannot update or archive Vendor 1's offering (404)
    And Venue B's admin never sees Venue A's offerings

  Scenario: Offering localization merges translated fields with English fallback and UI pages render cleanly
    Given a VendorOffering with a partial Spanish translation overlay
    When LocalizationContentMerger.MergeVendorOffering runs
    Then translated fields override English while omitted fields fall back to English
    And VendorOfferingsPortal and VenueAdminVendorOfferings render with bUnit
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 77 scoped (`slice-77.md`, `Type: UI`, `Risk: Low`, pricing calculator, contracts, endpoints, UI pages, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models/calculator, service, endpoints, localization hook, and Razor UI + isolated CSS
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-77.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` `16384` + `gemma4:e4b`), commit `slice-77`, and refresh `.ai/repo-map.md`
