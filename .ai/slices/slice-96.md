# Slice 96: Site-Wide Draft, Authenticated Live Preview, Publish & Rolling 10-Version Snapshot History (Backend)

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(new schema table/columns, `ISitePublishingService` contract, authenticated preview authorization boundary, cross-tenant version isolation, non-destructive media restoration -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini High Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Persist site-wide unpublished draft state (`SiteDraftJson`, `SiteDraftUpdatedAtUtc`, `SitePublishedAtUtc`, `IsSitePublished`) on `Tenant` and rolling 10-version published history in `site_version_snapshots` (`SiteVersionSnapshot : ITenantEntity`).
- Add idempotent PostgreSQL DDL (`NpgsqlSitePublishingSchemaStatements`) to `DatabaseInitializer.cs` and EF Core entity configuration to `AppDbContext.cs` (supporting both PostgreSQL `jsonb` and SQLite in-memory tests).
- Implement `ISitePublishingService` (`SitePublishingService`) covering:
  - Status & draft inspection (`GetStatusAsync`, `GetDraftAsync`)
  - Draft saving with partial-section merge (`SaveDraftAsync` for venue profile/settings, booking/payment rules, styles/fonts/colors/logo/favicon, homepage content, site navigation, and gallery media states) without mutating live published state
  - Draft discard (`DiscardDraftAsync`)
  - Publishing (`PublishDraftAsync`): promotes draft to live tenant + non-destructively applies media states, creates version snapshot (capturing initial live baseline as v1 on first publish of an already-published site so it is immediately restorable), prunes beyond the newest `10` versions (`MaxRetainedVersions = 10`), and evicts `ITenantResolver` host/slug caches
  - Version listing, detail inspection, and non-destructive rollback (`GetVersionsAsync`, `GetVersionDetailAsync`, `RestoreVersionAsync`): restores styles, fonts, settings, booking/payment rules, homepage, navigation, and media metadata/visibility/ordering without ever deleting `GalleryMedia` rows or storage blobs; records an auditable restore snapshot and prunes to max 10 versions; evicts tenant caches
- Implement authenticated live preview (`ISitePreviewContext`, `SitePreviewContext`, `SitePreviewMiddleware`, and preview resolution in `TenantCircuitHandler`) honoring `?preview=true` or HTTP-only preview cookie `ZeroCoolVenue.SitePreview=1` (and `?preview=false` override) ONLY for authenticated users passing `AppPolicies.RequireVenueReadOnly` for the resolved tenant. Anonymous users, `VenueCustomer`, `Vendor`, and cross-tenant admins MUST ALWAYS receive live published state.
- Wire optional `ISitePreviewContext` into `TenantContextThemeService`, `HomePageService`, `CmsService`, and `GalleryMediaService` so authorized preview serves draft theme, homepage, navigation, and gallery media visibility/order without breaking existing direct-update endpoints or tests.
- Expose REST endpoints under `/api/admin/site-publishing/*` with `RequireVenueReadOnly` (read + preview cookie toggle) and `RequireVenueAdmin` (draft save/discard, publish, restore).

### Out of Scope
- Venue Admin Razor UI toolbar, preview banner, and `/admin/versions` UI page (covered in **Slice 97**).
- Self-registered venue initial-draft provisioning flow (covered in **Slice 99**).
- Modifying existing direct-save endpoints (`PUT /api/admin/settings`, `PUT /api/admin/homepage`, `PUT /api/admin/design`) — those continue to work unchanged for backward compatibility with existing tests.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/SitePublishing/SitePublishingModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/SiteVersionSnapshot.cs`
  - `src/ZeroCoolVenue.Web/Features/SitePublishing/SitePreviewContext.cs`
  - `src/ZeroCoolVenue.Web/Features/SitePublishing/SitePreviewMiddleware.cs`
  - `src/ZeroCoolVenue.Web/Features/SitePublishing/SitePublishingService.cs`
  - `src/ZeroCoolVenue.Web/Features/SitePublishing/SitePublishingEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/SitePublishing/Slice96SitePublishingTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Features/Theming/TenantContextThemeService.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageService.cs`
  - `src/ZeroCoolVenue.Web/Features/Cms/CmsService.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryMediaService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantCircuitHandler.cs`
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `ISitePreviewContext`, `ISitePublishingService`, `SitePreviewMiddleware`, and `MapSitePublishingEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `using System.Text.Json;`
- `using System.Text.RegularExpressions;`
- `using Microsoft.AspNetCore.Authorization;`
- `using Microsoft.AspNetCore.Http;`
- `using Microsoft.EntityFrameworkCore;`
- `using ZeroCoolVenue.Shared.UI.Features.Auth;`
- `using ZeroCoolVenue.Shared.UI.Features.Cms;`
- `using ZeroCoolVenue.Shared.UI.Features.Gallery;`
- `using ZeroCoolVenue.Shared.UI.Features.Homepage;`
- `using ZeroCoolVenue.Shared.UI.Features.SitePublishing;`
- `using ZeroCoolVenue.Shared.UI.Features.Theming;`
- `using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;`
- `using ZeroCoolVenue.Web.Infrastructure.Tenancy;`

### DTOs & Contracts (`src/ZeroCoolVenue.Shared.UI/Features/SitePublishing/SitePublishingModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.SitePublishing;

public static class SitePublishingConstants
{
    public const int MaxRetainedVersions = 10;
    public const string PreviewCookieName = "ZeroCoolVenue.SitePreview";
    public const string PreviewQueryParam = "preview";
}

public sealed record SiteMediaStateDto(
    Guid MediaId,
    string Title,
    string Category,
    string AltText,
    int SortOrder,
    bool IsPublished,
    string UsageScope);

public sealed record SiteSnapshotPayload(
    string VenueName,
    string TimeZoneId,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    HomePageStyleDto Style,
    bool IncludeInOwnerPublicDirectory,
    VenueBookingRulesDto BookingRules,
    VenuePaymentRulesDto PaymentRules,
    HomePageContentDto HomePageContent,
    SiteNavigationConfigDto Navigation,
    IReadOnlyList<SiteMediaStateDto> MediaStates);

public sealed record SitePublishingStatusDto(
    Guid TenantId,
    string TenantSlug,
    bool IsSitePublished,
    bool HasUnpublishedDraft,
    DateTimeOffset? DraftUpdatedAtUtc,
    DateTimeOffset? LastPublishedAtUtc,
    int SavedVersionCount,
    int? LatestVersionNumber,
    int MaxRetainedVersions = SitePublishingConstants.MaxRetainedVersions);

public sealed record SiteDraftResponse(
    Guid TenantId,
    bool HasUnpublishedDraft,
    DateTimeOffset? DraftUpdatedAtUtc,
    SiteSnapshotPayload Payload);

public sealed record SaveSiteDraftRequest(
    UpdateVenueSettingsRequest? VenueSettings = null,
    HomePageStyleDto? HomePageStyle = null,
    HomePageContentDto? HomePageContent = null,
    SiteNavigationConfigDto? Navigation = null,
    IReadOnlyList<SiteMediaStateDto>? MediaStates = null);

public sealed record PublishSiteDraftRequest(
    string? Label = null);

public sealed record SiteVersionSummaryDto(
    Guid Id,
    int VersionNumber,
    string Label,
    Guid? CreatedByUserId,
    string? CreatedByName,
    DateTimeOffset CreatedAtUtc,
    string PrimaryColor,
    string HeadingFont,
    string BodyFont,
    int MediaItemCount);

public sealed record SiteVersionDetailDto(
    Guid Id,
    int VersionNumber,
    string Label,
    Guid? CreatedByUserId,
    string? CreatedByName,
    DateTimeOffset CreatedAtUtc,
    SiteSnapshotPayload Payload);

public sealed record SitePublishingResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static SitePublishingResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static SitePublishingResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static SitePublishingResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static SitePublishingResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record SitePublishingResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ISitePreviewContext
{
    bool IsPreviewActive { get; }
    bool HasDraft { get; }
    SiteSnapshotPayload? DraftSnapshot { get; }
    TenantThemeSnapshot? DraftTheme { get; }
    HomePageResponse? DraftHomePage { get; }
    void SetPreview(SiteSnapshotPayload? draftSnapshot, TenantThemeSnapshot? draftTheme, HomePageResponse? draftHomePage);
    void Clear();
}

public interface ISitePublishingService
{
    Task<SitePublishingResult<SitePublishingStatusDto>> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteDraftResponse>> GetDraftAsync(CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteDraftResponse>> SaveDraftAsync(SaveSiteDraftRequest request, CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SitePublishingStatusDto>> DiscardDraftAsync(CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteVersionSummaryDto>> PublishDraftAsync(PublishSiteDraftRequest? request = null, CancellationToken cancellationToken = default);
    Task<SitePublishingResult<IReadOnlyList<SiteVersionSummaryDto>>> GetVersionsAsync(CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteVersionDetailDto>> GetVersionDetailAsync(Guid versionId, CancellationToken cancellationToken = default);
    Task<SitePublishingResult<SiteVersionSummaryDto>> RestoreVersionAsync(Guid versionId, CancellationToken cancellationToken = default);
    Task<SiteSnapshotPayload?> GetAuthorizedDraftSnapshotAsync(Guid tenantId, CancellationToken cancellationToken = default);
}
```

### Entity (`src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/SiteVersionSnapshot.cs`)
```csharp
public sealed class SiteVersionSnapshot : ITenantEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public int VersionNumber { get; set; }
    public string Label { get; set; } = string.Empty;
    public string SnapshotJson { get; set; } = "{}";
    public Guid? CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public Tenant? Tenant { get; set; }
}
```

### Tenant Columns Added (`Tenant.cs`)
- `public bool IsSitePublished { get; set; } = true;`
- `public string? SiteDraftJson { get; set; }`
- `public DateTimeOffset? SiteDraftUpdatedAtUtc { get; set; }`
- `public DateTimeOffset? SitePublishedAtUtc { get; set; }`

### REST Endpoints (`SitePublishingEndpoints.cs`)
- `GET /api/admin/site-publishing/status` (`RequireVenueReadOnly`) -> `SitePublishingStatusDto`
- `GET /api/admin/site-publishing/draft` (`RequireVenueReadOnly`) -> `SiteDraftResponse` (returns current draft payload, or synthesized live payload with `HasUnpublishedDraft = false`)
- `PUT /api/admin/site-publishing/draft` (`RequireVenueAdmin`) -> saves/merges draft (`SaveSiteDraftRequest`) -> `SiteDraftResponse`
- `DELETE /api/admin/site-publishing/draft` (`RequireVenueAdmin`) -> clears unpublished draft -> `SitePublishingStatusDto`
- `POST /api/admin/site-publishing/publish` (`RequireVenueAdmin`) -> publishes draft & prunes history to 10 (`PublishSiteDraftRequest?`) -> `SiteVersionSummaryDto`
- `GET /api/admin/site-publishing/versions` (`RequireVenueReadOnly`) -> `IReadOnlyList<SiteVersionSummaryDto>` (newest first, max 10)
- `GET /api/admin/site-publishing/versions/{versionId:guid}` (`RequireVenueReadOnly`) -> `SiteVersionDetailDto`
- `POST /api/admin/site-publishing/versions/{versionId:guid}/restore` (`RequireVenueAdmin`) -> non-destructive rollback -> `SiteVersionSummaryDto`
- `POST /api/admin/site-publishing/preview/enable` (`RequireVenueReadOnly`) -> sets `HttpOnly`, `SameSite=Lax` cookie `ZeroCoolVenue.SitePreview=1`
- `POST /api/admin/site-publishing/preview/disable` (`RequireVenueReadOnly`) -> deletes `ZeroCoolVenue.SitePreview` cookie

### SQL Schema (`DatabaseInitializer.cs` — `NpgsqlSitePublishingSchemaStatements`)
```sql
ALTER TABLE tenants ADD COLUMN IF NOT EXISTS is_site_published boolean NOT NULL DEFAULT TRUE;
ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_draft_json jsonb NULL;
ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_draft_updated_at_utc timestamp with time zone NULL;
ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_published_at_utc timestamp with time zone NULL;

CREATE TABLE IF NOT EXISTS site_version_snapshots (
    id uuid NOT NULL PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    version_number integer NOT NULL,
    label character varying(200) NOT NULL,
    snapshot_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_by_user_id uuid NULL,
    created_by_name character varying(150) NULL,
    created_at_utc timestamp with time zone NOT NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_site_version_snapshots_tenant_version
    ON site_version_snapshots (tenant_id, version_number);

CREATE INDEX IF NOT EXISTS ix_site_version_snapshots_tenant_created
    ON site_version_snapshots (tenant_id, created_at_utc DESC);
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Site-Wide Draft, Authenticated Live Preview, Publish & Rolling 10-Version Snapshot History

  Scenario: Save draft without mutating live site and preview only while authorized
    Given an active published venue tenant with a live primary color "#093d2f", live heading font, and published gallery media
    When an authenticated VenueAdmin saves a site draft with primary color "#1b4d3e", updated heading font, updated homepage headline, and hidden gallery media state
    Then the site publishing status reports HasUnpublishedDraft as true
    And an anonymous request to GET /api/storefront/homepage and GET /api/storefront/homepage?preview=true still receives the live primary color "#093d2f" and live gallery items
    And an authenticated VenueCustomer requesting GET /api/storefront/homepage?preview=true also receives the live published state
    And the authenticated VenueAdmin requesting GET /api/storefront/homepage?preview=true and GET /api/gallery?preview=true receives the draft primary color "#1b4d3e", draft headline, and draft gallery visibility
    And after enabling the preview cookie via POST /api/admin/site-publishing/preview/enable, the authenticated VenueAdmin receives draft state without the query parameter until preview is disabled

  Scenario: Publish draft promotes changes to live, captures baseline, and enforces 10-version rolling cap
    Given a published venue tenant with an unpublished draft
    When the VenueAdmin publishes the draft with label "Spring Refresh"
    Then the live storefront immediately serves the published primary color, fonts, settings, homepage, navigation, and media visibility to anonymous visitors
    And HasUnpublishedDraft resets to false and the original live baseline is preserved as version 1 alongside "Spring Refresh" as version 2
    When the VenueAdmin saves and publishes 11 additional drafts in sequence
    Then GET /api/admin/site-publishing/versions returns exactly 10 versions ordered newest-first
    And the oldest versions beyond the newest 10 have been pruned

  Scenario: Non-destructive rollback restores styles, fonts, settings, homepage, navigation, and media without deleting uploaded files
    Given a venue tenant with version 1 (original color, font, settings, and Media A published) and version 2 (new color, font, settings, Media A unpublished, and newly uploaded Media B published)
    When the VenueAdmin calls POST /api/admin/site-publishing/versions/{version1Id}/restore
    Then the live tenant theme colors, fonts, venue settings, homepage content, and navigation match version 1
    And Media A is restored to IsPublished = true with its original title, category, and sort order
    And Media B's database row and storage key remain intact (never deleted) with IsPublished set to false
    And a new version snapshot recording the restoration is appended while total retained versions stay at most 10

  Scenario: Validation error on invalid draft style or empty publish returns 400 with no side effects
    Given a published venue tenant with no unpublished draft
    When the VenueAdmin submits a draft with an invalid hex color "not-a-color" or invalid font family
    Then PUT /api/admin/site-publishing/draft returns 400 Bad Request and HasUnpublishedDraft remains false
    When the VenueAdmin calls POST /api/admin/site-publishing/publish with no unpublished draft
    Then POST /api/admin/site-publishing/publish returns 400 Bad Request and no new version snapshot is created

  Scenario: Strict RBAC and cross-tenant isolation for site publishing endpoints
    Given Tenant A with saved version snapshots and Tenant B with its own VenueAdmin, plus a ReadOnly staff member on Tenant A
    When the ReadOnly staff member calls PUT /api/admin/site-publishing/draft, POST /api/admin/site-publishing/publish, or POST /api/admin/site-publishing/versions/{id}/restore
    Then the API returns 403 Forbidden
    When Tenant B's VenueAdmin requests Tenant A's version detail or restore endpoint, or attempts to preview Tenant A with ?preview=true
    Then Tenant A's admin endpoints deny access with 403 Forbidden and Tenant A's public storefront serves only Tenant A's live published site
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute tests covering all Gherkin scenarios (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Implement `SitePublishingModels`, `SiteVersionSnapshot`, `AppDbContext`/`DatabaseInitializer` schema, `SitePreviewContext`, `SitePreviewMiddleware`, `SitePublishingService`, `SitePublishingEndpoints`, preview hooks in theme/homepage/CMS/gallery/circuit handler, and DI/middleware registration in `Program.cs` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1` (build `-warnaserror`, tests, CSS checks; local fixes via `qwen3:8b`, max 2 retries)
- [x] **Pass-1 Review**: Run local `qwen3:8b` / `gemma4:e4b` review on `git diff --staged`
- [x] **Pass-2 Audit**: Submit `git diff --staged` for Gemini High architectural & security sign-off (`Risk: High`)
