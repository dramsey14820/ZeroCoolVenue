# Slice 90: Self-Serve Owner "Add Location" SaaS Checkout & Multi-Venue Bundle Pricing Config

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(provisions new tenant + primary owner membership + per-venue SaaS subscription from an authenticated owner session; gated by `MultiVenue:AllowSelfServeVenueCreation`, `RequireVenueOwner`, and ZeroCoolVenue software-fee-only pricing seam)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full `dotnet test`) -> Stage 6 (`gemma4:e4b` Pass-1 + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Configuration (`appsettings.json`)**:
  - Add `MultiVenue` section (`AllowSelfServeVenueCreation: true`, `EnableOwnerPublicLanding: true`) while preserving fail-closed `false` C# defaults on `new MultiVenueOptions()`.
  - Add `SaasBilling` section (`BillingMode: "PerVenue"`, `PricingTiers` containing `standard-venue` [1 venue, `$99/mo`, 0% off] and `multi-venue-bundle` [2+ venues, `$99/mo` base, `15%` off = `$84.15/mo`]).
- **Self-Serve Location Checkout Service & Endpoints (`SelfServeLocationModels.cs`, `SelfServeLocationService.cs`, `SelfServeLocationEndpoints.cs`)**:
  - `GET /api/admin/locations/quote` (`RequireVenueOwner`): returns `SelfServeLocationQuoteResponse` with `SelfServeEnabled`, current/projected venue count, and `SaasPricingQuoteDto` from `ISaasBillingService.QuoteForVenue(currentCount + 1)`.
  - `POST /api/admin/locations/checkout` (`RequireVenueOwner`):
    - Enforces `MultiVenueOptions.AllowSelfServeVenueCreation == true` (`403 Forbidden` when disabled).
    - Enforces `AcceptedSaasTerms == true` (`400 BadRequest` otherwise).
    - Enforces caller holds `Owner` role on the active venue (denies `Manager`, `ReadOnly`, `VenueCustomer`, `Vendor` with `403`).
    - Delegates provisioning cleanly to `IPlatformMultiVenueService.AddVenueForExistingOwnerAsync` with the quoted `PlanCode` so fresh defaults (English-only, empty content, empty venue Stripe config, independent per-venue `VenueSubscription`) are identical to platform-admin creation.
    - Never moves or touches venue customer payments/Stripe accounts — collects ZeroCoolVenue SaaS fee only.
- **Self-Serve Add Location UI (`VenueAdminAddLocation.razor` + `.razor.css`, `VenueAdminNav.razor`)**:
  - `@page "/admin/locations/add"` (`@attribute [Authorize(Policy = AppPolicies.RequireVenueOwner)]`).
  - Displays live SaaS pricing quote card (plan name, multi-venue bundle discount badge, effective monthly SaaS fee, software-fee-only disclaimer), location form, terms acceptance, and explicit `"Open New Location Admin"` link (`/admin?venue={slug}`) after creation.
  - Conditional `"Add Location"` link (`data-testid="add-location-link"`) inside `VenueAdminNav.razor`'s `.venue-context-bar` ONLY when `MultiVenueOptions.AllowSelfServeVenueCreation == true` AND caller's role on the active venue is `Owner` (keeps `[data-testid='venue-admin-nav']` at exact 13 links).

### Out of Scope
- Live external Stripe Billing Checkout redirect wiring (handled behind the `ISaasBillingService` provider seam; Stub confirms immediately).
- Cloning settings from an existing location (Slice 91).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/SelfServeLocationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/SelfServeLocationService.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/SelfServeLocationEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminAddLocation.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminAddLocation.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/Slice90SelfServeAddLocationTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/appsettings.json`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor.css`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin/locations/add` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests)*
- **Scope blocks**: SaaS pricing quote card, self-serve add-location form, success handoff callout, and `.venue-add-location-link` inside `.venue-context-bar`
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`, `--transition-smooth`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Self-Serve Owner Add Location Checkout and Multi-Venue Bundle Pricing

  Scenario: Existing single-venue owner sees multi-venue bundle quote and provisions a second location via self-serve checkout
    Given MultiVenue:AllowSelfServeVenueCreation is true and SaasBilling:PricingTiers includes a 15% multi-venue-bundle tier for 2+ venues
    And an owner owns Oasis Grand Hall (1 active venue)
    When the owner calls GET /api/admin/locations/quote
    Then SelfServeEnabled is true, ProjectedVenueCount is 2, PlanCode is "multi-venue-bundle", DiscountPercent is 15, and EffectiveMonthlyPriceCentsPerVenue is 8415
    When the owner calls POST /api/admin/locations/checkout with AcceptedSaasTerms = true for "Riverfront Ballroom" ("riverfront-ballroom")
    Then the response is 201 Created with a fresh Venue, Active VenueSubscription at 8415 cents/month, and CheckoutSessionId
    And the owner immediately has Owner access to both oasis-grand-hall and riverfront-ballroom without re-logging in

  Scenario: Self-serve checkout enforces config gate, terms acceptance, and Owner-only authorization
    Given MultiVenue:AllowSelfServeVenueCreation is false
    When an Owner calls POST /api/admin/locations/checkout
    Then the response is 403 Forbidden
    Given MultiVenue:AllowSelfServeVenueCreation is true
    When a Manager or ReadOnly staff member calls POST /api/admin/locations/checkout
    Then the response is 403 Forbidden
    When an Owner calls POST /api/admin/locations/checkout with AcceptedSaasTerms = false
    Then the response is 400 Bad Request

  Scenario: VenueAdminAddLocation renders live bundle quote card and form cleanly via bUnit
    Given VenueAdminAddLocation rendered with a 15% multi-venue bundle quote
    Then it displays the bundle discount badge, effective monthly SaaS fee, software-fee-only disclaimer, and submit button
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 90 scoped (`slice-90.md`, `Type: UI`, `Risk: High`, self-serve checkout + bundle pricing config, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement `appsettings.json` config, `SelfServeLocationModels/Service/Endpoints`, `VenueAdminAddLocation.razor/.css`, and `VenueAdminNav` link
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, deterministic CSS checks ZC1001–ZC1005, and full `dotnet test` (521/521 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local review (`gemma4:e4b` PASS), Pass-2 Audit (`Risk: High` PASS), commit `slice-90`
