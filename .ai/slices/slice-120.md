# Slice 120: Review Eligibility, Booking Statuses, Checkout Locale Capture & Idempotent Scheduler

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(modifies booking/payment reservation status & locale capture, introduces `IReviewSchedulerService` multi-tenant sweep + `BackgroundService`)*
- **Owner / Stage**: Stage 2 (Gemini Pro High) -> Stages 3–5 (Local Ollama) -> Stage 6 (Pass-1 Local Multi-Family + Pass-2 Gemini Pro High Audit)

---

## 1. Scope & Target Files

### In Scope
- Add `Completed` and `NoShow` to `ReservationStatuses` and accept them in `PipelineService` (`CreateReservationAsync`, `UpdateReservationStatusAsync`), while keeping `IsDateBlockingStatus` restricted to `DateHeld` and `Contracted`.
- Invisibly capture `EventReservation.BookingLocale` from `ILanguageContext.CurrentCultureCode` in `PaymentService.CreateCheckoutSessionAsync` and `PipelineService.CreateReservationAsync` (optional `ILanguageContext?` constructor parameter so existing tests stay 100% compatible; zero checkout UI changes).
- Add canonical `ReviewTokenUtility` (`GenerateSecureToken`, `HashToken`, `NormalizeEmail`, `HashEmail`, `IsValidEmail`) for reuse across Slices 120–122.
- Add `IReviewSchedulerService` and `ReviewSchedulerService`:
  - Multi-tenant idempotent sweep across active tenants (`.IgnoreQueryFilters()`).
  - Disabled venues (`VenueReviewSettings` missing or `Enabled == false`) create zero requests and zero skip rows.
  - Enforces configurable venue-local send window (`ReviewPolicyOptions.PreferredSendWindowStartHourLocal`..`PreferredSendWindowEndHourLocal`, default 10:00–20:00 via `Tenant.TimeZoneId` + `TourSlotEngine.ResolveTimeZone`), unless `IgnoreLocalSendWindow` is explicitly requested.
  - Evaluates bookings within `(todayLocal - TokenExpiryDays, todayLocal - RequestDelayDays]` equally (no review gating, no rating or customer filtering).
  - Eligible statuses: `DateHeld`, `Contracted`, `Completed`. Excludes `Cancelled`, `NoShow`, `PendingDeposit`, fully refunded bookings (`Payments` has `Refunded` and net `Succeeded` cents <= 0), missing/invalid email, venue-scoped `ReviewOptOut` email hash matches, existing non-withdrawn `Review`, and existing live/terminal `ReviewRequest`.
  - Records per-booking outcome (`Created` with `TokenHash = null` / `OptOutTokenHash = null` ready for Slice 122 dispatch, or `Skipped` with `ReviewRequestSkipReasons` without duplicating identical skip rows on reruns).
  - Writes `ReviewAuditEntry` (`ReviewAuditActions.RequestCreated`) for newly created requests.
  - Supports `DryRun = true` returning all eligibility decisions without persisting database rows.
- Add hourly `ReviewSchedulerBackgroundService` (`BackgroundService` + `PeriodicTimer(TimeSpan.FromHours(1))` + `IServiceScopeFactory`) and register both in `Program.cs`.

### Out of Scope
- Sending emails, reminders, or generating live clickable token URLs (Slice 122).
- Public review form, token verification endpoint, rate limiting, or captcha seam (Slice 121).
- Moderation queue UI, manual testimonials, public display, or photos (Slices 123–126).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Reviews/ReviewSchedulerModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewTokenUtility.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSchedulerService.cs`
  - `src/ZeroCoolVenue.Web/Features/Reviews/ReviewSchedulerBackgroundService.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Reviews/Slice120ReviewEligibilityAndSchedulerTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/PipelineModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineService.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts / Interfaces / Schema Notes

### Required Namespaces & Packages
- `System.Net.Mail`
- `System.Security.Cryptography`
- `System.Text`
- `Microsoft.EntityFrameworkCore`
- `Microsoft.Extensions.DependencyInjection`
- `Microsoft.Extensions.Hosting`
- `Microsoft.Extensions.Logging`
- `Microsoft.Extensions.Options`
- `ZeroCoolVenue.Shared.UI.Features.Localization`
- `ZeroCoolVenue.Shared.UI.Features.Payments`
- `ZeroCoolVenue.Shared.UI.Features.Pipeline`
- `ZeroCoolVenue.Shared.UI.Features.Reviews`
- `ZeroCoolVenue.Web.Features.Tours`
- `ZeroCoolVenue.Web.Infrastructure.Persistence`
- `ZeroCoolVenue.Web.Infrastructure.Persistence.Entities`

### Updated Reservation Statuses (`PipelineModels.cs`)
```csharp
public static class ReservationStatuses
{
    public const string PendingDeposit = "PendingDeposit";
    public const string DateHeld = "DateHeld";
    public const string Contracted = "Contracted";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string NoShow = "NoShow";
}
```

### Scheduler DTOs & Interface (`ReviewSchedulerModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Reviews;

public static class ReviewSweepOutcomes
{
    public const string Created = "Created";
    public const string Skipped = "Skipped";
    public const string ExistingRequest = "ExistingRequest";
}

public sealed record ReviewRequestSweepOptions(
    bool DryRun = false,
    bool IgnoreLocalSendWindow = false,
    Guid? TenantId = null);

public sealed record ReviewRequestDecisionItem(
    Guid TenantId,
    Guid ReservationId,
    string Outcome,
    string? SkipReason,
    string? ResolvedLocale,
    Guid? ReviewRequestId);

public sealed record ReviewRequestSweepResult(
    bool DryRun,
    int VenuesEvaluated,
    int VenuesEnabled,
    int VenuesOutsideSendWindow,
    int ReservationsInspected,
    int RequestsCreated,
    int SkippedCount,
    int ExistingRequestCount,
    IReadOnlyList<ReviewRequestDecisionItem> Decisions);

public interface IReviewSchedulerService
{
    Task<ReviewRequestSweepResult> SweepEligibleBookingsAsync(
        ReviewRequestSweepOptions? options = null,
        CancellationToken cancellationToken = default);
}
```

### Policy Defaults Surfaced (behind `ReviewPolicyOptions`)
- `DefaultRequestDelayDays = 2` (venue configurable `0..14`)
- `DefaultTokenExpiryDays = 30` (venue configurable `7..90`; events older than `TokenExpiryDays` are not retroactively swept)
- `PreferredSendWindowStartHourLocal = 10`, `PreferredSendWindowEndHourLocal = 20` (10:00–19:59 venue-local time via `Tenant.TimeZoneId`)

### Schema / Query Notes
- Uses existing tables created in Slice 118 (`venue_review_settings`, `review_requests`, `reviews`, `review_opt_outs`, `review_audit_entries`, `event_reservations.booking_locale`). No DDL changes required.
- Partial unique index `ux_review_requests_tenant_live_reservation` enforces at most one live request (`status IN ('Created', 'Sent', 'Reminded')`) per `(tenant_id, reservation_id)`.
- `TokenHash`, `ReminderTokenHash`, and `OptOutTokenHash` remain `null` on `Created` rows until Slice 122 mints raw tokens at email dispatch time; zero raw tokens are ever stored at rest.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Post-Event Review Eligibility, Booking Statuses, Checkout Locale Capture & Idempotent Scheduler

  Scenario: Booking statuses and invisible checkout locale capture
    Given an active published venue and a customer browsing in locale "es-US"
    When the customer creates a deposit checkout session via PaymentService or a reservation via PipelineService
    And an admin transitions the reservation status to Completed or NoShow via PipelineService
    Then EventReservation.BookingLocale is persisted as "es-US" without changing checkout response shape
    And both Completed and NoShow are accepted as valid non-date-blocking statuses

  Scenario: Disabled venue produces zero requests and zero skip rows
    Given a venue whose VenueReviewSettings is missing or Enabled is false
    And a Completed booking whose event date was 2 days ago
    When ReviewSchedulerService.SweepEligibleBookingsAsync runs during the venue-local send window
    Then zero ReviewRequest rows and zero ReviewAuditEntry rows are created for that venue

  Scenario: Eligible booking creates exactly one request idempotently using booking locale or fallback
    Given an enabled venue (RequestDelayDays = 2, TokenExpiryDays = 30) inside its 10:00-20:00 local send window
    And a Contracted booking 2 days ago with BookingLocale "es-US" and a Completed booking 3 days ago with null BookingLocale
    When SweepEligibleBookingsAsync runs twice in succession
    Then the first run creates 2 ReviewRequest rows with Status "Created", locales "es-US" and "en-US", ExpiresAtUtc 30 days after EventDate, and 2 RequestCreated audit entries
    And the second run creates 0 additional requests and reports 2 ExistingRequest outcomes

  Scenario: Ineligible bookings record deterministic skip reasons without duplicating on reruns
    Given an enabled venue inside its local send window with bookings 2 days ago that are Cancelled, NoShow, PendingDeposit, fully refunded, missing email, opted out in ReviewOptOut, or already reviewed
    When SweepEligibleBookingsAsync runs twice in succession
    Then each ineligible booking records a Skipped ReviewRequest with the matching ReviewRequestSkipReasons value (BookingCancelled, BookingNoShow, BookingUnpaid, FullyRefunded, MissingEmail, OptedOut, AlreadyReviewed)
    And the second run does not insert duplicate Skipped rows

  Scenario: Venue-local send window and eligibility timing boundaries are enforced
    Given an enabled venue in "America/Chicago" with RequestDelayDays = 2 and TokenExpiryDays = 30
    And bookings at T-1 day (too recent), T-2 days (eligible), and T-35 days (past token expiry)
    When SweepEligibleBookingsAsync runs at 03:00 local time
    Then VenuesOutsideSendWindow is 1 and 0 requests are created
    When SweepEligibleBookingsAsync runs at 14:00 local time
    Then only the T-2 day booking creates a ReviewRequest; T-1 and T-35 create none

  Scenario: DryRun mode evaluates eligibility without persisting changes and respects tenant isolation
    Given enabled Venue A with an eligible booking and enabled Venue B with an opt-out for the same customer email
    When SweepEligibleBookingsAsync runs with DryRun = true
    Then Decisions report Created for Venue A and Skipped(OptedOut) for Venue B while zero rows are written to the database
    And when run live (DryRun = false), Venue A's booking is still eligible despite Venue B's opt-out
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute tests covering all Gherkin scenarios (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Implement contracts, `ReviewTokenUtility`, `PipelineModels`/`PipelineService`/`PaymentService` updates, `ReviewSchedulerService`, `ReviewSchedulerBackgroundService`, and `Program.cs` registration (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-120.md -SkipVisual` (build `-warnaserror`, tests; local fixes via `qwen3:8b`, max 2 retries)
- [x] **Pass-1 Review**: Run local `qwen3:8b` + `gemma4:e4b` review on `git diff --staged`
- [x] **Pass-2 Audit**: Complete Gemini Pro (High) architectural & security audit (`Risk: High`) before committing
