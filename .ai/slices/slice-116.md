# Slice 116: Done-For-You Flag & Audited Admin Assist Mode (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(new `I*Service` contracts, owner-only enforcement, Platform Administrator audited assist mode, cross-tenant queue isolation, setup audit trail)*
- **Owner / Stage**: Stage 2 -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1` build, tests, CSS checks) -> Stage 6 (Pass-1 local `16384` -> Pass-2 security/architecture audit)

---

## 1. Scope & Target Files

### In Scope
- Venue-scoped Done-For-You (DFY) request lifecycle (`ISetupDoneForYouService`):
  - Owner-only request submission for `WholeSetup` or `SpecificSteps` (validated checklist step keys), contact preference (`Call`, `Text`, `Email`, `InPerson`), contact value, and optional request notes.
  - Zero in-product checkout; display indicative price only when `SelfServeSetupPolicyOptions.DoneForYouDisplayPriceCents` is configured; honor `DoneForYouEnabled`.
  - Automatically sets `VenueSetupProgress.HasActiveDoneForYou = true`, records a `SetupAuditEntry`, and notifies Platform Administrators via `NotificationTemplates.SetupDoneForYouRequested`.
  - Owner-only withdrawal for `Requested` or `Quoted` requests (transitions to `Declined`, recalculates `HasActiveDoneForYou`, writes `SetupAuditEntry`).
  - **Owner is never locked out**: active DFY requests never block venue owners or managers from editing setup steps or requesting go-live.
  - Venue-scoped recent Setup Audit Log visibility so owners can distinguish `Admin Assist` actions from `Owner`/`Manager` actions.
- Platform Administrator Done-For-You Queue (`IPlatformDoneForYouService`) at `/superadmin/done-for-you`:
  - Strictly `AppRoles.Administrator`-guarded queue of active and completed/declined DFY requests across venues.
  - Update DFY lifecycle status (`Requested` -> `Quoted` -> `AcceptedPaid` -> `InProgress` -> `Done` / `Declined`), optional `QuoteAmountCents`, `QuoteNote`, and `PlatformNotes`, synchronizing `VenueSetupProgress.HasActiveDoneForYou` and recording `SetupAuditEntry`.
- Explicit Audited Admin Assist Mode (`IAdminAssistService`):
  - Strictly `AppRoles.Administrator`-guarded `StartAssistSessionAsync` and `EndAssistSessionAsync` backed by `SetupAuditEntry` (`AdminAssistStarted` / `AdminAssistEnded` with `IsAdminAssist = true`, real admin `ActorUserId`, `ActorRole = Administrator`, optional reason and `DoneForYouRequestId`) — never silent impersonation.
  - Unmistakable **Audited Admin Assist Mode Banner** in Venue Admin navigation showing active admin actor name, venue name, session start time, and an "Exit Assist Mode" action (plus an explicit "Start Audited Assist Mode" prompt if a Platform Admin visits `/admin/*` without an active session).
- Shared UI pages & navigation links:
  - `/admin/setup/done-for-you` linked from `/admin/setup` (preserving `?venue=<slug>`).
  - `/superadmin/done-for-you` linked from `/superadmin`.
- Minimal API endpoints under `/api/admin/setup/done-for-you`, `/api/admin/assist/status`, `/api/superadmin/done-for-you`, and `/api/superadmin/admin-assist`.

### Out of Scope
- In-product DFY Stripe checkout or invoicing (explicitly excluded by Stage 1 policy).
- Onboarding-time instrumentation timers, support-touch logging, CSV reporting, and stall reminders (deferred to Slice 117).
- Schema/DDL changes (all required tables `done_for_you_requests`, `setup_audit_entries`, and `venue_setup_progress.has_active_done_for_you` already exist from Slice 106).

### Target Files
> Only list exact relative paths for this slice in backticks.
- `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
- `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupDoneForYouModels.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupDoneForYouService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/PlatformDoneForYouService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/AdminAssistService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupDoneForYouEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetup.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupDoneForYou.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupDoneForYou.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDoneForYouQueue.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDoneForYouQueue.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`
- `tests/ZeroCoolVenue.Tests/Setup/Slice116DoneForYouAndAdminAssistTests.cs`

---

## 2. UI Reference & Design Tokens

- **Route(s)**: `/admin/setup/done-for-you`, `/superadmin/done-for-you`, `/admin/setup`, `/superadmin`
- **Reference Counterpart**: None (new onboarding & platform admin routes; verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit).
- **Layout**: Pure CSS Grid & Flexbox, mobile-first (`min-height: 2.75rem` touch targets), `.razor.css` isolation, zero inline styles, zero hard-coded hex or px spacing, zero Bootstrap/Tailwind classes.
- **Tokens to use** (from app.css): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--btn-radius`, `--card-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--transition-smooth`.

---

## 3. Contracts & Data Flow

### Notifications
- Add `NotificationTemplates.SetupDoneForYouRequested = "SetupDoneForYouRequested"` with rendered subject, plain text, HTML-encoded body, and SMS fallback.

### Shared DTOs & Interfaces (SetupDoneForYouModels.cs)
- `AdminAssistAuditActions`: `Started = "AdminAssistStarted"`, `Ended = "AdminAssistEnded"`.
- `DoneForYouRequestDto`: `Id`, `TenantId`, `Scope`, `StepKeys`, `ContactPreference`, `ContactValue`, `Status`, `IsActive`, `QuoteAmountCents`, `QuoteNote`, `PlatformNotes`, `RequestedByUserId`, `RequestedAtUtc`, `UpdatedAtUtc`.
- `SetupAuditEntryDto`: `Id`, `ActorUserId`, `ActorRole`, `IsAdminAssist`, `Action`, `TargetType`, `TargetKey`, `Summary`, `CreatedAtUtc`.
- `SetupDoneForYouOverviewDto`: `TenantId`, `VenueName`, `VenueSlug`, `DoneForYouEnabled`, `DisplayPriceCents`, `HasActiveDoneForYou`, `IsOwner`, `CanEdit`, `CanSubmitRequest`, `CannotSubmitReason`, `ActiveRequest`, `RequestHistory`, `AvailableSteps`, `RecentAuditEntries`.
- `CreateDoneForYouRequest(string Scope, IReadOnlyList<string>? StepKeys, string ContactPreference, string ContactValue, string? Notes = null)`.
- `PlatformDoneForYouQueueItemDto`: `Id`, `TenantId`, `VenueName`, `VenueSlug`, `SetupState`, `Scope`, `StepKeys`, `ContactPreference`, `ContactValue`, `Status`, `IsActive`, `QuoteAmountCents`, `QuoteNote`, `PlatformNotes`, `RequestedAtUtc`, `UpdatedAtUtc`, `AdminSetupUrl`, `HasActiveAssistSession`.
- `PlatformDoneForYouQueueResponse`: `DoneForYouEnabled`, `DisplayPriceCents`, `ActiveCount`, `QuotedCount`, `InProgressCount`, `CompletedCount`, `ActiveRequests`, `ClosedRequests`, `ActiveAssistSessions`.
- `UpdateDoneForYouRequest(string Status, int? QuoteAmountCents = null, string? QuoteNote = null, string? PlatformNotes = null)`.
- `AdminAssistSessionDto`: `SessionId`, `TenantId`, `VenueName`, `VenueSlug`, `AdminUserId`, `AdminName`, `AdminEmail`, `Reason`, `DoneForYouRequestId`, `StartedAtUtc`, `AdminSetupUrl`.
- `AdminAssistBannerStateDto`: `IsPlatformAdministrator`, `HasActiveSession`, `ActiveSession`, `CurrentTenantId`, `CurrentVenueName`, `CurrentVenueSlug`.
- `StartAdminAssistRequest(string? Reason = null, Guid? DoneForYouRequestId = null)`.
- `EndAdminAssistRequest(string? SummaryNote = null)`.
- `ISetupDoneForYouService`: `GetOverviewAsync`, `CreateRequestAsync`, `WithdrawRequestAsync`.
- `IPlatformDoneForYouService`: `GetQueueAsync`, `UpdateRequestAsync`.
- `IAdminAssistService`: `GetCurrentVenueAssistStatusAsync`, `StartAssistSessionAsync`, `EndAssistSessionAsync`, `GetActiveAdminSessionsAsync`.

### Security & Guardrails
- `CreateRequestAsync` and `WithdrawRequestAsync` require Venue Owner (unless `StaffCanCommitOwnerActions == true` for managers); Managers and ReadOnly users receive `403 Forbidden`.
- `IPlatformDoneForYouService` and admin-assist start/end/list methods require `ICurrentUserService.IsAdministrator` (`403 Forbidden` for venue owners/staff/customers).
- All venue queries use strict `TenantId` scoping (`IgnoreQueryFilters()` + explicit `TenantId == tenantId`).
- Admin Assist Mode never swaps user identity or impersonates the venue owner; audit records always store the real admin `ActorUserId`, `ActorRole = Administrator`, and `IsAdminAssist = true`.
- `VenueAdminNav` resolves `IAdminAssistService` optionally via `IServiceProvider.GetService(...)` so existing bUnit tests remain unaffected.

---

## 4. Behavior (Gherkin Acceptance Criteria)

```gherkin
Feature: Done-For-You Flag & Audited Admin Assist Mode

  Scenario: Owner submits a Done-For-You request without locking out self-serve setup
    Given an unpublished venue with an authenticated Venue Owner and DoneForYouEnabled true
    When the owner submits a Done-For-You request for SpecificSteps "packages" and "photos-hero" via Call
    Then the request is saved with Status "Requested" and HasActiveDoneForYou becomes true
    And a SetupAuditEntry is recorded and Platform Administrators receive a SetupDoneForYouRequested notification
    And the venue owner can still edit setup steps and is never locked out
    And no price is displayed when DoneForYouDisplayPriceCents is null

  Scenario: Non-owner manager cannot submit or withdraw a Done-For-You request and duplicate active requests are rejected
    Given a venue with an authenticated Manager and a Venue Owner
    When the Manager attempts to submit a Done-For-You request
    Then the service returns 403 Forbidden
    When the Venue Owner submits a second Done-For-You request while one is already active
    Then the service returns 409 Conflict
    When the Venue Owner withdraws a Requested request
    Then the request transitions to Declined and HasActiveDoneForYou becomes false

  Scenario: Platform Admin manages the Done-For-You queue lifecycle and quote metadata
    Given an active Done-For-You request in Requested status
    When a non-administrator attempts to open the Platform Done-For-You queue
    Then the service returns 403 Forbidden
    When a Platform Administrator updates the request through Quoted, AcceptedPaid, InProgress, and Done
    Then the quote amount and platform notes are persisted and SetupAuditEntry rows are recorded
    And HasActiveDoneForYou remains true until the request transitions to Done

  Scenario: Platform Admin explicitly starts and exits Audited Admin Assist Mode without silent impersonation
    Given a Platform Administrator and an active venue tenant
    When the Platform Administrator starts Audited Admin Assist Mode for the venue with a reason
    Then an AdminAssistStarted SetupAuditEntry is recorded with IsAdminAssist true and the admin's real ActorUserId
    And GetCurrentVenueAssistStatusAsync reports HasActiveSession true with the admin actor name and venue name
    When the Platform Administrator exits Audited Admin Assist Mode
    Then an AdminAssistEnded SetupAuditEntry is recorded and HasActiveSession becomes false

  Scenario: Venue Admin Done-For-You page, SuperAdmin Queue page, and Assist Banner render cleanly
    Given bUnit hosts for VenueAdminSetupDoneForYou, SuperAdminDoneForYouQueue, and VenueAdminNav
    When rendered for Owner, Manager, and Platform Administrator in active Assist Mode
    Then VenueAdminSetupDoneForYou hides pricing when unconfigured, enforces owner-only submission, and displays the audit log
    And SuperAdminDoneForYouQueue displays queue items with status update and Start Assist actions
    And VenueAdminNav renders the Audited Admin Assist Mode banner with an Exit Assist Mode button
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice 116 technical spec finalized (`Status: Ready`)
- [x] **Stage 3 (Red)**: Generate and align SQLite + bUnit failing tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement notifications, services, endpoints, DI registration, and Shared UI components
- [x] **Stage 5 (Verify)**: `dotnet build -warnaserror`, full `dotnet test`, and `verify-slice.ps1 -CssChecksOnly` all green
- [x] **Stage 6 Pass-1**: Local multi-family diff reviews (`Review`, `Review2`, `Review3` at `num_ctx: 16384`)
- [x] **Stage 6 Pass-2**: Risk-High architectural and security audit on `git diff --staged`
- [x] **Commit & Index**: Mark `Status: Done`, log ledger, commit, and refresh repo map & semantic index
