# Slice 118: Post-Event Reviews Data Model, Policy Options & Venue Settings Service

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High`
- **Owner / Stage**: Stage 2 (Gemini High) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- `ReviewConstants.cs`: status/source/reason/audit constants, `ReviewSubjectTypes` seam (`Venue = "Venue"`, reserving future `"Vendor"`), and `ReviewPolicyOptions` (`SectionName = "Reviews"`) encoding all approved policy defaults.
- `ReviewSettingsModels.cs`: `VenueReviewSettingsResponse`, `UpdateVenueReviewSettingsRequest`, `ReviewResult` / `ReviewResult<T>`, and `IReviewSettingsService`.
- 6 new `ITenantEntity` entities: `VenueReviewSettings`, `ReviewRequest`, `Review`, `ReviewPhoto`, `ReviewOptOut`, `ReviewAuditEntry`.
- Additive nullable `BookingLocale` (`varchar(20)`, column `booking_locale`) on `EventReservation`.
- `AppDbContext` DbSets, fluent mappings, filtered unique constraints, and automatic `ITenantEntity` global filters.
- `DatabaseInitializer.NpgsqlPostEventReviewsSchemaStatements` (idempotent DDL, `{}` escaped as `{{}}`) invoked inside `InitializeAsync`.
- `ReviewSettingsService` + `ReviewSettingsEndpoints` (`GET /api/admin/reviews/settings` under `RequireVenueReadOnly`; `PUT /api/admin/reviews/settings` under `RequireVenueAdmin`). Returns safe disabled defaults when unpersisted, validates bounds, enforces venue role/tenant isolation, and writes a `ReviewAuditEntry` on update.
- Register `ReviewPolicyOptions`, `IReviewSettingsService`, and `MapReviewSettingsEndpoints()` in `Program.cs`.

### Out of Scope
- Admin UI page `/admin/reviews/settings` (Slice 119), scheduler/checkout locale capture (Slice 120), submission form/emails/moderation/CMS/photos/manual testimonials/JSON-LD/purge (Slices 121–127).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewConstants.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewSettingsModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueReviewSettings.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ReviewRequest.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Review.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ReviewPhoto.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ReviewOptOut.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ReviewAuditEntry.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSettingsService.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSettingsEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice118ReviewsDataModelAndSettingsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventReservation.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Contracts & Schema

### Constants & Policy Options (`ZeroCoolVenue.Shared.UI.Features.Reviews`)
- `ReviewSubjectTypes`: `Venue = "Venue"` *(reserved future seam for `"Vendor"`)*
- `ReviewRequestStatuses`: `Created`, `Sent`, `Reminded`, `Submitted`, `Expired`, `Revoked`, `OptedOut`, `Skipped`
- `ReviewRequestSkipReasons`: `VenueDisabled`, `MissingEmail`, `BookingCancelled`, `BookingNoShow`, `BookingUnpaid`, `FullyRefunded`, `OptedOut`, `AlreadyReviewed`, `ActiveRequestExists`, `BeforeEligibilityDate`, `OutsideLocalSendWindow`
- `ReviewSources`: `VerifiedBooking`, `Manual`
- `ManualTestimonialSources`: `Email`, `InPerson`, `Google`, `Facebook`, `Other`, `All`, `IsValid(string?)`
- `ReviewDisplayNameModes`: `FullName`, `FirstAndLastInitial`, `Anonymous`, `All`, `IsValid(string?)`
- `ReviewStatuses`: `Pending`, `Approved`, `Rejected`, `Withdrawn`
- `ReviewRejectionReasons`: `Spam`, `Abusive`, `ContainsPrivateInfo`, `NotAboutThisVenue`, `Other`, `All`, `IsValid(string?)`
- `ReviewOptOutSources`: `EmailLink`, `ReminderLink`, `AdminRecorded`
- `ReviewAuditActions`: `SettingsUpdated`, `RequestCreated`, `RequestSent`, `RequestReminded`, `RequestRevoked`, `ReviewSubmitted`, `ReviewApproved`, `ReviewRejected`, `ReviewFeatured`, `ReviewUnfeatured`, `ReviewWithdrawn`, `ReviewDeleted`, `ManualTestimonialAdded`, `OptOutRecorded`, `RetentionPurged`
- `ReviewPolicyOptions` (`SectionName = "Reviews"`):
  - `DefaultRequestDelayDays = 2`, `MinRequestDelayDays = 0`, `MaxRequestDelayDays = 14`
  - `DefaultReminderDelayDays = 7`, `DefaultTokenExpiryDays = 30`, `MinTokenExpiryDays = 7`, `MaxTokenExpiryDays = 90`
  - `PreferredSendWindowStartHourLocal = 10`, `PreferredSendWindowEndHourLocal = 20`
  - `DefaultAutoPublish = false`, `DefaultHideWhenEmpty = true`
  - `MaxPhotosPerReview = 4`, `MaxPhotoSizeBytes = 5 * 1024 * 1024`, `MaxReviewTextLength = 4000`
  - `RetentionMonths = 12`, `CaptchaEnabled = false`, `AllowManualTestimonialsInAggregate = false`

### Settings DTOs & Service (`ReviewSettingsModels.cs`)
- `VenueReviewSettingsResponse(Guid TenantId, bool IsPersisted, bool Enabled, int RequestDelayDays, bool ReminderEnabled, int ReminderDelayDays, int TokenExpiryDays, bool AutoPublish, bool PhotosAllowed, bool HideWhenEmpty, bool ShowAggregateRating, bool ShowRatingDistribution, int MinRequestDelayDays, int MaxRequestDelayDays, int MinTokenExpiryDays, int MaxTokenExpiryDays, int RetentionMonths, DateTimeOffset? UpdatedAtUtc)`
- `UpdateVenueReviewSettingsRequest(bool Enabled, int RequestDelayDays, bool ReminderEnabled, int ReminderDelayDays, int TokenExpiryDays, bool AutoPublish, bool PhotosAllowed, bool HideWhenEmpty, bool ShowAggregateRating, bool ShowRatingDistribution)` *(no minimum-rating threshold or selective-gating fields)*
- `ReviewResult` / `ReviewResult<T>` (`Ok`, `Fail` pattern matching `VenueAdminResult`)
- `IReviewSettingsService`: `GetSettingsAsync(CancellationToken ct = default)`, `UpdateSettingsAsync(UpdateVenueReviewSettingsRequest request, CancellationToken ct = default)`

### Entities & Tables (`ZeroCoolVenue.Web.Infrastructure.Persistence.Entities`)
- `EventReservation`: add `string? BookingLocale` (`booking_locale`, max 20).
- `VenueReviewSettings : ITenantEntity` -> `venue_review_settings`: `Id`, `TenantId` (unique `ux_venue_review_settings_tenant`), `Enabled` (false), `RequestDelayDays` (2), `ReminderEnabled` (true), `ReminderDelayDays` (7), `TokenExpiryDays` (30), `AutoPublish` (false), `PhotosAllowed` (false), `HideWhenEmpty` (true), `ShowAggregateRating` (true), `ShowRatingDistribution` (true), `UpdatedByUserId`, `CreatedAtUtc`, `UpdatedAtUtc`, `Tenant`.
- `ReviewRequest : ITenantEntity` -> `review_requests`: `Id`, `TenantId`, `SubjectType` ("Venue"), `SubjectId` (Guid), `ReservationId` (Guid), `CustomerEmailSnapshot` (256), `CustomerEmailHash` (64), `Locale` (20), `TokenHash` (64?), `ReminderTokenHash` (64?), `OptOutTokenHash` (64?), `Status` (32), `SkipReason` (64?), `FailureReason` (500?), `IsManualSend` (bool), `SentAtUtc`, `ReminderSentAtUtc`, `ExpiresAtUtc`, `SubmittedAtUtc`, `RevokedAtUtc`, `CreatedByUserId`, `CreatedAtUtc`, `UpdatedAtUtc`, `Tenant`, `Reservation`.
  - Unique `ux_review_requests_tenant_live_reservation` on `(tenant_id, reservation_id)` WHERE `status IN ('Created', 'Sent', 'Reminded')`; filtered unique indexes on non-null `token_hash`, `reminder_token_hash`, `opt_out_token_hash`; index `ix_review_requests_tenant_status` on `(tenant_id, status, expires_at_utc)`.
- `Review : ITenantEntity` -> `reviews`: `Id`, `TenantId`, `SubjectType` ("Venue"), `SubjectId` (Guid), `ReservationId` (Guid?), `ReviewRequestId` (Guid?), `Source` (32), `ManualSourceLabel` (40?), `ManualPermissionAttested` (bool), `Rating` (int?), `ReviewText` (4000), `AuthorDisplayName` (150), `AuthorDisplayMode` (32), `AuthorLocale` (20?), `EventDate` (DateOnly?), `PackageNameSnapshot` (200?), `SpaceLabelSnapshot` (200?), `Status` (32), `IsFeatured` (bool), `IsSpamFlagged` (bool), `SpamSignalSummary` (500?), `InternalRejectionReason` (64?), `InternalRejectionNote` (1000?), `ConsentedAtUtc`, `SubmittedAtUtc`, `ModeratedByUserId`, `ModeratedAtUtc`, `CreatedByUserId`, `CreatedAtUtc`, `UpdatedAtUtc`, `Tenant`, `Reservation`, `Photos`.
  - Unique `ux_reviews_tenant_reservation` on `(tenant_id, reservation_id)` WHERE `reservation_id IS NOT NULL AND status <> 'Withdrawn'`; index `ix_reviews_tenant_status_featured` on `(tenant_id, status, is_featured, submitted_at_utc)`.
- `ReviewPhoto : ITenantEntity` -> `review_photos`: `Id`, `TenantId`, `ReviewId`, `StorageProvider` (32), `StorageKey` (500), `ThumbnailStorageKey` (500?), `PublicUrl` (1000), `ThumbnailUrl` (1000?), `ContentType` (64), `FileSizeBytes` (long), `SortOrder` (int), `ExifStripped` (bool), `CreatedAtUtc`, `Tenant`, `Review`. Index `(tenant_id, review_id, sort_order)`.
- `ReviewOptOut : ITenantEntity` -> `review_opt_outs`: `Id`, `TenantId`, `EmailHash` (64), `Source` (32), `OptedOutAtUtc`, `Tenant`. Unique `ux_review_opt_outs_tenant_email_hash` on `(tenant_id, email_hash)`.
- `ReviewAuditEntry : ITenantEntity` -> `review_audit_entries`: `Id`, `TenantId`, `ReviewId` (Guid?), `ReviewRequestId` (Guid?), `ActorUserId` (Guid?), `ActorRole` (32), `Action` (64), `FromStatus` (32?), `ToStatus` (32?), `ReasonCode` (64?), `Summary` (500), `MetadataJson` (jsonb on Npgsql, default `"{}"`), `CreatedAtUtc`, `Tenant`. Index `(tenant_id, created_at_utc)`.

### Settings Service & Validation (`ReviewSettingsService`)
- Bounds: `RequestDelayDays` in `[MinRequestDelayDays, MaxRequestDelayDays]` (0..14); `TokenExpiryDays` in `[MinTokenExpiryDays, MaxTokenExpiryDays]` (7..90); when `ReminderEnabled` is true, `ReminderDelayDays > RequestDelayDays` and `ReminderDelayDays < TokenExpiryDays` (otherwise `0..MaxTokenExpiryDays`).
- Auth: `GetSettingsAsync` requires active tenant + authenticated `Administrator` or active venue member (`IVenueMembershipService`); `UpdateSettingsAsync` requires `Administrator` or active `Owner`/`Manager` (rejects `ReadOnly`, `Vendor`, `VenueCustomer`, non-member with 403). Updates write `ReviewAuditEntry` (`Action = SettingsUpdated`, `FromStatus`/`ToStatus`).

---

## 3. Gherkin Acceptance Criteria

```gherkin
Feature: Post-Event Reviews Data Model, Tenant Isolation, Constraints & Venue Settings

  Scenario: Tenant query filters strictly isolate all 6 review entities by TenantId
    Given Venue A and Venue B each have rows in all 6 review DbSets
    When AppDbContext queries run under Venue A's TenantContext
    Then only Venue A's rows are returned across all 6 DbSets

  Scenario: Partial unique constraints enforce one non-withdrawn review and one live request per booking
    Given Venue A has a reservation with a Pending review and a Sent review request
    When a second Pending review or second Sent request for the same reservation is saved
    Then the database rejects each with a unique constraint violation
    When the original review is marked Withdrawn and the original request is marked Revoked
    Then saving a replacement Pending review and a fresh Created request succeeds

  Scenario: Existing venues default to reviews disabled without mutating existing data
    Given an existing venue with no VenueReviewSettings row and an EventReservation without BookingLocale
    When GetSettingsAsync is called by a Venue Manager
    Then Enabled is false, IsPersisted is false, RequestDelayDays is 2, ReminderDelayDays is 7, TokenExpiryDays is 30, AutoPublish is false, PhotosAllowed is false, HideWhenEmpty is true, and BookingLocale is null

  Scenario: Venue Admin updates settings within policy bounds and writes an audit entry
    Given an authenticated Venue Manager for Venue A
    When UpdateSettingsAsync is called with valid bounds (Enabled = true, RequestDelayDays = 3, ReminderDelayDays = 8, TokenExpiryDays = 30)
    Then settings are persisted with IsPersisted = true and a ReviewAuditEntry with Action = "SettingsUpdated" is recorded
    When UpdateSettingsAsync is called with RequestDelayDays = 20 or ReminderDelayDays <= RequestDelayDays
    Then it returns 400 Bad Request and does not modify stored settings

  Scenario: Authorization blocks ReadOnly members, Vendors, Customers, and cross-venue users from mutating settings
    Given a Venue ReadOnly user, a Vendor user, and a Venue B Manager targeting Venue A
    When each attempts to update Venue A review settings
    Then each receives 403 Forbidden and no settings or audit entries are created

  Scenario: PostgreSQL post-event reviews DDL statements build cleanly without raw SQL format errors
    Given DatabaseInitializer.NpgsqlPostEventReviewsSchemaStatements
    When every statement is validated through EF Core IRawSqlCommandBuilder
    Then every statement builds without throwing FormatException and covers all 6 new tables plus event_reservations.booking_locale
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions tests in `Slice118ReviewsDataModelAndSettingsTests.cs` (`qwen2.5-coder:7b`, `8192`)
- [x] **Green**: Implement constants/options, DTOs, 6 entities, `EventReservation.BookingLocale`, `AppDbContext`, `DatabaseInitializer`, `ReviewSettingsService`, `ReviewSettingsEndpoints`, `Program.cs`
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-118.md -SkipVisual`
- [x] **Pass-1 Review**: Run local `Review`, `Review2`, `Review3` on `git diff --staged`
- [x] **Pass-2 Audit**: Gemini High architectural & security sign-off (`Risk: High`)
- [x] **Commit & Index**: Mark `Status: Done`, commit, refresh repo map & semantic index
