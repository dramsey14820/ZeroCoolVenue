# Slice 86: Platform-Admin Add/Link Venue Flow & Per-Venue SaaS Subscription Billing Seam

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `venue_subscriptions` table, configurable `SaasBillingOptions` pricing seam, independent per-venue subscription lapse handling, platform-admin add-venue-for-existing-owner and link-existing-venue flows, and SuperAdmin UI panels)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full test suite) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Per-Venue SaaS Billing Seam & Entity (`SaasBillingModels.cs`, `VenueSubscription.cs`, `SaasBillingService.cs`, `AppDbContext.cs`, `DatabaseInitializer.cs`)**:
  - `SaasBillingOptions` (`SectionName = "SaasBilling"`): policy default `BillingMode = "PerVenue"`, configurable `PricingTiers` keyed by `PlanCode` and `MinVenueCount`/`MaxVenueCount`/`DiscountPercent`, `SuspendTenantOnLapse = true` (per-venue isolation — never suspends sibling venues).
  - `VenueSubscription` platform entity (`venue_subscriptions` table, unique `ux_venue_subscriptions_tenant_id` on `tenant_id`, idempotent PostgreSQL DDL in `DatabaseInitializer.NpgsqlVenueSubscriptionsSchemaStatements`).
  - `ISaasBillingService`: `QuoteForVenue(ownerVenueCount, planCode)`, `StartVenueSubscriptionAsync(tenantId, billingOwnerUserId, planCode)`, `GetVenueSubscriptionAsync(tenantId)`, `UpdateSubscriptionStatusAsync(tenantId, request)`.
  - Lapsing Venue B's subscription suspends ONLY Venue B (`IsActive = false`, evicts Venue B cache) and leaves Venue A 100% active and unaffected.
- **Platform-Admin Add/Link Venue Service & Endpoints (`PlatformMultiVenueModels.cs`, `PlatformMultiVenueService.cs`, `PlatformMultiVenueEndpoints.cs`, `PlatformAdminService.cs`)**:
  - Policy default `MultiVenueOptions.AllowSelfServeVenueCreation = false` (platform-admin-assisted initially; data model and services do not assume admin-assisted creation so self-serve can be enabled later).
  - `POST /api/superadmin/owners/venues` (`RequireAdministrator`): creates a fresh venue (default theme/rules, English-only localization, fresh empty Stripe/provider config, public routing domain `{slug}.{PlatformBaseDomain}` or custom host), links it to an existing owner account (`Owner`, `IsPrimaryOwner = true`) without duplicating the user, and starts its independent per-venue subscription through `ISaasBillingService`.
  - `GET/POST/DELETE /api/superadmin/tenants/{tenantId}/memberships`: view linked owners/staff, link an existing user to an existing venue, and unlink with last-owner / last-venue protection.
  - `GET /api/superadmin/owners`, `GET/PATCH /api/superadmin/tenants/{tenantId}/subscription`, `GET /api/superadmin/billing/quote`.
  - `PlatformAdminService.ProvisionTenantAsync` also starts the newly provisioned tenant's per-venue subscription when `ISaasBillingService` is available.
- **SuperAdmin UI Panels (`SuperAdminAddVenuePanel.razor/.css`, `SuperAdminTenantBillingAndOwnersPanel.razor/.css`, `SuperAdminDashboard.razor`, `SuperAdminTenantDetail.razor`)**:
  - Mounted conditionally via `IServiceProvider` on `/superadmin` (Add Location for Existing Owner) and `/superadmin/tenants/{TenantId}` (Linked Owners/Memberships + Per-Venue SaaS Subscription Status & Lapse/Activate controls), preserving all existing SuperAdmin bUnit assertions.

### Out of Scope
- Self-serve owner checkout for adding a new location (follow-up once pricing is settled; gated by `MultiVenueOptions.AllowSelfServeVenueCreation`).
- Merging two separate existing owner accounts.
- Copying/cloning content or settings between locations.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SaasBillingModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/PlatformMultiVenueModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueSubscription.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/SaasBillingService.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformMultiVenueService.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformMultiVenueEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminAddVenuePanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminAddVenuePanel.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantBillingAndOwnersPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantBillingAndOwnersPanel.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/Slice86AddVenueAndBillingTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminService.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/superadmin`, `/superadmin/tenants/{TenantId}` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests; existing Oasis storefront routes untouched)*
- **Scope blocks**: SuperAdmin Add-Venue-to-Owner panel and Tenant Linked Owners + SaaS Subscription panel
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Platform-Admin Add/Link Venue Flow and Per-Venue SaaS Billing Seam

  Scenario: Platform admin creates a second fresh venue linked to an existing owner with its own routing and subscription
    Given an existing single-venue owner of Oasis Grand Hall
    When Platform Admin posts to POST /api/superadmin/owners/venues for "Sister Hall" (slug "sister-hall")
    Then a fresh active venue is created with English-only localization, empty provider config, public domain "sister-hall.zerocoolvenue.com", and an active per-venue subscription
    And the owner immediately sees both Oasis Grand Hall and Sister Hall in GET /api/auth/venues and can switch to Sister Hall without re-logging in

  Scenario: Pricing configuration seam resolves per-venue standard pricing by default and supports multi-venue bundle tiers via config
    Given SaasBillingOptions configured with a standard tier (1+ venues) and a bundle tier (2+ venues, 20% discount)
    When QuoteForVenue is called for venue count 1 vs venue count 2
    Then venue count 1 quotes standard full price and venue count 2 resolves the configured multi-venue discount without code changes

  Scenario: Lapsing one location's SaaS subscription suspends only that location and leaves sibling locations untouched
    Given an owner with active Venue A (Oasis Grand Hall) and active Venue B (Sister Hall), each with its own VenueSubscription
    When Platform Admin updates Venue B's subscription status to Lapsed via PATCH /api/superadmin/tenants/{venueBId}/subscription
    Then Venue B becomes suspended (404 on Venue B public storefront and 403 on ?venue=sister-hall)
    And Venue A remains 100% active (200 OK on Venue A storefront and Venue A admin)

  Scenario: Platform admin can link an existing venue to an owner and SuperAdmin panels render cleanly via bUnit
    Given an existing venue and an existing owner user
    When Platform Admin posts to POST /api/superadmin/tenants/{tenantId}/memberships
    Then the membership is created and listed in GET /api/superadmin/tenants/{tenantId}/memberships
    And SuperAdminAddVenuePanel and SuperAdminTenantBillingAndOwnersPanel render owner/billing controls cleanly in bUnit
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 86 scoped (`slice-86.md`, `Type: UI`, `Risk: High`, add/link venue flow, per-venue SaaS billing seam, independent lapse handling, SuperAdmin UI, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement `VenueSubscription`, `SaasBillingService`, `PlatformMultiVenueService`, endpoints, and SuperAdmin panels
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, deterministic CSS checks ZC1001–ZC1005, and full `dotnet test` (508/508 green)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` + 3/3 `gemma4:e4b` PASS), Pass-2 Audit (`Risk: High`) PASS, commit `slice-86`
