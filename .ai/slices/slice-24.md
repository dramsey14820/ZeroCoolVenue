# Slice 24: Oasis Grand Hall Reference Catalog, Suite Media & Month Availability API

- **Status**: `Done`
- **Risk**: `High` *(Adds `PresentationJson` columns on `VenueSpace`/`EventPackage`, extends `IPipelineService` + `IStorefrontCatalogService` DTOs, updates `OasisGrandHallSeeder`, and adds public `/api/availability/month` endpoint -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Register the 3 newly downloaded Oasis Grand Hall room/suite reference images (`fireside-room.png`, `grooms-room.png`, `intimate-gathering-space-room.jpg`) in `HomePageDefaults.OasisSeedMedia` so `OasisSeedAssetBootstrapper` and `OasisGrandHallSeeder` publish them under `/uploads/tenants/oasis-grand-hall/homepage/`.
- Add optional `PresentationJson` (`presentation_json`, `jsonb` on PostgreSQL, default `"{}"`) to `VenueSpace` and `EventPackage` entities, with idempotent `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` guards in `DatabaseInitializer.cs` for existing PostgreSQL databases.
- Extend `VenueSpaceResponse` / `UpsertVenueSpaceRequest` and `EventPackageResponse` / `UpsertEventPackageRequest` with **optional default-valued** presentation properties (preserving 100% backward compatibility for all existing callers and tests):
  - `VenueSpace`: `Category` (`"EventSpace"` or `"Suite"`), `AvailabilityLabel`, `BadgeLabel`, `BestFor`, `ImageUrls`.
  - `EventPackage`: `Summary`.
- Update `OasisGrandHallSeeder.cs` (including an idempotent upgrade path for dev databases still holding legacy placeholder slugs `grand-ballroom` / `intimate-celebration`) to seed the authentic Oasis Grand Hall **Getting Ready Suites** (`Bridal Suite`, `Groom's Room`), **Event Spaces** (`Rock Garden Room`, `Fireside Room`, `Both Rooms`, `Intimate Gathering Space`), and **Packages** (`Platinum`, `Gold`, `Silver`, `Bronze` with `"Call for pricing"`).
- Add a tenant-scoped `IPipelineService.GetMonthAvailabilityAsync(int year, int month, CancellationToken)` method and anonymous endpoint `GET /api/availability/month?year=YYYY&month=M` returning reserved/busy dates for the requested month in the active tenant's timezone.
- Add xUnit + FluentAssertions integration tests covering the new Oasis reference seed data, presentation metadata persistence, and `/api/availability/month` endpoint (including validation and tenant isolation).

### Out of Scope
- Redesigning `WeddingsEvents.razor`, `WeddingsEvents.razor.css`, or the browser calendar UI (covered in Slice 25).
- Editing `VenueAdminCatalog.razor` form UI for the new optional presentation fields.
- Changing existing `GET /api/availability?date=YYYY-MM-DD` behavior.

### Target Files
- **Include Existing Unstaged Assets**:
  - `assets/oasis-grand-hall/fireside-room.png`
  - `assets/oasis-grand-hall/grooms-room.png`
  - `assets/oasis-grand-hall/intimate-gathering-space-room.jpg`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/StorefrontModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/PipelineModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueSpace.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventPackage.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageDefaults.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontCatalogService.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineService.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/StorefrontEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineEndpointsTests.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `System.Text.Json`, `Microsoft.EntityFrameworkCore`, `ZeroCoolVenue.Shared.UI.Features.Storefront`, `ZeroCoolVenue.Shared.UI.Features.Pipeline`.

### DTOs & Contracts (`StorefrontModels.cs`)
```csharp
public static class SpaceCategories
{
    public const string EventSpace = "EventSpace";
    public const string Suite = "Suite";
}

public sealed record VenueSpaceResponse(
    Guid Id,
    string Slug,
    string Name,
    int CapacityMin,
    int CapacityMax,
    string Description,
    IReadOnlyList<string> Amenities,
    int SortOrder,
    bool IsActive,
    string Category = SpaceCategories.EventSpace,
    string? AvailabilityLabel = null,
    string? BadgeLabel = null,
    string? BestFor = null,
    IReadOnlyList<string>? ImageUrls = null);

public sealed record UpsertVenueSpaceRequest(
    string Slug,
    string Name,
    int CapacityMin,
    int CapacityMax,
    string Description,
    IReadOnlyList<string> Amenities,
    int SortOrder = 0,
    bool IsActive = true,
    string? Category = null,
    string? AvailabilityLabel = null,
    string? BadgeLabel = null,
    string? BestFor = null,
    IReadOnlyList<string>? ImageUrls = null);

public sealed record EventPackageResponse(
    Guid Id,
    string Slug,
    string Name,
    string GuestTierLabel,
    IReadOnlyList<string> IncludedSpaces,
    IReadOnlyList<string> Features,
    string PriceDisplay,
    int? PriceCents,
    int SortOrder,
    bool IsActive,
    string? Summary = null);

public sealed record UpsertEventPackageRequest(
    string Slug,
    string Name,
    string GuestTierLabel,
    IReadOnlyList<string> IncludedSpaces,
    IReadOnlyList<string> Features,
    string PriceDisplay,
    int? PriceCents,
    int SortOrder = 0,
    bool IsActive = true,
    string? Summary = null);
```

### DTOs & Interface (`PipelineModels.cs`)
```csharp
public sealed record MonthAvailabilityResponse(
    int Year,
    int Month,
    IReadOnlyList<DateOnly> ReservedDates,
    string TimeZoneId);

// Added to IPipelineService:
Task<PipelineResult<MonthAvailabilityResponse>> GetMonthAvailabilityAsync(
    int year,
    int month,
    CancellationToken cancellationToken = default);
```

### Endpoint Contract (`PipelineEndpoints.cs`)
- `GET /api/availability/month?year=2027&month=6` (`.AllowAnonymous()`)
  - Defaults missing `year` / `month` to current UTC year/month when omitted.
  - Returns `400 Bad Request` (`ProblemDetails`) if `year < 2000 || year > 2100 || month < 1 || month > 12`.
  - Returns `200 OK` with `MonthAvailabilityResponse` containing sorted distinct reserved/busy `DateOnly` values for the active tenant (excluding `PendingDeposit` and `Cancelled`).

### SQL Schema / Persistence Notes
- `VenueSpace.PresentationJson` -> column `presentation_json` (`jsonb` on Npgsql, default `"{}"`).
- `EventPackage.PresentationJson` -> column `presentation_json` (`jsonb` on Npgsql, default `"{}"`).
- `DatabaseInitializer.cs` executes idempotent PostgreSQL column guards after `EnsureCreatedAsync` when `dbContext.Database.IsNpgsql()`:
  ```sql
  ALTER TABLE venue_spaces ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{}'::jsonb;
  ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{}'::jsonb;
  ```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Oasis Reference Catalog, Suite Media, and Month Availability API

  Scenario: Oasis Grand Hall seeds authentic suites, event spaces, packages, and media
    Given the Oasis Grand Hall tenant is seeded by OasisGrandHallSeeder
    When GET /api/storefront/spaces and GET /api/storefront/packages are requested for Oasis Grand Hall
    Then spaces include Suite entries "Bridal Suite" and "Groom's Room" with image URLs and 9 am availability labels
    And spaces include EventSpace entries "Rock Garden Room", "Fireside Room", "Both Rooms" (2 image URLs), and "Intimate Gathering Space"
    And packages include "Platinum", "Gold", "Silver", and "Bronze" with summaries and "Call for pricing"

  Scenario: Month availability returns tenant-scoped reserved dates only
    Given Oasis Grand Hall has a DateHeld reservation on 2027-06-14 and a Cancelled reservation on 2027-06-20
    And another tenant has a Contracted reservation on 2027-06-15
    When GET /api/availability/month?year=2027&month=6 is called for Oasis Grand Hall
    Then the response is 200 OK with ReservedDates containing 2027-06-14
    And ReservedDates does not contain 2027-06-20 or 2027-06-15

  Scenario: Month availability rejects out-of-range year or month
    Given an active venue tenant
    When GET /api/availability/month?year=2027&month=13 is requested
    Then the response is 400 Bad Request with a ProblemDetails payload

  Scenario: Existing Oasis dev database with legacy placeholder catalog upgrades safely
    Given an existing Oasis Grand Hall database containing legacy slugs "grand-ballroom" and "intimate-celebration"
    When OasisGrandHallSeeder.SeedAsync runs again
    Then legacy placeholder spaces and packages are replaced idempotently with the authentic Oasis catalog
    And running SeedAsync a third time creates no duplicate rows
```

---

## 4. Implementation Subtasks

- [x] **Red**: Add failing integration tests in `StorefrontEndpointsTests.cs` and `PipelineEndpointsTests.cs` covering the Oasis reference catalog, suite/space presentation metadata, and `/api/availability/month` (`qwen2.5-coder:7b`)
- [x] **Green**: Implement entity/DTO presentation fields, PostgreSQL column guard, `HomePageDefaults` media entries, `OasisGrandHallSeeder` reference catalog + backfill, `StorefrontCatalogService` mapping, and `PipelineService`/`PipelineEndpoints` month availability (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Attempted local `qwen3.5:9b` (diff exceeded 8192-token local ceiling; escalated directly to Pass-2 Gemini High-Risk Audit)
- [x] **Pass-2 Audit**: Passed Gemini architectural & security audit (`Risk: High`) — verified tenant isolation, static DDL guard, `AsNoTracking()`, `CancellationToken`, and tightened `ImageUrls` to relative/`https://` schemes only
