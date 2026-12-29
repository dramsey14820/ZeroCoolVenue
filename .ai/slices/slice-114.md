# Slice 114: Guided Vendors in Setup (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `ISetupVendorsService`, owner-only vendor approval guard, setup audit entries, and checklist step evaluation refinement)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High / Gemini High fallback) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High / Gemini High fallback) -> Stage 5 (`verify-slice.ps1` build, tests, CSS checks) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + `llama3.1:8b` -> Claude Opus 5.5 High / Gemini High Pass-2 audit)

---

## 1. Scope & Target Files

### In Scope
- Guided Vendors setup page inside the Shared RCL that reuses the existing curated vendor management, offering, and compliance services with zero duplication of vendor invites, offerings, or private document storage.
- Per-vendor status summary showing approval status, latest invite state/expiry, active vs total offerings count, and compliance document readiness (verified, pending review, issues, or not uploaded).
- Inviting a preferred vendor directly from the setup checklist (delegating to the existing expiring single-use invite flow and logging a setup audit entry).
- Completing the recommended vendors setup step automatically as soon as at least one non-removed vendor is invited or connected—even while vendors are still pending invite acceptance or onboarding (never blocking go-live).
- Explicit "no outside vendors" attestation (and clear-attestation) flow when a venue does not list outside vendors, persisted on the venue setup step state and audited.
- Owner-only approval action for approving a vendor directly from setup (respecting the configurable staff-can-commit policy option), returning 403 Forbidden for non-owner staff, while allowing Managers to invite/attest and ReadOnly staff to view status read-only.
- Updating the setup checklist catalog route for vendors to the guided setup vendors page and excluding removed vendors from automatic step completion.

### Out of Scope
- Replacing or modifying the existing full vendor directory, marketplace discovery, offerings editor, compliance verification, or settlement pages.
- Creating new database tables or columns (all vendor and setup state entities already exist).
- Building the Go-Live review queue (Slice 115), Done-For-You queue (Slice 116), or onboarding time reporting (Slice 117).

### Target Files
> Only these files may be created or modified in this slice.
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupVendorsModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupVendors.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupVendors.razor.css`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupChecklistService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupVendorsService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupVendorsEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `tests/ZeroCoolVenue.Tests/Setup/Slice114SetupVendorsTests.cs`

---

## 2. Reference, Routes & Design Tokens

- **Route(s)**: `/admin/setup/vendors`
- **Reference Website Note**: Internal admin setup route with no public Oasis reference counterpart. Verified via deterministic CSS checks (`ZC1001`–`ZC1005`), bUnit component tests, and SQLite/service integration tests.
- **Tokens to use** (defined in shared stylesheet): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--btn-radius`, `--card-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--transition-smooth`
- **CSS Guardrails**: Pure CSS Grid & Flexbox, mobile-first with `min-height: 2.75rem` touch targets, zero inline styles, zero hard-coded hex colors or px spacing, zero Bootstrap/Tailwind classes.

---

## 3. Contracts & Security Invariants

### Shared Contracts (SetupVendorsModels)
- `SetupVendorComplianceSummaryDto(int TotalDocuments, int VerifiedDocuments, int PendingVerificationDocuments, int IssueDocuments, string SummaryStatus, string SummaryLabel)`
- `SetupVendorStatusItemDto(Guid VenueVendorId, string BusinessName, string DisplayName, string PrimaryCategory, string ContactName, string Email, string ApprovalStatus, bool IsVisibleOnStorefront, string? LatestInviteStatus, DateTimeOffset? InviteExpiresAtUtc, int TotalOfferingsCount, int ActiveOfferingsCount, SetupVendorComplianceSummaryDto Compliance, string SetupReadinessLabel, bool IsPendingOnboarding)`
- `SetupVendorsOverviewDto(Guid TenantId, string VenueName, string VenueSlug, bool IsOwner, bool CanEdit, bool CanApproveVendors, bool AllowPendingVendorsAtGoLive, bool AttestedNoOutsideVendors, DateTimeOffset? AttestedAtUtc, string? AttestationNote, bool IsStepComplete, string StepCompletionNote, int TotalVendorCount, int ApprovedVendorCount, int PendingVendorCount, int TotalOfferingsCount, int VerifiedDocumentsCount, IReadOnlyList<SetupVendorStatusItemDto> Vendors)`
- `AttestNoOutsideVendorsRequest(string? Note = null)`
- `SetupInviteVendorResultDto(InviteVendorResponse Invite, SetupVendorsOverviewDto Overview)`
- `ISetupVendorsService`:
  - `GetOverviewAsync(CancellationToken)`
  - `InviteVendorFromSetupAsync(InviteVendorRequest request, CancellationToken)`
  - `ApproveVendorFromSetupAsync(Guid venueVendorId, bool visibleOnStorefront = true, CancellationToken)`
  - `AttestNoOutsideVendorsAsync(AttestNoOutsideVendorsRequest? request = null, CancellationToken)`
  - `ClearNoOutsideVendorsAttestationAsync(CancellationToken)`

### API Endpoints
- `GET /api/admin/setup/vendors` (venue read-only+) -> returns `SetupVendorsOverviewDto`
- `POST /api/admin/setup/vendors/invite` (venue admin+) -> delegates to vendor invite service, clears any no-vendors attestation, logs audit entry
- `POST /api/admin/setup/vendors/{venueVendorId:guid}/approve` (venue admin route + owner-only service guard) -> approves vendor and logs audit entry
- `POST /api/admin/setup/vendors/attest-none` (venue admin+) -> records manual attestation that venue uses no outside vendors
- `DELETE /api/admin/setup/vendors/attest-none` (venue admin+) -> clears manual attestation

---

## 4. Behavior (Gherkin Scenarios)

```gherkin
Feature: Guided Vendors Step in Venue Setup

  Scenario: Overview aggregates per-vendor status, offerings counts, and compliance readiness from existing vendor services
    Given a venue with an Approved caterer (2 offerings, 1 verified COI) and an Invited photographer (0 offerings, 0 documents)
    When a venue team member requests the setup vendors overview
    Then the overview returns both vendors with accurate approval status, offerings counts, and compliance summaries
    And TotalVendorCount is 2, ApprovedVendorCount is 1, PendingVendorCount is 1, and IsStepComplete is true

  Scenario: Inviting a vendor from setup delegates to existing invite flow, audits, and completes checklist even while pending
    Given a new venue with no vendors and the vendors setup step NotStarted
    When the Owner invites a catering vendor from the guided setup step
    Then the existing vendor management invite service is invoked and returns the expiring invite URL
    And a SetupAuditEntry records VendorInvitedFromSetup
    And the setup checklist marks the vendors step Complete even though the vendor is still Invited

  Scenario: Venue with no outside vendors can attest none and clear attestation cleanly
    Given a venue with no active vendors
    When the Owner or Manager attests that the venue does not use outside vendors with a note
    Then the vendors step records ManualAttestation Complete, logs NoOutsideVendorsAttested, and the checklist marks vendors Complete
    When the attestation is cleared with still no vendors
    Then the vendors step reverts to NotStarted and logs NoOutsideVendorsCleared

  Scenario: Attesting no outside vendors is rejected when active vendors exist
    Given a venue that already has an invited or approved vendor
    When an Owner attempts to attest no outside vendors
    Then the service rejects the request with 400 Bad Request

  Scenario: Non-owner staff cannot approve vendors from setup and ReadOnly staff cannot mutate
    Given a venue with a pending vendor, a Manager, and a ReadOnly team member
    When the Manager attempts to approve the vendor from setup
    Then the service rejects the request with 403 Forbidden and never calls SetVendorApprovalStatusAsync
    When the ReadOnly member attempts to invite a vendor or attest no outside vendors
    Then the service rejects each request with 403 Forbidden

  Scenario: Guided Setup Vendors UI renders vendor status summaries, invite form, attest-none toggle, and owner-only approval controls
    Given the VenueAdminSetupVendors Blazor component rendered in bUnit
    When an Owner views a venue with one PendingSetup vendor and one Approved vendor
    Then the UI displays the pending-vendors-do-not-block notice, summary metrics, per-vendor offerings and compliance badges, the invite form, and the Approve button for the pending vendor
    When a Manager views the same venue
    Then the UI shows the owner-only approval notice and omits the Approve button while keeping the invite form available
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice 114 mini-spec finalized with contracts, security invariants, and Gherkin scenarios
- [x] **Stage 3 (Red)**: Failing xUnit/bUnit tests generated (`qwen2.5-coder:7b`, `num_ctx: 8192`) covering all 6 Gherkin scenarios
- [x] **Stage 4 (Green)**: Implemented target files reusing existing vendor services and adhering to C# and Blazor UI standards (`app.css` tokens, pure CSS Grid/Flexbox)
- [x] **Stage 5 (Verify)**: `dotnet build -warnaserror`, full `dotnet test`, and `verify-slice.ps1 -CssChecksOnly` all green
- [x] **Stage 6 Pass-1**: Local multi-family diff review (`Review`, `Review2`, `Review3`) green
- [x] **Stage 6 Pass-2**: Architectural & security audit on `git diff --staged` (zero vendor duplication, owner-only approval enforcement, tenant isolation, audit logging)
- [x] **Post-Commit**: Update `.ai/slices/slice-114.md` to `Status: Done`, log ledger rows, commit, and refresh `.ai/repo-map.md`
