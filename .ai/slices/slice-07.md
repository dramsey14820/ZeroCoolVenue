# Slice 07: Spaces, Packages & Public SSR/SEO Storefront (Oasis Grand Hall Parity)

- **Status**: `Done`
- **Risk**: `High` *(Adds `VenueSpace` and `EventPackage` `ITenantEntity` tables, Oasis Grand Hall reference seed expansion, new `IStorefrontCatalogService` contract, `/api/admin/catalog/*` RBAC endpoints, dynamic `/sitemap.xml`, and `EventVenue` JSON-LD SSR markup -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Add `VenueSpace` and `EventPackage` entities (`ITenantEntity`) and `venue_spaces` / `event_packages` EF Core mappings in `AppDbContext` with automatic global `TenantId` query filters.
- Extend `OasisGrandHallSeeder.SeedAsync` to idempotently seed Oasis Grand Hall reference spaces (`Grand Ballroom`, `Garden Courtyard`, `Bridal & Groom Suites`) and event packages (`Intimate Celebration`, `Signature Grand Package`, `All-Inclusive Estate Experience`) even when the `oasis-grand-hall` tenant row already exists.
- Implement `IStorefrontCatalogService` / `StorefrontCatalogService` scoped strictly to `_tenantContext.TenantId`:
  - Public storefront reads (`AsNoTracking()`): active spaces, active packages, combined storefront snapshot (venue profile + active spaces + active packages + featured published gallery), and canonical `/sitemap.xml` generation.
  - Admin catalog CRUD: list all spaces/packages (active + inactive), create, update, and delete with per-tenant slug uniqueness (`409 Conflict`).
- Expose `StorefrontEndpoints`:
  - Public: `GET /api/storefront/spaces`, `GET /api/storefront/packages`, `GET /api/storefront/snapshot`, and `GET /sitemap.xml` (`application/xml; charset=utf-8`).
  - Admin (`/api/admin/catalog`, `AppPolicies.RequireVenueAdmin`): CRUD for `/spaces` and `/packages`.
- Build Shared UI Static SSR storefront pages with Oasis Grand Hall route & SEO parity (`<PageTitle>`, `<HeadContent>`, canonical link, OpenGraph meta tags, and XSS-safe `EventVenue` JSON-LD):
  - Shared `StorefrontSeoHead.razor` component.
  - Enhanced `Home.razor` (`/`), new `WeddingsEvents.razor` (`/weddings-events`), `PublicGallery.razor` (`/gallery` with SSR `?category=` filter), `About.razor` (`/about`), and `VenueAdminCatalog.razor` (`/admin/catalog`).
  - Update `MainLayout.razor` primary navigation to include `/`, `/weddings-events`, `/gallery`, `/about`, and `/book-a-tour`.

### Out of Scope
- Interactive tour booking engine (`/book-a-tour`, Slice 09), event date availability checker & inquiry pipeline (`/availability`, Slice 11), Stripe checkout (`/payment`, Slice 12), and `VenueCustomer` portal (`/portal`, Slice 13).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueSpace.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventPackage.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/StorefrontModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/StorefrontSeoHead.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/WeddingsEvents.razor` & `WeddingsEvents.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/PublicGallery.razor` & `PublicGallery.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/About.razor` & `About.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/VenueAdminCatalog.razor` & `VenueAdminCatalog.razor.css`
  - `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontCatalogService.cs`
  - `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/StorefrontEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/StorefrontPagesTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs` *(add `DbSet<VenueSpace> VenueSpaces`, `DbSet<EventPackage> EventPackages`, and table/index/jsonb configs)*
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs` *(idempotently seed Oasis Grand Hall spaces & packages)*
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Storefront`)*
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor` *(add storefront nav links while preserving shell/header/footer contract)*
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor` & `Home.razor.css` *(add featured spaces/packages/gallery preview and `StorefrontSeoHead`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `IStorefrontCatalogService`, call `app.MapStorefrontEndpoints()`; preserve explicit `Program.Main`)*
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs` *(register mocked `IStorefrontCatalogService` alongside `ITenantThemeService`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- No new NuGet packages required.
- Namespaces: `Microsoft.AspNetCore.Components.Web` (`HeadContent`, `PageTitle`), `Microsoft.AspNetCore.Http`, `Microsoft.EntityFrameworkCore`, `System.Text.Encodings.Web` (`JavaScriptEncoder`), `System.Text.Json`, `System.Text.RegularExpressions`, `System.Xml.Linq`.

### Shared UI Contracts (`ZeroCoolVenue.Shared.UI.Features.Storefront`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Storefront;

using ZeroCoolVenue.Shared.UI.Features.Gallery;

public sealed record VenueSpaceResponse(
    Guid Id,
    string Slug,
    string Name,
    int CapacityMin,
    int CapacityMax,
    string Description,
    IReadOnlyList<string> Amenities,
    int SortOrder,
    bool IsActive);

public sealed record UpsertVenueSpaceRequest(
    string Slug,
    string Name,
    int CapacityMin,
    int CapacityMax,
    string Description,
    IReadOnlyList<string> Amenities,
    int SortOrder = 0,
    bool IsActive = true);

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
    bool IsActive);

public sealed record UpsertEventPackageRequest(
    string Slug,
    string Name,
    string GuestTierLabel,
    IReadOnlyList<string> IncludedSpaces,
    IReadOnlyList<string> Features,
    string PriceDisplay,
    int? PriceCents,
    int SortOrder = 0,
    bool IsActive = true);

public sealed record StorefrontVenueProfileResponse(
    string VenueName,
    string Slug,
    string Tagline,
    string PrimaryHost,
    string TimeZoneId,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    int DepositAmountCents,
    bool DepositNonRefundable,
    int BalanceDueDaysBeforeEvent,
    string TourHoursSummary);

public sealed record StorefrontSnapshotResponse(
    StorefrontVenueProfileResponse Profile,
    IReadOnlyList<VenueSpaceResponse> Spaces,
    IReadOnlyList<EventPackageResponse> Packages,
    IReadOnlyList<GalleryMediaItemResponse> FeaturedGallery);

public sealed record StorefrontResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static StorefrontResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static StorefrontResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static StorefrontResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static StorefrontResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record StorefrontResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IStorefrontCatalogService
{
    Task<StorefrontResult<StorefrontSnapshotResponse>> GetStorefrontSnapshotAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<IReadOnlyList<VenueSpaceResponse>>> GetPublicSpacesAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<IReadOnlyList<EventPackageResponse>>> GetPublicPackagesAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<string>> GenerateSitemapXmlAsync(string scheme, string requestHost, CancellationToken cancellationToken = default);

    Task<StorefrontResult<IReadOnlyList<VenueSpaceResponse>>> GetAdminSpacesAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<VenueSpaceResponse>> CreateSpaceAsync(UpsertVenueSpaceRequest request, CancellationToken cancellationToken = default);
    Task<StorefrontResult<VenueSpaceResponse>> UpdateSpaceAsync(Guid spaceId, UpsertVenueSpaceRequest request, CancellationToken cancellationToken = default);
    Task<StorefrontResult> DeleteSpaceAsync(Guid spaceId, CancellationToken cancellationToken = default);

    Task<StorefrontResult<IReadOnlyList<EventPackageResponse>>> GetAdminPackagesAsync(CancellationToken cancellationToken = default);
    Task<StorefrontResult<EventPackageResponse>> CreatePackageAsync(UpsertEventPackageRequest request, CancellationToken cancellationToken = default);
    Task<StorefrontResult<EventPackageResponse>> UpdatePackageAsync(Guid packageId, UpsertEventPackageRequest request, CancellationToken cancellationToken = default);
    Task<StorefrontResult> DeletePackageAsync(Guid packageId, CancellationToken cancellationToken = default);
}
```

### API & SEO Endpoints (`StorefrontEndpoints`)
- Public:
  - `GET /api/storefront/spaces` -> `200 OK` (`IReadOnlyList<VenueSpaceResponse>`) or `404`
  - `GET /api/storefront/packages` -> `200 OK` (`IReadOnlyList<EventPackageResponse>`) or `404`
  - `GET /api/storefront/snapshot` -> `200 OK` (`StorefrontSnapshotResponse`) or `404`
  - `GET /sitemap.xml` -> `200 OK` (`application/xml; charset=utf-8`) or `404`
- Admin group `endpoints.MapGroup("/api/admin/catalog").RequireAuthorization(AppPolicies.RequireVenueAdmin)`:
  - `GET /api/admin/catalog/spaces` -> `200 OK`
  - `POST /api/admin/catalog/spaces` -> `201 Created` (`/api/admin/catalog/spaces/{id}`), `400`, or `409`
  - `PUT /api/admin/catalog/spaces/{id:guid}` -> `200 OK`, `400`, `404`, or `409`
  - `DELETE /api/admin/catalog/spaces/{id:guid}` -> `204 No Content` or `404`
  - `GET /api/admin/catalog/packages` -> `200 OK`
  - `POST /api/admin/catalog/packages` -> `201 Created` (`/api/admin/catalog/packages/{id}`), `400`, or `409`
  - `PUT /api/admin/catalog/packages/{id:guid}` -> `200 OK`, `400`, `404`, or `409`
  - `DELETE /api/admin/catalog/packages/{id:guid}` -> `204 No Content` or `404`

### SQL Schema & Validation Rules
```sql
CREATE TABLE venue_spaces (
    id             uuid PRIMARY KEY,
    tenant_id      uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    slug           varchar(100) NOT NULL,
    name           varchar(150) NOT NULL,
    capacity_min   integer NOT NULL,
    capacity_max   integer NOT NULL,
    description    varchar(2000) NOT NULL,
    amenities_json jsonb NOT NULL DEFAULT '[]'::jsonb,
    sort_order     integer NOT NULL DEFAULT 0,
    is_active      boolean NOT NULL DEFAULT true
);
CREATE INDEX ix_venue_spaces_tenant_active_sort ON venue_spaces (tenant_id, is_active, sort_order);
CREATE UNIQUE INDEX ux_venue_spaces_tenant_slug ON venue_spaces (tenant_id, slug);

CREATE TABLE event_packages (
    id                   uuid PRIMARY KEY,
    tenant_id            uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    slug                 varchar(100) NOT NULL,
    name                 varchar(150) NOT NULL,
    guest_tier_label     varchar(100) NOT NULL,
    included_spaces_json jsonb NOT NULL DEFAULT '[]'::jsonb,
    features_json        jsonb NOT NULL DEFAULT '[]'::jsonb,
    price_display        varchar(100) NOT NULL,
    price_cents          integer NULL,
    sort_order           integer NOT NULL DEFAULT 0,
    is_active            boolean NOT NULL DEFAULT true
);
CREATE INDEX ix_event_packages_tenant_active_sort ON event_packages (tenant_id, is_active, sort_order);
CREATE UNIQUE INDEX ux_event_packages_tenant_slug ON event_packages (tenant_id, slug);
```
- **JSONB Portability**: Apply `.HasColumnType("jsonb")` only when `Database.IsNpgsql()` (matching `Tenant` config in `AppDbContext`) so SQLite/InMemory tests work seamlessly.
- **Validation**:
  - `Slug`: lowercase trimmed, required, max 100, matches `^[a-z0-9]+(?:-[a-z0-9]+)*$`. Duplicate slug within the same tenant returns `409 Conflict`.
  - `VenueSpace`: `Name` required (max 150), `CapacityMin >= 1`, `CapacityMax >= CapacityMin`, `Description` required (max 2000), `Amenities` <= 30 non-empty items (each <= 100 chars).
  - `EventPackage`: `Name` required (max 150), `GuestTierLabel` required (max 100), `PriceDisplay` required (max 100), `PriceCents` is `null` or `>= 0`, `IncludedSpaces` & `Features` <= 30 non-empty items each (each <= 150 chars).
- **SEO & XSS Safety**:
  - `StorefrontSeoHead.razor` renders `<PageTitle>`, `<HeadContent>` (`description`, `canonical`, `og:title`, `og:description`, `og:type`, `og:url`), and optional `EventVenue` JSON-LD serialized with `JsonSerializer.Serialize(payload, new JsonSerializerOptions { Encoder = JavaScriptEncoder.Default })` so `<`, `>`, `&` are safely escaped (no `</script>` injection).
  - `/sitemap.xml` uses `XDocument` (`http://www.sitemaps.org/schemas/sitemap/0.9`) with the tenant's primary `TenantDomain.HostName` (or sanitized `requestHost`) and emits `/`, `/weddings-events`, `/gallery`, `/about`, `/book-a-tour`, `/availability`, `/payment`.
- **UI**: Pure CSS Grid/Flexbox in `.razor.css`, mobile-first, `min-height: 44px` controls, Razor components inject `I*Service` interfaces only (never `AppDbContext`).

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Spaces, Packages, and Public SSR/SEO Storefront

  Scenario: Oasis Grand Hall seed populates spaces and packages and public APIs return active items only
    Given Oasis Grand Hall is seeded with active spaces and packages
    And a VenueAdmin creates an inactive space "hidden-loft" and an inactive package "draft-tier"
    When an anonymous visitor calls GET "/api/storefront/spaces" and GET "/api/storefront/packages" on host "oasisgrandhall.com"
    Then both return 200 OK ordered by SortOrder
    And neither response includes "hidden-loft" or "draft-tier"
    And GET "/api/admin/catalog/spaces" and GET "/api/admin/catalog/packages" as VenueAdmin include both active and inactive items

  Scenario: Admin catalog CRUD enforces validation, per-tenant slug uniqueness, and tenant isolation
    Given Tenant A ("oasisgrandhall.com") and Tenant B ("grandviewmanor.com") each have an authenticated VenueAdmin
    When Tenant A creates space "grand-ballroom" with CapacityMin = 50 and CapacityMax = 300 via POST "/api/admin/catalog/spaces"
    Then creating a duplicate "grand-ballroom" in Tenant A returns 409 Conflict
    And creating "grand-ballroom" in Tenant B returns 201 Created
    And creating a space with CapacityMin > CapacityMax or invalid slug returns 400 Bad Request
    And Tenant B attempting PUT or DELETE on Tenant A's space ID returns 404 Not Found

  Scenario: Anonymous, VenueCustomer, and cross-tenant VenueAdmin callers are blocked from /api/admin/catalog
    Given an anonymous client, a VenueCustomer of Oasis Grand Hall, and a VenueAdmin of Grandview Manor
    When each calls GET "/api/admin/catalog/spaces" on host "oasisgrandhall.com"
    Then the anonymous client receives 401 Unauthorized
    And the VenueCustomer and Grandview Manor VenueAdmin receive 403 Forbidden

  Scenario: Dynamic /sitemap.xml renders canonical URLs for the resolved tenant
    Given active tenant "Oasis Grand Hall" with primary domain "oasisgrandhall.com"
    When an anonymous visitor requests GET "/sitemap.xml" on host "oasisgrandhall.com"
    Then the response is 200 OK with Content-Type containing "application/xml"
    And the XML urlset contains "https://oasisgrandhall.com/", "https://oasisgrandhall.com/weddings-events", "https://oasisgrandhall.com/gallery", "https://oasisgrandhall.com/about", and "https://oasisgrandhall.com/book-a-tour"

  Scenario: WeddingsEvents and About pages render spaces, packages, venue info, and XSS-safe EventVenue JSON-LD
    Given IStorefrontCatalogService returns Oasis Grand Hall profile, 2 spaces, and 2 packages
    When WeddingsEvents and About are rendered in bUnit
    Then WeddingsEvents displays space names, capacities, package names, guest tiers, prices, and deposit policy notice
    And About displays the venue address "6009 Northwest Expy", contact details, and tour hours
    And StorefrontSeoHead emits valid "EventVenue" JSON-LD without unescaped "</script>" tags

  Scenario: PublicGallery renders published media with category filter via IGalleryMediaService
    Given IGalleryMediaService returns published gallery items across "Weddings" and "Spaces" categories
    When PublicGallery is rendered in bUnit with Category = "Weddings"
    Then IGalleryMediaService.GetPublishedGalleryAsync is invoked with "Weddings"
    And the rendered markup displays the matching media cards with alt text and category filter links
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute + bUnit tests covering all 6 Gherkin scenarios (`qwen2.5-coder:7b` + Gemini test-harness alignment)
- [x] **Green**: Implement `VenueSpace`/`EventPackage` entities, `AppDbContext` mappings, `OasisGrandHallSeeder` updates, `StorefrontCatalogService`, `StorefrontEndpoints`, SSR storefront pages + `StorefrontSeoHead` + `VenueAdminCatalog`, `MainLayout` nav update, and `Program.cs` wiring (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Attempted local `qwen3.5:9b` review on `git diff --staged` *(skipped: ~46k-token staged diff exceeded 8192-token local context cap; full diff audited in Pass-2)*
- [x] **Pass-2 Audit**: Submit `git diff --staged` for Gemini architectural & security sign-off (`Risk: High`) — **PASS**
