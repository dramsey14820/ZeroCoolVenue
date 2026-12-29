# ZeroCoolVenue — Post-Event Reviews & Testimonial Collection Requirements Brief (Stage 1)

- **Status**: `Approved` *(Approved by user: Completed+NoShow added to eligibility; keep both T+2 & T+7 token hashes valid until submission/revocation/opt-out/expiry; MIT SkiaSharp approved for Slice 125 Photos; Slice 118 split into Logic Data Model/Settings API + Slice 119 Settings UI)*
- **Feature**: Post-Event Reviews and Testimonial Collection
- **Reference Website**: `https://oasisgrandhall.com/` *(existing Oasis storefront routes preserve 100% visual parity; new public review form, dead-link/opt-out pages, venue moderation queue, and dynamic CMS Reviews block have no Oasis reference counterpart and are verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Starting Slice**: `slice-118.md` *(following `slice-117.md` `Done`)*

---

## 1. Business Goal & Hard Honesty Guardrails

- **Core Problem**: Venues grow through word of mouth, especially in immigrant communities. Today there is no built-in way to invite past booking customers to leave a review in their own language, moderate submissions safely, or display honest aggregates and reviews on the venue's site.
- **Complete Loop**:
  1. After a booking's event date, the customer automatically receives a localized review-request email with a signed, single-use, no-login link.
  2. On a mobile-first localized form, the customer submits a 1–5 star rating, written review, optional consented photos, name display preference, and explicit publication consent.
  3. Venue Owners/Managers moderate from a Shared RCL queue (web admin + MAUI/Android wrapper) with full audit logging and **zero ability to edit the customer's words, rating, or photos**.
  4. Approved reviews render in a placeable CMS Reviews section with verified aggregate rating/count/distribution in every enabled language (UI chrome localized via fallback chain; review text displayed verbatim in its written language).
  5. Venues may manually record external testimonials with required source + permission attestation; manual testimonials are clearly source-labeled, never show the verified badge, and are excluded from aggregate rating, review count, distribution, and JSON-LD markup by default.
- **Hard Non-Negotiable Constraints**:
  - **No review gating**: Every eligible booking receives the exact same request, form, and publication path. No sentiment pre-screen, no rating threshold routing, no selective-customer toggle.
  - **Never edit customer words**: No edit function exists anywhere (UI, API, or service) for rating, text, or photos — for venue staff or platform admins. Same for manual testimonials after saving (delete/withdraw + re-add with audit trail).
  - **No minimum-rating suppression**: Every approved verified-booking review (including 1–2★) displays and counts in the aggregate and distribution. No threshold-hiding setting.
  - **No fake/seeded reviews**: Starter presets may place a `Reviews` CMS block and default settings (disabled by default), never fake/example reviews or fake aggregates. Zero approved verified reviews = honest empty state or hidden section, never `0.0 ★ (0 reviews)` or empty JSON-LD `AggregateRating`.
  - **Genuine JSON-LD only, no promises**: Emit `schema.org` `AggregateRating` / `Review` on the existing `EventVenue` JSON-LD only for approved verified-booking reviews actually visible on that page, matching the visible aggregate exactly. Admin copy and code comments state plainly that search engines treat self-hosted business reviews as self-serving and do not guarantee star rich results.
  - **Legal disclaimer**: Help copy explains honest-review practices plainly and never claims legal compliance; attorney review should be flagged before launch.

---

## 2. Inspect-First Findings & Flagged Tradeoffs (Before Slice 118)

### 2.1 Booking Model (`EventReservation`, `Lead`, `Payment`)
- **What exists**:
  - `EventReservation` (`ITenantEntity`) has stable primary key `Id` (`Guid`), `TenantId`, `LeadId`, `CustomerUserId`, `EventDate` (`DateOnly`), `PackageId`, `PackageName`, `SelectedSpaceIdsJson`, `Status`, `TotalContractCents`, `DepositPaidCents`, `CreatedAtUtc`.
  - Customer contact details live on `Lead` (`FullName`, `Email`, `Phone`) and optionally `CustomerUser`.
  - `ReservationStatuses` currently has **only 4 values**: `PendingDeposit`, `DateHeld`, `Contracted`, `Cancelled`. There is **no `Completed` or `NoShow` status** yet.
  - `PaymentStatuses` has `Pending`, `Succeeded`, `Failed`, `Refunded` (no `PartiallyRefunded`).
- **Flagged Gaps & Tradeoffs**:
  1. **Checkout Locale Capture Is Missing (In Scope)**: Neither `EventReservation`, `Lead`, nor `CreateCheckoutRequest` currently records the customer's booking locale.
     - *Plan*: Add nullable `BookingLocale` (`varchar(20)`) to `EventReservation`, invisibly populated in `PaymentService` / `PipelineService` from `ILanguageContext.CurrentCultureCode` (falling back to venue default / `en-US` at request time if null on legacy reservations). Zero visible checkout UI changes.
  2. **Booking Status Eligibility Mapping (Confirmed)**:
     - Add `Completed` and `NoShow` to `ReservationStatuses` alongside `PendingDeposit`, `DateHeld`, `Contracted`, `Cancelled`.
     - Treat `DateHeld`, `Contracted`, and `Completed` reservations whose `EventDate` has passed by the configured delay days as **eligible**, excluding `PendingDeposit`, `Cancelled`, `NoShow`, and any reservation whose payments were **fully refunded** (all succeeded payments refunded / net succeeded payments ≤ 0 when a refund record exists).

### 2.2 Multiple Locations Architecture
- **Finding**: In ZeroCoolVenue (Slices 83–92), **each location IS its own `Tenant`** (`TenantId`), linked across sibling locations via `UserVenueMembership` and `OwnerLocationsDirectoryService`. Within a single venue (`Tenant`), bookable rooms are `VenueSpace` records (`SelectedSpaceIdsJson`). There is **no** separate `Location` table or `LocationId` column.
- **Implication**: Every review entity is strictly `TenantId`-scoped (`ITenantEntity` global query filter). On `Review`, we store `ReservationId` (nullable), `PackageNameSnapshot` (nullable), and `SpaceLabelSnapshot` (nullable — derived from the booking's `VenueSpace` names / tenant name) so visitors see the public package/space label cleanly without introducing an unused `LocationId` column. Per-owner cross-location rollups remain out of scope for this phase.

### 2.3 Notifications, Localization & Background Scheduler
- **What exists**:
  - `INotificationService` (`MailDev`, `ACS`, `Stub`, `NotificationLog`, `SendTemplatedEmailForTenantAsync`) is mature and ready to reuse.
  - Background jobs follow the repo's established `BackgroundService` + `PeriodicTimer` + `IServiceScopeFactory` pattern (`VendorHoldExpiryBackgroundService`, `VendorDocumentReminderBackgroundService`, `SetupStallReminderBackgroundService`).
  - `UiStringLocalizer` + `UiStringDefaults` + `LocalizationFallbackResolver` already support `en-US`, `es-US`, `bn`, `ne`, plus platform-admin-added languages with parent/default fallback (`es-HN -> es-US -> en-US`).
- **Flagged Gaps & Tradeoffs**:
  1. **Email Templates Are Currently English-Only**: `NotificationTemplateRenderer.Render(...)` does not yet look up localized strings.
     - *Plan*: Resolve localized review email/reminder strings through `IUiStringLocalizer` + `LocalizationFallbackResolver` (adding review keys for `en-US`, `es-US`, `bn`, `ne` in `UiStringDefaults` so admin-added languages inherit fallback automatically), inserting venue name, event date, package label, and signed links purely as data (never machine-translated).
  2. **"Civilized Venue-Local Hour" Scheduling**: Existing background services poll every 6 hours, which could trigger emails at 2 AM local time.
     - *Plan*: Run `ReviewSchedulerBackgroundService` on the exact same `BackgroundService` + `PeriodicTimer` pattern at a **1-hour interval** and check `Tenant.TimeZoneId` (via existing `TourSlotEngine.ResolveTimeZone`) so automated sends only dispatch within a configurable local window (default **10:00–20:00 venue-local time**). Also expose a `DryRun` sweep option on the scheduler service for safe verification before enabling live sends.
  3. **No Customer-Level Opt-Out Table Exists Yet**: Only owner setup-stall opt-out exists. Add venue-scoped `ReviewOptOut` storing normalized lowercase email **SHA-256 hash** (no plaintext customer email exposed in opt-out tables or URLs); bookings display only an `"Opted out"` badge to venue staff.

### 2.4 Signed Links & Reminder Token Behavior
- **What exists**: `VendorInvite`, `VendorBookingRequestService`, and `VendorConnectionService` establish a clean pattern: 32-byte `RandomNumberGenerator` base64url raw token (never stored at rest), lowercase hex `SHA-256` `TokenHash` in the database, explicit `ExpiresAtUtc`, status lifecycle, and tenant-scoped lookup.
- **Confirmed Reminder Link Token Strategy**:
  - Store `TokenHash` (initial T+2 email) and nullable `ReminderTokenHash` (T+7 reminder) as one-way SHA-256 hashes (zero raw tokens stored at rest). Both hashes stay valid until the review is submitted, revoked, opted out, or hits T+30 expiry — giving customers seamless phone UX if they tap either email in their inbox.
  - **Opt-Out Link**: Separate dedicated `OptOutTokenHash` (SHA-256, 32-byte random token) on `ReviewRequest` with zero PII in the URL; works without login even after the review token expires.

### 2.5 Media & Customer Photo EXIF Stripping — CRITICAL FLAG
- **Finding**: `ZeroCoolVenue.Web.csproj` has **NO image processing / re-encoding library** (`SixLabors.ImageSharp`, `SkiaSharp`, etc. are not referenced). `GalleryMediaService` and `MediaFileSignatureValidator` validate magic bytes (`image/jpeg`, `image/png`, `image/webp`, `image/avif`) and stream raw bytes straight to storage **without stripping EXIF/GPS metadata or generating thumbnails**.
- **Hard Rule**: Customer photos must **never** publish EXIF/GPS metadata.
- **Approved Approach for Slice 125 (Photos)**:
  - Add MIT-licensed `SkiaSharp` (plus Linux native assets if needed) for full decode, EXIF orientation normalization, clean pixel re-encode (stripping 100% of EXIF/GPS/XMP/IPTC metadata), dimension capping, and thumbnail generation. Slices 118–124 have zero dependency on customer photos.

### 2.6 Rate Limiting & Captcha Seam
- **Finding**: `Program.cs` currently has **no rate limiter middleware** (`AddRateLimiter` / `UseRateLimiter`).
- **Plan**: Wire ASP.NET Core's built-in `Microsoft.AspNetCore.RateLimiting` (zero external NuGet packages) with configurable per-IP and per-token-hash policies on public review form loads/submissions and opt-out routes. Add a clean `IReviewCaptchaVerifier` seam (disabled / no-op by default; no captcha provider integrated this phase) plus a honeypot field and duplicate/link-stuffing spam-signal flagger (flags for human review in queue; **never** auto-rejects or silently deletes).

### 2.7 CMS Sections, Existing Presets, Oasis Parity, & JSON-LD
- **CMS Section**: Add `CmsBlockTypes.Reviews = "Reviews"` into `CmsModels.cs`, `CmsBlockRenderer.razor`, `CmsBlockEditorCard.razor`, and `VenueAdminPageEditor.razor`.
- **Existing Fake-Review Preset Caught**: `CmsPresetPageCatalog.cs` currently includes a `testimonials` preset page (`Key: "testimonials"`) using `CmsBlockTypes.FeatureCards` with 3 hardcoded placeholder quotes labeled `"Verified Celebrations"`. In Slice 123, replace that block in the `testimonials` preset with `CmsBlockTypes.Reviews` so presets never seed fake reviews or fake aggregates.
- **Oasis Visual Parity Preserved**: Keep `CmsRenderHelpers.CreateDefaultOasisReviewsBlock()` untouched for Oasis Grand Hall's legacy `/about` page parity (`oasisgrandhall.com`).
- **Shared RCL (Web + MAUI/Android)**: `ZeroCoolVenue.Android` is a minimal MAUI WebView host wrapping `ZeroCoolVenue.Web`. Building the moderation queue and settings UI in `ZeroCoolVenue.Shared.UI` (pure CSS Grid/Flexbox, `app.css` tokens, mobile-first `min-height: 2.75rem` touch targets, `VenueAdminNav`) delivers web admin and MAUI/Android simultaneously.
- **Existing JSON-LD (`StorefrontSeoHead.razor`)**: `StorefrontSeoHead.razor` already renders `schema.org` `EventVenue` JSON-LD. Extend it in Slice 126 so `aggregateRating` and visible `review` items attach directly to `EventVenue` only when the `Reviews` block is rendered on the page with ≥1 approved verified-booking review.
- **Future Vendor Reviews Seam**: Include `SubjectType` (default `ReviewSubjectTypes.Venue = "Venue"`, reserving `"Vendor"` for future phase) and `SubjectId` (`Guid`, defaulting to `TenantId`) on `Review` and `ReviewRequest`. Build zero vendor-review UI, aggregates, or prompts this phase.

---

## 3. Configurable Policy Defaults (`ReviewPolicyOptions` + `VenueReviewSettings`)

All policy defaults live behind `ReviewPolicyOptions` (configurable in `appsettings.json`) and per-venue `VenueReviewSettings` (off by default):

1. **Enabled by Default**: `false` (off for all existing and newly created venues; disabled venue has zero requests, zero section, zero aggregate, zero JSON-LD).
2. **Request Timing**: First request **T+2 days** after `EventDate` (`DefaultRequestDelayDays = 2`), venue-configurable **0–14 days**, dispatched within **10:00–20:00 venue-local time**.
3. **Reminder & Token Expiry**: At most **1 reminder at T+7 days** after `EventDate` (`DefaultReminderDelayDays = 7`, reminder enabled by default once reviews are enabled), then silence. Token expires **30 days** after `EventDate` (`DefaultTokenExpiryDays = 30`).
4. **Moderation vs Auto-Publish**: Default **moderation required** (`AutoPublish = false`). Auto-publish is an explicit per-venue opt-in; spam-flagged submissions still wait in `Pending` for human moderation even when auto-publish is enabled.
5. **Minimum-Rating Policy**: **None.** All approved verified-booking reviews (1★–5★) display and count equally; no rating-threshold setting exists.
6. **Manual Testimonials**: Required `Source` (`Email`, `InPerson`, `Google`, `Facebook`, `Other`) + required `PermissionAttested = true` checkbox; **excluded** from aggregate rating, count, distribution, and JSON-LD by default (`IncludeManualInAggregate` is NOT exposed as an active toggle without David's explicit approval). No post-save editing (delete/withdraw + re-add with audit trail).
7. **Hide When Empty**: Venue setting `HideWhenEmpty` (default `true` so empty sections do not render a `0.0 ★ (0 reviews)` banner; when `false`, renders an honest localized empty state with zero aggregate/stars).
8. **Photos**: `PhotosAllowed` (default `false` until enabled by venue), max **4 photos per review**, max **5 MB per photo**, `image/jpeg` / `image/png` / `image/webp` only, EXIF/GPS stripped before storage.
9. **Retention**: Expired/unsubmitted tokens and `Rejected` reviews (including their stored photos) purgeable after **12 months** (`RetentionMonths = 12`); `Approved` reviews stay until withdrawn/deleted; `ReviewOptOut` records retained indefinitely.
10. **Permissions**: `Owner` and `Manager` (`AppPolicies.RequireVenueAdmin`) moderate their own venue only; `Administrator` follows existing platform-admin pattern with audit attribution; `Vendor` role has **zero** access to review endpoints/pages.

---

## 4. Approved Vertical-Slice Roadmap (`slice-118.md` – `slice-127.md`)

All schema changes follow the repository's additive, idempotent PostgreSQL DDL pattern in `DatabaseInitializer.cs` (safe on existing venues/bookings; off everywhere). Each slice is bounded for the local `8192` `num_ctx` ceiling and independently testable & committable.

| Slice | Type | Risk | Capability |
| :--- | :--- | :--- | :--- |
| `slice-118.md` | `Logic` | `High` | **Data Model, Policy Options & Venue Settings Service/API**: Entities (`VenueReviewSettings`, `ReviewRequest`, `Review`, `ReviewPhoto`, `ReviewOptOut`, `ReviewAuditEntry`) with `SubjectType`/`SubjectId` seam, `EventReservation.BookingLocale` column, EF config + `ITenantEntity` global filters + partial unique constraints, idempotent DDL in `DatabaseInitializer.cs`, `ReviewPolicyOptions`, `IReviewSettingsService`, & `/api/admin/reviews/settings` endpoints (off by default, audit-logged) |
| `slice-119.md` | `UI` | `Low` | **Venue Review Settings Admin UI (Shared RCL)**: Mobile-first `/admin/reviews/settings` page using `app.css` tokens + `VenueAdminNav` link (web admin + MAUI), plain honesty/legal policy copy, no gating or rating-threshold controls |
| `slice-120.md` | `Logic` | `High` | **Eligibility, Booking Statuses, Checkout Locale Capture & Idempotent Scheduler**: Add `Completed` & `NoShow` to `ReservationStatuses`; capture `BookingLocale` invisibly in `PaymentService`/`PipelineService` from `ILanguageContext`; `IReviewSchedulerService` with `DryRun` mode + persisted skip reasons; hourly `ReviewSchedulerBackgroundService` honoring venue-local send window |
| `slice-121.md` | `UI` | `High` | **Signed Single-Use Token & Mobile-First Localized Review Form**: SHA-256 hashed expiring tokens (`TokenHash` + `ReminderTokenHash`) bound to booking + venue, `IReviewSubmissionService`, `IReviewCaptchaVerifier` seam (disabled default), honeypot + built-in ASP.NET Core rate limiting (per-IP & per-token), spam-signal flagger (flags only, never auto-rejects), accessible 1–5 star radio form (`/reviews/submit/{token}`), name display choice, required unchecked consent checkbox, localized dead-link & already-submitted pages (no photos yet) |
| `slice-122.md` | `Logic` | `High` | **Localized Emails, One Reminder, Signed Opt-Out & Manual Send/Resend**: Localized `UiStringDefaults` keys (`en-US`, `es-US`, `bn`, `ne` + fallback chain), plain non-promotional review-request & T+7 reminder templates, scheduled dispatch + single T+7 reminder keeping both hashes live until submit/revoke/opt-out/expiry, signed no-login opt-out (`/reviews/opt-out/{token}`), manual send/resend from booking view |
| `slice-123.md` | `UI` | `High` | **Moderation Queue, Audit Log, Notifications & Header Stats (Shared RCL)**: `/admin/reviews` queue (Pending first) for web admin + MAUI; approve, reject with internal reason code, feature/unfeature, withdraw/delete; full `ReviewAuditEntry` trail; new-pending venue notification (with non-pressuring ≤2★ follow-up badge); header stats; verified absence of any edit function |
| `slice-124.md` | `UI` | `Low` | **Public Reviews CMS Section & Aggregate Display**: Add `CmsBlockTypes.Reviews`, `IPublicReviewsService` (verified aggregate/count/distribution guaranteed consistent with pageable list), `CmsReviewsBlock.razor` (featured-then-recent, pagination, verified badge, event month/year, package/space label, localized chrome, verbatim `lang`-tagged text, hide-when-empty/disabled); replace fake cards in `CmsPresetPageCatalog` `testimonials` preset |
| `slice-125.md` | `UI` | `High` | **Customer Review Photos & Mandatory EXIF/GPS Stripping (SkiaSharp)**: Optional photo upload gated by venue setting, MIT `SkiaSharp` decode + EXIF auto-orient + clean pixel re-encode + thumbnails, storage via `IMediaStorageProviderFactory`, queue + public display, physical photo deletion on withdraw/delete/purge, tests proving zero EXIF/GPS bytes survive |
| `slice-126.md` | `UI` | `Low` | **Manual Testimonials**: Add-testimonial flow in `/admin/reviews` (text, author display name, optional rating, date received, required source, required permission attestation), no post-save edit (delete + re-add with audit), small public source label (never verified badge), tests proving strict exclusion from aggregate/count/distribution/JSON-LD |
| `slice-127.md` | `UI` | `Low` | **Genuine JSON-LD Markup, Accessibility Polish & Retention Purge**: Extend `StorefrontSeoHead.razor` `EventVenue` JSON-LD with `AggregateRating` + visible approved verified `Review` entries matching visible aggregate (zero reviews = no `AggregateRating`), honest self-serving-review caveat in code + admin UI, accessibility pass, 12-month purge job for expired tokens & rejected reviews/photos |
