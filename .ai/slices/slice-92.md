# Slice 92: Opt-In Owner-Level Public Locations Directory (`/locations`)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(read-only anonymous public directory double-gated by `MultiVenue:EnableOwnerPublicLanding` and explicit per-venue `IncludeInOwnerPublicDirectory` opt-in; strictly scoped to the current venue's primary owner; zero cross-owner discovery and zero shared bookings)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full `dotnet test`) -> Stage 6 (`gemma4:e4b` Pass-1 review; `Risk: Low` gate)

---

## 1. Scope & Target Files

### In Scope
- **Per-Venue Opt-In Setting (`TenantThemeConfig`, `VenueBrandingDto`, `VenueAdminService`, `VenueAdminDashboard.razor`)**:
  - Add optional `bool IncludeInOwnerPublicDirectory = false` to `TenantThemeConfig` and `VenueBrandingDto` (defaults to `false`, zero DB schema migration, zero impact on existing sites).
  - Add opt-in checkbox in `VenueAdminDashboard.razor` (`"List this location on my public Locations directory (/locations)"`).
- **Owner Public Locations Directory Service & Endpoint (`OwnerLocationsModels.cs`, `OwnerLocationsDirectoryService.cs`, `OwnerLocationsEndpoints.cs`)**:
  - `GET /api/storefront/owner-locations` (`AllowAnonymous`):
    - Double-gated: returns `404 NotFound` unless BOTH `MultiVenueOptions.EnableOwnerPublicLanding == true` AND the active venue has `IncludeInOwnerPublicDirectory == true` AND the venue's primary owner has at least 2 active opted-in venues.
    - Returns ONLY active venues owned by the current venue's primary owner that have explicitly opted in (`IncludeInOwnerPublicDirectory == true`), each with Name, Tagline, Address/City, and independent primary public URL (`https://{primaryHost}/`).
    - Never exposes another owner's venues, inactive/lapsed venues, or non-opted-in sibling venues.
- **Public Directory Page (`OwnerLocationsPage.razor` + `.razor.css`)**:
  - Routes `@page "/locations"` and `@page "/{LangPrefix}/locations"`.
  - Renders luxury multi-location cards linking to each venue's independent storefront, or a clean disabled state when off/not opted in.

### Out of Scope
- Cross-owner directory or marketplace discovery.
- Shared calendars, shared availability, or cross-location booking.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/OwnerLocationsModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Storefront/OwnerLocationsDirectoryService.cs`
  - `src/ZeroCoolVenue.Web/Features/Storefront/OwnerLocationsEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/OwnerLocationsPage.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/OwnerLocationsPage.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/Slice92OwnerPublicDirectoryTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/locations` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests; existing Oasis storefront pages untouched)*
- **Scope blocks**: Owner public locations directory hero, location cards grid, and disabled callout
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Opt-In Owner-Level Public Locations Directory

  Scenario: Public locations directory is hidden (404) until config is enabled AND at least two of the owner's locations opt in
    Given an owner with Location A (Oasis Grand Hall) and Location B (Grandview Manor), plus separate Owner C (Sunset Pavilion)
    When public visitors query GET /api/storefront/owner-locations on Location A before opting in
    Then the response is 404 Not Found
    When Location A and Location B opt in via IncludeInOwnerPublicDirectory = true while Sunset Pavilion also opts in
    And public visitors query GET /api/storefront/owner-locations on Location A
    Then the response is 200 OK containing ONLY Location A and Location B with their independent public URLs (never Owner C's Sunset Pavilion)
    When MultiVenue:EnableOwnerPublicLanding is false
    Then GET /api/storefront/owner-locations returns 404 Not Found even when venues opted in

  Scenario: OwnerLocationsPage renders opted-in sibling location cards or disabled notice via bUnit
    Given OwnerLocationsPage rendered with IsEnabled = true and 2 locations
    Then it renders the "Our Locations" heading, both venue cards, and independent "Visit Venue Site" links
    Given OwnerLocationsPage rendered with IsEnabled = false
    Then it renders the disabled state with zero sibling location cards
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 92 scoped (`slice-92.md`, `Type: UI`, `Risk: Low`, double-gated opt-in owner locations directory, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement opt-in flag wiring, `OwnerLocationsDirectoryService`, `OwnerLocationsEndpoints`, and `OwnerLocationsPage.razor/.css`
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, deterministic CSS checks ZC1001–ZC1005, and full `dotnet test` (525/525 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local review (`gemma4:e4b` PASS), commit `slice-92`, refresh `.ai/repo-map.md`, and push
