# Slice 87: Shared Vendor Relationships Across an Owner's Locations

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(queries cross-venue `VenueVendor` / `VendorAccount` / `VendorDocument` records for sibling locations owned by the same user, enforces strict cross-owner isolation, reuses `VendorAccount` without re-creating vendor logins, keeps approval/storefront visibility/document verification/settlement/rules/legs strictly per-venue)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full test suite) -> Stage 6 (`gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Vendor Relationship Models & Service (`SharedVendorModels.cs`, `SharedVendorRelationshipService.cs`, `SharedVendorEndpoints.cs`)**:
  - `GET /api/admin/vendors/sibling-candidates` (`RequireVenueReadOnly`): lists vendors `Approved` at the current user's OTHER member venues who are not yet active at the current venue (strictly restricted to venues the caller belongs to — never exposes another owner's vendors).
  - `POST /api/admin/vendors/approve-from-sibling` (`RequireVenueAdmin`): shortcut ("already approved at your other location") that links the vendor's existing `VendorAccount` (zero duplicate user/account creation) to the current venue as an explicit per-venue `VenueVendor`, optionally pre-filling active offerings as per-venue copies and carrying over vendor compliance documents with `VerificationStatus = Uploaded` (requiring explicit per-venue verification at Location B).
  - Explicit per-venue approval rule: approval at Location A NEVER makes the vendor visible or bookable in Location B's public catalog (`GET /api/vendors/catalog`) until Location B explicitly approves them; approving at B with `ApproveImmediately = false` keeps them in `PendingSetup` (`IsVisibleOnStorefront = false`).
  - `GET /api/admin/vendors/{venueVendorId:guid}/shared-documents` (`RequireVenueReadOnly`): shows vendor-owned compliance documents across the vendor's active venue relationships while keeping verification status strictly per venue (flagged: existing `VendorDocument` stores `VerificationStatus` per `VenueVendor`, so Location B verifies independently without altering Location A's verification state).
  - Settlement ledger entries, requirement rules, and booking legs remain 100% per-venue (`ITenantEntity`).
- **Sibling Vendor Shortcut UI (`SiblingVenueVendorsPanel.razor/.css`, `VenueAdminVendors.razor`)**:
  - Mounted conditionally via `IServiceProvider` in `VenueAdminVendors.razor` (hidden for single-venue owners or when no sibling candidates exist).
  - Displays each sibling-approved vendor with source location badge, offerings/documents counts, and explicit pre-fill/approve actions.

### Out of Scope
- Cross-owner vendor directory or marketplace discovery across different owners.
- Shared bookings, shared calendars, or cross-venue vendor settlement pooling.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/SharedVendorModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/SharedVendorRelationshipService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/SharedVendorEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/SiblingVenueVendorsPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/SiblingVenueVendorsPanel.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice87SharedVendorRelationshipsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin/vendors` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests; existing Oasis storefront routes untouched)*
- **Scope blocks**: Sibling-location approved vendor shortcut panel inside `VenueAdminVendors`
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Shared Vendor Relationships Across an Owner's Locations

  Scenario: Vendor approved at Location A is NOT visible or bookable at Location B until Location B explicitly approves them
    Given an owner with Location A (Oasis Grand Hall) and Location B (Grandview Manor)
    And a vendor account approved at Location A with visible offerings and a verified COI
    When public visitors query GET /api/vendors/catalog on Location B before Location B approves the vendor
    Then Location B's public catalog does NOT include the vendor

  Scenario: Sibling approval shortcut reuses VendorAccount without re-registration, pre-fills offerings, and enforces per-venue document verification
    Given the owner switches to Location B and calls GET /api/admin/vendors/sibling-candidates?venue=grandview-manor
    Then the vendor from Location A appears as a sibling candidate with offerings and document counts
    When the owner calls POST /api/admin/vendors/approve-from-sibling?venue=grandview-manor with ApproveImmediately = true, MakeVisibleOnStorefront = true, CopyOfferings = true, CopyDocumentsForVerification = true
    Then Location B gets its own VenueVendor pointing to the EXACT same VendorAccountId (no duplicate ApplicationUser or VendorAccount)
    And the vendor can immediately log in on Location B with their existing credentials
    And Location B's carried-over COI starts as Uploaded (unverified) while Location A's COI remains Verified
    And Location B can download the carried-over COI and independently verify it without altering Location A

  Scenario: Cross-owner isolation prevents discovering or linking another owner's vendors
    Given a separate owner who owns Location C (Sunset Pavilion) with an approved vendor there
    When the owner of Locations A and B queries GET /api/admin/vendors/sibling-candidates?venue=grandview-manor or posts Location C's VenueVendorId to approve-from-sibling
    Then Location C's vendor is never listed and direct posting returns 403 Forbidden

  Scenario: SiblingVenueVendorsPanel renders shortcut candidates and actions via bUnit
    Given SiblingVenueVendorsPanel rendered with a sibling candidate from Oasis Grand Hall
    Then it renders the "Already Approved at Your Other Locations" heading, source venue badge, and pre-fill action buttons
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 87 scoped (`slice-87.md`, `Type: UI`, `Risk: High`, sibling vendor shortcut, `VendorAccount` reuse, per-venue verification, cross-owner isolation, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement `SharedVendorModels`, `SharedVendorRelationshipService`, `SharedVendorEndpoints`, and `SiblingVenueVendorsPanel`
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, deterministic CSS checks ZC1001–ZC1005, and full `dotnet test` (510/510 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local review (`gemma4:e4b` PASS), Pass-2 Audit (`Risk: High` PASS), commit `slice-87`
