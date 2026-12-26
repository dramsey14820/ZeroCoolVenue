# Slice 67: InteractiveServer Tenant Circuit Resolution, Role-Based Login Redirects, Browser Sign-Out & Payment Authorization

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(touches authentication, authorization policies, Blazor SignalR `CircuitHandler` tenancy resolution, `/logout`, and payment checkout protection -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stages 3–5 (Local Ollama `qwen2.5-coder:7b` / `qwen3:8b`) -> Stage 6 (Pass-1 local `qwen3:8b` + `gemma4:e4b` -> Pass-2 Gemini High audit)

---

## 1. Scope & Target Files

### In Scope
1. **InteractiveServer Blazor Circuit Tenant & User Resolution**:
   - Extract host-to-tenant resolution (`IsPlatformHost`, `IsPlatformSubdomain`, `IsLocalHost`, `ResolveAsync`) into `ITenantHostResolver` / `TenantHostResolver` shared by `TenantResolutionMiddleware` and a new scoped `TenantCircuitHandler : CircuitHandler`.
   - Register `TenantCircuitHandler` so every `@rendermode InteractiveServer` circuit (`/admin/homepage`, `/admin/design`, `/admin/navigation`, `/admin/pages`, `/admin/pages/{Id}`, `/book-a-tour`, SuperAdmin panels) resolves `ITenantContext` from `NavigationManager.BaseUri` (falling back to `IHttpContextAccessor.HttpContext?.Request.Host.Host`) on `OnCircuitOpenedAsync` and `CreateInboundActivityHandler`, fixing `"Active venue tenant not resolved."`.
   - Add scoped `ICircuitUserAccessor` / `CircuitUserAccessor` populated by `TenantCircuitHandler` from `AuthenticationStateProvider` and used as fallback by `HttpCurrentUserService` when `HttpContext` is null inside SignalR circuits.
2. **Role-Based Post-Login & Post-Register Redirects**:
   - Add `AuthNavigationHelper` in `ZeroCoolVenue.Shared.UI.Features.Auth` with `ResolvePostLoginPath(...)` and `BuildLoginUrl(string currentPath)`.
   - After login in `Login.razor`: if a safe, non-generic `ReturnUrl` (not `/`, `/login`, `/register`, `/access-denied`) is allowed for the user's roles and current host, redirect there; otherwise redirect by role:
     - `Administrator` -> `/superadmin` (when on Platform Root or `localhost` / `127.0.0.1`), or `/admin` on a non-localhost custom tenant host.
     - `VenueAdmin` -> `/admin`
     - `VenueCustomer` -> `/portal`
   - After customer registration in `Register.razor`: redirect via `AuthNavigationHelper.ResolvePostLoginPath(...)` (defaults to `/portal`, or safe `ReturnUrl` such as `/payment`).
3. **Browser Form-Post Sign-Out Endpoint**:
   - Map `POST /logout` in `AuthEndpoints.cs` (antiforgery-protected via `UseAntiforgery()`, calls `IAuthService.LogoutAsync`, returns `Results.LocalRedirect("/")`) while preserving `POST /api/auth/logout`.
   - Allow `/logout` in `TenantResolutionMiddleware.IsAllowedPlatformRootPath` so Platform Administrators can sign out on the platform root host (`zerocoolvenue.localtest.me`).
4. **Require Sign-In for Payments & ReturnUrl-Aware Sign-In Prompt**:
   - Update `SignInRequired.razor` to link to `/login?ReturnUrl=<encodedPath>` when the current path is not `/`, while keeping `href="/login"` when at `/`.
   - Update `PaymentPage.razor` and `PaymentPage.razor.cs` to wrap checkout content in `<AuthorizeView Policy="@AppPolicies.RequireTenantAccess">`, immediately showing `<SignInRequired />` when signed out and `<AccessDenied />` when signed in for a different tenant, and enforcing `IAuthorizationService` inside `HandleCheckoutAsync`.
   - Protect `POST /api/payments/checkout` in `PaymentEndpoints.cs` with `.RequireAuthorization(AppPolicies.RequireTenantAccess)` while keeping `GET /api/payments/policy` and `POST /api/payments/webhooks/stripe` anonymous.

### Out of Scope
- Header chrome changes (hamburger utility icon, hiding `Book a Tour` on `/admin`, hiding `Request a Demo` on `/superadmin`, auth-aware user info + Sign Out menu items in `SiteHeader` / `PlatformHeader`) — deferred to Slice 68 (`Type: UI`).
- Database schema changes or new EF Core migrations.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthNavigationHelper.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantHostResolver.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantCircuitHandler.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/CircuitUserAccessor.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Auth/Slice67AuthAndCircuitTenancyTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/HttpCurrentUserService.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/AuthEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/Register.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/SignInRequired.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentUiTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Auth/AuthPagesUiTests.cs`

---

## 2. Data Contracts / Interfaces / Implementation Notes

### Required Namespaces & Packages
- `Microsoft.AspNetCore.Components`
- `Microsoft.AspNetCore.Components.Authorization`
- `Microsoft.AspNetCore.Components.Server.Circuits`
- `Microsoft.AspNetCore.Authorization`
- `Microsoft.AspNetCore.Http`
- `Microsoft.Extensions.Options`
- `ZeroCoolVenue.Shared.UI.Features.Auth`
- `ZeroCoolVenue.Shared.UI.Features.Theming`
- `ZeroCoolVenue.Web.Infrastructure.Tenancy`

### Contracts & Helper Signatures

```csharp
// src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthNavigationHelper.cs
namespace ZeroCoolVenue.Shared.UI.Features.Auth;

public static class AuthNavigationHelper
{
    public static string GetDefaultLandingPath(
        IReadOnlyCollection<string>? roles,
        bool allowSuperAdminRoute = true);

    public static string ResolvePostLoginPath(
        IReadOnlyCollection<string>? roles,
        string? returnUrl,
        bool allowSuperAdminRoute = true);

    public static string BuildLoginUrl(string? currentRelativePath);

    public static bool IsLocalHostUri(string? uri);
}
```

Rules for `AuthNavigationHelper`:
- `GetDefaultLandingPath(roles, allowSuperAdminRoute)`:
  - If `roles` contains `AppRoles.Administrator` (ordinal): return `allowSuperAdminRoute ? "/superadmin" : "/admin"`.
  - If `roles` contains `AppRoles.VenueAdmin`: return `"/admin"`.
  - If `roles` contains `AppRoles.VenueCustomer`: return `"/portal"`.
  - Fallback: `"/"`.
- `ResolvePostLoginPath(roles, returnUrl, allowSuperAdminRoute)`:
  - Validate `returnUrl` is a safe local path (`StartsWith('/')`, not `StartsWith("//")`, not `StartsWith("/\\")`, no `\r` or `\n`).
  - Extract path portion (before `?` or `#`). Treat empty, `"/"`, `"/login"`, `"/register"`, `"/access-denied"`, `"/logout"` (case-insensitive) as generic -> fall back to `GetDefaultLandingPath(roles, allowSuperAdminRoute)`.
  - Enforce role compatibility on explicit `returnUrl`:
    - Starts with `"/superadmin"`: requires `AppRoles.Administrator` AND `allowSuperAdminRoute`.
    - Starts with `"/admin"`: requires `AppRoles.VenueAdmin` or `AppRoles.Administrator`.
    - Starts with `"/portal"`: requires `AppRoles.VenueCustomer`.
    - Otherwise (e.g. `"/payment"`, `"/pay-retainer"`): allowed for any authenticated role.
  - If compatible, return the sanitized `returnUrl`; otherwise return `GetDefaultLandingPath(roles, allowSuperAdminRoute)`.
- `BuildLoginUrl(currentRelativePath)`:
  - Normalize `currentRelativePath` (trim leading `/`, ignore empty, `/`, `/login`, `/register`, `/access-denied`).
  - If empty/generic -> return `"/login"`.
  - Otherwise return `$"/login?ReturnUrl={Uri.EscapeDataString(normalizedWithLeadingSlash)}"`.
- `IsLocalHostUri(uri)`:
  - Uses `Uri.TryCreate(uri, UriKind.Absolute, out var parsed)` and returns `true` when `parsed.Host` is `"localhost"` or `"127.0.0.1"` (case-insensitive).

```csharp
// src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantHostResolver.cs
namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed record TenantHostResolutionResult(
    bool IsPlatformRoot,
    ResolvedTenant? Tenant);

public interface ITenantHostResolver
{
    bool IsPlatformHost(string host);
    bool IsPlatformSubdomain(string host);
    bool IsLocalHost(string host);
    Task<TenantHostResolutionResult> ResolveAsync(string host, CancellationToken cancellationToken = default);
}

public sealed class TenantHostResolver : ITenantHostResolver
{
    public TenantHostResolver(ITenantResolver tenantResolver, IOptions<TenancyOptions> options);
    // Exact same resolution order as TenantResolutionMiddleware:
    // 1. IsPlatformHost(host) -> TenantHostResolutionResult(true, null)
    // 2. ResolveByHostAsync(host)
    // 3. TryExtractPlatformSubdomainSlug(host) -> ResolveBySlugAsync(slug)
    // 4. IsLocalHost(host) && !string.IsNullOrWhiteSpace(FallbackSlug) -> ResolveBySlugAsync(FallbackSlug)
    // 5. Else TenantHostResolutionResult(false, null)
}
```

```csharp
// src/ZeroCoolVenue.Web/Features/Auth/CircuitUserAccessor.cs
using System.Security.Claims;

namespace ZeroCoolVenue.Web.Features.Auth;

public interface ICircuitUserAccessor
{
    ClaimsPrincipal? User { get; set; }
}

public sealed class CircuitUserAccessor : ICircuitUserAccessor
{
    public ClaimsPrincipal? User { get; set; }
}
```

```csharp
// src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantCircuitHandler.cs
namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed class TenantCircuitHandler : CircuitHandler
{
    // Injected: ITenantContext, ITenantHostResolver, NavigationManager, IHttpContextAccessor,
    //           AuthenticationStateProvider, ICircuitUserAccessor
    // OnCircuitOpenedAsync: calls EnsureCircuitContextAsync(cancellationToken)
    // CreateInboundActivityHandler: wraps next so EnsureCircuitContextAsync(CancellationToken.None) runs before next(context)
    // EnsureCircuitContextAsync:
    //   1. If !_tenantContext.IsResolved && !_tenantContext.IsPlatformRoot:
    //      extract host from NavigationManager.BaseUri (catch InvalidOperationException -> fallback to HttpContext?.Request.Host.Host),
    //      call _hostResolver.ResolveAsync(host, ct), set PlatformRoot or Tenant on _tenantContext.
    //   2. If _circuitUserAccessor.User is null:
    //      await _authenticationStateProvider.GetAuthenticationStateAsync() and store state.User in _circuitUserAccessor.User.
}
```

Notes for `HttpCurrentUserService`:
- Inject `IHttpContextAccessor httpContextAccessor` and optional `ICircuitUserAccessor? circuitUserAccessor = null`.
- `private ClaimsPrincipal? Principal => _httpContextAccessor.HttpContext?.User ?? _circuitUserAccessor?.User;`
- Keeps existing single-arg unit-test construction valid while supporting SignalR circuits seamlessly.

Notes for `Program.cs`:
- Register:
  - `builder.Services.AddScoped<ITenantHostResolver, TenantHostResolver>();`
  - `builder.Services.AddScoped<ICircuitUserAccessor, CircuitUserAccessor>();`
  - `builder.Services.AddScoped<CircuitHandler, TenantCircuitHandler>();`

Notes for `PaymentPage.razor` / `PaymentPage.razor.cs`:
- Keep `@page "/payment"` and `@page "/pay-retainer"`.
- Wrap the page body inside:
  ```razor
  <AuthorizeView Policy="@AppPolicies.RequireTenantAccess">
      <Authorized>
          @* existing payment-page markup *@
      </Authorized>
      <NotAuthorized>
          @if (context.User.Identity?.IsAuthenticated == true)
          {
              <AccessDenied />
          }
          else
          {
              <SignInRequired />
          }
      </NotAuthorized>
  </AuthorizeView>
  ```
- In `PaymentPage.razor.cs`, inject `[CascadingParameter] private Task<AuthenticationState>? AuthenticationStateTask { get; set; }` and `[Inject] private IAuthorizationService AuthorizationService { get; set; } = null!;`. In `HandleCheckoutAsync()`, verify the user is authenticated and authorized under `AppPolicies.RequireTenantAccess` before calling `PaymentService.CreateCheckoutSessionAsync`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: InteractiveServer Tenancy, Role-Based Login Redirects, Sign-Out & Payment Authorization

  Scenario: InteractiveServer circuit resolves active tenant from circuit base URI
    Given a Blazor InteractiveServer circuit opens on host "localhost" with an empty scoped TenantContext and null HttpContext
    When TenantCircuitHandler initializes the circuit context
    Then TenantContext.IsResolved is true and TenantContext.Slug is "oasis-grand-hall"
    And HttpCurrentUserService reads claims from the circuit AuthenticationStateProvider fallback

  Scenario: InteractiveServer circuit on platform root sets IsPlatformRoot
    Given a Blazor InteractiveServer circuit opens on host "zerocoolvenue.localtest.me"
    When TenantCircuitHandler initializes the circuit context
    Then TenantContext.IsPlatformRoot is true and TenantContext.IsResolved is false

  Scenario: Role-based post-login routing lands each user on their role dashboard
    Given a user signs in without a specific ReturnUrl (or with ReturnUrl "/" or "/login")
    When the user has role "Administrator" on platform root or localhost
    Then Login redirects to "/superadmin"
    When the user has role "VenueAdmin"
    Then Login redirects to "/admin"
    When the user has role "VenueCustomer"
    Then Login redirects to "/portal"

  Scenario: Safe ReturnUrl is preserved only when compatible with the user's role
    Given a VenueCustomer was sent to "/login?ReturnUrl=%2Fpayment"
    When they sign in successfully
    Then Login redirects to "/payment"
    Given a VenueCustomer was sent to "/login?ReturnUrl=%2Fadmin%2Fpages"
    When they sign in successfully
    Then Login ignores the unauthorized ReturnUrl and redirects to "/portal"

  Scenario: Browser POST /logout clears authentication cookie on both tenant and platform root hosts
    Given an authenticated user on either "oasisgrandhall.com" or "www.zerocoolvenue.com"
    When they submit a valid POST request to "/logout"
    Then the response redirects locally to "/" and clears the auth cookie

  Scenario: Unsigned-in visitors cannot access /payment checkout and see Sign In Required immediately
    Given an anonymous visitor requests "/payment" or submits POST "/api/payments/checkout"
    When the PaymentPage renders anonymously
    Then SignInRequired is displayed with a link to "/login?ReturnUrl=%2Fpayment"
    And POST "/api/payments/checkout" returns 401 Unauthorized
    And GET "/api/payments/policy" and POST "/api/payments/webhooks/stripe" remain publicly accessible
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute + bUnit + integration tests covering all Gherkin scenarios (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Implement `AuthNavigationHelper`, `TenantHostResolver`, `TenantCircuitHandler`, `CircuitUserAccessor`, `HttpCurrentUserService`, `TenantResolutionMiddleware`, `AuthEndpoints`, `PaymentEndpoints`, `Login.razor`, `Register.razor`, `SignInRequired.razor`, `PaymentPage.razor(.cs)`, and `Program.cs` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-67.md -SkipVisual` (build `-warnaserror`, tests, CSS checks; local fixes via `qwen3:8b`, max 2 retries)
- [x] **Pass-1 Review**: Run local `qwen3:8b` (`Review`) + `gemma4:e4b` (`Review2`) on `git diff --staged`
- [x] **Pass-2 Audit**: Perform Gemini High architectural & security sign-off on `git diff --staged`
