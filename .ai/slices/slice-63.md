# Slice 63: Unified Media & Video Library (UsageScope, Direct MP4/WebM + Posters, YouTube/Vimeo Embeds)

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `Low` *(extends existing `GalleryMedia`, `IGalleryMediaService`, and `/api/admin/gallery` CRUD with `UsageScope` separation, file-signature validation for MP4/WebM + poster thumbnails, and validated YouTube/Vimeo embed support)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- **UsageScope Separation (`Gallery` | `CmsAsset` | `Both`)**:
  - Extend `GalleryMedia` entity (`gallery_media`) with `UsageScope` (`usage_scope`, `varchar(20)`, NOT NULL, default `'Gallery'`), `VideoProvider` (`video_provider`, `varchar(20)`, nullable), `EmbedUrl` (`embed_url`, `varchar(1000)`, nullable), and `PosterStorageKey` (`poster_storage_key`, `varchar(500)`, nullable).
  - Add composite index `ix_gallery_media_tenant_scope_published` on `(tenant_id, usage_scope, is_published, sort_order)` in `AppDbContext` and idempotent PostgreSQL upgrade statements in `DatabaseInitializer.NpgsqlMediaLibraryColumnStatements`.
  - Set `UsageScope = MediaUsageScopes.Both` on newly seeded Oasis homepage media in `OasisGrandHallSeeder.SeedHomepageMediaAsync`.
  - Enforce in `GetPublishedGalleryAsync` (`GET /api/gallery`) that only published items with `UsageScope` in `{ "Gallery", "Both" }` are returned — `CmsAsset` items NEVER leak into the public `/gallery`.
  - Add `QueryAdminMediaAsync(MediaLibraryFilter? filter, CancellationToken)` and query-parameter filtering (`?usageScope=&mediaType=&category=&search=`) on `GET /api/admin/gallery`:
    - `usageScope=Gallery` returns items with `UsageScope` in `{ "Gallery", "Both" }`.
    - `usageScope=CmsAsset` returns items with `UsageScope` in `{ "CmsAsset", "Both" }`.
    - `usageScope=Both` returns items with `UsageScope == "Both"`.
    - Invalid `usageScope` or `mediaType` returns `400 Bad Request`.
- **Validated Direct MP4/WebM Uploads & Poster Thumbnails**:
  - Add `MediaFileSignatureValidator` to inspect binary magic bytes (supporting both seekable and non-seekable streams without buffering entire videos):
    - `image/jpeg`: `FF D8 FF`
    - `image/png`: `89 50 4E 47`
    - `image/webp`: `RIFF....WEBP`
    - `image/avif`: `....ftyp`
    - `video/mp4`: `....ftyp` (min 12 bytes)
    - `video/webm`: `1A 45 DF A3` (EBML header, min 4 bytes)
  - Reject mismatched/spoofed file signatures (e.g., an executable or text file renamed `.mp4`) with `400 Bad Request` and zero storage/DB side effects.
  - Route upload storage folders under tenant prefix `tenants/{slug}/...`: `"homepage"` when `Category` is `"Homepage"`, `"cms"` when `UsageScope == "CmsAsset"`, `"videos"` for uploaded `Gallery`/`Both` videos, `"gallery"` for `Gallery`/`Both` images, and `"posters"` for uploaded poster thumbnails.
  - Set `VideoProvider = VideoProviders.Uploaded` on uploaded MP4/WebM videos (and `null` on images).
  - Support optional inline poster image upload (`poster` multipart field) or safe `thumbnailUrl` on `POST /api/admin/gallery` via `UploadMediaWithPosterAsync` (validates BOTH primary media and poster BEFORE uploading either so invalid poster uploads leave zero orphan files).
  - Add `PUT /api/admin/gallery/{id:guid}/poster` (`UploadVideoPosterAsync`) to upload or replace a poster thumbnail image for any existing tenant media item, deleting any prior `PosterStorageKey` from storage.
  - Allow updating `UsageScope` and `ThumbnailUrl` via `UpdateGalleryMediaRequest` (optional trailing parameters preserving 100% backwards compatibility; `null` preserves existing value, `""` clears `ThumbnailUrl` and deletes any stored `PosterStorageKey`).
- **Validated YouTube & Vimeo Video Embed Support**:
  - Add pure `VideoEmbedUrlParser` in `ZeroCoolVenue.Shared.UI/Features/Gallery/VideoEmbedUrlParser.cs` validating `https://` URLs only (rejecting `http://`, `javascript:`, `data:`, userinfo, control chars/backslashes, non-allowlisted hosts, and malformed video IDs):
    - YouTube (`youtube.com`, `www.youtube.com`, `m.youtube.com`, `youtu.be`, `youtube-nocookie.com`, `www.youtube-nocookie.com`; `/watch?v=`, `/embed/`, `/shorts/`, or `youtu.be/{id}`; strict 11-char ID `^[A-Za-z0-9_-]{11}$`) -> canonical `EmbedUrl = https://www.youtube-nocookie.com/embed/{id}`, `PublicUrl = https://www.youtube.com/watch?v={id}`, default `ThumbnailUrl = https://i.ytimg.com/vi/{id}/hqdefault.jpg`.
    - Vimeo (`vimeo.com`, `www.vimeo.com`, `player.vimeo.com`; `/{id}`, `/video/{id}`, optional unlisted hex hash `/{id}/{hash}` or `?h={hash}`; strict numeric ID `^[0-9]{6,15}$`) -> canonical `EmbedUrl = https://player.vimeo.com/video/{id}` (plus `?h={hash}` if present), `PublicUrl = https://vimeo.com/{id}` (plus `/{hash}` if present), default `ThumbnailUrl = null`.
  - Add `CreateVideoEmbedAsync` and `POST /api/admin/gallery/embeds` (`201 Created`) storing `MediaType = "Video"`, `VideoProvider = "YouTube" | "Vimeo"`, `StorageProvider = "ExternalEmbed"`, `StorageKey = "tenants/{slug}/embeds/{id:N}"`, canonical `PublicUrl` & `EmbedUrl`, and custom or default `ThumbnailUrl`.
  - Update `DeleteMediaAsync` so deleting an `ExternalEmbed` skips primary storage deletion while still deleting any uploaded `PosterStorageKey` (always enforcing the `tenants/{slug}/` prefix check on any deleted storage key).

### Out of Scope
- Blazor UI changes to `/admin/gallery`, `/gallery`, or reusable Media Picker modal UI (Slices 64–65).
- Server-side video transcoding, FFmpeg frame extraction, or third-party oEmbed HTTP fetches.

### Target Files
> Edit or create ONLY these files:
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/VideoEmbedUrlParser.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/MediaFileSignatureValidator.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Gallery/MediaLibraryTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Gallery/GalleryModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/GalleryMedia.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryMediaService.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryEndpoints.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `using System.Text.RegularExpressions;`
- `using Microsoft.AspNetCore.Http;`
- `using Microsoft.AspNetCore.Mvc;` (`RequestSizeLimitAttribute`)
- `using Microsoft.EntityFrameworkCore;`
- `using ZeroCoolVenue.Shared.UI.Features.Auth;`
- `using ZeroCoolVenue.Shared.UI.Features.Gallery;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;`
- `using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;`
- `using ZeroCoolVenue.Web.Infrastructure.Tenancy;`

### Shared Contracts (`src/ZeroCoolVenue.Shared.UI/Features/Gallery/GalleryModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Gallery;

public static class MediaStorageProviders
{
    public const string LocalDisk = "LocalDisk";
    public const string AzureBlob = "AzureBlob";
    public const string AwsS3 = "AwsS3";
    public const string CloudflareR2 = "CloudflareR2";
    public const string ExternalEmbed = "ExternalEmbed";
}

public static class MediaTypes
{
    public const string Image = "Image";
    public const string Video = "Video";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Image,
        Video
    };
}

public static class MediaUsageScopes
{
    public const string Gallery = "Gallery";
    public const string CmsAsset = "CmsAsset";
    public const string Both = "Both";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Gallery,
        CmsAsset,
        Both
    };
}

public static class VideoProviders
{
    public const string Uploaded = "Uploaded";
    public const string YouTube = "YouTube";
    public const string Vimeo = "Vimeo";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Uploaded,
        YouTube,
        Vimeo
    };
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
    DateTimeOffset CreatedAtUtc,
    string UsageScope = MediaUsageScopes.Gallery,
    string? VideoProvider = null,
    string? EmbedUrl = null);

public sealed record UploadGalleryMediaRequest(
    string Title,
    string Category,
    string AltText,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    int SortOrder = 0,
    bool IsPublished = true,
    string UsageScope = MediaUsageScopes.Gallery,
    string? ThumbnailUrl = null);

public sealed record UploadMediaPosterRequest(
    string FileName,
    string ContentType,
    long FileSizeBytes);

public sealed record CreateVideoEmbedRequest(
    string Title,
    string Category,
    string AltText,
    string VideoUrl,
    string UsageScope = MediaUsageScopes.Gallery,
    string? ThumbnailUrl = null,
    int SortOrder = 0,
    bool IsPublished = true);

public sealed record MediaLibraryFilter(
    string? UsageScope = null,
    string? MediaType = null,
    string? Category = null,
    string? Search = null);

public sealed record UpdateGalleryMediaRequest(
    string Title,
    string Category,
    string AltText,
    int SortOrder,
    bool IsPublished,
    string? UsageScope = null,
    string? ThumbnailUrl = null);
```

### Additional `IGalleryMediaService` Methods (preserving all existing method signatures)
```csharp
Task<GalleryResult<IReadOnlyList<GalleryMediaItemResponse>>> QueryAdminMediaAsync(
    MediaLibraryFilter? filter = null, CancellationToken cancellationToken = default);
Task<GalleryResult<GalleryMediaItemResponse>> UploadMediaWithPosterAsync(
    UploadGalleryMediaRequest request,
    Stream content,
    UploadMediaPosterRequest? posterRequest,
    Stream? posterContent,
    CancellationToken cancellationToken = default);
Task<GalleryResult<GalleryMediaItemResponse>> CreateVideoEmbedAsync(
    CreateVideoEmbedRequest request, CancellationToken cancellationToken = default);
Task<GalleryResult<GalleryMediaItemResponse>> UploadVideoPosterAsync(
    Guid mediaId, UploadMediaPosterRequest request, Stream posterContent, CancellationToken cancellationToken = default);
```

### Video Embed Parser (`src/ZeroCoolVenue.Shared.UI/Features/Gallery/VideoEmbedUrlParser.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Gallery;

public sealed record ParsedVideoEmbed(
    string VideoProvider,
    string VideoId,
    string PublicUrl,
    string EmbedUrl,
    string? DefaultThumbnailUrl);

public static partial class VideoEmbedUrlParser
{
    public static bool TryParse(
        string? rawUrl,
        out ParsedVideoEmbed? parsed,
        out string? errorMessage);
}
```

### Entity Extensions (`GalleryMedia.cs`) & PostgreSQL Upgrade SQL (`DatabaseInitializer.cs`)
```sql
ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS usage_scope character varying(20) NOT NULL DEFAULT 'Gallery';
ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS video_provider character varying(20) NULL;
ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS embed_url character varying(1000) NULL;
ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS poster_storage_key character varying(500) NULL;
CREATE INDEX IF NOT EXISTS ix_gallery_media_tenant_scope_published ON gallery_media (tenant_id, usage_scope, is_published, sort_order);
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Unified Media & Video Library with UsageScope separation, MP4/WebM + posters, and YouTube/Vimeo embeds

  Scenario: UsageScope separation keeps CmsAsset media out of public /gallery while exposing Gallery and Both
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When the VenueAdmin uploads a published image with UsageScope "Gallery", a published image with UsageScope "CmsAsset", and a published image with UsageScope "Both"
    Then anonymous GET /api/gallery includes the "Gallery" and "Both" items and excludes the "CmsAsset" item
    And GET /api/admin/gallery?usageScope=CmsAsset includes the "CmsAsset" and "Both" items and excludes the "Gallery"-only item
    And GET /api/admin/gallery?usageScope=Gallery includes the "Gallery" and "Both" items and excludes the "CmsAsset"-only item
    And GET /api/admin/gallery?usageScope=InvalidScope returns 400 Bad Request

  Scenario: Validated direct MP4 and WebM uploads with inline poster thumbnail and poster replacement
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When the VenueAdmin uploads a valid MP4 file (ftyp header) with an inline PNG poster image and UsageScope "Both"
    Then POST /api/admin/gallery returns 201 Created with MediaType "Video", VideoProvider "Uploaded", non-null ThumbnailUrl under tenants/oasis-grand-hall/posters/, and StorageKey under tenants/oasis-grand-hall/videos/
    When the VenueAdmin uploads a valid WebM file (EBML header) with UsageScope "CmsAsset" and later replaces its poster via PUT /api/admin/gallery/{id}/poster
    Then the WebM item is stored under tenants/oasis-grand-hall/cms/ and updated with the new poster ThumbnailUrl
    And deleting the video removes both the stored video file and the stored poster file from disk

  Scenario: Spoofed video file signatures and invalid posters are rejected atomically with no side effects
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When uploading a file named "fake.mp4" with Content-Type "video/mp4" whose bytes are not an MP4 ftyp header
    Then POST /api/admin/gallery returns 400 Bad Request and writes no file or database record
    When uploading a valid MP4 video accompanied by an invalid poster file ("bad.exe" or spoofed JPEG bytes)
    Then POST /api/admin/gallery returns 400 Bad Request and leaves no orphan video file or database record

  Scenario: Validated YouTube and Vimeo embed creation, normalization, and custom poster cleanup
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When calling POST /api/admin/gallery/embeds with "https://youtu.be/dQw4w9WgXcQ?t=12" and UsageScope "CmsAsset"
    Then the response is 201 Created with MediaType "Video", VideoProvider "YouTube", StorageProvider "ExternalEmbed", EmbedUrl "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", PublicUrl "https://www.youtube.com/watch?v=dQw4w9WgXcQ", and ThumbnailUrl "https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg"
    When calling POST /api/admin/gallery/embeds with "https://vimeo.com/123456789/abcdef0123" and UsageScope "Gallery"
    Then the response is 201 Created with VideoProvider "Vimeo", EmbedUrl "https://player.vimeo.com/video/123456789?h=abcdef0123", and appears in anonymous GET /api/gallery
    When uploading a custom poster via PUT /api/admin/gallery/{id}/poster and later deleting the embed via DELETE /api/admin/gallery/{id}
    Then DELETE returns 204 No Content and removes the custom poster file from storage

  Scenario: Unsafe or unsupported embed URLs are rejected
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When calling POST /api/admin/gallery/embeds with "http://www.youtube.com/watch?v=dQw4w9WgXcQ", "javascript:alert(1)", "https://evil.com/watch?v=dQw4w9WgXcQ", "https://youtube.com.evil.com/watch?v=dQw4w9WgXcQ", or "https://vimeo.com/not-numeric"
    Then each request returns 400 Bad Request and persists no record

  Scenario: Strict multi-tenant isolation and metadata/scope updates
    Given Tenant A ("oasis-grand-hall") and Tenant B ("grandview-manor")
    When Tenant A updates a "CmsAsset" item's UsageScope to "Gallery" via PUT /api/admin/gallery/{id}
    Then anonymous GET /api/gallery on Tenant A now includes that item
    And Tenant B cannot upload a poster to or delete Tenant A's media item (returns 404 Not Found)
    And Tenant B's GET /api/admin/gallery?mediaType=Video never returns Tenant A's videos
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions tests in `tests/ZeroCoolVenue.Tests/Features/Gallery/MediaLibraryTests.cs` covering all 6 Gherkin scenarios *(local `qwen2.5-coder:7b` run + `WebApplicationFactory` harness alignment; Red confirmed `CS0103`/`CS0246`)*
- [x] **Green**: Implement `VideoEmbedUrlParser.cs`, `MediaFileSignatureValidator.cs`, and updates to `GalleryModels.cs`, `GalleryMedia.cs`, `AppDbContext.cs`, `DatabaseInitializer.cs`, `OasisGrandHallSeeder.cs`, `GalleryMediaService.cs`, and `GalleryEndpoints.cs` *(local `qwen2.5-coder:7b` attempt + surgical wiring)*
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-63.md` (`dotnet build -warnaserror`, `dotnet test`; 100% green on first run, 13/13 new tests passing)
- [x] **Pass-1 Review**: Run local `qwen3:8b` (`-Stage Review`, `0 High` across 3 batches) + `gemma4:e4b` (`-Stage Review2`, `PASS` across 3 batches) at `16384`
- [x] **Pass-2 Audit**: Security & contract sanity audit — **PASS** *(added 12 MB request size limit on `PUT /api/admin/gallery/{id}/poster` and strict dual-hash validation in `VideoEmbedUrlParser.cs`; `verify-slice.ps1` re-verified 100% green)*
- [x] **Commit & Map**: Mark `slice-63.md` `Done`, commit, and run `.\.ai\update-repo-map.ps1`
