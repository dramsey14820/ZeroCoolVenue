# Slice 02: PostgreSQL Persistence, Multi-Tenant Resolution & Oasis Grand Hall Seed

- **Status**: `Done`
- **Risk**: `High` *(Introduces EF Core 10 + PostgreSQL `AppDbContext`, global `TenantId` query filters, `TenantResolutionMiddleware`, caching, and reference tenant seeding -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Add EF Core 10 + PostgreSQL (`Npgsql.EntityFrameworkCore.PostgreSQL`) persistence (`AppDbContext`) with `Tenant` and `TenantDomain` entities (`jsonb` configuration columns on PostgreSQL).
- Define `ITenantEntity` and automatic EF Core Global Query Filter (`e => _tenantContext.TenantId.HasValue && e.TenantId == _tenantContext.TenantId.Value`) applied to all `ITenantEntity` models.
- Implement `ITenantContext` (scoped), `ITenantResolver` (host lookup + `IMemoryCache` + cache eviction), and `TenantResolutionMiddleware` (resolves custom domain or subdomain, bypasses `/api/health`, returns `404 Not Found` for unknown/inactive hosts, supports `localhost` dev fallback to `oasis-grand-hall`).
- Upgrade `ITenantThemeService` (`TenantContextThemeService`) to serve the resolved tenant's theme from `ITenantContext`.
- Implement idempotent `OasisGrandHallSeeder` for the reference venue tenant (`oasisgrandhall.com`, `America/Chicago`, Mon–Sat 11:00–19:00 / 48h notice, `$500` non-refundable deposit / 30-day balance due).

### Out of Scope
- ASP.NET Core Identity, users, login, and role policies (Slice 03).
- Admin UI / API endpoints to create or edit tenants (Slices 04–05).
- VenueSpaces, EventPackages, GalleryMedia, Leads, Tours, Reservations, Payments (Slices 06–12).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantEntity.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantResolver.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolver.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/TenantDomain.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/Theming/TenantContextThemeService.cs`
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Tenancy/TenantResolutionTests.cs`
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Persistence/TenantIsolationAndSeedTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj` *(add Npgsql EF Core 10 packages)*
  - `src/ZeroCoolVenue.Web/appsettings.json` *(add `ConnectionStrings:DefaultConnection` and `Tenancy:FallbackSlug`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `AppDbContext`, `MemoryCache`, tenancy services, `TenantContextThemeService`, and `TenantResolutionMiddleware`; preserve explicit `Program.Main`)*
  - `tests/ZeroCoolVenue.Tests/ZeroCoolVenue.Tests.csproj` *(add `Microsoft.EntityFrameworkCore.Sqlite` for fast relational tests)*
  - `tests/ZeroCoolVenue.Tests/Features/Health/GetHealth/HealthEndpointTests.cs` *(configure in-memory SQLite + Oasis seed in `WebApplicationFactory` so Slice 01 tests stay green without external Postgres)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Packages & Namespaces
- `ZeroCoolVenue.Web.csproj`:
  - `Npgsql.EntityFrameworkCore.PostgreSQL` (`10.0.*`)
  - `Microsoft.EntityFrameworkCore.Design` (`10.0.*`, `PrivateAssets="all"`)
- `ZeroCoolVenue.Tests.csproj`:
  - `Microsoft.EntityFrameworkCore.Sqlite` (`10.0.*`)
- Key Namespaces:
  - `using System.Linq.Expressions;`
  - `using System.Text.Json;`
  - `using Microsoft.Data.Sqlite;`
  - `using Microsoft.EntityFrameworkCore;`
  - `using Microsoft.Extensions.Caching.Memory;`

### Core Interfaces & Records
```csharp
namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public interface ITenantEntity
{
    Guid TenantId { get; set; }
}

public sealed record TenantThemeConfig(
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont,
    string? LogoUrl = null,
    string? FaviconUrl = null);

public sealed record TenantBookingRules(
    int[] AllowedDaysOfWeek,
    int StartHourLocal,
    int EndHourLocal,
    int SlotDurationMinutes,
    int MinLeadHours);

public sealed record TenantPaymentRules(
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent);

public sealed record ResolvedTenant(
    Guid TenantId,
    string Slug,
    string Name,
    string TimeZoneId,
    bool IsActive,
    ZeroCoolVenue.Shared.UI.Features.Theming.TenantThemeSnapshot Theme);

public interface ITenantContext
{
    Guid? TenantId { get; }
    string? Slug { get; }
    string? Name { get; }
    string TimeZoneId { get; }
    ZeroCoolVenue.Shared.UI.Features.Theming.TenantThemeSnapshot? Theme { get; }
    bool IsResolved { get; }
    void SetTenant(ResolvedTenant tenant);
}

public interface ITenantResolver
{
    Task<ResolvedTenant?> ResolveByHostAsync(string host, CancellationToken cancellationToken = default);
    void EvictHost(string host);
}
```

### PostgreSQL Schema (`AppDbContext`)
```sql
CREATE TABLE tenants (
    id uuid PRIMARY KEY,
    name varchar(200) NOT NULL,
    slug varchar(100) NOT NULL UNIQUE,
    is_active boolean NOT NULL DEFAULT true,
    max_admin_seats int NOT NULL DEFAULT 5,
    time_zone_id varchar(100) NOT NULL DEFAULT 'America/Chicago',
    contact_phone varchar(40) NOT NULL DEFAULT '',
    contact_email varchar(200) NOT NULL DEFAULT '',
    address_line varchar(250) NOT NULL DEFAULT '',
    city_state_zip varchar(150) NOT NULL DEFAULT '',
    theme_json jsonb NOT NULL,
    booking_rules_json jsonb NOT NULL,
    payment_rules_json jsonb NOT NULL,
    provider_config_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at_utc timestamptz NOT NULL
);

CREATE TABLE tenant_domains (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    host_name varchar(255) NOT NULL UNIQUE,
    is_primary boolean NOT NULL DEFAULT false,
    ssl_verified boolean NOT NULL DEFAULT false
);
```

### Implementation Notes
- In `AppDbContext.OnModelCreating`, apply `HasColumnType("jsonb")` on `ThemeJson`, `BookingRulesJson`, `PaymentRulesJson`, and `ProviderConfigJson` **when `Database.IsNpgsql()`** so PostgreSQL uses native `jsonb` while SQLite in-memory tests execute cleanly.
- Expose `protected virtual void ApplyTenantQueryFilters(ModelBuilder modelBuilder)` called at the end of `OnModelCreating` that iterates `modelBuilder.Model.GetEntityTypes()` implementing `ITenantEntity` and attaches a global query filter comparing `EF.Property<Guid>(e, nameof(ITenantEntity.TenantId))` to `_tenantContext.TenantId` (`_tenantContext.TenantId.HasValue && e.TenantId == _tenantContext.TenantId.Value`).
- `TenantResolutionMiddleware`:
  - Skip resolution for `/api/health` (and static paths `/_framework`, `/_content`, `/css`).
  - Normalize `context.Request.Host.Host.Trim().ToLowerInvariant()`.
  - If `host` is `"localhost"` or `"127.0.0.1"`, fall back to `Tenancy:FallbackSlug` (`"oasis-grand-hall"`) when no explicit domain matches.
  - If no active tenant resolves, set `context.Response.StatusCode = StatusCodes.Status404NotFound` and short-circuit.
  - Otherwise call `tenantContext.SetTenant(resolved)` and invoke `_next(context)`.
- `OasisGrandHallSeeder.SeedAsync(AppDbContext db, TimeProvider timeProvider, CancellationToken ct)`:
  - Checks `await db.Tenants.AnyAsync(t => t.Slug == "oasis-grand-hall", ct)`; returns immediately if present.
  - Seeds Oasis Grand Hall (`6009 Northwest Expy`, `Oklahoma City, OK 73132`, `events@oasisgrandhall.com`, `America/Chicago`, Mon–Sat `[1,2,3,4,5,6]` 11–19 / 60m / 48h lead, `50000` cents non-refundable / 30 days prior, primary domain `oasisgrandhall.com`, secondary domain `oasis.zerocoolvenue.com`).

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Multi-Tenant Resolution, Data Isolation, and Oasis Grand Hall Seeding

  Scenario: Resolving active tenant storefront by custom domain
    Given "Oasis Grand Hall" is seeded as active with domain "oasisgrandhall.com" and primary color "#1B365D"
    When a public visitor requests GET "/" with Host header "oasisgrandhall.com"
    Then the response status code is 200 OK
    And the HTML response contains "Oasis Grand Hall" and "--brand-primary: #1B365D"

  Scenario: Resolving a second tenant by subdomain with isolated branding
    Given "Grandview Manor" is active with domain "grandview.zerocoolvenue.com" and primary color "#2E4A3B"
    When a public visitor requests GET "/" with Host header "grandview.zerocoolvenue.com"
    Then the response status code is 200 OK
    And the HTML response contains "Grandview Manor" and "--brand-primary: #2E4A3B"
    And does not contain "Oasis Grand Hall"

  Scenario: Unknown or inactive tenant host returns 404 while health check remains 200
    Given "Suspended Hall" is inactive with domain "suspended.zerocoolvenue.com"
    When a client requests GET "/" with Host "unknown.example.com" or "suspended.zerocoolvenue.com"
    Then the response status code is 404 Not Found
    And GET "/api/health" with Host "unknown.example.com" still returns 200 OK

  Scenario: EF Core global query filter isolates ITenantEntity records per TenantId
    Given two tenants "Oasis Grand Hall" and "Grandview Manor" each have records implementing ITenantEntity
    When queries run with ITenantContext set to "Oasis Grand Hall"
    Then only records matching Oasis Grand Hall's TenantId are returned
    And no records belonging to "Grandview Manor" are exposed

  Scenario: Oasis Grand Hall reference seeder is idempotent
    Given an empty database
    When OasisGrandHallSeeder.SeedAsync is executed twice
    Then exactly one tenant with slug "oasis-grand-hall" exists with timezone "America/Chicago"
    And its booking rules specify 48-hour minimum notice and payment rules specify 50000 cents deposit
    And its primary domain is "oasisgrandhall.com"
```

---

## 4. Implementation Subtasks

- [x] **Red**: Add NuGet packages and generate failing xUnit + FluentAssertions tests covering all 5 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Implement `AppDbContext`, `Tenant`/`TenantDomain`, `ITenantEntity` global query filter, `ITenantContext`, `ITenantResolver`, `TenantResolutionMiddleware`, `TenantContextThemeService`, `OasisGrandHallSeeder`, and `Program.cs` wiring (`qwen2.5-coder:7b` timed out >4m -> Gemini escalation)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` via `.\.ai\verify-slice.ps1`
- [x] **Pass-1 Review**: Local `qwen3.5:9b` review attempted (blocked by stuck `qwen2.5-coder:7b` VRAM runner -> covered by full-diff Pass-2 Gemini audit)
- [x] **Pass-2 Audit**: Full `git diff --staged` passed Gemini architectural & security sign-off
