# Slice 117: Onboarding-Time Instrumentation, Support-Touch Hook, Reporting & Stall Reminders (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(new `I*Service` contracts, admin-only timing metadata & reporting, CSV export sanitization, background stall reminder job, cross-tenant reporting isolation)*
- **Owner / Stage**: Stage 2 -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1` build, tests, CSS checks) -> Stage 6 (Pass-1 local `16384` -> Pass-2 security/architecture audit)

---

## 1. Scope & Target Files

### In Scope
- **Owner/Staff Active-Time Instrumentation** (`IOnboardingMetricsService` + `OnboardingActiveTimeCalculator`):
  - Metadata-only step activity recording (`RecordOwnerStepActivityAsync` accepting only optional validated `StepKey` — never keystrokes, form contents, or customer data).
  - Pure idle-gap exclusion helper excluding idle gaps strictly greater than `SelfServeSetupPolicyOptions.IdleGapExclusionMinutes` (default 15 minutes); wall-clock signup-to-go-live days calculated separately.
- **Platform Admin (David) Time Logging** (`IOnboardingMetricsService`):
  - Start/stop timer (`StartAdminTimerAsync` / `StopAdminTimerAsync` persisted on open `OnboardingTimeEntry` rows).
  - Quick manual time log (`LogAdminTimeAsync` with `Minutes`, optional `StepKey`, `IsDoneForYou`, `Note`).
  - Automatic review-queue open-to-decision capture (`RecordReviewQueueTimeAsync`, `Source = ReviewQueue`), wired optionally into the SuperAdmin Go-Live Queue.
  - Paid Done-For-You minutes (`IsDoneForYou = true`) tracked and reported strictly separate from self-serve platform minutes.
- **Support-Touch Logging & Programmatic Hook** (`ISupportTouchService`):
  - Strictly `AppRoles.Administrator`-guarded `LogSupportTouchAsync`, `GetVenueSupportTouchesAsync`, and `MarkResolvedAsync` usable both from the Platform Admin UI form and as a clean DI service hook for future integrations.
- **Per-Venue & Cross-Venue Reporting + CSV Export** (`IOnboardingMetricsService` + `/superadmin/onboarding-metrics`):
  - Strictly `AppRoles.Administrator`-guarded dashboard and per-venue drilldown showing owner active minutes, wall-clock days to go-live, self-serve David minutes, support-touch count & minutes, paid Done-For-You minutes (separate), comparison against `TargetPlatformMinutesPerVenue` (default 120 minutes), step breakdown, and health classification (`Live`, `Active`, `Stalled`, `Abandoned` at 14+ days inactive).
  - CSV export (`/api/superadmin/onboarding-metrics/export.csv`) with RFC 4180 escaping and formula-injection neutralization.
- **Stall Reminders & Opt-Out** (`ISetupStallReminderService` + `SetupStallReminderBackgroundService`):
  - Evaluates active, non-live venues against `StallReminderDays` (default 3 days and 10 days), sends `NotificationTemplates.SetupStallReminder` with a login-gated link to `/admin/setup`, increments `RemindersSentCount`, records `SetupAuditEntry`, and stops strictly after all configured reminder thresholds (2 reminders).
  - Honors `RemindersOptedOut` immediately via venue-scoped opt-out toggle on `/admin/setup` and API endpoint.
  - Registers `SetupStallReminderBackgroundService` as a hosted service mirroring the repository's `PeriodicTimer` + `IServiceScopeFactory` pattern.
- **Shared UI & Endpoints**:
  - `/superadmin/onboarding-metrics` linked from `/superadmin`.
  - Optional reminder opt-out toggle in `/admin/setup` and optional review-queue timing capture in `/superadmin/go-live` (resolved via `IServiceProvider.GetService` so existing bUnit tests remain unaffected).
  - Minimal API endpoints under `/api/admin/setup/metrics`, `/api/admin/setup/reminders`, `/api/superadmin/onboarding-metrics`, `/api/superadmin/support-touches`, and `/api/superadmin/stall-reminders`.

### Out of Scope
- Keystroke logging, session replay, form-content capture, or public/owner visibility into internal Platform Admin timing reports.
- Schema/DDL changes (all required tables `onboarding_time_entries`, `support_touches`, `venue_setup_progress`, and `setup_audit_entries` already exist from Slice 106).
- Automated third-party telephony/SMS CRM sync (clean `ISupportTouchService` hook is provided for future wiring).

### Target Files
> Only list exact relative paths for this slice in backticks.
- `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
- `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupOnboardingMetricsModels.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/OnboardingMetricsService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SupportTouchService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupStallReminderService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupStallReminderBackgroundService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupOnboardingMetricsEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetup.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetup.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminGoLiveQueue.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminOnboardingMetrics.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminOnboardingMetrics.razor.css`
- `tests/ZeroCoolVenue.Tests/Setup/Slice117OnboardingMetricsAndRemindersTests.cs`

---

## 2. UI Reference & Design Tokens

- **Route(s)**: `/superadmin/onboarding-metrics`, `/superadmin`, `/superadmin/go-live`, `/admin/setup`
- **Reference Counterpart**: None (new platform instrumentation & venue setup controls; verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit).
- **Layout**: Pure CSS Grid & Flexbox, mobile-first (`min-height: 2.75rem` touch targets), `.razor.css` isolation, zero inline styles, zero hard-coded hex or px spacing, zero Bootstrap/Tailwind classes.
- **Tokens to use** (from app.css): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--btn-radius`, `--card-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--transition-smooth`.

---

## 3. Contracts & Data Flow

### Notifications
- Add `NotificationTemplates.SetupStallReminder = "SetupStallReminder"` rendered with subject, plain text, HTML-encoded body, and SMS fallback directing the venue owner to their login-gated `/admin/setup` URL.

### Shared DTOs & Interfaces (SetupOnboardingMetricsModels.cs)
- `OnboardingHealthStatuses`: `Live`, `Active`, `Stalled`, `Abandoned`.
- `OnboardingActiveTimeCalculator`:
  - `CalculateActiveMinutes(IReadOnlyList<DateTimeOffset> activityTimestampsUtc, int idleGapExclusionMinutes)` — pure deterministic calculation excluding gaps strictly greater than `idleGapExclusionMinutes`.
  - `CalculateIncrementalDeltaMinutes(DateTimeOffset previousActivityUtc, DateTimeOffset currentActivityUtc, int idleGapExclusionMinutes, out bool startedNewWindow)` — incremental calculation for live activity pings.
- `IOnboardingMetricsService`:
  - `RecordOwnerStepActivityAsync(RecordOwnerActivityRequest request, CancellationToken cancellationToken = default)`
  - `GetActiveAdminTimerAsync(CancellationToken cancellationToken = default)`
  - `StartAdminTimerAsync(StartAdminTimerRequest request, CancellationToken cancellationToken = default)`
  - `StopAdminTimerAsync(Guid entryId, StopAdminTimerRequest? request = null, CancellationToken cancellationToken = default)`
  - `LogAdminTimeAsync(LogAdminTimeRequest request, CancellationToken cancellationToken = default)`
  - `RecordReviewQueueTimeAsync(RecordReviewQueueTimeRequest request, CancellationToken cancellationToken = default)`
  - `GetDashboardAsync(CancellationToken cancellationToken = default)`
  - `GetVenueMetricsAsync(Guid tenantId, CancellationToken cancellationToken = default)`
  - `ExportMetricsCsvAsync(CancellationToken cancellationToken = default)`
- `ISupportTouchService`:
  - `LogSupportTouchAsync(LogSupportTouchRequest request, CancellationToken cancellationToken = default)`
  - `GetVenueSupportTouchesAsync(Guid tenantId, CancellationToken cancellationToken = default)`
  - `MarkResolvedAsync(Guid supportTouchId, bool isResolved, CancellationToken cancellationToken = default)`
- `ISetupStallReminderService`:
  - `GetCurrentVenueReminderPreferenceAsync(CancellationToken cancellationToken = default)`
  - `UpdateCurrentVenueReminderPreferenceAsync(UpdateReminderPreferenceRequest request, CancellationToken cancellationToken = default)`
  - `RunDueRemindersSweepAsync(CancellationToken cancellationToken = default)` *(Administrator-guarded manual trigger)*
  - `ProcessDueRemindersForAllTenantsAsync(CancellationToken cancellationToken = default)` *(background service entry point)*

### Security & Guardrails
- Timing reports, CSV export, admin timer/manual/review-queue logging, support-touch mutations, and manual stall-reminder sweeps strictly require `ICurrentUserService.IsAdministrator` (`403 Forbidden` for owners, managers, and customers).
- Owner activity pings store timing metadata only (`StepKey`, timestamps, active minutes) and never store keystrokes, form contents, or customer PII.
- Paid Done-For-You minutes (`IsDoneForYou = true`) are strictly separated from self-serve platform minutes and never count against `TargetPlatformMinutesPerVenue` (120 minutes).
- CSV export neutralizes leading `=`, `+`, `-`, `@`, tab, and carriage return characters to prevent spreadsheet formula injection.
- Stall reminders strictly stop after all configured thresholds (`StallReminderDays`, default 3d & 10d), immediately honor `RemindersOptedOut`, and link only to the `[Authorize]`-protected `/admin/setup` route.

---

## 4. Behavior (Gherkin Acceptance Criteria)

```gherkin
Feature: Onboarding-Time Instrumentation, Support-Touch Hook, Reporting & Stall Reminders

  Scenario: Owner active minutes exclude idle gaps longer than 15 minutes while tracking wall-clock separately
    Given a sequence of owner setup activity timestamps with a 10-minute active span, a 45-minute idle gap, and a 5-minute active span
    When active minutes are calculated with IdleGapExclusionMinutes equal to 15
    Then the idle gap is excluded and total active minutes equal 15
    And recording live owner step pings persists metadata-only OnboardingTimeEntry records and updates LastActivityAtUtc

  Scenario: Platform Admin tracks self-serve time, review-queue time, paid DFY time, and support touches separately
    Given an authenticated Platform Administrator and a non-administrator Venue Owner
    When the Venue Owner attempts to access onboarding metrics, log admin time, or log a support touch
    Then the services return 403 Forbidden
    When the Platform Administrator starts and stops a self-serve timer, logs review-queue time, logs a paid Done-For-You entry, and logs a support touch
    Then per-venue and cross-venue metrics compare self-serve platform minutes plus support-touch minutes against the 120-minute target
    And paid Done-For-You minutes are reported strictly separately and excluded from the self-serve target calculation
    And the CSV export neutralizes spreadsheet formula-injection characters

  Scenario: Stall reminder sweep sends 3-day and 10-day reminders, stops after 2, honors opt-out, and classifies 14+ day venues as Abandoned
    Given unpublished venues at 4 days inactive, 11 days inactive with 1 prior reminder, 15 days inactive with 2 prior reminders, and 5 days inactive with RemindersOptedOut true
    When the stall reminder sweep runs
    Then the 4-day venue receives reminder #1 and the 11-day venue receives reminder #2 with login-gated links to /admin/setup
    And the 15-day venue with 2 prior reminders receives no additional reminder and is classified as Abandoned in metrics reporting
    And the opted-out venue receives no reminder
    When a venue owner updates reminder preferences to opt out
    Then RemindersOptedOut becomes true and a SetupAuditEntry is recorded

  Scenario: SuperAdmin Onboarding Metrics dashboard and Venue Setup reminder opt-out render cleanly
    Given bUnit hosts for SuperAdminOnboardingMetrics and VenueAdminSetup
    When rendered with dashboard metrics, an active admin timer, support touches, and reminder preferences
    Then SuperAdminOnboardingMetrics displays KPI targets, active timer stop controls, manual time and support-touch forms, venue health badges, and CSV export link
    And VenueAdminSetup displays the setup stall reminder opt-out toggle without breaking existing checklist rendering
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice 117 technical spec finalized (`Status: Ready`)
- [x] **Stage 3 (Red)**: Generate and align SQLite + bUnit failing tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement notifications, services, background job, endpoints, DI registration, and Shared UI components
- [x] **Stage 5 (Verify)**: `dotnet build -warnaserror`, full `dotnet test`, and `verify-slice.ps1 -CssChecksOnly` all green
- [x] **Stage 6 Pass-1**: Local multi-family diff reviews (`Review`, `Review2`, `Review3` at `num_ctx: 16384`)
- [x] **Stage 6 Pass-2**: Risk-High architectural and security audit on `git diff --staged`
- [x] **Commit & Index**: Mark `Status: Done`, log ledger, commit, and refresh repo map & semantic index
