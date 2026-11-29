# Slice 04: Platform Administrator Portal & Tenant Provisioning

- **Status**: `Done`
- **Risk**: `High` *(Adds `IPlatformAdminService`, provisions tenants/domains/initial `VenueAdmin` users, modifies `ITenantResolver` cache eviction, and exposes `/superadmin` + `/api/superadmin/*` -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Implement `IPlatformAdminService` / `PlatformAdminService` for global `Administrator` operations: platform-wide metrics & tenant listing, tenant detail retrieval, atomic new-tenant provisioning (tenant + primary domain + default theme/booking/payment JSON + initial `VenueAdmin` user), tenant configuration updates (`Name`, `TimeZoneId`, `MaxAdminSeats`, contact info), tenant activation/suspension with immediate `ITenantResolver` host+slug cache eviction, and domain mapping (add/remove domains).
- Expose `PlatformAdminEndpoints` under `/api/superadmin` guarded strictly by `AppPolicies.RequireAdministrator`.
- Extend `ITenantResolver` / `TenantResolver` with `EvictSlug(string slug)` so tenant suspension/updates evict both host and slug cache entries.
- Build Shared UI Static SSR pages `SuperAdminDashboard.razor` (`/superadmin`) and `SuperAdminTenantDetail.razor` (`/superadmin/tenants/{TenantId:guid}`) with `[Authorize(Policy = AppPolicies.RequireAdministrator)]` and pure CSS Grid/Flexbox mobile-first styling.

### Out of Scope
- Venue-level branding/team management (`/admin`, Slice 05), automated DNS/TLS verification (post-v1), SaaS subscription billing (post-v1), and email onboarding notifications (Slice 08).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/PlatformAdminModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor` & `SuperAdminDashboard.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor` & `SuperAdminTenantDetail.razor.css`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminService.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/PlatformAdminEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminDashboardTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantResolver.cs` *(add `void EvictSlug(string slug);`)*
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolver.cs` *(implement `EvictSlug(string slug)`)*
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using Microsoft.AspNetCore.Authorization` and `@using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `IPlatformAdminService` -> `PlatformAdminService` scoped; call `app.MapPlatformAdminEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `System.Text.Json`, `System.Text.RegularExpressions`, `Microsoft.AspNetCore.Authorization`, `Microsoft.AspNetCore.Identity`, `Microsoft.EntityFrameworkCore`
- Existing types: `AppRoles`, `AppPolicies`, `AppDbContext`, `Tenant`, `TenantDomain`, `ApplicationUser`, `IdentitySeeder`, `ITenantResolver`, `TenantThemeConfig`, `TenantBookingRules`, `TenantPaymentRules`.

### Contracts (`ZeroCoolVenue.Shared.UI.Features.PlatformAdmin`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public sealed record TenantDomainResponse(Guid Id, string HostName, bool IsPrimary, bool SslVerified);

public sealed record TenantSummaryResponse(
    Guid Id,
    string Name,
    string Slug,
    bool IsActive,
    string TimeZoneId,
    int MaxAdminSeats,
    int UsedAdminSeats,
    string? PrimaryHostName,
    DateTimeOffset CreatedAtUtc);

public sealed record TenantDetailResponse(
    Guid Id,
    string Name,
    string Slug,
    bool IsActive,
    string TimeZoneId,
    int MaxAdminSeats,
    int UsedAdminSeats,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<TenantDomainResponse> Domains);

public sealed record PlatformOverviewResponse(
    int TotalTenants,
    int ActiveTenants,
    int SuspendedTenants,
    int TotalVenueAdmins,
    int TotalVenueCustomers,
    IReadOnlyList<TenantSummaryResponse> Tenants);

public sealed record ProvisionTenantRequest(
    string Name,
    string Slug,
    string PrimaryHostName,
    string TimeZoneId,
    int MaxAdminSeats,
    string InitialAdminFullName,
    string InitialAdminEmail,
    string InitialAdminPassword,
    string? ContactPhone = null,
    string? ContactEmail = null,
    string? AddressLine = null,
    string? CityStateZip = null);

public sealed record UpdateTenantRequest(
    string Name,
    string TimeZoneId,
    int MaxAdminSeats,
    string? ContactPhone = null,
    string? ContactEmail = null,
    string? AddressLine = null,
    string? CityStateZip = null);

public sealed record SetTenantStatusRequest(bool IsActive);
public sealed record AddTenantDomainRequest(string HostName, bool IsPrimary = false, bool SslVerified = false);

public sealed record PlatformResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static PlatformResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static PlatformResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
}

public sealed record PlatformResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value)
{
    public static PlatformResult<T> Ok(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static PlatformResult<T> Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public interface IPlatformAdminService
{
    Task<PlatformOverviewResponse> GetOverviewAsync(CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDetailResponse>> GetTenantByIdAsync(Guid tenantId, CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDetailResponse>> ProvisionTenantAsync(ProvisionTenantRequest request, CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDetailResponse>> UpdateTenantAsync(Guid tenantId, UpdateTenantRequest request, CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDetailResponse>> SetTenantStatusAsync(Guid tenantId, SetTenantStatusRequest request, CancellationToken cancellationToken = default);
    Task<PlatformResult<TenantDomainResponse>> AddTenantDomainAsync(Guid tenantId, AddTenantDomainRequest request, CancellationToken cancellationToken = default);
    Task<PlatformResult> RemoveTenantDomainAsync(Guid tenantId, Guid domainId, CancellationToken cancellationToken = default);
}
```

### API Endpoints (`PlatformAdminEndpoints`)
All routes under `endpoints.MapGroup("/api/superadmin").RequireAuthorization(AppPolicies.RequireAdministrator)`:
- `GET /api/superadmin/overview` -> `200 OK` (`PlatformOverviewResponse`)
- `GET /api/superadmin/tenants/{tenantId:guid}` -> `200 OK` (`TenantDetailResponse`) or `404`
- `POST /api/superadmin/tenants` -> `201 Created` (`/api/superadmin/tenants/{id}`, `TenantDetailResponse`), `400`, or `409`
- `PUT /api/superadmin/tenants/{tenantId:guid}` -> `200 OK` (`TenantDetailResponse`), `400`, or `404`
- `PATCH /api/superadmin/tenants/{tenantId:guid}/status` -> `200 OK` (`TenantDetailResponse`) or `404`
- `POST /api/superadmin/tenants/{tenantId:guid}/domains` -> `201 Created` (`TenantDomainResponse`), `400`, `404`, or `409`
- `DELETE /api/superadmin/tenants/{tenantId:guid}/domains/{domainId:guid}` -> `204 No Content`, `400`, or `404`

### SQL Schema / Query & Validation Rules
- **No new tables or columns required**: reuses `tenants`, `tenant_domains`, `users`, `roles`, and `user_roles` from Slices 02–03.
- **Read queries**: Use `AsNoTracking()` for `GetOverviewAsync` and `GetTenantByIdAsync`. Compute `UsedAdminSeats` / `TotalVenueAdmins` / `TotalVenueCustomers` via `user_roles` joined to `roles` (`AppRoles.VenueAdmin`, `AppRoles.VenueCustomer`) and `users` (`IsActive == true` for seat usage).
- **Normalization & Validation**:
  - `Slug`: trim + lowercase; match `^[a-z0-9]+(?:-[a-z0-9]+)*$`, length 2–100.
  - `HostName`: trim + lowercase; must be a valid DNS hostname (`Uri.CheckHostName(host) == UriHostNameType.Dns`, no scheme/port/path/spaces, length 3–255).
  - `TimeZoneId`: must resolve via `TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _)`.
  - `MaxAdminSeats`: integer in `1..50`; on `UpdateTenantAsync`, reject with `400` if less than current active `VenueAdmin` count for that tenant.
- **Atomic Provisioning**:
  - Before writing, validate all inputs, validate `InitialAdminPassword` against `UserManager.PasswordValidators`, and verify uniqueness of `Slug`, `PrimaryHostName`, and `InitialAdminEmail` (return `409` on duplicate).
  - Seed default `ThemeJson` (`TenantThemeConfig`), `BookingRulesJson` (`TenantBookingRules`: Mon–Sat, 11–19, 60 min, 48h lead), `PaymentRulesJson` (`TenantPaymentRules`: 50000 cents, non-refundable, 30 days), and `ProviderConfigJson = "{}"`.
  - Wrap `Tenant` + `TenantDomain` + `ApplicationUser` + `VenueAdmin` role assignment in a transaction when `_dbContext.Database.IsRelational()`. If user/role creation fails, roll back (or delete the created tenant when non-relational) and return `400`.
- **Cache Eviction**: On `ProvisionTenantAsync`, `UpdateTenantAsync`, `SetTenantStatusAsync`, `AddTenantDomainAsync`, and `RemoveTenantDomainAsync`, evict affected hostname(s) via `_tenantResolver.EvictHost(...)` and slug via `_tenantResolver.EvictSlug(tenant.Slug)`.
- **Domain Removal Guard**: Reject `RemoveTenantDomainAsync` with `400` if the tenant has only one domain left. If removing the primary domain, promote the next remaining domain (ordered by `HostName`) to `IsPrimary = true`.
- **UI**: Static SSR `<EditForm>` with `FormName` and `[SupplyParameterFromForm]` (matching `Login.razor`), pure CSS Grid/Flexbox in `.razor.css`, `min-height: 44px` interactive controls, inject `IPlatformAdminService` only.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Platform Administrator Portal and Tenant Provisioning

  Scenario: Administrator provisions a new venue tenant with default config and initial VenueAdmin
    Given an authenticated Administrator user and seeded Identity roles
    When the Administrator sends POST "/api/superadmin/tenants" with valid Name, Slug, PrimaryHostName, TimeZoneId, MaxAdminSeats, and initial VenueAdmin credentials
    Then the response status code is 201 Created with the new TenantDetailResponse
    And the new tenant resolves on its PrimaryHostName with default ThemeJson, BookingRulesJson, and PaymentRulesJson
    And the initial VenueAdmin can sign in via POST "/api/auth/login" on the new tenant's host

  Scenario: Duplicate slug, hostname, or admin email returns 409 Conflict without partial records
    Given an existing tenant with slug "oasis-grand-hall" and domain "oasisgrandhall.com"
    When an Administrator attempts to provision a tenant reusing that slug, hostname, or an existing user email
    Then the response status code is 409 Conflict
    And no partial tenant, domain, or user record is created

  Scenario: Non-Administrator and anonymous callers are blocked from /api/superadmin endpoints
    Given an active VenueAdmin, an active VenueCustomer, and an anonymous client
    When each calls GET "/api/superadmin/overview" or POST "/api/superadmin/tenants"
    Then the anonymous client receives 401 Unauthorized
    And the VenueAdmin and VenueCustomer receive 403 Forbidden

  Scenario: Suspending a tenant immediately evicts cache and blocks storefront resolution
    Given an active tenant "Grandview Manor" resolving on "grandview.zerocoolvenue.com"
    When an Administrator sends PATCH "/api/superadmin/tenants/{id}/status" with IsActive = false
    Then the response status code is 200 OK with IsActive = false
    And a subsequent GET "/" on host "grandview.zerocoolvenue.com" returns 404 Not Found

  Scenario: Administrator updates tenant settings and manages tenant domains with guardrails
    Given an active tenant with 1 primary domain and 1 active VenueAdmin
    When the Administrator updates Name and MaxAdminSeats via PUT "/api/superadmin/tenants/{id}"
    And adds a secondary domain via POST "/api/superadmin/tenants/{id}/domains" and removes the original primary domain via DELETE
    Then the updated settings persist, the remaining domain is promoted to IsPrimary = true, and removing the last remaining domain returns 400 Bad Request

  Scenario: SuperAdminDashboard renders platform metrics and tenant overview via IPlatformAdminService
    Given IPlatformAdminService returns platform totals and two tenants (one active, one suspended)
    When SuperAdminDashboard is rendered in bUnit
    Then it displays the platform metric counts, both tenant names, seat usage, and active/suspended status badges
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate failing xUnit + FluentAssertions + bUnit tests covering all 6 Gherkin scenarios (`qwen2.5-coder:7b` + Gemini test-harness alignment)
- [x] **Green**: Implement `EvictSlug`, `PlatformAdminModels`, `PlatformAdminService`, `PlatformAdminEndpoints`, `SuperAdminDashboard`, `SuperAdminTenantDetail`, and `Program.cs` DI/endpoint wiring (`qwen2.5-coder:7b` timed out >240s -> Gemini escalation)
- [x] **Verify**: Pass `dotnet build -warnaserror` (0 warnings/0 errors) and `dotnet test` (27/27 passing)
- [x] **Pass-1 Review**: Local `qwen3.5:9b` timed out >180s near 8192 VRAM ceiling -> consolidated into Pass-2 Gemini full-diff audit
- [x] **Pass-2 Audit**: Full Slice 04 staged diff passed Gemini architectural & security sign-off (contact field length validation & null-forgiving removal applied)
