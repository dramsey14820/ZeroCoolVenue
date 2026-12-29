# Slice 110: Guided Packages, Pricing & Add-Ons Step & Sample Non-Bookability Guard (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `ISetupPackagesService` contract, modifies public storefront/checkout/modeler/portal package queries to enforce sample/draft non-bookability, and updates venue payment rules)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — *DEGRADED:claude-opus-5.5>gemini-high*) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High — *DEGRADED:claude-sonnet-5.5>gemini-high*) -> Stage 5 (`verify-slice.ps1` build + tests + CSS checks `ZC1001`–`ZC1005`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + `llama3.1:8b` -> Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Guided Packages & Add-Ons Contracts** (`SetupPackagesModels.cs`):
  - `ISetupPackagesService` and DTOs: `SetupPackagesOverviewDto`, `SetupPackageItemDto`, `SetupAddOnItemDto`, `SetupPaymentRulesDto`, `SetupPackageExampleDto`, `SetupAddOnExampleDto`, `SaveSetupPackageRequest`, `SaveSetupAddOnRequest`, `UpdateSetupPaymentRulesRequest`.
  - Built-in plain-language starter examples/defaults (`SetupPackageExamples`) for event packages (e.g., Half-Day Celebration, Full-Day Wedding, Weekend Buyout) and venue-owned extras/add-ons (e.g., Extra Event Hour, Tables/Chairs/Linens, In-House Lighting & AV, Additional Guest Seating).
  - Update `SetupStepCatalog` in `SetupChecklistModels.cs` so `packages` and `addons` route to `/admin/setup/packages`.
- **Guided Packages, Pricing & Add-Ons Service & Endpoints** (`SetupPackagesService.cs`, `SetupPackagesEndpoints.cs`):
  - Read overview (`GET /api/admin/setup/packages`, `RequireVenueReadOnly`): returns tenant packages, venue-owned add-ons, venue deposit/balance rules, starter examples, completion flags (`RealActivePackageCount >= 1`, `RealActiveAddOnCount >= 1`), placeholder counts, and a clear venue-vs-SaaS fee disclosure (100% of customer payments go directly to the venue's Stripe account; zero commission or split payouts; separate ZeroCoolVenue platform subscription).
  - Package CRUD (`POST /api/admin/setup/packages`, `PUT /api/admin/setup/packages/{packageId:guid}`, `DELETE /api/admin/setup/packages/{packageId:guid}`, `RequireVenueAdmin`):
    - Supports incremental **Draft saving** (`IsDraft: true`, only `Name` required; pricing/details may be filled in later) and **Sample marking** (`IsSample: true`), as well as publishing **real bookable packages** (`IsDraft: false`, `IsSample: false`, `IsActive: true`, validating name, guest tier, and non-negative price).
    - Auto-generates unique tenant-scoped URL slugs from the package name when omitted and auto-formats `PriceDisplay` from `PriceCents` when omitted.
    - Enforces `VenueMembershipRoles.CanWrite` (`403 Forbidden` for `ReadOnly`), strict tenant isolation (`404 Not Found` across tenants), and writes a `SetupAuditEntry` on every mutation.
    - Deleting the last real active package immediately reverts the checklist `packages` step via existing live evaluation.
  - Venue Deposit & Balance Rules (`PUT /api/admin/setup/packages/payment-rules`, `RequireVenueAdmin`): updates `Tenant.PaymentRulesJson` (`DepositAmountCents`, `DepositNonRefundable`, `BalanceDueDaysBeforeEvent`) with validation and `SetupAuditEntry`.
  - Venue-Owned Extras / Add-Ons CRUD (`POST /api/admin/setup/addons`, `PUT /api/admin/setup/addons/{addOnId:guid}`, `DELETE /api/admin/setup/addons/{addOnId:guid}`, `RequireVenueAdmin`):
    - Manages tenant-owned `VenueAddOn` rows (`Flat`, `PerHour`, `PerGuest`, `Quantity` pricing models), supporting draft saving, sample marking, publishing real active add-ons, tenant isolation, `ReadOnly` guard, and `SetupAuditEntry`.
- **Sample & Draft Package Non-Bookability Enforcement** *(Risk: High defense-in-depth)*:
  - `StorefrontCatalogService`: `GetStorefrontSnapshotAsync` and `GetPublicPackagesAsync` exclude any `EventPackage` where `IsSample || IsDraft`.
  - `PaymentService`: `CreateCheckoutSessionAsync` rejects checkout attempts targeting a sample or draft package by `PackageId` or by `PackageName` (`400 Bad Request`).
  - `PackageModelerService`: `SaveModelAsync` rejects saving a package estimate referencing a sample or draft `EventPackage` (`400 Bad Request`).
  - `CustomerPortalService`: `GetOverviewAsync` excludes sample/draft packages from `AvailablePackages`, and `UpdateReservationOptionsAsync` rejects selecting a sample or draft `EventPackage` (`400 Bad Request`).
- **Guided Packages, Pricing & Add-Ons UI** (`VenueAdminSetupPackages.razor`, `VenueAdminSetupPackages.razor.css`):
  - Mobile-first pure CSS Grid/Flexbox page at `/admin/setup/packages` using `app.css` tokens only (`ZC1001`–`ZC1005` clean).
  - Surfaces the unmistakable **Venue-vs-SaaS Fee Disclosure**, venue deposit/balance rules form, starter package examples, package list with Bookable/Draft/Sample badges, Save Draft & Publish Bookable Package actions, and venue-owned extras/add-ons section with pricing model selector and starter examples.
  - Enforces disabled controls + read-only notice when `!CanEdit`.
- **Automated Tests** (`Slice110SetupPackagesTests.cs`): xUnit + SQLite integration tests + bUnit UI tests covering every Gherkin scenario.

### Out of Scope
- Per-package custom payment schedules (uses existing venue-level deposit/balance rules in `TenantPaymentRules`).
- Contract template upload (Slice 111), Languages (Slice 112), and Stripe Connect onboarding (Slice 113).
- Schema changes / DDL (`EventPackage.IsSample`, `EventPackage.IsDraft`, `EventPackage.DurationLabel`, `EventPackage.Description`, and `VenueAddOn` table were created in Slice 106).
- Playwright visual diff against `oasisgrandhall.com` (new `/admin/setup/packages` route has no Oasis counterpart; verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit).

### Target Files
> Only these files may be created or modified in this slice.
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs` *(update `SetupStepCatalog` routes for `packages` and `addons` -> `/admin/setup/packages`)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupPackagesModels.cs` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupPackages.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupPackages.razor.css` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/SetupPackagesService.cs` *(new)*
- `src/ZeroCoolVenue.Web/Features/Setup/SetupPackagesEndpoints.cs` *(new)*
- `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontCatalogService.cs` *(exclude `IsSample || IsDraft` from public storefront packages)*
- `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs` *(reject `IsSample || IsDraft` packages at checkout by ID or Name)*
- `src/ZeroCoolVenue.Web/Features/PackageModeler/PackageModelerService.cs` *(reject `IsSample || IsDraft` packages when saving models)*
- `src/ZeroCoolVenue.Web/Features/Portal/CustomerPortalService.cs` *(exclude `IsSample || IsDraft` packages in portal overview and reservation updates)*
- `src/ZeroCoolVenue.Web/Program.cs` *(register `ISetupPackagesService` and map `MapSetupPackagesEndpoints`)*
- `tests/ZeroCoolVenue.Tests/Setup/Slice110SetupPackagesTests.cs` *(new)*

---

## 2. Reference, Routes & Design Tokens

- **Route(s)**: `/admin/setup/packages`
- **Reference counterpart**: None (internal guided onboarding UI; Oasis storefront routes untouched when packages are real/published)
- **CSS Gate**: Deterministic checks `ZC1001`–`ZC1005` via `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-110.md -CssChecksOnly`
- **Tokens to use** (from `wwwroot/css/app.css`):
  - Colors/surfaces: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--section-about-bg`, `--surface-warm`
  - Spacing: `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`
  - Typography & shape: `--font-heading`, `--font-body`, `--card-radius`, `--btn-radius`, `--transition-smooth`

---

## 3. Contracts & API Endpoints

### Service Interface (`ISetupPackagesService`)
```csharp
public interface ISetupPackagesService
{
    Task<SetupResult<SetupPackagesOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPackageItemDto>> CreatePackageAsync(
        SaveSetupPackageRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPackageItemDto>> UpdatePackageAsync(
        Guid packageId,
        SaveSetupPackageRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPackagesOverviewDto>> DeletePackageAsync(
        Guid packageId,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPaymentRulesDto>> UpdatePaymentRulesAsync(
        UpdateSetupPaymentRulesRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupAddOnItemDto>> CreateAddOnAsync(
        SaveSetupAddOnRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupAddOnItemDto>> UpdateAddOnAsync(
        Guid addOnId,
        SaveSetupAddOnRequest request,
        CancellationToken cancellationToken = default);

    Task<SetupResult<SetupPackagesOverviewDto>> DeleteAddOnAsync(
        Guid addOnId,
        CancellationToken cancellationToken = default);
}
```

### Endpoints (`SetupPackagesEndpoints`)
- `GET /api/admin/setup/packages` (`RequireVenueReadOnly`)
- `POST /api/admin/setup/packages` (`RequireVenueAdmin`)
- `PUT /api/admin/setup/packages/{packageId:guid}` (`RequireVenueAdmin`)
- `DELETE /api/admin/setup/packages/{packageId:guid}` (`RequireVenueAdmin`)
- `PUT /api/admin/setup/packages/payment-rules` (`RequireVenueAdmin`)
- `POST /api/admin/setup/addons` (`RequireVenueAdmin`)
- `PUT /api/admin/setup/addons/{addOnId:guid}` (`RequireVenueAdmin`)
- `DELETE /api/admin/setup/addons/{addOnId:guid}` (`RequireVenueAdmin`)

---

## 4. Behavior (Gherkin Scenarios)

```gherkin
Feature: Guided Packages, Pricing & Add-Ons Setup Step and Sample Non-Bookability

  Scenario: Draft and sample packages can be saved incrementally without completing the packages step
    Given an authenticated Venue Manager on an unpublished venue tenant
    When they create an EventPackage with IsDraft true and only a Name provided
    Then the package is persisted as a draft with an auto-generated slug and SetupAuditEntry
    And the setup checklist keeps the packages step in InProgress (not Complete)
    When they update that package with real pricing and set IsDraft false and IsSample false
    Then the setup checklist automatically marks the packages step as Complete

  Scenario: Sample and draft packages are never exposed on the storefront or bookable in checkout, modeler, or portal
    Given a published venue tenant with one real active package, one active sample package, and one active draft package
    When StorefrontCatalogService.GetPublicPackagesAsync is called
    Then only the real active package is returned
    When PaymentService.CreateCheckoutSessionAsync is called with the sample package ID or draft package name
    Then checkout is rejected with 400 Bad Request
    When PackageModelerService.SaveModelAsync or CustomerPortalService.UpdateReservationOptionsAsync targets the sample package ID
    Then the request is rejected with 400 Bad Request

  Scenario: Deleting the last real active package immediately reverts the packages checklist step
    Given a venue tenant with a single real active package
    When an authenticated Venue Manager deletes that package via DeletePackageAsync
    Then the package is removed with a SetupAuditEntry
    And the setup checklist reverts the packages step from Complete to NotStarted
    And attempting to delete a package belonging to another tenant returns 404 Not Found

  Scenario: Venue-owned extras and add-ons support Flat, PerHour, PerGuest, and Quantity pricing and complete the addons step
    Given an authenticated Venue Manager on an unpublished venue tenant
    When they create an active non-sample VenueAddOn with PricingModel PerHour and UnitPriceCents 25000
    Then the add-on is persisted with a SetupAuditEntry
    And the setup checklist marks the addons step as Complete
    And invalid pricing models or negative prices are rejected with 400 Bad Request

  Scenario: Updating venue deposit rules validates bounds and records an audit entry
    Given an authenticated Venue Manager
    When they call UpdatePaymentRulesAsync with DepositAmountCents 75000, DepositNonRefundable true, and BalanceDueDaysBeforeEvent 45
    Then Tenant.PaymentRulesJson is updated and returned in GetOverviewAsync along with the venue-vs-SaaS fee disclosure
    And negative deposits or out-of-range balance days are rejected with 400 Bad Request

  Scenario: Read-only venue members can view guided packages and add-ons but cannot mutate them
    Given an authenticated ReadOnly member of a venue tenant
    When they call CreatePackageAsync, UpdatePaymentRulesAsync, or CreateAddOnAsync
    Then the service rejects the request with 403 Forbidden
    And VenueAdminSetupPackages renders disabled controls with a read-only notice

  Scenario: Guided Packages UI renders fee disclosure, starter examples, sample warnings, and add-on controls
    Given VenueAdminSetupPackages renders with one sample package, one active add-on, and starter examples
    Then it displays the venue-vs-SaaS 100% direct-to-venue Stripe fee disclosure
    And it displays the sample-package non-bookable warning and starter example buttons
    And clicking Use Example pre-fills the package form for editing
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice 110 spec finalized (`Type: UI`, `Risk: High`, routes, contracts, non-bookability guards, tokens, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models, `SetupPackagesService`, `SetupPackagesEndpoints`, non-bookability guards, `VenueAdminSetupPackages`, and DI wiring
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -m:1 --no-restore -warnaserror`, `dotnet test`, and `verify-slice.ps1 -SlicePath .ai\slices\slice-110.md -CssChecksOnly` all green
- [x] **Stage 6 (Review & Audit)**: Pass-1 local diff review (`qwen3:8b` `16384` + `gemma4:e4b` + `llama3.1:8b`) + Pass-2 architectural/security audit (`Risk: High`), mark `Done`, commit, and run `.\.ai\update-repo-map.ps1`
