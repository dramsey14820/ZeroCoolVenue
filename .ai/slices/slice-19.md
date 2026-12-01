# Slice 19: Platform Administrator Cross-Tenant Homepage, Style & Tenant-Scoped Media Management (`/superadmin/tenants/{TenantId}`)

- **Status**: `Done`
- **Risk**: `High` *(Platform `Administrator` cross-tenant read/write endpoints with `IgnoreQueryFilters()` strictly bounded by `TenantId`, cross-tenant media upload into `tenants/{targetSlug}/homepage/...`, and target-tenant cache eviction -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Extend `IHomePageService` (`HomePageModels.cs`) and `HomePageService.cs`:
  - `GetTenantHomePageAsync(Guid tenantId, CancellationToken)` — returns target tenant's `HomePageResponse` (`404` if missing), regardless of host-resolved tenant.
  - `UpdateTenantHomePageAsync(Guid tenantId, UpdateHomePageRequest, CancellationToken)` — validates style/content with the same strict rules, persists `Name`, `ThemeJson`, and `HomePageConfigJson` to the target `tenantId`, and evicts that tenant's slug + all mapped domain hostnames from `ITenantResolver`.
- Extend `IGalleryMediaService` (`GalleryModels.cs`) and `GalleryMediaService.cs`:
  - `GetTenantGalleryAsync(Guid tenantId, CancellationToken)` — returns media strictly filtered by `m.TenantId == tenantId` (`IgnoreQueryFilters().AsNoTracking().Where(m => m.TenantId == tenantId)`), returning `404` if tenant does not exist.
  - `UploadTenantMediaAsync(Guid tenantId, UploadGalleryMediaRequest, Stream, CancellationToken)` — validates MIME/size/extension, resolves the target tenant's storage provider, uploads under `tenants/{targetTenant.Slug}/homepage/...` (when category is `Homepage`) or `gallery/...`, and saves `GalleryMedia` with `TenantId = targetTenant.Id`.
- Add platform-admin HTTP endpoints in `PlatformAdminEndpoints.cs` (all protected by `AppPolicies.RequireAdministrator`):
  - `GET /api/superadmin/tenants/{tenantId:guid}/homepage`
  - `PUT /api/superadmin/tenants/{tenantId:guid}/homepage`
  - `GET /api/superadmin/tenants/{tenantId:guid}/media`
  - `POST /api/superadmin/tenants/{tenantId:guid}/media` (`multipart/form-data`, `DisableAntiforgery()`)
- Create interactive `SuperAdminTenantHomepagePanel.razor` (`@page "/superadmin/tenants/{TenantId:guid}/homepage"`, `@attribute [Authorize(Policy = AppPolicies.RequireAdministrator)]`, `InteractiveServer`) reusing `HomePageEditorPanel.razor` from Slice 18, and embed it in `SuperAdminTenantDetail.razor` (`/superadmin/tenants/{TenantId:guid}`) using only the serializable `TenantId` parameter.

### Out of Scope
- Deleting or moving media across tenants (strictly forbidden to preserve tenant isolation).
- Allowing `VenueAdmin` to access any `/api/superadmin/...` or `/superadmin/...` route.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantHomepagePanel.razor`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminHomepageEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminTenantHomepagePanelTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/GalleryModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageService.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryMediaService.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor`

---

## 2. Data Contracts / Interfaces / Endpoints

### Required Namespaces & Packages
- `Microsoft.EntityFrameworkCore` (`IgnoreQueryFilters`, `AsNoTracking`)
- `ZeroCoolVenue.Shared.UI.Features.Auth`, `ZeroCoolVenue.Shared.UI.Features.Gallery`, `ZeroCoolVenue.Shared.UI.Features.Homepage`, `ZeroCoolVenue.Shared.UI.Features.PlatformAdmin`
- Tests: `Bunit`, `FluentAssertions`, `Microsoft.Extensions.DependencyInjection`, `NSubstitute`, `Xunit`, `System.Net.Http.Json`

### Extended Service Contracts
```csharp
// IHomePageService additions:
Task<HomePageResult<HomePageResponse>> GetTenantHomePageAsync(
    Guid tenantId, CancellationToken cancellationToken = default);
Task<HomePageResult<HomePageResponse>> UpdateTenantHomePageAsync(
    Guid tenantId, UpdateHomePageRequest request, CancellationToken cancellationToken = default);

// IGalleryMediaService additions:
Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetTenantGalleryAsync(
    Guid tenantId, CancellationToken cancellationToken = default);
Task<GalleryResult<GalleryMediaItemResponse>> UploadTenantMediaAsync(
    Guid tenantId, UploadGalleryMediaRequest request, Stream content, CancellationToken cancellationToken = default);
```

### API Endpoints (`AppPolicies.RequireAdministrator`)
- `GET /api/superadmin/tenants/{tenantId:guid}/homepage` -> `200 OK` (`HomePageResponse`) | `404 Not Found`
- `PUT /api/superadmin/tenants/{tenantId:guid}/homepage` -> `200 OK` (`HomePageResponse`) | `400 Bad Request` | `404 Not Found`
- `GET /api/superadmin/tenants/{tenantId:guid}/media` -> `200 OK` (`IReadOnlyList<GalleryMediaItemResponse>`) | `404 Not Found`
- `POST /api/superadmin/tenants/{tenantId:guid}/media` -> `201 Created` (`GalleryMediaItemResponse`) | `400 Bad Request` | `404 Not Found`

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Platform Administrator Cross-Tenant Homepage & Media Management

  Scenario: Happy path - Administrator updates another tenant's homepage and evicts its cache without affecting Oasis Grand Hall
    Given a second provisioned tenant "grandview-manor" alongside "oasis-grand-hall"
    And an authenticated Platform Administrator calling against host "oasisgrandhall.com"
    When the Administrator sends PUT /api/superadmin/tenants/{grandviewTenantId}/homepage with updated title, accent color, and hero headline
    Then the response status is 200 OK
    And GET /api/storefront/homepage for host "grandview.zerocoolvenue.com" immediately reflects the updated title, accent color, and hero headline
    And Oasis Grand Hall's homepage configuration remains unchanged

  Scenario: Happy path - Administrator uploads tenant-scoped media strictly isolated to the target tenant
    Given an authenticated Platform Administrator
    When they POST a valid PNG image to /api/superadmin/tenants/{grandviewTenantId}/media with Category "Homepage"
    Then the response status is 201 Created
    And the returned StorageKey starts with "tenants/grandview-manor/homepage/"
    And GET /api/superadmin/tenants/{grandviewTenantId}/media includes the uploaded item while Oasis Grand Hall's media list does not

  Scenario: Authorization - VenueAdmin and anonymous callers are blocked from superadmin homepage and media endpoints
    Given an anonymous caller or an authenticated VenueAdmin
    When they call GET/PUT /api/superadmin/tenants/{tenantId}/homepage or GET/POST /api/superadmin/tenants/{tenantId}/media
    Then anonymous callers receive 401 Unauthorized and VenueAdmins receive 403 Forbidden

  Scenario: Not found - Unknown tenantId returns 404 across superadmin homepage and media endpoints
    Given an authenticated Platform Administrator
    When they request GET /api/superadmin/tenants/{unknownTenantId}/homepage or GET /api/superadmin/tenants/{unknownTenantId}/media
    Then the response status is 404 Not Found

  Scenario: UI - SuperAdminTenantHomepagePanel loads target tenant config and saves via UpdateTenantHomePageAsync
    Given IHomePageService.GetTenantHomePageAsync and IGalleryMediaService.GetTenantGalleryAsync return data for targetTenantId
    When SuperAdminTenantHomepagePanel renders for targetTenantId and the Administrator edits the title and submits Save
    Then IHomePageService.UpdateTenantHomePageAsync is called with targetTenantId and the updated request
    And a success banner is displayed
```

---

## 4. Implementation Subtasks

- [x] **Red**: Create `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminHomepageEndpointsTests.cs` and `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminTenantHomepagePanelTests.cs` covering all 5 Gherkin scenarios
- [x] **Green**: Implement `IHomePageService` / `HomePageService` cross-tenant methods, `IGalleryMediaService` / `GalleryMediaService` cross-tenant methods, `PlatformAdminEndpoints` routes, `SuperAdminTenantHomepagePanel.razor`, and embed in `SuperAdminTenantDetail.razor`
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test`
- [x] **Pass-2 Audit**: Audit `IgnoreQueryFilters()` tenant scoping, `AppPolicies.RequireAdministrator` enforcement, target-tenant storage key prefixing, and cache eviction (`Risk: High`), mark Slice 19 `Done`, and refresh `.ai/repo-map.md`
