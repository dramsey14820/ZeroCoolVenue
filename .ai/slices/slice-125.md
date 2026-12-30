# Slice 125: Customer Review Photos & Mandatory EXIF/GPS Stripping (SkiaSharp)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` (adds `IReviewPhotoSanitizer` / `IReviewPhotoStorageService`, adds MIT `SkiaSharp` image decoding/re-encoding pipeline, accepts untrusted public image uploads, and deletes physical storage blobs on moderation withdraw/delete)
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1 -SkipVisual`, build + tests + CSS checks `ZC1001`–`ZC1005`) -> Stage 6 (`qwen3:8b` / `gemma4:e4b` `16384` -> Pass-2 security & architecture audit)

---

## 1. Scope & Target Files

### In Scope
- Add MIT-licensed `SkiaSharp` (+ `SkiaSharp.NativeAssets.Linux.NoDependencies` for Linux container parity) to `src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj`.
- Implement `IReviewPhotoSanitizer` / `SkiaReviewPhotoSanitizer`:
  - Enforce allowed MIME types (`image/jpeg`, `image/png`, `image/webp` only) and magic-byte validation (`MediaFileSignatureValidator`).
  - Enforce size limit (`ReviewPolicyOptions.MaxPhotoSizeBytes`, default 5 MB) and decompression-bomb pixel dimension limits.
  - Decode via `SKCodec`, apply EXIF orientation (`SKEncodedOrigin`) to upright pixels, cap full-size max dimension (1600px) and thumbnail max dimension (480px), and cleanly re-encode both from raw pixel bitmaps.
  - Fail closed if any EXIF/GPS/XMP/IPTC/comment metadata marker survives in the encoded output bytes.
- Implement `IReviewPhotoStorageService` / `ReviewPhotoStorageService`:
  - Store sanitized full photo + thumbnail via `IMediaStorageProviderFactory` under tenant-scoped keys `tenants/{tenantSlug}/reviews/{reviewId:N}/{photoId:N}{ext}` and `-thumb{ext}`.
  - Clean up uploaded blobs on partial upload or DB commit failure (no orphans).
  - Delete physical full + thumbnail blobs cleanly on moderation `WithdrawReviewAsync` and `DeleteReviewAsync` (reusable in Slice 127 retention purge).
- Extend `ReviewSubmissionService` and `ReviewSubmissionEndpoints`:
  - Expose `PhotosAllowed`, `MaxPhotosPerReview`, and `MaxPhotoSizeBytes` on `ReviewFormContextResponse`.
  - Accept optional photos on `SubmitPublicReviewRequest` (and support both `application/json` and `multipart/form-data` on `POST /api/reviews/submit/{token}`).
  - Reject photos with `400 Bad Request` when `VenueReviewSettings.PhotosAllowed == false` or when count exceeds `MaxPhotosPerReview` (4).
  - Persist `ReviewPhoto` rows with `ExifStripped = true`.
- Extend `ReviewModerationService` and `PublicReviewsService`:
  - Include ordered `Photos` (`IReadOnlyList<ReviewPhotoDto>`) on `ModerationReviewItemDto` and `PublicReviewCardDto` (public only returns `Approved` reviews' `ExifStripped == true` photos).
  - Delete physical photo blobs and remove `ReviewPhoto` records on `WithdrawReviewAsync` and `DeleteReviewAsync`.
  - Preserve hard honesty guardrail: zero edit capability for customer words, ratings, or photos.
- Extend UI components & localized strings (`en-US`, `es-US`, `bn`, `ne`):
  - `PublicReviewForm.razor` + `.razor.css`: optional photo upload picker gated strictly by `PhotosAllowed`, localized EXIF-stripping notice, removable pre-submit list, touch-friendly `44px` targets.
  - `VenueAdminReviews.razor` + `.razor.css`: read-only thumbnail strip in moderation cards (zero edit controls).
  - `CmsReviewsBlock.razor` + `.razor.css`: responsive thumbnail strip on public review cards opening full sanitized image.

### Out of Scope
- Manual testimonials (`slice-126.md`).
- JSON-LD `AggregateRating`/`Review` markup and 12-month retention purge job (`slice-127.md`).
- Client-side photo cropping/editing or venue-side photo editing (explicitly prohibited by honesty guardrail).
- Oasis reference visual comparison (new review form, moderation queue, and dynamic Reviews block have no Oasis reference counterpart; Oasis `/about` parity remains untouched).

### Target Files
- `src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewPhotoModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewSubmissionModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewModerationModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewsModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewForm.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/PublicReviewForm.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviews.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Reviews/VenueAdminReviews.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsReviewsBlock.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Cms/Blocks/CmsReviewsBlock.razor.css`
- `src/ZeroCoolVenue.Web/Features/Reviews/ReviewPhotoSanitizer.cs`
- `src/ZeroCoolVenue.Web/Features/Reviews/ReviewPhotoStorageService.cs`
- `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSubmissionService.cs`
- `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSubmissionEndpoints.cs`
- `src/ZeroCoolVenue.Web/Features/Reviews/ReviewModerationService.cs`
- `src/ZeroCoolVenue.Web/Features/Reviews/PublicReviewsService.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice125ReviewPhotosAndExifTests.cs`

---

## 2. Reference & Design Tokens

- **Routes**: `/reviews/submit/{Token}`, `/{LangPrefix}/reviews/submit/{Token}`, `/admin/reviews`, CMS pages containing `CmsBlockTypes.Reviews`
- **Verification**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-125.md -SkipVisual` (build `-warnaserror`, full xUnit/bUnit suite, deterministic CSS checks `ZC1001`–`ZC1005`)
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--surface-warm`, `--section-about-bg`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--transition-smooth`

---

## 3. Behavior (Gherkin Acceptance Criteria)

```gherkin
Feature: Customer Review Photos & Mandatory EXIF/GPS Stripping

  Scenario: SkiaSharp sanitizer strips 100% of EXIF and GPS metadata and normalizes orientation
    Given a valid JPEG image containing EXIF APP1 headers with GPS coordinates and Rotate90 orientation
    When IReviewPhotoSanitizer.SanitizeAsync processes the photo
    Then it returns a sanitized full JPEG and a sanitized thumbnail JPEG
    And neither the full image nor the thumbnail contains any EXIF APP1, GPS, XMP, or IPTC marker bytes
    And the output dimensions reflect the upright oriented image capped at the configured max bounds

  Scenario: Sanitizer rejects disallowed MIME types, spoofed signatures, and oversized files
    Given an image with disallowed MIME type "image/svg+xml", or PNG bytes claiming "image/jpeg", or bytes exceeding MaxPhotoSizeBytes
    When IReviewPhotoSanitizer.SanitizeAsync processes the photo
    Then it returns a validation failure without producing output bytes

  Scenario: Photo uploads are rejected when venue PhotosAllowed is disabled or photo count exceeds 4
    Given a venue with Reviews enabled and PhotosAllowed set to false
    When a customer submits a valid review token with 1 attached photo
    Then ReviewSubmissionService rejects the submission with HTTP 400
    And when PhotosAllowed is true and 5 photos are attached
    Then ReviewSubmissionService rejects the submission with HTTP 400

  Scenario: Valid review submission with EXIF-laden JPEG stores sanitized full and thumbnail blobs
    Given a venue with Reviews enabled and PhotosAllowed set to true
    When a customer submits a verified review with an EXIF/GPS-laden JPEG photo
    Then the review and ReviewPhoto record are persisted with ExifStripped equal to true
    And both the stored full file and stored thumbnail file on disk contain zero EXIF or GPS bytes
    And the moderation queue and approved public reviews endpoint return the photo URLs

  Scenario: Withdrawing or deleting a review physically deletes stored photo and thumbnail blobs
    Given an approved review with stored full and thumbnail photo files on disk
    When a venue admin withdraws or deletes the review via IReviewModerationService
    Then both physical files are deleted from storage
    And no ReviewPhoto rows remain for that review

  Scenario: PublicReviewForm, VenueAdminReviews, and CmsReviewsBlock render photos safely and read-only
    Given a valid review form context with PhotosAllowed false vs true
    When PublicReviewForm renders
    Then the photo upload section is hidden when PhotosAllowed is false and visible with localized EXIF notice when true
    And VenueAdminReviews and CmsReviewsBlock render sanitized photo thumbnails with zero photo-editing controls
```

---

## 4. Subtasks

- [x] **Stage 2**: slice scoped (`slice-125.md`, SkiaSharp sanitizer, storage/cleanup contracts, Gherkin scenarios)
- [x] **Stage 3 (Red)**: tests generated via Ollama (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: NuGet packages added, sanitizer, storage service, service/endpoint integrations, UI components, and tests passing
- [x] **Stage 5**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-125.md -SkipVisual` green (build `-warnaserror`, full test suite, CSS checks `ZC1001`–`ZC1005`)
- [x] **Stage 6 (Pass-1)**: `run-stage.ps1 -Stage Review` (`num_ctx: 16384`) + `Review2` (`gemma4:e4b` PASS across all 3 batches)
- [x] **Stage 6 (Pass-2)**: Architectural & security audit on `git diff --staged` (tightened JPEG `APP1..APP15` marker rejection & bounded `FormOptions` multipart body length)
- [x] **Post-commit**: commit `slice-125`, refresh `.ai/repo-map.md` and `.ai/index.json`
