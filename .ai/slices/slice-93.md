# Slice 93: Platform Admin Languages Scroll-to-Strings & Clickable Metric Directory Tables

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(read-only Platform Admin directory queries + UI views gated by existing `AppPolicies.RequireAdministrator`, plus a tiny client-side scroll helper; zero schema migrations and zero public storefront changes)*
- **Owner / Stage**: Stage 2 (Gemini Medium/High — hybrid override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini in chat — hybrid override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full `dotnet test`) -> Stage 6 (`qwen3:8b` / `gemma4:e4b` Pass-1 review; `Risk: Low` gate)

---

## 1. Scope & Target Files

### In Scope
1. **Languages Page Scroll to UI Chrome Strings (`SuperAdminLanguages.razor`, `site-chrome.js`)**:
   - Add `id="salang-strings-section"` to the UI Chrome Strings `<section>` in `SuperAdminLanguages.razor`.
   - Add a small helper `window.zeroCoolScrollToElement(elementId)` in `site-chrome.js` that calls `el.scrollIntoView({ behavior: 'smooth', block: 'start' })` (respecting `prefers-reduced-motion`).
   - When the Platform Administrator clicks any configured language's **Manage UI Strings** button (`SelectUiStringsLanguageAsync`), flag a pending scroll and invoke `zeroCoolScrollToElement("salang-strings-section")` in `OnAfterRenderAsync` once the UI Chrome Strings section renders/updates.
2. **Clickable SuperAdmin Dashboard Metric Cards (`SuperAdminDashboard.razor`, `SuperAdminDashboard.razor.css`)**:
   - Convert the 5 metric cards (`Total Tenants`, `Active Tenants`, `Suspended Tenants`, `Venue Admins`, `Venue Customers`) into accessible clickable `<a class="metric-card metric-card--link">` links pointing to:
     - `/superadmin/directory/tenants`
     - `/superadmin/directory/active-tenants`
     - `/superadmin/directory/suspended-tenants`
     - `/superadmin/directory/venue-admins`
     - `/superadmin/directory/venue-customers`
   - Preserve all existing `SuperAdminDashboardTests` assertions (do not add extra `a.btn-luxury.btn-luxury--outline` elements).
3. **Platform Admin Directory Tables & Record Detail Viewer (`PlatformDirectoryModels.cs`, `PlatformDirectoryService.cs`, `PlatformAdminEndpoints.cs`, `SuperAdminDirectory.razor`, `SuperAdminDirectory.razor.css`)**:
   - New read-only `IPlatformDirectoryService` + `/api/superadmin/directory/*` endpoints (`RequireAdministrator`):
     - `GET /api/superadmin/directory/tenants?status=all|active|suspended`
     - `GET /api/superadmin/directory/venue-admins`
     - `GET /api/superadmin/directory/venue-admins/{userId:guid}`
     - `GET /api/superadmin/directory/venue-customers`
     - `GET /api/superadmin/directory/venue-customers/{userId:guid}`
   - Interactive Blazor page `@page "/superadmin/directory/{Category}"` with:
     - Category tabs for all 5 views + live search filter.
     - Semantic data table with extensible `Actions` column ready for future management features.
     - Clicking any row or its `View Details` button loads and displays the full read-only detail panel for that record:
       - **Tenant**: full profile, primary domain, seat usage, domains list, and link to `/superadmin/tenants/{Id}` (`Open Full Management`).
       - **Venue Admin**: profile, email, phone, status, created timestamp, and linked venue memberships/roles with links to each tenant.
       - **Venue Customer**: profile, email, phone, venue tenant link, status, created timestamp, and activity summary (leads, tours, reservations, payments count, total paid).

### Out of Scope
- Destructive or mutating management actions inside the directory tables (deferred to a future slice; tables are structured with an `Actions` column to support them later).
- Changes to public storefront pages or Oasis Grand Hall visual layout.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/PlatformDirectoryModels.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformDirectoryService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDirectory.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDirectory.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/Slice93SuperAdminDirectoryAndScrollTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/site-chrome.js`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminLanguages.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor.css`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Contracts (`PlatformDirectoryModels.cs`)
```csharp
public static class PlatformDirectoryCategories
{
    public const string Tenants = "tenants";
    public const string ActiveTenants = "active-tenants";
    public const string SuspendedTenants = "suspended-tenants";
    public const string VenueAdmins = "venue-admins";
    public const string VenueCustomers = "venue-customers";
}

public sealed record PlatformVenueAdminSummaryDto(
    Guid UserId,
    string FullName,
    string Email,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    int VenueCount,
    string PrimaryVenueSummary);

public sealed record PlatformVenueAdminMembershipItemDto(
    Guid TenantId,
    string TenantName,
    string TenantSlug,
    string Role,
    bool IsPrimaryOwner,
    bool IsActive);

public sealed record PlatformVenueAdminDetailDto(
    Guid UserId,
    string FullName,
    string Email,
    string? PhoneNumber,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<PlatformVenueAdminMembershipItemDto> Memberships);

public sealed record PlatformVenueCustomerSummaryDto(
    Guid UserId,
    string FullName,
    string Email,
    Guid TenantId,
    string TenantName,
    string TenantSlug,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    int TourCount,
    int ReservationCount);

public sealed record PlatformVenueCustomerDetailDto(
    Guid UserId,
    string FullName,
    string Email,
    string? PhoneNumber,
    Guid TenantId,
    string TenantName,
    string TenantSlug,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    int LeadCount,
    int TourCount,
    int ReservationCount,
    int PaymentCount,
    long TotalPaidCents);

public interface IPlatformDirectoryService
{
    Task<PlatformResult<IReadOnlyList<TenantSummaryResponse>>> GetTenantsAsync(
        string? statusFilter = null,
        CancellationToken cancellationToken = default);
    Task<PlatformResult<IReadOnlyList<PlatformVenueAdminSummaryDto>>> GetVenueAdminsAsync(
        CancellationToken cancellationToken = default);
    Task<PlatformResult<PlatformVenueAdminDetailDto>> GetVenueAdminByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
    Task<PlatformResult<IReadOnlyList<PlatformVenueCustomerSummaryDto>>> GetVenueCustomersAsync(
        CancellationToken cancellationToken = default);
    Task<PlatformResult<PlatformVenueCustomerDetailDto>> GetVenueCustomerByIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
```

### Visual & CSS Gate Compliance
- **Route(s)**: `/superadmin`, `/superadmin/languages`, `/superadmin/directory/{Category}` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests; existing Oasis storefront pages untouched)*
- **Scope blocks**: SuperAdmin clickable metric cards, SuperAdmin directory table & detail panel
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--surface-warm`, `--section-about-bg`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--btn-radius`, `--card-radius`, `--container-max`, `--transition-smooth`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Platform Admin Languages Scroll & Clickable Metric Directory Views

  Scenario: Clicking Manage UI Strings on a configured language scrolls to the UI Chrome Strings section
    Given the Platform Administrator is on /superadmin/languages with en-US and es-US configured
    When they click the "Manage UI Strings" button for es-US
    Then the UI Chrome Strings panel renders with id "salang-strings-section" for es-US
    And the client-side scroll helper "zeroCoolScrollToElement" is invoked with "salang-strings-section"

  Scenario: SuperAdmin dashboard metric cards link to their corresponding directory table routes
    Given the Platform Administrator loads /superadmin with tenants, venue admins, and venue customers
    Then the 5 metric cards render as clickable links to:
      | Card              | Href                                       |
      | Total Tenants     | /superadmin/directory/tenants              |
      | Active Tenants    | /superadmin/directory/active-tenants       |
      | Suspended Tenants | /superadmin/directory/suspended-tenants    |
      | Venue Admins      | /superadmin/directory/venue-admins         |
      | Venue Customers   | /superadmin/directory/venue-customers      |

  Scenario: Platform Admin directory endpoints enforce Administrator role and return filtered tables and record details
    Given seeded active and suspended tenants, a VenueAdmin with venue memberships, and a VenueCustomer with tours and reservations
    When an unauthenticated user or VenueAdmin calls GET /api/superadmin/directory/venue-admins
    Then the response is 401 Unauthorized or 403 Forbidden
    When an Administrator calls GET /api/superadmin/directory/tenants?status=active and ?status=suspended
    Then each response returns 200 OK containing only tenants matching that status
    When an Administrator calls GET /api/superadmin/directory/venue-admins/{userId} and /venue-customers/{userId}
    Then each response returns 200 OK with full profile details, memberships, or activity counts

  Scenario: SuperAdminDirectory renders the selected table and opens record details on click
    Given SuperAdminDirectory is rendered for category "venue-admins" or "venue-customers" or "tenants"
    When the Platform Administrator clicks a record row or its "View Details" button
    Then the record detail panel renders the selected record's full read-only information
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 93 scoped (`slice-93.md`, `Type: UI`, `Risk: Low`, contracts, Gherkin, target files)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement scroll helper, clickable metric cards, `PlatformDirectoryService`, endpoints, and `SuperAdminDirectory.razor/.css`
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, deterministic CSS checks ZC1001–ZC1005 (`verify-slice.ps1 -CssChecksOnly`), and full `dotnet test` (530/530 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local review (`gemma4:e4b` PASS; `Risk: Low` gate), commit `slice-93`, refresh `.ai/repo-map.md`
