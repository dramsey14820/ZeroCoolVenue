# Slice 91: Explicit Copy / Clone Settings & Catalog Between Sibling Locations

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(reads cross-venue settings/spaces/packages via `IgnoreQueryFilters()`, enforces strict same-owner membership authorization, guarantees zero leakage of Stripe keys/provider secrets/domains/bookings, and preserves zero implicit inheritance)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full `dotnet test`) -> Stage 6 (`gemma4:e4b` Pass-1 + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Sibling Clone Models, Service & Endpoints (`VenueCloneModels.cs`, `VenueCloneService.cs`, `VenueCloneEndpoints.cs`)**:
  - `GET /api/admin/settings/clone-sources` (`RequireVenueOwner`): lists the caller's OTHER active member venues (excluding the active venue; never returns another owner's venues).
  - `POST /api/admin/settings/clone-from-sibling` (`RequireVenueOwner`): performs an explicit, one-time snapshot copy of selected sections from `SourceTenantId` into the active venue:
    - `CopyBrandingAndTheme` -> `ThemeJson`
    - `CopyBookingAndPaymentRules` -> `BookingRulesJson`, `PaymentRulesJson`
    - `CopyEnabledLanguages` -> `LocalizationConfigJson`
    - `CopyHomepageAndNavigation` -> `HomePageConfigJson`, `SiteNavigationJson`
    - `CopySpacesAndPackages` -> deep-copies `VenueSpace` and `EventPackage` rows (new IDs, `TenantId = currentTenantId`, skipping any slug already present on the target venue)
  - **Strict Security & Isolation Rules**:
    - Requires at least one copy flag (`400 BadRequest` otherwise) and `SourceTenantId != currentTenantId` (`400 BadRequest`).
    - Denies cloning from any venue the caller is not a member of (`403 Forbidden`, logged).
    - Requires `Owner` role on the target venue (`403 Forbidden` for `Manager`/`ReadOnly`).
    - **NEVER copies**: `ProviderConfigJson` (Stripe API keys / ConnectedAccountId / notification / calendar credentials), `TenantDomains`, venue identity (`Name`/`Slug`/`Address`/`Contact`), `Leads`, `EventReservations`, `Payments`, `VenueVendors`, `UserVenueMemberships`, or `VenueSubscriptions`.
    - Future edits to either location remain 100% independent (no implicit inheritance).
    - Evicts `_tenantResolver` host & slug cache for the target venue.
- **UI (`VenueCloneFromSiblingPanel.razor` + `.razor.css`, `VenueAdminDashboard.razor`)**:
  - Mounted conditionally via `IServiceProvider` in `VenueAdminDashboard.razor`; renders ONLY when the caller has at least one sibling location (single-venue owners see zero change).
  - Source venue selector, section checkboxes, clear snapshot/secret-exclusion notice, and `"Copy Selected Settings"` action.

### Out of Scope
- Live synchronization or inheritance between locations.
- Copying bookings, reservations, Stripe configurations, or custom domains.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueCloneModels.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueCloneService.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueCloneEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueCloneFromSiblingPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueCloneFromSiblingPanel.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/Slice91VenueCloneTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests)*
- **Scope blocks**: Sibling settings clone panel inside `VenueAdminDashboard`
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Explicit Copy or Clone Settings Between Sibling Locations

  Scenario: Multi-venue owner copies selected branding, rules, languages, and catalog from Location A to Location B without copying Stripe secrets or breaking independence
    Given an owner with Location A (customized branding, Stripe Connect config, enabled Spanish language, and spaces/packages) and fresh Location B
    When the owner switches to Location B and calls POST /api/admin/settings/clone-from-sibling?venue=grandview-manor with CopyBrandingAndTheme, CopyBookingAndPaymentRules, CopyEnabledLanguages, CopySpacesAndPackages = true
    Then Location B receives Location A's theme colors, booking/payment rules, enabled languages, and independent copies of spaces/packages
    And Location B's ProviderConfigJson (Stripe credentials) and Name/Slug/Domains remain strictly untouched
    And later editing Location A's settings does NOT alter Location B

  Scenario: Cross-owner and non-owner clone attempts are denied with 403 Forbidden
    Given separate Owner C who owns Location C (Sunset Pavilion)
    When Owner A/B queries GET /api/admin/settings/clone-sources?venue=grandview-manor or posts Location C's TenantId to clone-from-sibling
    Then Location C is never listed and cloning from Location C returns 403 Forbidden
    When a Manager at Location B attempts to call clone-from-sibling
    Then the response is 403 Forbidden

  Scenario: VenueCloneFromSiblingPanel hides for single-venue owners and renders checkboxes for multi-venue owners via bUnit
    Given VenueCloneFromSiblingPanel with 0 sibling sources
    Then nothing is rendered
    Given VenueCloneFromSiblingPanel with Oasis Grand Hall as a sibling source
    Then it renders the source dropdown, section checkboxes, secret-exclusion notice, and submit button
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 91 scoped (`slice-91.md`, `Type: UI`, `Risk: High`, selective sibling clone, secret exclusion, cross-owner isolation, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement `VenueCloneModels/Service/Endpoints`, `VenueCloneFromSiblingPanel.razor/.css`, and `VenueAdminDashboard.razor` wiring
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, deterministic CSS checks ZC1001–ZC1005, and full `dotnet test` (523/523 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local review (`gemma4:e4b` PASS), Pass-2 Audit (`Risk: High` PASS), commit `slice-91`
