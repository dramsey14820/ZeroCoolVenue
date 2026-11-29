# Slice 03: ASP.NET Core Identity, Roles & Cross-Tenant Guards

- **Status**: `Done`
- **Risk**: `High` *(Adds Identity schema, `tenant_id` claims, cross-tenant authorization handlers, cookie rules, and auth endpoints -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Extend `AppDbContext` to `IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>` with `ApplicationUser` (`TenantId?`, `FullName`, `IsActive`, `CreatedAtUtc`) mapped to `users`, `roles`, `user_roles`, `user_claims`, `user_logins`, `user_tokens`, `role_claims`.
- Define `AppRoles` (`Administrator`, `VenueAdmin`, `VenueCustomer`), `AppPolicies` (`RequireAdministrator`, `RequireVenueAdmin`, `RequireVenueCustomer`, `RequireTenantAccess`), and `AppClaimTypes` (`tenant_id`, `full_name`).
- Implement `IdentitySeeder` (idempotent role seeding + explicit user seeding helper), `ApplicationUserClaimsPrincipalFactory`, `SameTenantRequirement`/`SameTenantAuthorizationHandler`, `ICurrentUserService`/`HttpCurrentUserService`, `IAuthService`/`AuthService`, and `AuthEndpoints` (`/api/auth/register`, `/api/auth/login`, `/api/auth/logout`, `/api/auth/me`).
- Add `<CascadingAuthenticationState>`/`<AuthorizeRouteView>` to `Routes.razor` and Static SSR pages (`Login.razor`, `Register.razor`, `AccessDenied.razor`) with pure CSS Grid/Flexbox isolation.

### Out of Scope
- `/superadmin` (Slice 04), `/admin` (Slice 05), email/SMS confirmation (Slice 08), and `/portal` (Slice 13).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthConstants.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor` & `Login.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/Register.razor` & `Register.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/AccessDenied.razor`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ApplicationUser.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Identity/ApplicationUserClaimsPrincipalFactory.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Identity/SameTenantGuard.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Identity/IdentitySeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/HttpCurrentUserService.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/AuthService.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/AuthEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Identity/AuthorizationGuardTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Auth/AuthFlowAndCrossTenantTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `Microsoft.AspNetCore.Components.Forms`, `System.ComponentModel.DataAnnotations`, `ZeroCoolVenue.Shared.UI.Features.Auth`)*
  - `src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj` *(add `Microsoft.AspNetCore.Identity.EntityFrameworkCore` `10.0.*`)*
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs` *(inherit `IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>`; map Identity tables; keep `Tenant`, `TenantDomain`, and `ApplyTenantQueryFilters`)*
  - `src/ZeroCoolVenue.Web/Components/_Imports.razor` *(add `Microsoft.AspNetCore.Components.Authorization`, `ZeroCoolVenue.Shared.UI.Features.Auth`)*
  - `src/ZeroCoolVenue.Web/Components/Routes.razor` *(wrap with `<CascadingAuthenticationState>` + `<AuthorizeRouteView>`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(register Identity, Cookie 401/403 API events, policies, scoped `SameTenantAuthorizationHandler`, `ICurrentUserService`, `IAuthService`, `UseAuthentication()`, `UseAuthorization()`, `MapAuthEndpoints()`, preserve `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Contracts (`ZeroCoolVenue.Shared.UI.Features.Auth`)
```csharp
public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string VenueAdmin = "VenueAdmin";
    public const string VenueCustomer = "VenueCustomer";
}
public static class AppPolicies
{
    public const string RequireAdministrator = "RequireAdministrator";
    public const string RequireVenueAdmin = "RequireVenueAdmin";
    public const string RequireVenueCustomer = "RequireVenueCustomer";
    public const string RequireTenantAccess = "RequireTenantAccess";
}
public static class AppClaimTypes
{
    public const string TenantId = "tenant_id";
    public const string FullName = "full_name";
}

public sealed record RegisterCustomerRequest(string FullName, string Email, string Password);
public sealed record LoginRequest(string Email, string Password, bool RememberMe = false);
public sealed record AuthUserResponse(Guid UserId, string Email, string FullName, Guid? TenantId, IReadOnlyList<string> Roles);
public sealed record AuthResult(bool Succeeded, int StatusCode, string? ErrorMessage, AuthUserResponse? User);

public interface IAuthService
{
    Task<AuthResult> RegisterCustomerAsync(RegisterCustomerRequest request, CancellationToken cancellationToken = default);
    Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);
    Task LogoutAsync(CancellationToken cancellationToken = default);
}

public interface ICurrentUserService
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    Guid? TenantId { get; }
    string? Email { get; }
    string? FullName { get; }
    IReadOnlyCollection<string> Roles { get; }
    bool IsInRole(string role);
    bool IsAdministrator { get; }
    bool CanAccessCustomerRecord(Guid? ownerUserId, Guid recordTenantId);
}
```

### Schema (`AppDbContext`)
- `ApplicationUser : IdentityUser<Guid>` -> table `users`: `tenant_id uuid NULL REFERENCES tenants(id) ON DELETE RESTRICT` (indexed), `full_name varchar(150) NOT NULL`, `is_active boolean NOT NULL DEFAULT true`, `created_at_utc timestamptz NOT NULL`.
- Map `IdentityRole<Guid>` -> `roles`, `IdentityUserRole<Guid>` -> `user_roles`, `IdentityUserClaim<Guid>` -> `user_claims`, `IdentityUserLogin<Guid>` -> `user_logins`, `IdentityUserToken<Guid>` -> `user_tokens`, `IdentityRoleClaim<Guid>` -> `role_claims`.
- **`ApplicationUser` does NOT implement `ITenantEntity`**: `Administrator` has `TenantId = null` and authenticates across hosts; tenant isolation is enforced via login guard, `SameTenantAuthorizationHandler`, and `CanAccessCustomerRecord`.

### Security & Implementation Rules
- **`SameTenantAuthorizationHandler`**: Inherit `AuthorizationHandler<SameTenantRequirement>` and register **Scoped** (injects scoped `ITenantContext`). Succeeds if `User.IsInRole(AppRoles.Administrator)` AND `!User.HasClaim(c => c.Type == AppClaimTypes.TenantId)`; else requires `_tenantContext.IsResolved && _tenantContext.TenantId.HasValue` and `tenant_id` claim `Guid` == `_tenantContext.TenantId.Value`.
- **`IdentitySeeder`**: Static methods `SeedRolesAsync(RoleManager<IdentityRole<Guid>> roleManager, CancellationToken cancellationToken = default)` and `EnsureUserAsync(UserManager<ApplicationUser> userManager, RoleManager<IdentityRole<Guid>> roleManager, TimeProvider timeProvider, string email, string password, string fullName, string role, Guid? tenantId, bool isActive = true, CancellationToken cancellationToken = default)` (enforces `role == AppRoles.Administrator ? tenantId is null : tenantId.HasValue`).
- **Policies**: `RequireAdministrator` (`Administrator` + `SameTenantRequirement`); `RequireVenueAdmin` (`VenueAdmin, Administrator` + `SameTenantRequirement`); `RequireVenueCustomer` (`VenueCustomer` + `SameTenantRequirement`); `RequireTenantAccess` (authenticated + `SameTenantRequirement`).
- **`HttpCurrentUserService.CanAccessCustomerRecord(ownerUserId, recordTenantId)`**: `false` if `!IsAuthenticated`; `true` if `IsAdministrator && TenantId is null`; `false` if `TenantId != recordTenantId`; `true` if `VenueAdmin` of same tenant; `ownerUserId == UserId` if `VenueCustomer`.
- **`AuthService`**:
  - `RegisterCustomerAsync`: requires resolved `_tenantContext.TenantId`, binds `TenantId = _tenantContext.TenantId.Value` server-side, assigns `VenueCustomer`, returns `409` on duplicate email, `400` on validation/password errors, `201` + cookie sign-in on success.
  - `LoginAsync`: rejects missing/`!IsActive` users and bad passwords (`CheckPasswordSignInAsync(..., lockoutOnFailure: true)`). Before `SignInAsync`, enforces `isAdministrator ? user.TenantId is null : _tenantContext.IsResolved && user.TenantId == _tenantContext.TenantId`; returns `401` (`"Invalid email or password."`) without minting a cookie on mismatch.
- **Cookies & Pipeline (`Program.cs`)**: `HttpOnly = true`, `SameSite = SameSiteMode.Lax`, `SecurePolicy = CookieSecurePolicy.SameAsRequest`, `LoginPath = "/login"`, `AccessDeniedPath = "/access-denied"`. On `OnRedirectToLogin`/`OnRedirectToAccessDenied`, return `401`/`403` directly for `/api` paths (no `302`). Order: `UseStaticFiles` -> `TenantResolutionMiddleware` -> `UseAuthentication` -> `UseAuthorization` -> `UseAntiforgery`. Do not run DB queries/seeding in `Program.Main`.
- **SSR Auth UI (`Login.razor`, `Register.razor`, `AccessDenied.razor`)**: Use `<EditForm Model="Input" FormName="..." OnValidSubmit="..." method="post">`, `[SupplyParameterFromForm]`, `Input ??= new();` in `OnInitialized()`. Sanitize `ReturnUrl` (local `/` only, reject `//` and `/\`), never wrap `NavigationManager.NavigateTo` in broad `catch (Exception)`, and style mobile-first CSS Grid/Flexbox (`min-height: 44px`).

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: ASP.NET Core Identity, Roles, and Cross-Tenant Guards

  Scenario: VenueCustomer registration binds user to resolved tenant and issues session cookie
    Given "Oasis Grand Hall" is active on host "oasisgrandhall.com" and Identity roles are seeded
    When an anonymous visitor sends POST "/api/auth/register" on host "oasisgrandhall.com" with valid FullName, Email, and Password
    Then the response status code is 201 Created
    And the persisted ApplicationUser has TenantId equal to Oasis Grand Hall's Id and role "VenueCustomer"
    And GET "/api/auth/me" with the issued cookie on host "oasisgrandhall.com" returns 200 OK with role "VenueCustomer"

  Scenario: Cross-tenant login guard rejects valid credentials on another venue's host
    Given active tenants "Oasis Grand Hall" and "Grandview Manor" ("grandview.zerocoolvenue.com")
    And an active VenueAdmin belonging to "Oasis Grand Hall"
    When that VenueAdmin sends POST "/api/auth/login" with valid credentials on host "grandview.zerocoolvenue.com"
    Then the response status code is 401 Unauthorized and no auth cookie is issued

  Scenario: Cross-tenant request guard blocks replayed auth cookie on another tenant host
    Given a VenueAdmin of "Oasis Grand Hall" signs in on host "oasisgrandhall.com"
    When that client calls GET "/api/auth/me" using the issued cookie with host "grandview.zerocoolvenue.com"
    Then the response status code is 403 Forbidden

  Scenario: Global Administrator accesses across tenant hosts while tenant roles fail RequireAdministrator
    Given an active Administrator user with TenantId = null
    When that Administrator signs in via POST "/api/auth/login" and calls GET "/api/auth/me" on both "oasisgrandhall.com" and "grandview.zerocoolvenue.com"
    Then both responses return 200 OK with TenantId = null and role "Administrator"
    And SameTenantAuthorizationHandler grants RequireAdministrator and RequireVenueAdmin for Administrator while denying RequireAdministrator for VenueAdmin and VenueCustomer

  Scenario: Inactive user login is rejected and VenueCustomer ownership guard isolates records
    Given an inactive user (IsActive = false) and two VenueCustomers (Customer1, Customer2) plus VenueAdmin1 in Tenant A
    When the inactive user sends POST "/api/auth/login" on Tenant A's host
    Then the response status code is 401 Unauthorized
    And CanAccessCustomerRecord allows Customer1's own record in Tenant A, denies Customer2's record and Tenant B records, and allows VenueAdmin1 for Customer2's record in Tenant A only

  Scenario: Anonymous API requests return 401 without redirect, logout clears session, and auth SSR pages render
    Given the ZeroCoolVenue web application is running with "Oasis Grand Hall" seeded
    When an anonymous client sends GET "/api/auth/me", calls POST "/api/auth/logout" after sign-in, and requests GET "/login", "/register", and "/access-denied"
    Then anonymous GET "/api/auth/me" returns 401 Unauthorized (not 302)
    And POST "/api/auth/logout" returns 200 OK and subsequent GET "/api/auth/me" returns 401 Unauthorized
    And GET "/login", "/register", and "/access-denied" return 200 OK with tenant branding
```

---

## 4. Implementation Subtasks

- [x] **Red**: Add `Microsoft.AspNetCore.Identity.EntityFrameworkCore` (`10.0.*`) and generate failing xUnit + FluentAssertions tests covering all 6 Gherkin scenarios (`qwen2.5-coder:7b` + Gemini test-harness alignment)
- [x] **Green**: Implement `ApplicationUser`, `AppDbContext` Identity mapping, `AuthConstants`, `AuthModels`, `ApplicationUserClaimsPrincipalFactory`, `SameTenantGuard`, `IdentitySeeder`, `HttpCurrentUserService`, `AuthService`, `AuthEndpoints`, `Login`/`Register`/`AccessDenied`, `Routes.razor`, and `Program.cs` (`qwen2.5-coder:7b` timed out >240s -> Gemini escalation)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` via `.\.ai\verify-slice.ps1`
- [x] **Pass-1 Review**: Run local `qwen3.5:9b` review on Slice 03 diff (Batch 1A + Batch 1B; valid lockout & prod `CookieSecurePolicy.Always` hardenings applied)
- [x] **Pass-2 Audit**: Full Slice 03 diff passed Gemini architectural & security sign-off
