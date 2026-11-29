# Slice 06: Pluggable Media Storage & Gallery Management

- **Status**: `Done`
- **Risk**: `High` *(Adds `GalleryMedia` `ITenantEntity` table, `IMediaStorageProvider` / `IMediaStorageProviderFactory` for Azure Blob / AWS S3 / Cloudflare R2 / Local Disk, Data Protection secret encryption in `Tenant.ProviderConfigJson`, multipart file upload validation, and `/api/admin/gallery` + `/admin/gallery` -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Add `GalleryMedia` entity (`ITenantEntity`) and `gallery_media` EF Core mapping in `AppDbContext` with automatic global `TenantId` query filter.
- Implement pluggable media storage infrastructure (`Infrastructure/Providers/Storage/`):
  - `IMediaStorageProvider` and `IMediaStorageProviderFactory` supporting **LocalDisk**, **AzureBlob**, **AwsS3**, and **CloudflareR2**.
  - Strict tenant storage key prefix enforcement (`tenants/{tenantSlug}/{folder}/{guid}{ext}`) and path-traversal protection.
  - Per-tenant storage provider configuration stored in `Tenant.ProviderConfigJson` with credentials encrypted via ASP.NET Core Data Protection (`IDataProtector`), falling back to platform `MediaStorageOptions` (`LocalDisk` default for local dev/tests).
- Implement `IGalleryMediaService` / `GalleryMediaService` scoped strictly to `_tenantContext.TenantId`:
  - Public published gallery listing (optional `category` filter, ordered by `SortOrder`, `CreatedAtUtc`).
  - Admin gallery listing (published + draft), multipart media upload with MIME/extension/size validation, metadata update (`Title`, `Category`, `AltText`, `SortOrder`, `IsPublished`), and atomic DB + storage deletion.
  - Admin storage provider config read (redacted, `HasCredentials` flag only) and update (encrypted secret persistence).
- Expose `GalleryEndpoints` (`/api/gallery` public; `/api/admin/gallery/*` protected by `AppPolicies.RequireVenueAdmin`).
- Build Shared UI Static SSR page `VenueAdminGallery.razor` (`/admin/gallery`) with `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, pure CSS Grid/Flexbox mobile-first styling, and strict `IGalleryMediaService` injection only.

### Out of Scope
- Public storefront `/gallery` SSR page and Oasis Grand Hall seeded spaces/packages (Slice 07), image resizing/transcoding pipelines, CDN cache purging, and direct browser-to-cloud presigned URL uploads.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/GalleryModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/VenueAdminGallery.razor` & `VenueAdminGallery.razor.css`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/GalleryMedia.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/MediaStorageContracts.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/LocalDiskMediaStorageProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/AzureBlobMediaStorageProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/S3CompatibleMediaStorageProvider.cs` *(handles both `AwsS3` and `CloudflareR2`)*
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/MediaStorageProviderFactory.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryMediaService.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Providers/Storage/MediaStorageProviderFactoryTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Gallery/GalleryEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Gallery/VenueAdminGalleryTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj` *(add `Azure.Storage.Blobs` `12.*` and `AWSSDK.S3` `3.7.*`)*
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs` *(add `DbSet<GalleryMedia> GalleryMedia` and `gallery_media` entity config)*
  - `src/ZeroCoolVenue.Web/appsettings.json` *(add `MediaStorage` config section)*
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Gallery`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(add `AddDataProtection()`, configure `MediaStorageOptions`, register `IMediaStorageProviderFactory` & `IGalleryMediaService`, call `app.MapGalleryEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- Packages: `Azure.Storage.Blobs` (`12.*`), `AWSSDK.S3` (`3.7.*`); built-in `Microsoft.AspNetCore.DataProtection`.
- Namespaces: `Amazon.Runtime`, `Amazon.S3`, `Amazon.S3.Model`, `Azure.Storage.Blobs`, `Azure.Storage.Blobs.Models`, `Microsoft.AspNetCore.DataProtection`, `Microsoft.AspNetCore.Http`, `Microsoft.EntityFrameworkCore`, `System.Text.Json`.

### Shared UI Contracts (`ZeroCoolVenue.Shared.UI.Features.Gallery`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Gallery;

public static class MediaStorageProviders
{
    public const string LocalDisk = "LocalDisk";
    public const string AzureBlob = "AzureBlob";
    public const string AwsS3 = "AwsS3";
    public const string CloudflareR2 = "CloudflareR2";
}

public sealed record GalleryMediaItemResponse(
    Guid Id,
    string Title,
    string Category,
    string MediaType,
    string StorageProvider,
    string StorageKey,
    string PublicUrl,
    string? ThumbnailUrl,
    string AltText,
    int SortOrder,
    bool IsPublished,
    DateTimeOffset CreatedAtUtc);

public sealed record UploadGalleryMediaRequest(
    string Title,
    string Category,
    string AltText,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    int SortOrder = 0,
    bool IsPublished = true);

public sealed record UpdateGalleryMediaRequest(
    string Title,
    string Category,
    string AltText,
    int SortOrder,
    bool IsPublished);

public sealed record StorageProviderConfigResponse(
    string Provider,
    string? BucketOrContainerName,
    string? EndpointOrAccountId,
    string? Region,
    string? PublicBaseUrl,
    bool HasCredentials);

public sealed record UpdateStorageProviderConfigRequest(
    string Provider,
    string? BucketOrContainerName,
    string? EndpointOrAccountId,
    string? Region,
    string? PublicBaseUrl,
    string? AccessKeyOrConnectionString,
    string? SecretAccessKey);

public sealed record GalleryResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static GalleryResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static GalleryResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static GalleryResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static GalleryResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record GalleryResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IGalleryMediaService
{
    Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetPublishedGalleryAsync(
        string? category = null, CancellationToken cancellationToken = default);
    Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> GetAdminGalleryAsync(
        CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UploadMediaAsync(
        UploadGalleryMediaRequest request, Stream content, CancellationToken cancellationToken = default);
    Task<GalleryResult<GalleryMediaItemResponse>> UpdateMediaAsync(
        Guid mediaId, UpdateGalleryMediaRequest request, CancellationToken cancellationToken = default);
    Task<GalleryResult> DeleteMediaAsync(Guid mediaId, CancellationToken cancellationToken = default);
    Task<GalleryResult<StorageProviderConfigResponse>> GetStorageConfigAsync(
        CancellationToken cancellationToken = default);
    Task<GalleryResult<StorageProviderConfigResponse>> UpdateStorageConfigAsync(
        UpdateStorageProviderConfigRequest request, CancellationToken cancellationToken = default);
}
```

### Storage Provider Contracts (`ZeroCoolVenue.Web.Infrastructure.Providers.Storage`)
```csharp
namespace ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

public sealed record MediaStorageUploadRequest(
    string TenantSlug,
    string Folder,
    string FileName,
    string ContentType,
    Stream Content);

public sealed record MediaStorageUploadResult(
    string ProviderName,
    string StorageKey,
    string PublicUrl);

public sealed record TenantStorageConfig(
    string Provider,
    string? BucketOrContainerName = null,
    string? EndpointOrAccountId = null,
    string? Region = null,
    string? PublicBaseUrl = null,
    string? ProtectedAccessKey = null,
    string? ProtectedSecretKey = null);

public sealed class MediaStorageOptions
{
    public const string SectionName = "MediaStorage";
    public string DefaultProvider { get; set; } = "LocalDisk";
    public string LocalRootPath { get; set; } = "wwwroot/uploads";
    public string LocalPublicBaseUrl { get; set; } = "/uploads";
    public long MaxImageBytes { get; set; } = 10 * 1024 * 1024;
    public long MaxVideoBytes { get; set; } = 50 * 1024 * 1024;
}

public interface IMediaStorageProvider
{
    string ProviderName { get; }
    Task<MediaStorageUploadResult> UploadAsync(MediaStorageUploadRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default);
}

public interface IMediaStorageProviderFactory
{
    IMediaStorageProvider CreateProvider(TenantStorageConfig? tenantConfig);
}
```

### API Endpoints (`GalleryEndpoints`)
- Public: `GET /api/gallery?category=...` -> `200 OK` (`IReadOnlyList<GalleryMediaItemResponse>`) or `404`
- Admin group `endpoints.MapGroup("/api/admin/gallery").RequireAuthorization(AppPolicies.RequireVenueAdmin)`:
  - `GET /api/admin/gallery` -> `200 OK` (`IReadOnlyList<GalleryMediaItemResponse>`)
  - `POST /api/admin/gallery` (`.DisableAntiforgery()`, `multipart/form-data`: `IFormFile file`, `title`, `category`, `altText`, `sortOrder`, `isPublished`) -> `201 Created` (`/api/admin/gallery/{id}`), `400`, or `404`
  - `PUT /api/admin/gallery/{id:guid}` -> `200 OK` (`GalleryMediaItemResponse`), `400`, or `404`
  - `DELETE /api/admin/gallery/{id:guid}` -> `204 No Content` or `404`
  - `GET /api/admin/gallery/storage-config` -> `200 OK` (`StorageProviderConfigResponse`)
  - `PUT /api/admin/gallery/storage-config` -> `200 OK` (`StorageProviderConfigResponse`) or `400`

### SQL Schema & Validation Rules
```sql
CREATE TABLE gallery_media (
    id               uuid PRIMARY KEY,
    tenant_id        uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    title            varchar(150) NOT NULL,
    category         varchar(60)  NOT NULL,
    media_type       varchar(20)  NOT NULL, -- 'Image' | 'Video'
    storage_provider varchar(30)  NOT NULL, -- 'LocalDisk' | 'AzureBlob' | 'AwsS3' | 'CloudflareR2'
    storage_key      varchar(500) NOT NULL,
    public_url       varchar(1000) NOT NULL,
    thumbnail_url    varchar(1000) NULL,
    alt_text         varchar(250) NOT NULL,
    sort_order       integer NOT NULL DEFAULT 0,
    is_published     boolean NOT NULL DEFAULT true,
    created_at_utc   timestamptz NOT NULL
);
CREATE INDEX ix_gallery_media_tenant_published_sort ON gallery_media (tenant_id, is_published, sort_order);
CREATE UNIQUE INDEX ux_gallery_media_tenant_storage_key ON gallery_media (tenant_id, storage_key);
```
- **Tenant Prefix & Key Safety**: Always generate `StorageKey = $"tenants/{tenantSlug}/{folder}/{Guid.NewGuid():N}{safeExt}"` where `tenantSlug` and `folder` match `^[a-z0-9-]+$` and `safeExt` comes from an explicit allowlist (`.jpg`, `.jpeg`, `.png`, `.webp`, `.avif`, `.mp4`, `.webm`). Never use user-supplied filenames or paths in `StorageKey`. On delete, verify `StorageKey.StartsWith($"tenants/{tenantSlug}/", StringComparison.Ordinal)`.
- **Upload Validation**: Allowed MIME types: `image/jpeg`, `image/png`, `image/webp`, `image/avif` (`MediaType = "Image"`, <= `MaxImageBytes`) and `video/mp4`, `video/webm` (`MediaType = "Video"`, <= `MaxVideoBytes`). Reject zero-byte files, mismatched extension/MIME, missing `Title` (max 150), missing `Category` (max 60), or `AltText` > 250 with `400 Bad Request`.
- **Secret Protection**: Store tenant storage config under `"Storage"` in `Tenant.ProviderConfigJson` (preserving other future provider sections). Encrypt `AccessKeyOrConnectionString` and `SecretAccessKey` via `IDataProtectionProvider.CreateProtector("ZeroCoolVenue.TenantStorageSecrets.v1")`. Never return decrypted credentials in any API/UI response.
- **Provider Resolution**: `MediaStorageProviderFactory` returns `LocalDiskMediaStorageProvider`, `AzureBlobMediaStorageProvider`, or `S3CompatibleMediaStorageProvider` (`AwsS3` using AWS region; `CloudflareR2` using `https://{accountId}.r2.cloudflarestorage.com` with `ForcePathStyle = true` and `DisablePayloadSigning = true`).
- **UI**: Static SSR `<EditForm>` in `VenueAdminGallery.razor`, pure CSS Grid/Flexbox in `VenueAdminGallery.razor.css`, `min-height: 44px` controls, inject `IGalleryMediaService` only.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Pluggable Media Storage and Gallery Management

  Scenario: VenueAdmin uploads gallery media with tenant-prefixed key and public gallery returns published items only
    Given an active tenant "Oasis Grand Hall" (slug "oasis-grand-hall") with an authenticated VenueAdmin
    When the VenueAdmin uploads a valid JPEG with IsPublished = true and a valid PNG with IsPublished = false via POST "/api/admin/gallery"
    Then both return 201 Created with StorageKey starting with "tenants/oasis-grand-hall/gallery/"
    And GET "/api/admin/gallery" returns both items while anonymous GET "/api/gallery" returns only the published item

  Scenario: Unsupported MIME type, mismatched extension, or oversized file returns 400 Bad Request
    Given an authenticated VenueAdmin on host "oasisgrandhall.com"
    When the VenueAdmin uploads an ".exe" ("application/octet-stream") file or an image exceeding MaxImageBytes
    Then POST "/api/admin/gallery" returns 400 Bad Request and creates no storage object or database row

  Scenario: Update and delete enforce tenant isolation and remove stored objects on delete
    Given Tenant A owns a gallery item and Tenant B has an authenticated VenueAdmin
    When Tenant A updates the item's Title, SortOrder, and IsPublished via PUT "/api/admin/gallery/{id}"
    Then the response is 200 OK with updated metadata
    When Tenant B attempts PUT or DELETE on Tenant A's item
    Then the response is 404 Not Found
    When Tenant A deletes the item via DELETE "/api/admin/gallery/{id}"
    Then the response is 204 No Content and both the stored file and database row are removed

  Scenario: Per-tenant storage provider configuration encrypts secrets and factory resolves all providers
    Given an authenticated VenueAdmin on host "oasisgrandhall.com"
    When the VenueAdmin sends PUT "/api/admin/gallery/storage-config" selecting "CloudflareR2" with bucket, account ID, access key, and secret key
    Then GET "/api/admin/gallery/storage-config" returns Provider "CloudflareR2" and HasCredentials = true without raw secrets
    And the raw Tenant.ProviderConfigJson in the database does not contain the plaintext secret key
    And IMediaStorageProviderFactory resolves LocalDisk, AzureBlob, AwsS3, and CloudflareR2 providers respectively

  Scenario: Anonymous, VenueCustomer, and cross-tenant VenueAdmin callers are blocked from /api/admin/gallery
    Given an anonymous client, a VenueCustomer of Oasis Grand Hall, and a VenueAdmin of Grandview Manor
    When each calls GET "/api/admin/gallery" on host "oasisgrandhall.com"
    Then the anonymous client receives 401 Unauthorized
    And the VenueCustomer and Grandview Manor VenueAdmin receive 403 Forbidden

  Scenario: VenueAdminGallery renders active storage provider and gallery items via IGalleryMediaService
    Given IGalleryMediaService returns provider "CloudflareR2" and 2 gallery items (1 Published, 1 Draft)
    When VenueAdminGallery is rendered in bUnit
    Then it displays the "CloudflareR2" provider badge, both item titles, categories, and "Published" / "Draft" status badges
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute + bUnit tests covering all 6 Gherkin scenarios (`qwen2.5-coder:7b` + Gemini test-harness alignment)
- [x] **Green**: Implement `GalleryMedia` entity, `AppDbContext` mapping, pluggable storage providers + factory, `GalleryMediaService`, `GalleryEndpoints`, `VenueAdminGallery`, and `Program.cs` wiring (`qwen2.5-coder:7b` timed out >240s -> Gemini escalation)
- [x] **Verify**: Pass `dotnet build -warnaserror` (0 warnings/0 errors) and `dotnet test` (45/45 passing)
- [x] **Pass-1 Review**: Consolidated into Pass-2 Gemini full-diff audit (Stage 4 escalated + `Risk: High`)
- [x] **Pass-2 Audit**: Full Slice 06 diff passed Gemini architectural & security sign-off (defense-in-depth stream length check applied)
