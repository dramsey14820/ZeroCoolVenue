# Slice 57: Platform Root, Wildcard Subdomains, Forwarded Headers & `/superadmin` Lockdown

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(modifies multi-tenant host resolution, reverse-proxy forwarded headers, `/superadmin` host lockdown, and canonical custom-domain redirects -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- **Azure Reverse-Proxy Forwarded Headers (`Program.cs`)**:
  - Register `ForwardedHeadersOptions` (`ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost`) and invoke `app.UseForwardedHeaders()` **before** `TenantResolutionMiddleware` so Azure App Service, Azure Container Apps, Azure Front Door, and Cloudflare preserve the visitor's original `Host` and `https` scheme.
  - When `TenancyOptions.TrustForwardedHeaders` is `true` (default), clear `KnownIPNetworks` and `KnownProxies` (using .NET 10's `KnownIPNetworks`, not obsolete `KnownNetworks`).
- **Platform Root Mode (`ITenantContext`, `TenantContext`, `TenantContextThemeService`)**:
  - Extend `ITenantContext` and `TenantContext` with `bool IsPlatformRoot { get; }` and `void SetPlatformRoot()`.
  - Configure `TenancyOptions` with:
    - `PlatformBaseDomain` (default `"zerocoolvenue.com"`)
    - `PlatformHosts` (default `["zerocoolvenue.com", "www.zerocoolvenue.com", "zerocoolvenue.localtest.me", "www.zerocoolvenue.localtest.me"]`)
    - `EnableCanonicalCustomDomainRedirect` (default `true`)
    - `TrustForwardedHeaders` (default `true`)
  - When a request matches `PlatformHosts` (case-insensitive), `TenantResolutionMiddleware` calls `tenantContext.SetPlatformRoot()` and **never** falls back to `FallbackSlug` (`oasis-grand-hall`).
  - Update `TenantContextThemeService` so when `_tenantContext.IsPlatformRoot` is `true`, it returns a dedicated `ZeroCoolVenue` platform `TenantThemeSnapshot` (`VenueName: "ZeroCoolVenue"`, never `"Oasis Grand Hall"`).
- **Wildcard Subdomain Resolution (`{slug}.{PlatformBaseDomain}`)**:
  - When `ResolveByHostAsync(host)` returns `null` and `host` is a single-label subdomain of `PlatformBaseDomain` (e.g., `starlight-pavilion.zerocoolvenue.com` where the left label has no extra dots and is not `"www"`), extract `{slug}` and call `ResolveBySlugAsync(slug)` so newly provisioned venues work immediately with zero per-customer Azure DNS/config.
- **Canonical Custom-Domain `301` Redirect**:
  - Extend `ResolvedTenant` with `string? CanonicalCustomHost = null`.
  - In `TenantResolver`, include `Domains` when resolving by host or slug and populate `CanonicalCustomHost` with the tenant's verified primary custom domain (`IsPrimary && SslVerified` whose `HostName` does **not** end with `.{PlatformBaseDomain}` and is not a `PlatformHost`), if one exists.
  - When `EnableCanonicalCustomDomainRedirect` is `true`, the request arrived on a platform subdomain (`*.{PlatformBaseDomain}`), `resolved.CanonicalCustomHost` is non-empty, the HTTP method is `GET` or `HEAD`, and the path does not start with `/api/payments/webhooks`, respond with **`301 Moved Permanently`** and `Location: https://{CanonicalCustomHost}{Path}{QueryString}` (short-circuiting before `_next`).
- **Route Lockdown (`/superadmin` Root-Only & Platform-Root Route Filtering)**:
  - On **tenant hosts** (any custom domain or tenant subdomain — i.e., `!tenantContext.IsPlatformRoot && !IsLocalHost(host)`), requests to `/superadmin`, `/superadmin/*`, or `/api/superadmin/*` return **`404 Not Found`** immediately in `TenantResolutionMiddleware`.
  - On **Platform Root hosts** (`tenantContext.IsPlatformRoot == true`), allow only platform paths (`/`, `/login`, `/access-denied`, `/superadmin`, `/superadmin/*`, `/api/auth/*`, `/api/superadmin/*`, `/api/health`, `/_blazor`, `/_blazor/*`, `/_framework/*`, `/_content/*`, static assets). Return **`404 Not Found`** for tenant-only storefront/portal/admin paths (`/weddings-events`, `/pricing`, `/gallery`, `/about`, `/faq`, `/weddings`, `/private-events`, `/thank-you`, `/book-a-tour`, `/availability`, `/payment`, `/pay-retainer`, `/portal`, `/admin`, `/sitemap.xml`, `/api/storefront/*`, `/api/homepage/*`, `/api/tours/*`, `/api/pipeline/*`, `/api/payments/*`, `/api/portal/*`, `/api/admin/*`).
  - Keep `localhost` / `127.0.0.1` fallback to `FallbackSlug` (`oasis-grand-hall`) intact for local dev and existing Playwright visual verification.
- **Update Existing SuperAdmin Integration Tests**:
  - Update `PlatformAdminEndpointsTests.cs` and `SuperAdminHomepageEndpointsTests.cs` to call `/api/superadmin/*` using `PlatformHost = "www.zerocoolvenue.com"` instead of `OasisHost = "oasisgrandhall.com"`.

### Out of Scope
- ZeroCoolVenue Platform Root landing page UI and custom platform layout (deferred to **Slice 58**).
- Live DNS `CNAME`/`TXT` verification service and SuperAdmin domain verification UI (deferred to **Slices 59–60**).
- Any database schema migrations (uses existing `Tenants` and `TenantDomains` tables).

### Target Files
- **Create**:
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Tenancy/PlatformRootAndSubdomainTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolver.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`
  - `src/ZeroCoolVenue.Web/Features/Theming/TenantContextThemeService.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Web/appsettings.json`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/PlatformAdminEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminHomepageEndpointsTests.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `using Microsoft.AspNetCore.HttpOverrides;` *(for `ForwardedHeadersOptions` and `ForwardedHeaders` in `Program.cs`)*
- `using Microsoft.Extensions.Options;` *(for `IOptions<TenancyOptions>` in `TenantResolver` and `TenantResolutionMiddleware`)*

### DTOs & Options (`TenantSettingsModels.cs`)
```csharp
namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed record ResolvedTenant(
    Guid TenantId,
    string Slug,
    string Name,
    string TimeZoneId,
    bool IsActive,
    TenantThemeSnapshot Theme,
    string? CanonicalCustomHost = null);

public sealed class TenancyOptions
{
    public const string SectionName = "Tenancy";

    public string FallbackSlug { get; set; } = "oasis-grand-hall";
    public string PlatformBaseDomain { get; set; } = "zerocoolvenue.com";
    public string[] PlatformHosts { get; set; } =
    [
        "zerocoolvenue.com",
        "www.zerocoolvenue.com",
        "zerocoolvenue.localtest.me",
        "www.zerocoolvenue.localtest.me"
    ];
    public bool EnableCanonicalCustomDomainRedirect { get; set; } = true;
    public bool TrustForwardedHeaders { get; set; } = true;
}
```

### Interface Update (`ITenantContext.cs`)
```csharp
namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public interface ITenantContext
{
    Guid? TenantId { get; }
    string? Slug { get; }
    string? Name { get; }
    string TimeZoneId { get; }
    TenantThemeSnapshot? Theme { get; }
    bool IsResolved { get; }
    bool IsPlatformRoot { get; }
    void SetTenant(ResolvedTenant tenant);
    void SetPlatformRoot();
}
```

### Resolution & Caching Notes (`TenantResolver.cs`)
- Inject `IOptions<TenancyOptions>` into `TenantResolver` (optional/defaulted if needed, or standard DI constructor parameter — check all unit test instantiations of `TenantResolver`).
- Both `ResolveByHostAsync` and `ResolveBySlugAsync` must `.Include(t => t.Domains)` (or `.Include(d => d.Tenant).ThenInclude(t => t.Domains)`) so `CanonicalCustomHost` is accurately computed:
  - Select the primary verified domain where `d.IsPrimary && d.SslVerified` AND `d.HostName` is NOT a `PlatformHost` AND does NOT end with `.{PlatformBaseDomain}` (case-insensitive).
- `TenantContext.SetPlatformRoot()` sets `_current = null` and `IsPlatformRoot = true`; `SetTenant(tenant)` sets `_current = tenant` and `IsPlatformRoot = false`.
- `TenantContextThemeService.GetCurrentThemeAsync()` returns `PlatformTheme` (`VenueName: "ZeroCoolVenue"`, `HeaderByline: "Multi-Tenant Event Venue Platform"`, `Tagline: "White-label websites and operations for premier event venues."`) when `_tenantContext.IsPlatformRoot` is `true`; otherwise `_tenantContext.Theme ?? FallbackTheme`.

### SQL Schema / Query Notes
- No schema changes required; reads existing `Tenants` and `TenantDomains` tables via EF Core `AsNoTracking()`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Platform Root Isolation, Wildcard Subdomains & Canonical Custom Domain Redirects

  Scenario: Wildcard subdomain resolves active tenant by slug without explicit TenantDomain row
    Given an active tenant with Slug "starlight-pavilion" and no TenantDomain row for "starlight-pavilion.zerocoolvenue.com"
    When a GET request is sent to "/" with Host "starlight-pavilion.zerocoolvenue.com"
    Then the response status code is 200 OK
    And the rendered response contains "Starlight Pavilion" and does not contain "Oasis Grand Hall"

  Scenario: Platform subdomain redirects 301 to verified primary custom domain
    Given Oasis Grand Hall has Slug "oasis-grand-hall" and primary verified custom domain "oasisgrandhall.com"
    When a GET request is sent to "/weddings-events?ref=hero" with Host "oasis-grand-hall.zerocoolvenue.com" (without following redirects)
    Then the response status code is 301 Moved Permanently
    And the Location header equals "https://oasisgrandhall.com/weddings-events?ref=hero"

  Scenario: Platform subdomain without a verified custom domain serves 200 without redirecting
    Given Grandview Manor has primary domain "grandview.zerocoolvenue.com" and no verified custom domain
    When a GET request is sent to "/" with Host "grandview.zerocoolvenue.com"
    Then the response status code is 200 OK
    And the rendered response contains "Grandview Manor"

  Scenario: Platform root host isolates ZeroCoolVenue from tenant storefronts and branding
    Given a request arrives with Host "www.zerocoolvenue.com"
    When a GET request is sent to "/weddings-events" or "/api/storefront" or "/admin"
    Then the response status code is 404 Not Found
    And when TenantContextThemeService resolves the theme on the platform root
    Then VenueName is "ZeroCoolVenue" and is not "Oasis Grand Hall"

  Scenario: SuperAdmin routes are locked to platform root and return 404 on tenant hosts
    Given an authenticated Administrator user
    When requests are sent to "/superadmin" and "/api/superadmin/overview" with Host "oasisgrandhall.com" or "grandview.zerocoolvenue.com"
    Then the response status code is 404 Not Found
    When the same authenticated Administrator requests "/api/superadmin/overview" with Host "www.zerocoolvenue.com"
    Then the response status code is 200 OK

  Scenario: Forwarded headers from Azure reverse proxy resolve tenant host correctly
    Given a GET request is sent to "/" with Host "internal-app.azurewebsites.net" and header "X-Forwarded-Host: oasisgrandhall.com" and "X-Forwarded-Proto: https"
    When the request is processed by UseForwardedHeaders and TenantResolutionMiddleware
    Then the response status code is 200 OK
    And the rendered response contains "Oasis Grand Hall"
```

---

## 4. Implementation Subtasks

- [x] **Red**: Add/update xUnit + FluentAssertions integration tests in `PlatformRootAndSubdomainTests.cs`, `PlatformAdminEndpointsTests.cs`, and `SuperAdminHomepageEndpointsTests.cs` covering all 6 Gherkin scenarios (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Implement `ITenantContext`, `TenantContext`, `TenancyOptions`/`ResolvedTenant`, `TenantResolver`, `TenantResolutionMiddleware`, `TenantContextThemeService`, `Program.cs` (`UseForwardedHeaders`), and `appsettings.json` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-57.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`; local fixes via `qwen3:8b`, max 2 retries + 1 Expert Fix `qwen3-coder:30b` Q2_K)
- [x] **Pass-1 Review**: Run local `qwen3:8b` review on `git diff --staged` (`.\.ai\run-stage.ps1 -Stage Review -SlicePath .ai\slices\slice-57.md`; plus `-Stage Review2` `gemma4:e4b`)
- [x] **Pass-2 Audit**: Submit `git diff --staged` for Gemini architectural & security sign-off (`Risk: High`)
