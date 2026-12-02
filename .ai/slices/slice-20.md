# Slice 20: Concurrency-Safe `IDbContextFactory<AppDbContext>` for Blazor Services

- **Status**: `Done`
- **Risk**: `High` *(Core persistence infrastructure, `AppDbContext` lifetime/factory wiring in `Program.cs`, and multi-tenant service data access across Blazor SSR + InteractiveServer -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### Problem Summary
During Blazor SSR (`StaticHtmlRenderer`) and InteractiveServer rendering, `MainLayout.razor` (`OnInitializedAsync` -> `IHomePageService.GetPublicHomePageAsync`) executes concurrently with the active page component (`Home.razor`, `About.razor`, `PublicGallery.razor`, `BookTour.razor`, `Availability.razor`, `PaymentPage.razor`, `CustomerPortal.razor`, `VenueAdmin*.razor`, `SuperAdminTenantDetail.razor` + nested `SuperAdminTenantHomepagePanel.razor`). Because all services previously shared a single scoped `AppDbContext`, EF Core threw:

> `InvalidOperationException: A second operation was started on this context instance before a previous operation completed.`

### In Scope
- Create `ScopedAppDbContextFactory : IDbContextFactory<AppDbContext>` in `src/ZeroCoolVenue.Web/Infrastructure/Persistence/ScopedAppDbContextFactory.cs` that creates a fresh `AppDbContext` bound to the current scoped `DbContextOptions<AppDbContext>` and `ITenantContext` on each call.
- Register `builder.Services.AddScoped<IDbContextFactory<AppDbContext>, ScopedAppDbContextFactory>();` in `src/ZeroCoolVenue.Web/Program.cs` while preserving `AddDbContext<AppDbContext>(...)` for ASP.NET Core Identity (`UserManager`, `SignInManager`) and existing `WebApplicationFactory` test overrides.
- Refactor all non-Identity Blazor-facing feature services to inject `IDbContextFactory<AppDbContext>` and create a short-lived `await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);` per operation:
  - `HomePageService`
  - `StorefrontCatalogService`
  - `GalleryMediaService`
  - `TourBookingService`
  - `PipelineService`
  - `PaymentService`
  - `CustomerPortalService`
  - `CalendarSyncService`
  - `NotificationService`
- Preserve all global `TenantId` query filters, `AsNoTracking()` read behavior, transactions (within a single created `dbContext`), and `CancellationToken` propagation.
- Add automated regression tests verifying concurrent calls across `HomePageService`, `StorefrontCatalogService`, and `GalleryMediaService` within the same DI scope (simulating `MainLayout` + `@Body` concurrent execution) and end-to-end SSR `GET /` rendering with zero `InvalidOperationException`.

### Out of Scope
- Changing `AuthService`, `PlatformAdminService`, or `VenueAdminService` Identity `UserManager`/`SignInManager` transactions (they remain on the scoped `AppDbContext`, which no longer collides with `MainLayout` or any non-Identity service).
- Database schema changes or EF Core migrations.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/ScopedAppDbContextFactory.cs`
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Persistence/DbContextConcurrencyTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageService.cs`
  - `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontCatalogService.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryMediaService.cs`
  - `src/ZeroCoolVenue.Web/Features/Tours/TourBookingService.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineService.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Web/Features/Portal/CustomerPortalService.cs`
  - `src/ZeroCoolVenue.Web/Features/Calendar/CalendarSyncService.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`

---

## 2. Data Contracts / Interfaces / Architecture

### Required Namespaces & Packages
- `Microsoft.EntityFrameworkCore` (`IDbContextFactory<AppDbContext>`, `DbContextOptions<AppDbContext>`)
- `ZeroCoolVenue.Web.Infrastructure.Persistence`
- `ZeroCoolVenue.Web.Infrastructure.Tenancy` (`ITenantContext`)
- Tests: `FluentAssertions`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.Data.Sqlite`, `Microsoft.EntityFrameworkCore`, `Microsoft.Extensions.DependencyInjection`, `Xunit`

### `ScopedAppDbContextFactory` Contract
```csharp
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public sealed class ScopedAppDbContextFactory : IDbContextFactory<AppDbContext>
{
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ITenantContext _tenantContext;

    public ScopedAppDbContextFactory(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tenantContext);

        _options = options;
        _tenantContext = tenantContext;
    }

    public AppDbContext CreateDbContext() => new(_options, _tenantContext);
}
```

### Service Pattern
Every method in the refactored services creates and disposes its own context:
```csharp
await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
```
Because `ScopedAppDbContextFactory` passes the request/circuit's scoped `ITenantContext` into each `AppDbContext`, EF Core's global `TenantId` query filter (`e.TenantId == CurrentTenantId.Value`) remains strictly enforced on every query.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Concurrency-Safe DbContext Access Across Blazor Layout and Page Services

  Scenario: Happy path - Concurrent HomePageService and StorefrontCatalogService calls in one DI scope succeed without DbContext collision
    Given a seeded Oasis Grand Hall tenant backed by a multi-connection SQLite database file
    And a single DI scope with TenantContext resolved to Oasis Grand Hall
    When HomePageService.GetPublicHomePageAsync, HomePageService.GetPublicHomePageAsync, StorefrontCatalogService.GetStorefrontSnapshotAsync, and GalleryMediaService.GetPublishedGalleryAsync execute concurrently via Task.WhenAll
    Then all four calls succeed with HTTP 200 results and zero InvalidOperationException errors

  Scenario: Tenant isolation - Contexts created by ScopedAppDbContextFactory enforce global TenantId query filters
    Given two tenants "oasis-grand-hall" and "grandview-manor" each with distinct GalleryMedia rows
    And TenantContext is set to "oasis-grand-hall"
    When ScopedAppDbContextFactory.CreateDbContext creates two separate AppDbContext instances
    Then both instances are distinct object references and only return GalleryMedia belonging to "oasis-grand-hall"

  Scenario: SSR rendering - GET / renders MainLayout and Home.razor concurrently without unhandled exception
    Given a running WebApplicationFactory host with Oasis Grand Hall seeded
    When a client requests GET / with Host "oasisgrandhall.com"
    Then the response status is 200 OK
    And the HTML contains both the MainLayout navigation header and the Home.razor luxury hero headline
```

---

## 4. Implementation Subtasks

- [x] **Red**: Create `tests/ZeroCoolVenue.Tests/Infrastructure/Persistence/DbContextConcurrencyTests.cs` covering all 3 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Create `ScopedAppDbContextFactory.cs`, wire DI in `Program.cs`, and refactor the 9 feature services to use `IDbContextFactory<AppDbContext>` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Checked staged diff (exceeded 8192-token local context cap across 9 refactored services; audited in full during Pass-2)
- [x] **Pass-2 Audit**: PASS — Gemini architectural & security audit (`Risk: High`) verified `ScopedAppDbContextFactory` preserves global `TenantId` query filters, every service uses `await using` short-lived contexts, transactions stay atomic within one context, and `dotnet build -warnaserror` + `dotnet test` pass 100%
