# Slice 84: Admin Venue Context Routing & Multi-Venue Switcher Chrome

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds authenticated URL/header venue context switching for `/admin` and `/api/admin`, SignalR circuit venue resolution, strict unauthorized-venue denial with zero silent redirect or tenant metadata leak, and the multi-venue switcher chrome across all admin pages)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Admin Venue Context Models & URL Helper (`AdminVenueContextModels.cs`)**:
  - `AdminVenueContextState(UserVenueSummaryDto? CurrentVenue, IReadOnlyList<UserVenueSummaryDto> AccessibleVenues, bool IsExplicitVenueSelected)` with computed `HasMultipleVenues => AccessibleVenues.Count > 1`.
  - `IAdminVenueContextService` (`GetAdminVenueContextAsync(CancellationToken)`).
  - Pure `AdminVenueUrlHelper`:
    - `TryGetRequestedVenueSlug(string? uriOrQuery, out string slug)` — extracts and validates `?venue={slug}` (`^[a-z0-9]+(?:-[a-z0-9]+)*$`, 2–100 chars).
    - `BuildAdminHref(string baseAdminPath, string? activeVenueSlug)` — appends `?venue={slug}` only when an explicit venue slug is active (preserving bare `/admin/*` URLs for single-venue owners).
    - `BuildSwitchFormAction(string? currentUri)` — strips query/fragment and normalizes entity-ID subpaths (e.g. `/admin/pages/{guid}` -> `/admin/pages`) so switching venues stays on the same admin section without landing on a foreign entity GUID.
    - `FormatVenueLabel(UserVenueSummaryDto venue)` — displays `"{Name} — {CityStateZip}"` when `CityStateZip` is populated, else `Name`.
- **Authenticated Admin Venue Context Resolution (`ITenantContext.cs`, `TenantContext.cs`, `AdminVenueContextMiddleware.cs`, `TenantCircuitHandler.cs`, `AdminVenueContextService.cs`, `AuthEndpoints.cs`, `Program.cs`)**:
  - Add `ClearTenant()` to `ITenantContext` / `TenantContext`.
  - Add `AdminVenueContextMiddleware` registered after `UseAuthentication()` and before `UseAuthorization()`:
    - Applies **strictly** to `/admin`, `/api/admin`, and `/api/auth/venues` — never to public storefront, checkout, webhook, portal, vendor, or superadmin routes.
    - Reads `?venue={slug}` (or `X-Venue-Slug` header on `/api/admin/*` and `/api/auth/venues`).
    - When authenticated and an explicit venue slug is requested:
      - Resolves tenant via `ITenantResolver.ResolveBySlugAsync(slug)`.
      - Verifies authorization via global `Administrator` (no `tenant_id` claim) OR `IVenueMembershipService.HasAccessAsync(userId, target.TenantId, VenueMembershipRoles.ReadOnly)`.
      - If authorized: calls `tenantContext.SetTenant(target)` so every downstream service and EF Core global query filter scopes automatically to that venue.
      - If unknown slug, inactive tenant, or unauthorized user: calls `tenantContext.ClearTenant()` and **denies** (`403 Forbidden` on `/api/admin/*`; `403` + `<AccessDenied />` on `/admin/*`) — **never silently redirects** to another venue and never leaks the target venue's name/branding.
  - Update `TenantCircuitHandler` to mirror `?venue={slug}` resolution + membership verification inside InteractiveServer SignalR circuits using `NavigationManager.Uri` + `AuthenticationStateProvider`.
  - Add `GET /api/auth/venues` (`RequireAuthorization()`) returning `AdminVenueContextState`.
- **Admin Chrome & Venue Switcher UI (`VenueAdminNav.razor`, `VenueAdminNav.razor.css`, `VenueAdminPages.razor`, `VenueAdminVendors.razor`, `VenueAdminDashboard.razor`)**:
  - Add an always-visible `venue-context-bar` (`data-testid="venue-context-bar"`) above `<nav data-testid="venue-admin-nav">` (keeping the exact 13 `<NavLink>` items inside `venue-admin-nav` so all existing bUnit assertions pass):
    - **Single-venue user**: renders a static `active-venue-indicator` pill (`Venue Name`, `CityStateZip` if set, and role badge) with **no switcher**.
    - **Multi-venue user (2+ venues)**: renders the `active-venue-indicator` pill **plus** an SSR-and-InteractiveServer-compatible `<form method="get">` switcher (`data-testid="venue-switcher"`) with venue name + city/location label + per-venue role, submitting a full GET reload so unsaved form edits from the previous venue are cleanly discarded (not silently carried over).
    - All 13 `VenueAdminNav` links (plus subpage links in `VenueAdminPages.razor` and `VenueAdminVendors.razor`) preserve `?venue={slug}` when active and omit it when bare `/admin` is used.
  - Remove the pre-existing duplicate `VenueLanguageSettingsPanel` block inside `VenueAdminDashboard.razor`'s `<header>` (lines 16–22).
- **Policy Defaults Surfaced**:
  - Single-venue owners notice zero URL or chrome disruption; owner public landing remains OFF (`MultiVenueOptions.EnableOwnerPublicLanding = false`); venue creation remains platform-admin-assisted (`AllowSelfServeVenueCreation = false`).

### Out of Scope
- Full endpoint-by-endpoint authorization audit & `ReadOnly` vs `Manager` split across all admin endpoints (Slice 85).
- Platform-admin add/link additional venue UI & SaaS subscription billing (Slice 86).
- Shared vendor sibling-venue approval & owner rollup reporting (Slices 87–88).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/AdminVenueContextModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/AdminVenueContextMiddleware.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/AdminVenueContextService.cs`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/Slice84AdminVenueSwitcherTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantCircuitHandler.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/AuthEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminPages.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests; existing Oasis storefront routes untouched)*
- **Scope blocks**: Admin venue context bar, static current-venue pill, and multi-venue switcher form in `VenueAdminNav`
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`, `--transition-smooth`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Admin Venue Context Routing and Multi-Venue Switcher

  Scenario: Single-venue owner sees static current-venue indicator, no switcher, and unchanged URLs
    Given a logged-in owner with membership at exactly one venue (Oasis Grand Hall)
    When VenueAdminNav renders on /admin
    Then the active venue indicator displays "Oasis Grand Hall" and no venue switcher form is rendered
    And all 13 navigation links retain bare /admin/* hrefs without a venue query parameter

  Scenario: Multi-venue owner sees venue switcher with location labels and switches context via URL
    Given a logged-in owner with memberships at Oasis Grand Hall (Oklahoma City) and Grandview Manor (Tulsa)
    When VenueAdminNav renders on /admin/pipeline?venue=grandview-manor
    Then the active venue indicator displays Grandview Manor and the venue switcher lists both locations with city labels
    And all 13 navigation links preserve ?venue=grandview-manor
    And switching from /admin/pages/{guid}?venue=oasis-grand-hall targets /admin/pages?venue=grandview-manor

  Scenario: Authenticated multi-venue owner switches venue on a single host via query/header without re-logging in
    Given an owner logged in once on oasisgrandhall.com who owns both oasis-grand-hall and grandview-manor
    When the owner calls GET /api/admin/settings?venue=grandview-manor and GET /api/admin/settings with X-Venue-Slug: grandview-manor
    Then both responses return 200 OK with Grandview Manor's settings while bare GET /api/admin/settings returns Oasis Grand Hall's settings
    And public storefront GET /api/storefront/snapshot?venue=grandview-manor ignores the override and still returns Oasis Grand Hall

  Scenario: Guessing or bookmarking an unauthorized or nonexistent venue slug is denied, never silently redirected
    Given an owner logged in on oasisgrandhall.com who is NOT a member of sunset-pavilion
    When the owner requests GET /api/admin/settings?venue=sunset-pavilion or GET /api/admin/settings?venue=does-not-exist
    Then both requests return 403 Forbidden (not 200 and not 302 redirect)
    And requesting GET /admin?venue=sunset-pavilion renders Access Denied with HTTP 403 (never redirecting to Oasis Grand Hall)
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 84 scoped (`slice-84.md`, `Type: UI`, `Risk: High`, URL/header/circuit venue context, switcher chrome, denial guard, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement admin venue context middleware, circuit handler updates, `IAdminVenueContextService`, `/api/auth/venues`, and `VenueAdminNav` switcher chrome
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, full `dotnet test` (499/499 green), and deterministic CSS checks ZC1001–ZC1005
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` `16384` + `gemma4:e4b` PASS), Pass-2 Audit (`Risk: High`) PASS, commit `slice-84`
