# Slice 115: Go-Live Review Gate (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `ISetupGoLiveService` and `IPlatformGoLiveReviewService`, owner-only go-live submission, platform-admin approval and change-request workflow, configurable gate enforcement, site publication + tenant cache eviction, notification templates, and immutable `GoLiveReview` decision snapshots)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High / Gemini High fallback) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High / Gemini High fallback) -> Stage 5 (`verify-slice.ps1` build, tests, CSS checks) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + `llama3.1:8b` -> Claude Opus 5.5 High / Gemini High Pass-2 audit)

---

## 1. Scope & Target Files

### In Scope
- Pre-go-live review overview service (`ISetupGoLiveService`) for venue teams aggregating:
  - Required launch blockers from the canonical setup checklist (plus optional policy blockers if deferred contracts, pending vendors, or missing translations are configured to block).
  - Explicit non-blocking warnings summary: deferred contract notice, pending vendor onboarding count, translation-needed and placeholder copy counts across enabled languages (reusing the setup languages service), sample/unconfirmed photos or packages, remaining skipped/incomplete recommended steps, and Stripe test/stub mode warning.
  - Full preview links for every enabled venue language (`/?preview=true`, `/{prefix}/?preview=true`) with desktop and mobile viewport preview switching in the UI.
  - Effective go-live gate mode (`ReviewRequired`, `FirstGoLiveOnly`, `AutoApprove`) and immutable `GoLiveReview` submission/decision history.
- Owner-only go-live submission (`RequestGoLiveAsync`):
  - Enforces required step readiness (`400` if blocked), prevents duplicate pending submissions (`409`), and enforces owner-only commitment (`403` for Manager/ReadOnly unless staff-commit policy is enabled).
  - Under `AutoApprove` (or `FirstGoLiveOnly` for an already-previously-published venue): immediately publishes any pending draft, sets the venue live (`IsSitePublished = true`, `SitePublishedAtUtc`, `VenueSetupProgress.State = Live`, `GoLiveAtUtc`, `GateModeApplied`), evicts tenant resolution caches, records an immutable `GoLiveReview` snapshot (`Approved`) and `SetupAuditEntry`, and dispatches the approval notification.
  - Under `ReviewRequired` or first-time `FirstGoLiveOnly`: persists an immutable `GoLiveReview` snapshot (`Pending`), transitions `VenueSetupProgress.State` to `AwaitingReview`, logs a `SetupAuditEntry`, and dispatches `SetupGoLiveRequested` to Platform Admin(s).
- Platform Admin (`/superadmin/go-live`) review queue & decision service (`IPlatformGoLiveReviewService`, strictly `AppRoles.Administrator`):
  - Lists pending go-live submissions (FIFO) with venue preview links, warnings snapshots, and recent decided history.
  - `ApproveReviewAsync`: validates pending state (`409` if already decided), applies any pending draft snapshot, marks the venue live (`IsSitePublished = true`, `SitePublishedAtUtc`, `VenueSetupProgress.State = Live`, `GoLiveAtUtc`), evicts tenant caches, records `Approved` on `GoLiveReview` and `SetupAuditEntry`, and dispatches `SetupGoLiveApproved` to the venue owner.
  - `RequestChangesAsync`: requires non-empty feedback notes (`400` if blank), marks `GoLiveReview` as `ChangesRequested`, sets `VenueSetupProgress.State = ChangesRequested` while keeping the venue unpublished, logs `SetupAuditEntry`, and dispatches `SetupGoLiveChangesRequested` to the venue owner.
  - `UpdateTenantGateModeOverrideAsync`: allows Platform Admin to configure per-venue gate mode overrides (`ReviewRequired`, `FirstGoLiveOnly`, `AutoApprove`, or `null` for platform default), logged via `SetupAuditEntry` with tenant cache eviction.
- Shared UI pages:
  - Venue Owner / Staff guided Go-Live page at `/admin/setup/go-live` with desktop/mobile preview frame toggle, language preview switcher, blockers list, explicit warnings summary, owner-only submission controls, reviewer feedback callout on `ChangesRequested`, and decision history log.
  - Platform Admin Go-Live Review Queue page at `/superadmin/go-live` linked from `/superadmin` dashboard.
  - Update setup checklist catalog route for `review-go-live` to `/admin/setup/go-live`.
- Notification templates for `SetupGoLiveRequested`, `SetupGoLiveApproved`, and `SetupGoLiveChangesRequested`.

### Out of Scope
- Done-For-You queue and audited admin assist mode (Slice 116).
- Onboarding time tracking, automatic review-queue timer instrumentation, support-touch logging, CSV reporting, and stall reminders (Slice 117).
- Adding new database tables or columns (all go-live entities and `Tenant.GoLiveGateModeOverride` already exist from Slice 106).

### Target Files
> Only these files may be created or modified in this slice.
- `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupGoLiveModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupGoLive.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupGoLive.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminGoLiveQueue.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminGoLiveQueue.razor.css`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
- `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupGoLivePublishingHelper.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupGoLiveService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/PlatformGoLiveReviewService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupGoLiveEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `tests/ZeroCoolVenue.Tests/Setup/Slice115SetupGoLiveTests.cs`

---

## 2. Reference, Routes & Design Tokens

- **Route(s)**: `/admin/setup/go-live`, `/superadmin/go-live`
- **Reference Website Note**: Internal admin setup and platform review routes with no public Oasis reference counterpart. Verified via deterministic CSS checks (`ZC1001`–`ZC1005`), bUnit component tests, and SQLite/service integration tests.
- **Tokens to use** (defined in shared stylesheet): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--btn-radius`, `--card-radius`, `--container-max`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **CSS Guardrails**: Pure CSS Grid & Flexbox, mobile-first with `min-height: 2.75rem` touch targets, zero inline styles, zero hard-coded hex colors or px spacing, zero Bootstrap/Tailwind classes.

---

## 3. Contracts & Security Invariants

### Shared Contracts
- `SetupGoLiveWarningCategories`: `Contract`, `Vendors`, `Translations`, `Placeholders`, `RecommendedSteps`, `PaymentsMode`
- `SetupGoLivePreviewLinkDto(string CultureCode, string LanguageName, string UrlPrefix, string PreviewPath, bool IsDefault, bool IsRtl)`
- `SetupGoLiveBlockerDto(string StepKey, string Title, string Reason, string RouteHref)`
- `SetupGoLiveWarningDto(string Category, string Severity, string Title, string Detail, string? RouteHref)`
- `SetupGoLiveReviewHistoryItemDto(Guid Id, Guid TenantId, string Decision, string GateModeApplied, Guid? RequestedByUserId, DateTimeOffset RequestedAtUtc, Guid? DecidedByUserId, DateTimeOffset? DecidedAtUtc, string? Note, int ProgressPercentAtSubmission, int WarningCountAtSubmission)`
- `SetupGoLiveOverviewDto(...)`
- `RequestGoLiveRequest(string? SubmissionNote = null)`
- `RequestGoLiveResponse(bool WentLiveImmediately, string SetupState, string EffectiveGateMode, SetupGoLiveReviewHistoryItemDto Review, SetupGoLiveOverviewDto Overview)`
- `PlatformGoLiveQueueItemDto(...)`
- `PlatformGoLiveQueueResponse(string PlatformDefaultGateMode, int PendingCount, int ChangesRequestedCount, int ApprovedCount, IReadOnlyList<PlatformGoLiveQueueItemDto> PendingReviews, IReadOnlyList<PlatformGoLiveQueueItemDto> RecentDecisions)`
- `DecideGoLiveReviewRequest(string? Note = null)`
- `UpdateVenueGoLiveGateModeRequest(string? GateModeOverride)`
- `ISetupGoLiveService`:
  - `GetOverviewAsync(CancellationToken)`
  - `RequestGoLiveAsync(RequestGoLiveRequest? request = null, CancellationToken)`
- `IPlatformGoLiveReviewService`:
  - `GetReviewQueueAsync(CancellationToken)`
  - `ApproveReviewAsync(Guid reviewId, DecideGoLiveReviewRequest? request = null, CancellationToken)`
  - `RequestChangesAsync(Guid reviewId, DecideGoLiveReviewRequest request, CancellationToken)`
  - `UpdateTenantGateModeOverrideAsync(Guid tenantId, UpdateVenueGoLiveGateModeRequest request, CancellationToken)`

### API Endpoints
- `GET /api/admin/setup/go-live` (`RequireVenueReadOnly`) -> returns `SetupGoLiveOverviewDto`
- `POST /api/admin/setup/go-live/request` (`RequireVenueAdmin` + owner-only service guard) -> submits or auto-approves go-live
- `GET /api/superadmin/go-live/queue` (`RequireAdministrator`) -> returns `PlatformGoLiveQueueResponse`
- `POST /api/superadmin/go-live/reviews/{reviewId:guid}/approve` (`RequireAdministrator`) -> approves pending review & publishes venue
- `POST /api/superadmin/go-live/reviews/{reviewId:guid}/request-changes` (`RequireAdministrator`) -> rejects with required feedback notes
- `PUT /api/superadmin/go-live/tenants/{tenantId:guid}/gate-mode` (`RequireAdministrator`) -> updates per-venue gate mode override

---

## 4. Behavior (Gherkin Scenarios)

```gherkin
Feature: Go-Live Review Gate

  Scenario: Pre-go-live overview builds desktop/mobile/language preview links and explicit non-blocking warnings
    Given a venue with all required steps complete, a deferred contract, 1 pending vendor, and 2 translation-needed items in es-MX
    When the Owner loads the go-live overview
    Then CanRequestGoLive is true and Blockers is empty
    And Warnings explicitly report the deferred contract, pending vendor count, and translation-needed count
    And PreviewLinks include both en-US (/?preview=true) and es-MX (/es/?preview=true)

  Scenario: Owner requesting go-live under FirstGoLiveOnly queues a Pending snapshot review and notifies Platform Admin
    Given an unpublished venue ready for launch under FirstGoLiveOnly gate mode
    When the Owner submits a go-live request with an optional note
    Then a Pending GoLiveReview row is persisted with the checklist and warnings snapshot JSON
    And VenueSetupProgress transitions to AwaitingReview while Tenant.IsSitePublished remains false
    And a SetupAuditEntry and SetupGoLiveRequested notification are recorded
    And submitting a second duplicate request while Pending fails with 409 Conflict

  Scenario: Platform Admin approving a review publishes the venue, evicts tenant caches, logs immutable decision, and notifies Owner
    Given a Pending GoLiveReview in the /superadmin review queue
    When a Platform Administrator approves the review with an approval note
    Then the GoLiveReview records Approved, DecidedByUserId, DecidedAtUtc, and Note
    And Tenant.IsSitePublished becomes true with SitePublishedAtUtc set and VenueSetupProgress becomes Live
    And tenant slug and domain caches are evicted and SetupGoLiveApproved is dispatched to the Owner
    And attempting to re-decide the same review fails with 409 Conflict

  Scenario: Platform Admin requesting changes requires clear notes and keeps the venue unpublished for resubmission
    Given a Pending GoLiveReview in the /superadmin review queue
    When a Platform Administrator attempts to request changes with blank notes
    Then the service rejects the request with 400 Bad Request
    When the Platform Administrator requests changes with clear feedback notes
    Then the GoLiveReview records ChangesRequested with the notes, VenueSetupProgress becomes ChangesRequested, and Tenant.IsSitePublished stays false
    And SetupGoLiveChangesRequested is dispatched to the Owner
    And the Owner can later resubmit, creating a second GoLiveReview row while preserving the prior decision record

  Scenario: AutoApprove gate mode immediately publishes the venue with an immutable Approved review snapshot
    Given an unpublished venue ready for launch whose per-venue gate override is set to AutoApprove by Platform Admin
    When the Owner requests go-live
    Then WentLiveImmediately is true, Tenant.IsSitePublished becomes true, and VenueSetupProgress becomes Live
    And an immutable Approved GoLiveReview row with GateModeApplied AutoApprove is persisted

  Scenario: Authorization and readiness guards block Managers, ReadOnly staff, non-administrators, and incomplete venues
    Given a venue missing required steps and another ready venue accessed by a Manager and ReadOnly user
    When the Owner requests go-live on the incomplete venue
    Then the request fails with 400 Bad Request
    When a Manager or ReadOnly user attempts to request go-live on the ready venue
    Then the request fails with 403 Forbidden
    When a non-administrator calls PlatformGoLiveReviewService methods
    Then each call fails with 403 Forbidden

  Scenario: Guided Go-Live UI and SuperAdmin Review Queue UI render preview controls, warnings, owner guards, and decision actions
    Given VenueAdminSetupGoLive rendered in bUnit for an Owner and a Manager
    Then the Owner sees desktop/mobile preview controls, language preview links, explicit warnings, reviewer feedback on ChangesRequested, and the Request Go-Live button
    And the Manager sees the owner-only notice and no Request Go-Live button
    Given SuperAdminGoLiveQueue rendered in bUnit for a Platform Administrator
    Then pending venues, warnings snapshots, gate mode selector, Approve, and Request Changes controls render clearly
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice 115 mini-spec finalized with contracts, security invariants, and Gherkin scenarios
- [x] **Stage 3 (Red)**: Failing xUnit/bUnit tests generated (`qwen2.5-coder:7b`, `num_ctx: 8192`) covering all 7 Gherkin scenarios
- [x] **Stage 4 (Green)**: Implemented target files adhering to C# and Blazor UI standards (`app.css` tokens, pure CSS Grid/Flexbox)
- [x] **Stage 5 (Verify)**: `dotnet build -warnaserror`, full `dotnet test`, and `verify-slice.ps1 -CssChecksOnly` all green
- [x] **Stage 6 Pass-1**: Local multi-family diff review (`Review`, `Review2`, `Review3`) green
- [x] **Stage 6 Pass-2**: Architectural & security audit on `git diff --staged` (gate bypass prevention, owner-only request, administrator-only review/override, cache eviction, snapshot immutability)
- [x] **Post-Commit**: Update `.ai/slices/slice-115.md` to `Status: Done`, log ledger rows, commit, and refresh `.ai/repo-map.md`
