# Slice 05: Venue Admin Branding, Settings & Team Quota Management

- **Status**: `Done`
- **Risk**: `High` *(Adds `IVenueAdminService`, mutates tenant branding/booking/payment JSON, creates/deactivates `VenueAdmin` users with seat-quota and cross-tenant guards, and exposes `/admin` + `/api/admin/*` -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Implement `IVenueAdminService` / `VenueAdminService` scoped strictly to the resolved `_tenantContext.TenantId` for `VenueAdmin` (and global `Administrator` acting on the resolved host):
  - Read and update venue profile (`Name`, `TimeZoneId`, `ContactPhone`, `ContactEmail`, `AddressLine`, `CityStateZip`), white-label branding (`ThemeJson`: `Tagline`, `PrimaryColor`, `SecondaryColor`, `AccentColor`, `TextColor`, `HeadingFont`, `BodyFont`, `LogoUrl`, `FaviconUrl`), tour booking rules (`BookingRulesJson`), and payment rules (`PaymentRulesJson`), with immediate `ITenantResolver` host + slug cache eviction.
  - Read team roster + seat usage (`UsedAdminSeats / MaxAdminSeats`), add a new `VenueAdmin` user within the tenant's seat quota, and activate/deactivate existing `VenueAdmin` members in the same tenant with cross-tenant isolation, self-deactivation prevention, last-active-admin protection, and reactivation seat-quota enforcement.
- Expose `VenueAdminEndpoints` under `/api/admin` protected by `AppPolicies.RequireVenueAdmin`.
- Build Shared UI Static SSR page `VenueAdminDashboard.razor` (`/admin`) with `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, pure CSS Grid/Flexbox mobile-first styling, and strict `IVenueAdminService` injection only.

### Out of Scope
- Media uploads & gallery storage providers (Slice 06), spaces/packages catalog (Slice 07), email/SMS invitation notifications (Slice 08), provider secret management (Slices 10/12), and `VenueCustomer` portal (Slice 13).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor` & `VenueAdminDashboard.razor.css`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminService.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/VenueAdminEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/VenueAdminDashboardTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.VenueAdmin`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `IVenueAdminService` -> `VenueAdminService` scoped; call `app.MapVenueAdminEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `System.Text.Json`, `System.Text.RegularExpressions`, `Microsoft.AspNetCore.Authorization`, `Microsoft.AspNetCore.Identity`, `Microsoft.EntityFrameworkCore`
- Existing types: `AppRoles`, `AppPolicies`, `ICurrentUserService`, `ITenantContext`, `ITenantResolver`, `AppDbContext`, `Tenant`, `ApplicationUser`, `IdentitySeeder`, `TenantThemeConfig`, `TenantBookingRules`, `TenantPaymentRules`.

### Contracts (`ZeroCoolVenue.Shared.UI.Features.VenueAdmin`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

public sealed record VenueBrandingDto(
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont,
    string? LogoUrl = null,
    string? FaviconUrl = null);

public sealed record VenueBookingRulesDto(
    IReadOnlyList<int> AllowedDaysOfWeek,
    int StartHourLocal,
    int EndHourLocal,
    int SlotDurationMinutes,
    int MinLeadHours);

public sealed record VenuePaymentRulesDto(
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent);

public sealed record VenueSettingsResponse(
    Guid TenantId,
    string Name,
    string Slug,
    string TimeZoneId,
    int MaxAdminSeats,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    VenueBrandingDto Branding,
    VenueBookingRulesDto BookingRules,
    VenuePaymentRulesDto PaymentRules);

public sealed record UpdateVenueSettingsRequest(
    string Name,
    string TimeZoneId,
    string? ContactPhone,
    string? ContactEmail,
    string? AddressLine,
    string? CityStateZip,
    VenueBrandingDto Branding,
    VenueBookingRulesDto BookingRules,
    VenuePaymentRulesDto PaymentRules);

public sealed record VenueTeamMemberResponse(
    Guid UserId,
    string FullName,
    string Email,
    bool IsActive,
    DateTimeOffset CreatedAtUtc);

public sealed record VenueTeamResponse(
    Guid TenantId,
    int MaxAdminSeats,
    int UsedAdminSeats,
    IReadOnlyList<VenueTeamMemberResponse> Members);

public sealed record AddVenueAdminRequest(
    string FullName,
    string Email,
    string Password);

public sealed record SetVenueAdminStatusRequest(bool IsActive);

public sealed record VenueAdminResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static VenueAdminResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static VenueAdminResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static VenueAdminResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static VenueAdminResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record VenueAdminResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IVenueAdminService
{
    Task<VenueAdminResult<VenueSettingsResponse>> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueSettingsResponse>> UpdateSettingsAsync(UpdateVenueSettingsRequest request, CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueTeamResponse>> GetTeamAsync(CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueTeamMemberResponse>> AddTeamMemberAsync(AddVenueAdminRequest request, CancellationToken cancellationToken = default);
    Task<VenueAdminResult<VenueTeamMemberResponse>> SetTeamMemberStatusAsync(Guid userId, SetVenueAdminStatusRequest request, CancellationToken cancellationToken = default);
}
```

### API Endpoints (`VenueAdminEndpoints`)
All routes under `endpoints.MapGroup("/api/admin").RequireAuthorization(AppPolicies.RequireVenueAdmin)`:
- `GET /api/admin/settings` -> `200 OK` (`VenueSettingsResponse`) or `404`
- `PUT /api/admin/settings` -> `200 OK` (`VenueSettingsResponse`), `400`, or `404`
- `GET /api/admin/team` -> `200 OK` (`VenueTeamResponse`) or `404`
- `POST /api/admin/team` -> `201 Created` (`/api/admin/team/{userId}`, `VenueTeamMemberResponse`), `400`, `404`, or `409`
- `PATCH /api/admin/team/{userId:guid}/status` -> `200 OK` (`VenueTeamMemberResponse`), `400`, `404`, or `409`

### SQL Schema / Query & Validation Rules
- **No new tables or columns required**: reuses `tenants`, `tenant_domains`, `users`, `roles`, and `user_roles`.
- **Tenant Scoping**: All operations resolve the active tenant strictly from `_tenantContext.TenantId` (never from client-supplied tenant IDs). Return `404` if `_tenantContext.TenantId` is null or tenant is missing.
- **Settings Validation**:
  - `Name`: required, max 200; `TimeZoneId`: valid via `TimeZoneInfo.TryFindSystemTimeZoneById`; `ContactPhone` <= 40, `ContactEmail` <= 200, `AddressLine` <= 250, `CityStateZip` <= 150.
  - `Branding`: hex colors (`PrimaryColor`, `SecondaryColor`, `AccentColor`, `TextColor`) must match `^#[0-9A-Fa-f]{6}$`; `Tagline` <= 200; `HeadingFont` & `BodyFont` required, <= 120; `LogoUrl` & `FaviconUrl` optional, if provided must be relative `/` or `https://` URL (reject `javascript:` / unsafe schemes).
  - `BookingRules`: `AllowedDaysOfWeek` non-empty with distinct values in `0..6`; `StartHourLocal` in `0..23`, `EndHourLocal` in `1..24`, `StartHourLocal < EndHourLocal`; `SlotDurationMinutes` in `15..240`; `MinLeadHours` in `0..720`.
  - `PaymentRules`: `DepositAmountCents` >= 0; `BalanceDueDaysBeforeEvent` in `0..365`.
  - On `UpdateSettingsAsync`, serialize `TenantThemeConfig`, `TenantBookingRules`, `TenantPaymentRules`, save, and immediately call `_tenantResolver.EvictHost(d.HostName)` for all tenant domains + `_tenantResolver.EvictSlug(tenant.Slug)`.
- **Team Seat Quota & Isolation Guardrails**:
  - `UsedAdminSeats` = count of `users` with `TenantId == tenantId`, `IsActive == true`, and role `AppRoles.VenueAdmin`.
  - `AddTeamMemberAsync`: reject with `409 Conflict` if `UsedAdminSeats >= tenant.MaxAdminSeats` or email already exists; validate password rules (`400`); bind `TenantId = tenantId` server-side and assign `AppRoles.VenueAdmin`.
  - `SetTeamMemberStatusAsync`: target user MUST belong to `tenantId` AND hold `AppRoles.VenueAdmin` (otherwise return `404 Not Found` — prevents cross-tenant modification and touching `Administrator` or `VenueCustomer` accounts).
    - When `IsActive == false`: reject with `400 Bad Request` if `userId == _currentUserService.UserId` (self-lockout) or if active `VenueAdmin` count would drop to `0` (last active admin).
    - When `IsActive == true` (reactivating an inactive member): reject with `409 Conflict` if `UsedAdminSeats >= tenant.MaxAdminSeats`.
- **UI**: Static SSR `<EditForm>` with `FormName` and `[SupplyParameterFromForm]`, pure CSS Grid/Flexbox in `VenueAdminDashboard.razor.css`, `min-height: 44px` interactive controls, inject `IVenueAdminService` only.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Venue Admin Branding, Settings, and Team Quota Management

  Scenario: VenueAdmin updates branding and rules and storefront immediately reflects new theme
    Given an active tenant "Oasis Grand Hall" on host "oasisgrandhall.com" with an authenticated VenueAdmin
    When the VenueAdmin sends PUT "/api/admin/settings" updating Name, PrimaryColor "#7A1C2E", Tagline, BookingRules, and PaymentRules
    Then the response status code is 200 OK with the updated VenueSettingsResponse
    And a subsequent GET "/" on host "oasisgrandhall.com" immediately renders "--brand-primary: #7A1C2E" and the updated Tagline

  Scenario: Invalid hex color, invalid timezone, or invalid booking hours returns 400 Bad Request
    Given an authenticated VenueAdmin on host "oasisgrandhall.com"
    When the VenueAdmin sends PUT "/api/admin/settings" with an invalid hex color or StartHourLocal >= EndHourLocal
    Then the response status code is 400 Bad Request and tenant settings remain unchanged

  Scenario: VenueAdmin adds team members up to MaxAdminSeats and exceeds quota with 409 Conflict
    Given an active tenant with MaxAdminSeats = 2 and 1 active VenueAdmin
    When that VenueAdmin sends POST "/api/admin/team" to add a second VenueAdmin
    Then the response status code is 201 Created and UsedAdminSeats becomes 2
    And a second POST "/api/admin/team" for a third VenueAdmin returns 409 Conflict

  Scenario: Deactivating a team member enforces self-lockout, cross-tenant isolation, and reactivation quota
    Given Tenant A (MaxAdminSeats = 2) with active VenueAdmin1 and VenueAdmin2, and Tenant B with VenueAdminB
    When VenueAdmin1 attempts to deactivate themselves via PATCH "/api/admin/team/{VenueAdmin1.Id}/status"
    Then the response status code is 400 Bad Request
    When VenueAdmin1 attempts to deactivate VenueAdminB via PATCH "/api/admin/team/{VenueAdminB.Id}/status"
    Then the response status code is 404 Not Found
    When VenueAdmin1 deactivates VenueAdmin2 and adds VenueAdmin3 (filling 2/2 seats), then attempts to reactivate VenueAdmin2
    Then reactivating VenueAdmin2 returns 409 Conflict

  Scenario: Anonymous, VenueCustomer, and cross-tenant VenueAdmin callers are blocked from /api/admin
    Given an anonymous client, a VenueCustomer of Oasis Grand Hall, and a VenueAdmin of Grandview Manor
    When each calls GET "/api/admin/settings" on host "oasisgrandhall.com"
    Then the anonymous client receives 401 Unauthorized
    And the VenueCustomer and Grandview Manor VenueAdmin receive 403 Forbidden

  Scenario: VenueAdminDashboard renders branding settings and team quota via IVenueAdminService
    Given IVenueAdminService returns venue settings and a team roster using 2 of 5 admin seats
    When VenueAdminDashboard is rendered in bUnit
    Then it displays the venue name, primary color, seat usage "2 / 5", and team member status badges
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate failing xUnit + FluentAssertions + bUnit tests covering all 6 Gherkin scenarios (`qwen2.5-coder:7b` + Gemini test-harness alignment)
- [x] **Green**: Implement `VenueAdminModels`, `VenueAdminService`, `VenueAdminEndpoints`, `VenueAdminDashboard`, and `Program.cs` DI/endpoint wiring (`qwen2.5-coder:7b` timed out >240s -> Gemini escalation)
- [x] **Verify**: Pass `dotnet build -warnaserror` (0 warnings/0 errors) and `dotnet test` (33/33 passing)
- [x] **Pass-1 Review**: Consolidated into Pass-2 Gemini full-diff audit (Stage 4 escalated + `Risk: High`)
- [x] **Pass-2 Audit**: Full Slice 05 diff passed Gemini architectural & security sign-off (CSS font-family allowlist regex hardening applied)
