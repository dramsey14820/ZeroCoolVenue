# Slice 61: Multi-Tenant CMS Pages, Site Navigation, Oasis Seed & Dynamic Sitemap

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(adds `CmsPage` `ITenantEntity` table + `tenants.site_navigation_json` column, introduces `ICmsService` shared contract, enforces reserved-slug / URL / preview authorization guards, seeds Oasis Grand Hall CMS pages & navigation, and updates `/sitemap.xml` -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- **Persistence (`CmsPage`, `Tenant`, `AppDbContext`, `DatabaseInitializer`)**:
  - Create `CmsPage : ITenantEntity` (`cms_pages`) with tenant-scoped global query filter, unique `(tenant_id, slug)` index (`ux_cms_pages_tenant_slug`), status/enabled/sort index (`ix_cms_pages_tenant_status_enabled`), `DraftBlocksJson` (`jsonb`), `PublishedBlocksJson` (`jsonb`, nullable), `IsBuiltIn`, `IsEnabled`, `IncludeInSitemap`, `Status` (`Draft` | `Published`), `SortOrder`, `CreatedAtUtc`, `UpdatedAtUtc`, `PublishedAtUtc`.
  - Add `SiteNavigationJson` (`site_navigation_json`, `jsonb`, required, default `"{}"`) to `Tenant`.
  - Add `DatabaseInitializer.NpgsqlCmsSchemaStatements` (keeping existing `NpgsqlPresentationColumnStatements` and `NpgsqlDomainVerificationColumnStatements` untouched) executed on Npgsql startup:
    - `ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_navigation_json jsonb NOT NULL DEFAULT '{{}}'::jsonb;`
    - `CREATE TABLE IF NOT EXISTS cms_pages (...);`
    - `CREATE UNIQUE INDEX IF NOT EXISTS ux_cms_pages_tenant_slug ON cms_pages (tenant_id, slug);`
    - `CREATE INDEX IF NOT EXISTS ix_cms_pages_tenant_status_enabled ON cms_pages (tenant_id, status, is_enabled, sort_order);`
- **Shared CMS Contracts (`CmsModels.cs`)**:
  - Define `CmsPageStatuses` (`Draft`, `Published`), `CmsBlockTypes` (`PageHero`, `SplitTextMedia`, `FeatureCards`, `FaqAccordion`, `VideoShowcase`, `GalleryStrip`, `CtaBanner`, `RichText`), `CmsBlockItemDto`, `CmsBlockDto`, `SiteNavLinkDto`, `SiteFooterColumnDto`, `SiteNavigationConfigDto`, `SiteNavigationResponse`, `UpdateSiteNavigationRequest`, `CmsPageSummaryResponse`, `CmsPageDetailResponse`, `PublicCmsPageResponse`, `CreateCmsPageRequest`, `SaveCmsPageDraftRequest`, `CmsResult` / `CmsResult<T>`, and `ICmsService`.
- **CMS Defaults, Reserved-Slug Guard & Oasis Seed (`CmsDefaults.cs`, `OasisGrandHallSeeder.cs`)**:
  - Define `CmsDefaults` with:
    - Reserved slug list (system & dedicated storefront routes): `admin`, `portal`, `superadmin`, `login`, `register`, `logout`, `access-denied`, `api`, `_framework`, `_content`, `uploads`, `health`, `sitemap`, `sitemap.xml`, `robots.txt`, `weddings-events`, `pricing`, `gallery`, `book-a-tour`, `availability`, `payment`, `pay-retainer`.
    - Built-in CMS slugs: `about`, `faq`, `weddings`, `private-events`, `thank-you`.
    - `CreateDefaultNavigation()` and `CreateOasisNavigation()` (exact match to Oasis header links, primary CTA, utility links, and footer `Company` links).
    - `CreateOasisBuiltInPages(Guid tenantId, DateTimeOffset now)` seeding all 5 Oasis built-in pages as `IsBuiltIn = true`, `IsEnabled = true`, `Status = Published`, with `IncludeInSitemap = false` for `thank-you` and `true` for the other 4, plus authentic structured blocks matching existing Oasis pages.
  - Update `OasisGrandHallSeeder.SeedAsync(...)` to:
    - Populate `SiteNavigationJson` on newly created Oasis tenant and backfill existing Oasis tenant when `SiteNavigationJson` is empty or `"{}"` (idempotent; never overwrites admin edits).
    - Seed missing built-in Oasis `CmsPage` rows using `.IgnoreQueryFilters()` (idempotent; never overwrites existing admin edits).
- **CMS Service (`CmsService.cs`)**:
  - Implement `ICmsService` scoped to `_tenantContext.TenantId` (`404` when no active tenant resolved):
    - **Draft -> Preview -> Publish for Pages**:
      - `GetPublicPageBySlugAsync(slug, includeDraftPreview, ct)`: normalizes slug; when `includeDraftPreview == false`, returns `200` with `PublishedBlocks` only if `IsEnabled && Status == Published && PublishedBlocksJson is not null` (else `404`); when `includeDraftPreview == true`, returns `200` with `DraftBlocks` and `IsPreview = true` (even if `Draft` or disabled, `404` only if slug does not exist for tenant).
      - `CreatePageAsync`: validates slug format (`^[a-z0-9]+(?:-[a-z0-9]+)*$`, `1..100`), rejects reserved slugs (`400`), rejects duplicate slug for tenant (`409`), validates title/meta/blocks/URLs (`400`), creates page in `Status = Draft` with `PublishedBlocksJson = null` (`201 Created`).
      - `SavePageDraftAsync`: finds page by `Id` (tenant-scoped via global query filter, `404` if missing); rejects renaming `Slug` on `IsBuiltIn` pages (`400`); rejects reserved slugs (`400`) and duplicate tenant slugs (`409`); updates `DraftBlocksJson` and metadata without altering `PublishedBlocksJson` or `Status` (`HasUnpublishedChanges` reflects `Status != Published || DraftBlocksJson != PublishedBlocksJson`).
      - `PublishPageAsync`: copies `DraftBlocksJson` -> `PublishedBlocksJson`, sets `Status = Published`, `PublishedAtUtc = now`, `UpdatedAtUtc = now`.
      - `UnpublishPageAsync`: sets `Status = Draft`, `PublishedBlocksJson = null`, `PublishedAtUtc = null`, `UpdatedAtUtc = now`.
      - `DeletePageAsync`: returns `404` if missing; rejects `IsBuiltIn == true` (`400 Bad Request`); removes custom page (`204 NoContent`).
    - **Draft -> Preview -> Publish for Site Navigation**:
      - Stores `SiteNavigationStorageEnvelope` (`Draft`, `Published`, `UpdatedAtUtc`, `PublishedAtUtc`) in `Tenant.SiteNavigationJson`.
      - `GetPublicNavigationAsync(includeDraftPreview, ct)`: returns `Draft` when `includeDraftPreview == true`, else `Published` (falling back to `CmsDefaults.CreateDefaultNavigation()` if unset).
      - `GetAdminNavigationAsync`, `SaveNavigationDraftAsync`, `PublishNavigationAsync`: enforces layout-safe caps (`HeaderLinks <= 7`, `UtilityLinks <= 6`, `FooterColumns <= 4`, `Links per column <= 10`) and safe link URLs (`/` relative excluding `//`, or `https://`; rejects `javascript:`, `data:`, `http://`, protocol-relative `//`).
    - **Content & URL Safety Validation**:
      - Blocks: max `30` blocks per page; `Type` must be in `CmsBlockTypes.All`; `MediaUrl`, `PosterUrl`, `CtaHref`, `SecondaryCtaHref`, `Item.MediaUrl`, `Item.LinkHref` must be safe relative (`/` not `//`) or `https://`; `VideoEmbedUrl` must be `https://` on allowlisted hosts (`youtube.com`, `www.youtube.com`, `youtu.be`, `youtube-nocookie.com`, `www.youtube-nocookie.com`, `vimeo.com`, `player.vimeo.com`).
- **CMS API Endpoints (`CmsEndpoints.cs`)**:
  - Public storefront endpoints (`.AllowAnonymous()`, tenant-resolved):
    - `GET /api/storefront/cms/navigation` (optional `?preview=true` requires authenticated authorization against `AppPolicies.RequireVenueAdmin`, returning `401` if unauthenticated or `403` if unauthorized!)
    - `GET /api/storefront/cms/pages/{slug}` (same strict `?preview=true` authorization gate!)
  - VenueAdmin endpoints (`/api/admin/cms`, `.RequireAuthorization(AppPolicies.RequireVenueAdmin)`):
    - `GET /api/admin/cms/pages`
    - `GET /api/admin/cms/pages/{id:guid}`
    - `POST /api/admin/cms/pages` (`201 Created`)
    - `PUT /api/admin/cms/pages/{id:guid}`
    - `POST /api/admin/cms/pages/{id:guid}/publish`
    - `POST /api/admin/cms/pages/{id:guid}/unpublish`
    - `DELETE /api/admin/cms/pages/{id:guid}` (`204 NoContent`)
    - `GET /api/admin/cms/navigation`
    - `PUT /api/admin/cms/navigation`
    - `POST /api/admin/cms/navigation/publish`
- **Dynamic `/sitemap.xml` (`StorefrontCatalogService.cs`)**:
  - Keep core interactive/catalog storefront routes (`/`, `/weddings-events`, `/gallery`, `/book-a-tour`, `/availability`, `/payment`).
  - Query tenant-scoped `dbContext.CmsPages.AsNoTracking().Where(p => p.IsEnabled && p.IncludeInSitemap && p.Status == CmsPageStatuses.Published).OrderBy(p => p.SortOrder).ThenBy(p => p.Slug)` and emit `/{page.Slug}` entries (deduplicated case-insensitively), omitting `Draft`, disabled (`IsEnabled = false`), or excluded (`IncludeInSitemap = false`, e.g., `thank-you`) pages.
- **DI & Endpoint Registration (`Program.cs`)**:
  - Register `ICmsService -> CmsService` (scoped) and call `app.MapCmsEndpoints();`.

### Out of Scope
- Blazor UI wiring of `SiteHeader`/`SiteFooter` and `/admin/navigation` menu editor (Slice 62).
- Media `UsageScope` and video file uploads (Slice 63).
- Blazor CMS block renderer components and `/{Slug}` dynamic route migration (Slice 64).
- VenueAdmin Page & Block Builder UI (`/admin/pages`) and Style Studio (`/admin/design`) / SuperAdmin cross-tenant CMS endpoints (Slices 65–66).

### Target Files
> Edit or create ONLY these files:
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/CmsPage.cs`
  - `src/ZeroCoolVenue.Web/Features/Cms/CmsDefaults.cs`
  - `src/ZeroCoolVenue.Web/Features/Cms/CmsService.cs`
  - `src/ZeroCoolVenue.Web/Features/Cms/CmsEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/CmsEndpointsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontCatalogService.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `using System.Text.Json;`
- `using System.Text.RegularExpressions;`
- `using Microsoft.AspNetCore.Authorization;`
- `using Microsoft.AspNetCore.Http;` (`StatusCodes`, `Results`, `HttpContext`)
- `using Microsoft.EntityFrameworkCore;`
- `using ZeroCoolVenue.Shared.UI.Features.Auth;`
- `using ZeroCoolVenue.Shared.UI.Features.Cms;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;`
- `using ZeroCoolVenue.Web.Infrastructure.Tenancy;`

### Shared Contracts (`src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Cms;

public static class CmsPageStatuses
{
    public const string Draft = "Draft";
    public const string Published = "Published";
}

public static class CmsBlockTypes
{
    public const string PageHero = "PageHero";
    public const string SplitTextMedia = "SplitTextMedia";
    public const string FeatureCards = "FeatureCards";
    public const string FaqAccordion = "FaqAccordion";
    public const string VideoShowcase = "VideoShowcase";
    public const string GalleryStrip = "GalleryStrip";
    public const string CtaBanner = "CtaBanner";
    public const string RichText = "RichText";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        PageHero,
        SplitTextMedia,
        FeatureCards,
        FaqAccordion,
        VideoShowcase,
        GalleryStrip,
        CtaBanner,
        RichText
    };
}

public sealed record CmsBlockItemDto(
    string Heading,
    string Body,
    string? MediaUrl = null,
    string? MediaAlt = null,
    string? LinkLabel = null,
    string? LinkHref = null,
    string? Badge = null);

public sealed record CmsBlockDto(
    string Id,
    string Type,
    int SortOrder,
    string? Eyebrow = null,
    string? Heading = null,
    string? Subheading = null,
    string? Body = null,
    string? MediaUrl = null,
    string? MediaAlt = null,
    string? VideoEmbedUrl = null,
    string? PosterUrl = null,
    string? CtaLabel = null,
    string? CtaHref = null,
    string? SecondaryCtaLabel = null,
    string? SecondaryCtaHref = null,
    string? Variant = null,
    IReadOnlyList<CmsBlockItemDto>? Items = null);

public sealed record SiteNavLinkDto(
    string Label,
    string Href,
    bool IsVisible = true,
    int SortOrder = 0,
    bool OpenInNewTab = false);

public sealed record SiteFooterColumnDto(
    string Heading,
    IReadOnlyList<SiteNavLinkDto> Links,
    int SortOrder = 0);

public sealed record SiteNavigationConfigDto(
    IReadOnlyList<SiteNavLinkDto> HeaderLinks,
    SiteNavLinkDto PrimaryCta,
    IReadOnlyList<SiteNavLinkDto> UtilityLinks,
    IReadOnlyList<SiteFooterColumnDto> FooterColumns);

public sealed record SiteNavigationResponse(
    SiteNavigationConfigDto Draft,
    SiteNavigationConfigDto Published,
    bool HasUnpublishedChanges,
    DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record UpdateSiteNavigationRequest(
    IReadOnlyList<SiteNavLinkDto> HeaderLinks,
    SiteNavLinkDto PrimaryCta,
    IReadOnlyList<SiteNavLinkDto> UtilityLinks,
    IReadOnlyList<SiteFooterColumnDto> FooterColumns);

public sealed record CmsPageSummaryResponse(
    Guid Id,
    string Slug,
    string Title,
    string? MetaDescription,
    bool IsBuiltIn,
    bool IsEnabled,
    bool IncludeInSitemap,
    string Status,
    bool HasUnpublishedChanges,
    int SortOrder,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record CmsPageDetailResponse(
    Guid Id,
    string Slug,
    string Title,
    string? MetaDescription,
    bool IsBuiltIn,
    bool IsEnabled,
    bool IncludeInSitemap,
    string Status,
    bool HasUnpublishedChanges,
    int SortOrder,
    IReadOnlyList<CmsBlockDto> DraftBlocks,
    IReadOnlyList<CmsBlockDto>? PublishedBlocks,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public sealed record PublicCmsPageResponse(
    Guid Id,
    string Slug,
    string Title,
    string? MetaDescription,
    bool IsBuiltIn,
    bool IsPreview,
    IReadOnlyList<CmsBlockDto> Blocks,
    DateTimeOffset? PublishedAtUtc);

public sealed record CreateCmsPageRequest(
    string Slug,
    string Title,
    string? MetaDescription = null,
    bool IsEnabled = true,
    bool IncludeInSitemap = true,
    int SortOrder = 0,
    IReadOnlyList<CmsBlockDto>? Blocks = null);

public sealed record SaveCmsPageDraftRequest(
    string Slug,
    string Title,
    string? MetaDescription = null,
    bool IsEnabled = true,
    bool IncludeInSitemap = true,
    int SortOrder = 0,
    IReadOnlyList<CmsBlockDto>? Blocks = null);

public sealed record CmsResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static CmsResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static CmsResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static CmsResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static CmsResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record CmsResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ICmsService
{
    Task<CmsResult<PublicCmsPageResponse>> GetPublicPageBySlugAsync(
        string slug,
        bool includeDraftPreview = false,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationConfigDto>> GetPublicNavigationAsync(
        bool includeDraftPreview = false,
        CancellationToken cancellationToken = default);

    Task<CmsResult<IReadOnlyList<CmsPageSummaryResponse>>> GetAdminPagesAsync(
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> GetAdminPageByIdAsync(
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> CreatePageAsync(
        CreateCmsPageRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> SavePageDraftAsync(
        Guid pageId,
        SaveCmsPageDraftRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> PublishPageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<CmsPageDetailResponse>> UnpublishPageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult> DeletePageAsync(
        Guid pageId,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> GetAdminNavigationAsync(
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> SaveNavigationDraftAsync(
        UpdateSiteNavigationRequest request,
        CancellationToken cancellationToken = default);

    Task<CmsResult<SiteNavigationResponse>> PublishNavigationAsync(
        CancellationToken cancellationToken = default);
}
```

### Entity (`src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/CmsPage.cs`)
```csharp
namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class CmsPage : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? MetaDescription { get; set; }
    public bool IsBuiltIn { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IncludeInSitemap { get; set; } = true;
    public string Status { get; set; } = "Draft";
    public string DraftBlocksJson { get; set; } = "[]";
    public string? PublishedBlocksJson { get; set; }
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? PublishedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
}
```

### SQL Schema (PostgreSQL Upgrade Statements in `DatabaseInitializer.cs`)
```sql
ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_navigation_json jsonb NOT NULL DEFAULT '{}'::jsonb;

CREATE TABLE IF NOT EXISTS cms_pages (
    id uuid NOT NULL PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    slug character varying(100) NOT NULL,
    title character varying(200) NOT NULL,
    meta_description character varying(500) NULL,
    is_built_in boolean NOT NULL DEFAULT FALSE,
    is_enabled boolean NOT NULL DEFAULT TRUE,
    include_in_sitemap boolean NOT NULL DEFAULT TRUE,
    status character varying(20) NOT NULL DEFAULT 'Draft',
    draft_blocks_json jsonb NOT NULL DEFAULT '[]'::jsonb,
    published_blocks_json jsonb NULL,
    sort_order integer NOT NULL DEFAULT 0,
    created_at_utc timestamp with time zone NOT NULL,
    updated_at_utc timestamp with time zone NOT NULL,
    published_at_utc timestamp with time zone NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_cms_pages_tenant_slug ON cms_pages (tenant_id, slug);
CREATE INDEX IF NOT EXISTS ix_cms_pages_tenant_status_enabled ON cms_pages (tenant_id, status, is_enabled, sort_order);
```
*(In `DatabaseInitializer.NpgsqlCmsSchemaStatements`, double-escape `{` and `}` as `{{` and `}}` so EF Core `ExecuteSqlRawAsync` / `IRawSqlCommandBuilder` formats cleanly without `FormatException`.)*

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Multi-tenant CMS pages, navigation, Oasis seed, and dynamic sitemap

  Scenario: Happy path - Draft -> Preview -> Publish workflow isolates draft edits from public storefront
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When the VenueAdmin creates a custom page with slug "corporate-retreats" and a PageHero block
    Then POST /api/admin/cms/pages returns 201 Created with Status = "Draft" and HasUnpublishedChanges = true
    And anonymous GET /api/storefront/cms/pages/corporate-retreats returns 404 Not Found
    And authenticated VenueAdmin GET /api/storefront/cms/pages/corporate-retreats?preview=true returns 200 OK with IsPreview = true and the draft block
    When the VenueAdmin calls POST /api/admin/cms/pages/{id}/publish
    Then anonymous GET /api/storefront/cms/pages/corporate-retreats returns 200 OK with IsPreview = false and the published block
    When the VenueAdmin saves a new draft heading via PUT /api/admin/cms/pages/{id} without publishing
    Then anonymous GET /api/storefront/cms/pages/corporate-retreats still serves the previous published heading while ?preview=true serves the updated draft heading

  Scenario: Reserved-slug, built-in protection, and unsafe URL / block validation guards
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When creating a page with a reserved slug ("admin", "api", "gallery", or "_framework") or an invalid block type or a "javascript:alert(1)" link or a non-YouTube/Vimeo video embed URL
    Then POST /api/admin/cms/pages returns 400 Bad Request
    And creating a page with an already existing tenant slug returns 409 Conflict
    And attempting to rename the slug of or delete a seeded built-in page ("about") returns 400 Bad Request

  Scenario: Site navigation Draft -> Preview -> Publish and layout-safe header link cap
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When saving navigation draft with 8 header links or a "javascript:" href
    Then PUT /api/admin/cms/navigation returns 400 Bad Request
    When saving a valid navigation draft with an added "Corporate Events" link
    Then anonymous GET /api/storefront/cms/navigation still returns the published Oasis navigation while authenticated ?preview=true returns the draft navigation
    When calling POST /api/admin/cms/navigation/publish
    Then anonymous GET /api/storefront/cms/navigation returns the updated navigation with "Corporate Events"

  Scenario: Oasis Grand Hall seed populates built-in CMS pages and navigation idempotently
    Given OasisGrandHallSeeder.SeedAsync runs twice against a database
    Then Oasis Grand Hall has exactly 5 built-in Published CMS pages ("about", "faq", "weddings", "private-events", "thank-you") with "thank-you" marked IncludeInSitemap = false
    And Oasis SiteNavigationJson contains the 5 Oasis header links, "Book a Tour" CTA, 3 utility links, and the "Company" footer column
    And running SeedAsync again does not overwrite a VenueAdmin's published edit to the "about" page

  Scenario: Dynamic /sitemap.xml reflects published, enabled, sitemap-included CMS pages only
    Given Oasis Grand Hall has seeded built-in pages plus a newly created custom page "corporate-retreats" in Draft
    When anonymous GET /sitemap.xml is requested on oasisgrandhall.com
    Then /sitemap.xml includes core routes plus /about, /faq, /weddings, /private-events and excludes /thank-you and /corporate-retreats
    When "corporate-retreats" is published with IncludeInSitemap = true and "faq" is disabled (IsEnabled = false)
    Then /sitemap.xml includes /corporate-retreats and excludes /faq

  Scenario: Strict multi-tenant isolation, preview authorization, and platform-root isolation
    Given Tenant A ("oasis-grand-hall") and Tenant B ("starlight-pavilion") each with CMS pages
    When an anonymous caller requests GET /api/storefront/cms/pages/about?preview=true
    Then the response is 401 Unauthorized
    When a VenueAdmin for Tenant A requests GET /api/storefront/cms/pages/about?preview=true or admin CMS endpoints on Tenant B's host
    Then the response is 403 Forbidden
    And Tenant B's admin page list never returns Tenant A's pages
    And requesting GET /api/storefront/cms/pages/about or GET /sitemap.xml on the platform root host returns 404 Not Found
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute tests in `tests/ZeroCoolVenue.Tests/Features/Cms/CmsEndpointsTests.cs` covering all 6 Gherkin scenarios *(local `qwen2.5-coder:7b` run + `WebApplicationFactory` harness alignment; Red confirmed `CS0234`)*
- [x] **Green**: Implement `CmsModels.cs`, `CmsPage.cs`, `CmsDefaults.cs`, `CmsService.cs`, `CmsEndpoints.cs`, plus entity/DbContext/initializer/seeder/sitemap/DI wiring *(local `qwen2.5-coder:7b` + surgical completion)*
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-61.md` (`dotnet build -warnaserror`, `dotnet test`; 100% green, 0 warnings/errors)
- [x] **Pass-1 Review**: Run local `qwen3:8b` (`-Stage Review`) + `qwen3.5:9b`/`gemma4:e4b` (`-Stage Review2`, `PASS`) at `16384` across staged production batches (triaged `qwen3:8b` false positives; zero valid findings)
- [x] **Pass-2 Audit**: Gemini architectural & security audit on `git diff --staged` — **PASS** *(hardened `Cache-Control: no-store, private` on preview responses, rejected credential-bearing `userinfo` URLs & control chars, bounded all block/item text field lengths, and handled concurrent slug `DbUpdateException` races as `409 Conflict`; `verify-slice.ps1` re-verified 100% green)*
- [x] **Commit & Map**: Commit Slice 61 and run `.\.ai\update-repo-map.ps1`
