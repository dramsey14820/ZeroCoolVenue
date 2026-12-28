# Slice 107: Self-Serve Setup Checklist Engine, Resume Landing, Shared RCL Setup Home & Unpublished Venue Guard (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `ISetupChecklistService`, modifies `ITenantContext`/`ResolvedTenant`, adds `UnpublishedVenueGuardMiddleware`, hardens `PaymentService`/`TourBookingService`/`PipelineService`/`SitePublishingService`)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — *DEGRADED:claude-opus>gemini-high*) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High / chat) -> Stage 5 (`verify-slice.ps1` build + tests + CSS checks `ZC1001`–`ZC1005`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` -> Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Shared Setup Checklist Contracts & Step Catalog** (`SetupChecklistModels.cs`): `SetupResult<T>`, `SetupChecklistSummaryDto`, `SetupStepItemDto`, `SetupResumeInfoDto`, `SkipSetupStepRequest`, `ISetupChecklistService`, and `SetupStepCatalog` (plain-language labels, descriptions, action text, owner-commit flags, and valid current admin route mappings for all 12 steps).
- **Configurable Progress Formula Engine** (`SetupProgressCalculator.cs`): Pure, deterministic calculator reading `SelfServeSetupPolicyOptions` (`EqualWeightRequiredAndRecommended` default):
  - Equal weight across active `Required` + `Recommended` steps whose status is not `NotAvailableYet`.
  - Excludes `Optional` (`photos-logo`) and `NotAvailableYet` steps from the denominator.
  - Counts `Complete` and skipped `Recommended` steps as addressed in the numerator while displaying skipped steps distinctly as `Skipped`.
  - Computes `CanRequestGoLive` (`true` only when every active `Required` step other than `review-go-live` is `Complete`), `RequiredRemainingCount`, `RecommendedRemainingCount`, and `RecommendedNextStepKey`.
- **Live Data-Driven Checklist Service & Endpoints** (`SetupChecklistService.cs`, `SetupChecklistEndpoints.cs`):
  - Evaluates every step dynamically from live database records (`Tenant`, `GalleryMedia`, `EventPackage`, `VenueAddOn`, `ContractTemplate`, `VenueVendor`, `VenueStripeConnection`, `VenueSetupStepState`, `VenueSetupProgress`) on every call — deleting the last real non-sample active package or disconnecting Stripe immediately reverts that step from `Complete`, drops `ProgressPercent`, and re-blocks `CanRequestGoLive`.
  - Syncs `VenueSetupProgress` and `VenueSetupStepState` idempotently while never demoting existing `IsSitePublished == true` / `Live` venues back into `InSetup`.
  - Supports skipping/unskipping `Recommended` steps only (`400 Bad Request` for `Required` or `Optional`), writing a `SetupAuditEntry` (`StepSkipped` / `StepUnskipped`).
  - Exposes `/api/admin/setup/checklist` (`GET`, `RequireVenueReadOnly`), `/api/admin/setup/resume` (`GET`, `RequireVenueReadOnly`), `/api/admin/setup/steps/{stepKey}/skip` (`POST` & `DELETE`, `RequireVenueAdmin`).
- **Unpublished Storefront, Booking & Checkout Guard**:
  - Propagates `IsSitePublished` through `ResolvedTenant`, `TenantResolver`, and `ITenantContext`/`TenantContext` (defaulting to `true` on `ResolvedTenant` for backwards compatibility with existing unit tests).
  - Adds `UnpublishedVenueGuardMiddleware` (registered immediately after `SitePreviewMiddleware` in `Program.cs`): when `IsResolved && !IsPlatformRoot && !IsSitePublished && !sitePreviewContext.IsPreviewActive`, blocks public storefront routes and public booking/checkout/inquiry APIs with `503 Service Unavailable` (`Cache-Control: no-store`, clean "Coming Soon — Venue Setup in Progress" page with owner sign-in link for HTML, `ProblemDetails` for `/api/*`) while keeping admin, auth, preview, static assets, health, and webhook endpoints accessible.
  - Defense-in-depth service guards: `PaymentService.CreateCheckoutSessionAsync`, `TourBookingService.BookTourCoreAsync`/`RegisterAndBookTourAsync`, and `PipelineService.SubmitInquiryAsync` reject requests with `403 Forbidden` when `!tenant.IsSitePublished`.
  - First-time go-live guard on `SitePublishingService.PublishDraftAsync`: when `!tenant.IsSitePublished` and effective gate mode (`tenant.GoLiveGateModeOverride ?? _setupPolicy.DefaultGoLiveGateMode`) is `ReviewRequired` or `FirstGoLiveOnly`, returns `403 Forbidden` directing the owner to the Setup Checklist (`/admin/setup`) instead of allowing direct unreviewed publish. (Already-published venues continue publishing drafts normally.)
- **Shared RCL Setup Checklist Home (`/admin/setup`) & Resume Landing**:
  - `VenueAdminSetup.razor` + `VenueAdminSetup.razor.css`: mobile-first pure CSS Grid/Flexbox page using `app.css` tokens only (`ZC1001`–`ZC1005` clean), accessible at `/admin/setup` (and `?venue={slug}` multi-location context), showing venue setup status pill, progress meter, "Continue Setup" primary CTA, "Preview Site" link (`/?preview=true`), grouped Required / Recommended / Optional step cards with status badges, plain-language guidance, estimated minutes, and Skip/Unskip actions for Recommended steps.
  - `VenueAdminNav.razor`: adds `Setup Checklist` link (`/admin/setup`).
  - `VenueSelfRegistrationService.cs`: returns `AdminUrl = "https://{subdomainHost}/admin/setup"` and seeds an initial `VenueSetupProgress` row (`State = NotStarted`) for newly self-registered venues.
  - `Login.razor`: when a `VenueAdmin` signs in with default landing `/admin` and `ISetupChecklistService.GetResumeInfoAsync` reports `ShouldLandOnSetup == true`, lands on `/admin/setup` (existing live venues continue landing on `/admin`).
  - `VenueAdminDashboard.razor`: shows a non-blocking "Continue Venue Setup" resume banner linking to `/admin/setup` when the active venue is not yet live.

### Out of Scope
- Dedicated guided step forms for Venue Basics, Photos, Starting Design, Packages/Add-Ons, Contract upload, Languages, Stripe Connect OAuth/Account Links, Vendors setup, Go-Live Review queue, Done-For-You queue, and Time Instrumentation (Slices 108–117).
- Changes to public Oasis Grand Hall storefront pages when `IsSitePublished == true` (100% visual parity preserved).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetup.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetup.razor.css`
  - `src/ZeroCoolVenue.Web/Features/Setup/SetupProgressCalculator.cs`
  - `src/ZeroCoolVenue.Web/Features/Setup/SetupChecklistService.cs`
  - `src/ZeroCoolVenue.Web/Features/Setup/SetupChecklistEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/UnpublishedVenueGuardMiddleware.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Setup/Slice107SetupChecklistTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Setup/Slice107SetupChecklistUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/ITenantContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolver.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Web/Features/Tours/TourBookingService.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineService.cs`
  - `src/ZeroCoolVenue.Web/Features/SitePublishing/SitePublishingService.cs`
  - `src/ZeroCoolVenue.Web/Features/Platform/VenueSelfRegistrationService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference & Scope (UI Verification)

- **Route(s)**: `/admin/setup` *(new authenticated VenueAdmin setup route — no Oasis Grand Hall public reference counterpart; verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit integration tests)*
- **Scope blocks**: N/A (admin portal route; Oasis public routes `/` etc. untouched when `IsSitePublished == true`)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (mobile-first CSS Grid/Flexbox responsive layout)
- **Tokens to use** (from `src/ZeroCoolVenue.Shared.UI/wwwroot/css/app.css`):
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`
  - Typography: `--font-heading`, `--font-body`
  - Radii & Spacing: `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
- **CSS Gate Guardrails**: Zero inline `style=""` (`ZC1001`), zero hard-coded hex colors (`ZC1002`), zero hard-coded `px` padding/margin/gap (`ZC1003`), all `var(--...)` defined in `app.css` (`ZC1004`), zero Bootstrap/Tailwind classes (`ZC1005`).

---

## 3. Contracts & Interfaces

### `ZeroCoolVenue.Shared.UI.Features.Setup`
```csharp
public sealed record SetupResult<T>(bool Succeeded, int StatusCode, T? Value, string? ErrorMessage);

public sealed record SetupStepItemDto(
    string StepKey,
    string Title,
    string Description,
    string Classification,
    string Status,
    int EstimatedMinutes,
    int SortOrder,
    string DependencyFeature,
    string? CompletionSource,
    DateTimeOffset? CompletedAtUtc,
    string? BlockedReason,
    string RouteHref,
    string ActionLabel,
    bool CanSkip,
    bool IsOwnerOnlyCommit,
    bool CountsTowardProgress,
    string? SummaryNote);

public sealed record SetupChecklistSummaryDto(
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string State,
    bool IsSitePublished,
    int ProgressPercent,
    int CompletedApplicableCount,
    int TotalApplicableCount,
    int RequiredRemainingCount,
    int RecommendedRemainingCount,
    bool CanRequestGoLive,
    bool IsOwner,
    bool CanEdit,
    bool HasActiveDoneForYou,
    string EffectiveGoLiveGateMode,
    string? RecommendedNextStepKey,
    string? RecommendedNextStepTitle,
    string? RecommendedNextStepRoute,
    DateTimeOffset? LastActivityAtUtc,
    DateTimeOffset? GoLiveAtUtc,
    IReadOnlyList<SetupStepItemDto> Steps);

public sealed record SetupResumeInfoDto(
    bool ShouldLandOnSetup,
    string State,
    int ProgressPercent,
    string? NextStepKey,
    string? NextStepTitle,
    string NextStepRoute);

public sealed record SkipSetupStepRequest(string? Note = null);

public interface ISetupChecklistService
{
    Task<SetupResult<SetupChecklistSummaryDto>> GetChecklistAsync(CancellationToken cancellationToken = default);
    Task<SetupResult<SetupChecklistSummaryDto>> SkipRecommendedStepAsync(string stepKey, SkipSetupStepRequest? request = null, CancellationToken cancellationToken = default);
    Task<SetupResult<SetupChecklistSummaryDto>> UnskipStepAsync(string stepKey, CancellationToken cancellationToken = default);
    Task<SetupResult<SetupResumeInfoDto>> GetResumeInfoAsync(CancellationToken cancellationToken = default);
}
```

### Live Step Auto-Evaluation Rules (`SetupChecklistService`)
| Step Key | Classification | Live Data Condition for `Complete` | Reversion / Partial States |
| :--- | :--- | :--- | :--- |
| `venue-basics` | `Required` | `Name`, `ContactEmail`, `AddressLine`, `CityStateZip`, `TimeZoneId` all non-empty | `InProgress` if partial; `NotStarted` if empty |
| `starting-design` | `Required` | `ManualAttestation` on step state OR non-empty customized `ThemeJson` (`!= "{}"`) OR `IsSitePublished` | `NotStarted` (blank start available; notes presets coming soon) |
| `photos-hero` | `Required` | ≥1 published `GalleryMedia` (`MediaSlot == Hero` or hero image in `HomePageConfigJson`) that is `!IsSample` or `StockConfirmedAtUtc != null` | `InProgress` if only unconfirmed sample; else `NotStarted` |
| `photos-gallery` | `Recommended` | ≥ `RecommendedGalleryPhotoCount` (default 5) published real/confirmed `GalleryMedia` items | `Skipped` if skipped; `InProgress` if 1..N-1; else `NotStarted` |
| `photos-logo` | `Optional` | `LogoUrl` set in `ThemeJson` OR published `GalleryMedia` with `MediaSlot == Logo` | Excluded from progress denominator |
| `packages` | `Required` | ≥1 `EventPackage` with `IsActive && !IsSample && !IsDraft` | Deleting last real active package immediately reverts to `InProgress` (if draft/sample exist) or `NotStarted` |
| `addons` | `Recommended` | ≥1 `VenueAddOn` with `IsActive` | `Skipped` if skipped; else `NotStarted` |
| `contract` | `Recommended` | ≥1 `ContractTemplate` with `IsActive` | `Skipped` if skipped or `ContractDeferred`; else `NotStarted` |
| `vendors` | `Recommended` | ≥1 `VenueVendor` exists OR `ManualAttestation` | `Skipped` if skipped; else `NotStarted` |
| `languages` | `Recommended` | `LocalizationConfigJson` has enabled languages (`!= "{}"`) OR `ManualAttestation` | `Skipped` if skipped; else `NotStarted` |
| `payments` | `Required` | `VenueStripeConnection` with `State == Connected && ChargesEnabled` (or legacy configured provider when `Tenant.IsSitePublished == true`) | Disconnecting immediately reverts to `NotStarted`; `ActionNeeded` -> `Blocked`; `Incomplete` -> `InProgress` |
| `review-go-live` | `Required` | `Tenant.IsSitePublished == true` or `VenueSetupProgress.State == Live` | `InProgress` when `AwaitingReview`/`ChangesRequested`; `Blocked` when other required steps incomplete; `NotStarted` when ready |

---

## 4. Behavior (Gherkin Scenarios)

```gherkin
Feature: Self-Serve Venue Setup Checklist Engine, Home & Unpublished Venue Guard

  Scenario: Progress formula weights Required and Recommended equally while excluding Optional and NotAvailableYet
    Given a venue has 6 Required steps, 5 Recommended steps, and 1 Optional step
    And 1 Recommended step is marked Skipped and 1 step is NotAvailableYet
    When the progress calculator evaluates the checklist
    Then Optional and NotAvailableYet steps are excluded from the denominator
    And Skipped Recommended steps count as addressed while remaining labeled Skipped
    And CanRequestGoLive is false until every Required step except review-go-live is Complete

  Scenario: Live data reversion immediately updates progress and re-blocks go-live
    Given an unpublished venue has completed packages and payments steps
    When its only active non-sample EventPackage is deleted or its VenueStripeConnection is set to Disconnected
    And the setup checklist is requested
    Then the affected step reverts from Complete to NotStarted
    And ProgressPercent drops accordingly and CanRequestGoLive becomes false

  Scenario: Skipping is allowed only for Recommended steps and writes an audit entry
    Given a VenueAdmin (Manager or Owner) is setting up an unpublished venue
    When they skip the Recommended "addons" step
    Then "addons" becomes Skipped and a SetupAuditEntry is recorded
    When they attempt to skip the Required "payments" step
    Then the API rejects the request with 400 Bad Request

  Scenario: Unpublished venue blocks public storefront, bookings, and checkout while allowing authorized preview
    Given a newly registered venue has IsSitePublished equal to false
    When an anonymous visitor requests "/", "/api/tours/book", "/api/pipeline/inquiries", or "/api/payments/checkout"
    Then the public storefront and public booking/checkout endpoints reject access (503/403)
    When the venue Owner accesses "/?preview=true" while authenticated
    Then preview renders normally without exposing the public site to anonymous visitors

  Scenario: First-time direct publish is blocked when go-live review gate is active
    Given an unpublished venue is under the default FirstGoLiveOnly gate mode
    When an admin calls POST /api/admin/site-publishing/publish directly
    Then the service returns 403 Forbidden directing them to complete Setup Checklist review
    And already-live venues (IsSitePublished == true) continue publishing draft updates normally

  Scenario: Setup Checklist Home renders progress, grouped steps, and resume landing cleanly
    Given an authenticated Owner visits /admin/setup for an unpublished venue
    Then VenueAdminSetup renders the progress bar, Continue Setup CTA, Preview Site link, and Required/Recommended/Optional step groups
    And clicking Skip on a Recommended step invokes ISetupChecklistService.SkipRecommendedStepAsync
    And existing live venues are never forced into /admin/setup on login
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice 107 spec finalized (`slice-107.md`, `Type: UI`, `Risk: High`) and approved
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`) in `Slice107SetupChecklistTests.cs` and `Slice107SetupChecklistUiTests.cs`
- [x] **Stage 4 (Green)**: Implement checklist models/engine/endpoints, unpublished venue guards, resume landing, and `VenueAdminSetup.razor` + `.razor.css`
- [x] **Stage 5 (Verify)**: Run `.\.ai\verify-slice.ps1` (`dotnet build -warnaserror`, `dotnet test`, CSS checks `ZC1001`–`ZC1005`) until green
- [x] **Stage 6 (Pass-1 Review)**: Run `.\.ai\run-stage.ps1 -Stage Review` (`qwen3:8b`, `16384`) and `-Stage Review2` (`gemma4:e4b`)
- [x] **Stage 6 (Pass-2 Audit)**: Architectural & security audit on staged diff (tenant isolation, unpublished guard bypass checks, role enforcement, no regression on live venues)
- [ ] **Stage 6 (Commit)**: Mark `slice-107.md` `Done`, commit, and run `.\.ai\update-repo-map.ps1`
