# Slice 60: SuperAdmin Domain Verification & Custom Domain Management UI

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(consumes existing `IDomainVerificationService` and `IPlatformAdminService` contracts from Slices 04 & 59; zero backend, DB, auth, endpoint, or host changes)*
- **Track**: Standard UI pipeline — `/superadmin/tenants/{TenantId}` has **no reference site**, so run `verify-slice.ps1 -SlicePath .ai\slices\slice-60.md -SkipVisual` (build `-warnaserror`, tests, CSS checks ZC1001–ZC1005), then `.ai\ui\verify-ui.ps1 -SkipBuild` to confirm zero regressions on locked Oasis reference routes. Logic retry cap (2) applies.
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`, bUnit) -> Stage 4 Green (Claude Sonnet 5.5 High / chat) -> Stage 5 (`verify-slice.ps1 -SkipVisual` + locked-route regression, max 2 + Expert Fix) -> Stage 6 (`qwen3:8b` `16384` Pass-1; Pass-2 deferred per `Risk: Low`)

---

## 1. Scope & Target Files

### In Scope
- **Dedicated interactive panel (`SuperAdminDomainVerificationPanel.razor` + `.razor.css`)**:
  - Declares `@rendermode Microsoft.AspNetCore.Components.Web.RenderMode.InteractiveServer`, `@inject IDomainVerificationService DomainVerificationService`, and `@inject IPlatformAdminService PlatformAdminService`.
  - Parameters: `Guid TenantId` and `string? TenantSlug`.
  - Loads domain verification state via `IDomainVerificationService.GetTenantDomainsVerificationStateAsync(TenantId, CancellationToken.None)` in `OnParametersSetAsync` (guarding `TenantId == Guid.Empty` and avoiding duplicate fetches when `TenantId` has not changed).
  - **Subdomain & Canonical Redirect Summary** (`div.domain-routing-summary[data-testid="domain-routing-summary"]`):
    - Displays the tenant's default platform subdomain (from the platform-managed domain entry, or `{TenantSlug}.zerocoolvenue.com` when `TenantSlug` is provided).
    - When a verified custom domain (`!IsPlatformManaged && IsPrimary && SslVerified`) is primary: displays active canonical redirect status (`Canonical 301 redirect active` pointing to `https://{primaryCustomDomain}/`).
    - Otherwise: displays inactive canonical redirect note explaining that the platform subdomain serves traffic directly until a verified custom domain is set as primary.
  - **Mapped Domain Cards** (`ul.domain-list`, each `li.domain-item[data-testid="domain-item"]`):
    - Hostname (`<strong>@domain.HostName</strong>`) and status badges:
      - Role badge: `Primary` (`.domain-badge--primary`) or `Secondary` (`.domain-badge--neutral`)
      - Type badge: `Platform Subdomain` (when `domain.IsPlatformManaged`) or `Custom Domain`
      - Verification status badge (`data-testid="domain-status-badge"`): `Verified` (`.domain-badge--verified`), `Pending` (`.domain-badge--pending`), or `Failed` (`.domain-badge--failed`)
      - SSL indicator: `SSL Verified` or `SSL Pending`
    - **DNS Setup Instructions**:
      - When `domain.IsPlatformManaged`: render `[data-testid="platform-managed-note"]` (`Managed automatically by ZeroCoolVenue — no external DNS records required.`) and omit DNS instructions.
      - When `!domain.IsPlatformManaged` and `(domain.TxtRecord is not null || domain.CnameRecord is not null)`: render `div.dns-instructions[data-testid="dns-instructions"]` with a responsive Grid list displaying both `TXT` and `CNAME` rows (Record Type, Host, Expected Value in `<code>`, and per-record match badge `Matched` / `Pending` using the latest live check result when available, else `record.IsVerified`).
    - **Verification Timestamps & Diagnostics**:
      - Display formatted UTC `LastVerificationAttemptUtc` and `VerifiedAtUtc` (`yyyy-MM-dd HH:mm 'UTC'`) when present.
      - Display `[data-testid="domain-verification-error"]` (`role="alert"`) whenever a live check returned `FailureReason` or `domain.LastVerificationError` is non-empty.
      - When a live check in this session failed (`!check.Verified`), render `[data-testid="observed-dns-records"]` listing `ObservedTxtRecords` and `ObservedCnameTargets` (or `None found` when empty) so operators can immediately spot DNS mismatches.
    - **Per-Domain Actions** (`div.domain-actions`):
      - **Verify DNS** button (`type="button"`, `class="btn-luxury btn-luxury--outline"`, `data-testid="verify-domain-btn"`, disabled while `_verifyingDomainId == domain.DomainId`, showing `"Verifying..."` while busy): invokes `DomainVerificationService.VerifyDomainAsync(TenantId, domain.DomainId, CancellationToken.None)`. On success, updates the domain entry in place, stores the `DomainVerificationCheckResponse` for diagnostics, and renders `[role="status"]` (when verified) or `[role="alert"]` (when verification failed). On non-success (e.g. `503`), renders `[role="alert"]` and reloads domain states so persisted attempt metadata appears.
      - **Set as Primary** button (`type="button"`, `class="btn-luxury btn-luxury--outline"`, `data-testid="set-primary-btn"`): shown only when `!domain.IsPrimary`. Enabled when `domain.IsPlatformManaged || domain.SslVerified`; **disabled** when `!domain.IsPlatformManaged && !domain.SslVerified` with `title="Verify DNS before setting as primary"`. Clicking invokes `DomainVerificationService.SetPrimaryDomainAsync(TenantId, domain.DomainId, CancellationToken.None)`, reloads states, and shows `[role="status"]` or `[role="alert"]`.
      - **Remove** form (shown only when `_domains.Count > 1`): `<form @onsubmit="() => HandleRemoveDomainAsync(domain.DomainId)" @onsubmit:preventDefault="true"><button type="submit" class="btn-luxury btn-luxury--outline btn-luxury--danger" data-testid="remove-domain-btn">Remove</button></form>` invoking `PlatformAdminService.RemoveTenantDomainAsync(TenantId, domain.DomainId, CancellationToken.None)` and reloading states.
  - **Add Domain Form** (`EditForm`, `class="add-domain-form"`):
    - `Hostname` input (`#new-host`, `[Required]`, `[StringLength(255)]`), optional `Set as primary domain` and `SSL verified` checkboxes (default unchecked), brief helper note that custom domains start `Pending` until verified via **Verify DNS**, and `<button type="submit" class="btn-luxury">Add Domain</button>`.
    - Invokes `PlatformAdminService.AddTenantDomainAsync(TenantId, ...)` and refreshes `GetTenantDomainsVerificationStateAsync(TenantId)` so newly added custom domains immediately display generated `TXT`/`CNAME` instructions.
- **Integrate into `SuperAdminTenantDetail`**:
  - Replace the static Mapped Domains list, Add Domain form, and domain handlers in `SuperAdminTenantDetail.razor` with `<SuperAdminDomainVerificationPanel TenantId="TenantId" TenantSlug="@_tenant.Slug" />` inside `<section class="panel" aria-labelledby="domains-heading">`.
  - Remove obsolete domain-specific CSS selectors from `SuperAdminTenantDetail.razor.css` (migrated to `SuperAdminDomainVerificationPanel.razor.css`).
- **Tests**:
  - Create bUnit test suite `SuperAdminDomainVerificationPanelTests.cs` covering all 6 Gherkin scenarios.
  - Update `SuperAdminTenantDetailTests.cs` to register mocked `IDomainVerificationService` and assert `[data-testid="superadmin-domain-verification-panel"]` renders while keeping all existing hero, status, settings, add/remove button, and homepage-panel assertions green.

### Out of Scope
- Changes to `IDomainVerificationService`, `IPlatformAdminService`, backend services, API endpoints, EF Core entities, or SQL schema (completed in Slice 59).
- Browser JS clipboard interop (`navigator.clipboard`) — selectable `<code>` blocks work identically across Blazor Server and Android.
- Modifications to global stylesheets (`app.css`) or public storefront routes.
- Multi-tenant CMS pages/navigation (deferred to Slices 61–66).

### Target Files
> Edit or create ONLY these files:
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDomainVerificationPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDomainVerificationPanel.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminDomainVerificationPanelTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminTenantDetailTests.cs`

---

## 2. Existing Contracts Consumed (Read-Only)

All contracts already exist in `ZeroCoolVenue.Shared.UI.Features.PlatformAdmin` (no contract changes):
- `DomainVerificationStatuses` (`Pending`, `Verified`, `Failed`)
- `DomainDnsRecordInstruction(string RecordType, string HostName, string ExpectedValue, bool IsVerified)`
- `DomainVerificationStateResponse(Guid DomainId, Guid TenantId, string HostName, bool IsPrimary, bool SslVerified, bool IsPlatformManaged, string VerificationStatus, DomainDnsRecordInstruction? TxtRecord, DomainDnsRecordInstruction? CnameRecord, DateTimeOffset? LastVerificationAttemptUtc, DateTimeOffset? VerifiedAtUtc, string? LastVerificationError)`
- `DomainVerificationCheckResponse(DomainVerificationStateResponse Domain, bool Verified, bool TxtVerified, bool CnameVerified, IReadOnlyList<string> ObservedTxtRecords, IReadOnlyList<string> ObservedCnameTargets, string? FailureReason = null)`
- `IDomainVerificationService`:
  - `GetTenantDomainsVerificationStateAsync(Guid tenantId, CancellationToken cancellationToken = default)`
  - `VerifyDomainAsync(Guid tenantId, Guid domainId, CancellationToken cancellationToken = default)`
  - `SetPrimaryDomainAsync(Guid tenantId, Guid domainId, CancellationToken cancellationToken = default)`
- `IPlatformAdminService`:
  - `AddTenantDomainAsync(Guid tenantId, AddTenantDomainRequest request, CancellationToken cancellationToken = default)`
  - `RemoveTenantDomainAsync(Guid tenantId, Guid domainId, CancellationToken cancellationToken = default)`
- `PlatformResult.Ok(value)` / `PlatformResult.Fail<T>(statusCode, message)` / `PlatformResult.Ok()` / `PlatformResult.Fail(statusCode, message)`

---

## 3. Reference, Tokens & CSS Gate

- **Route(s)**: `/superadmin/tenants/{TenantId:guid}` — **no reference capture** -> `-SkipVisual`.
- **Regression lock**: All locked Oasis routes on `localhost:5099` must remain green in `.ai\ui\verify-ui.ps1 -SkipBuild`.
- **Viewports** (mobile-first): 375 / 768 / 1280.
- **Allowed design tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`
  - Typography: `--font-heading`, `--font-body`
  - Layout & radii: `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared utilities: `.btn-luxury`, `.btn-luxury--outline`
- **Gate rules**:
  - ZC1001: zero inline `style="..."` attributes.
  - ZC1002: zero hard-coded hex colors in `.razor.css` (use `var(--...)` and `color-mix(in srgb, var(--x) N%, ...)`).
  - ZC1003: zero hard-coded `px` values on `margin`/`padding`/`gap`/`inset`/`border-radius` (use `var(--space-*)`, `var(--card-radius)`, `var(--btn-radius)`, or `rem`).
  - ZC1004: only use tokens defined in global design tokens or local component custom properties.
  - ZC1005: zero Bootstrap/Tailwind classes.
  - Accessibility & mobile: pure CSS Grid/Flexbox, `min-height: 44px` on interactive controls, visible `:focus-visible`, `overflow-wrap: anywhere` on DNS hostname/value `<code>` cells so long tokens never overflow on 375px viewports.

---

## 4. Behavioral Acceptance Criteria (Gherkin for bUnit)

```gherkin
Feature: SuperAdmin domain verification and custom domain management UI

  Scenario: Renders platform subdomain summary, custom domain DNS instructions, and disabled primary action while unverified
    Given a tenant with platform-managed primary domain "grandview.zerocoolvenue.com" (IsPlatformManaged = true, VerificationStatus = "Verified")
    And an unverified custom domain "events.grandviewmanor.com" (IsPlatformManaged = false, SslVerified = false, VerificationStatus = "Pending") with TXT and CNAME instructions
    When SuperAdminDomainVerificationPanel renders
    Then "[data-testid='domain-routing-summary']" displays "grandview.zerocoolvenue.com" and indicates canonical redirect is inactive
    And the platform domain displays "[data-testid='platform-managed-note']" without "[data-testid='dns-instructions']"
    And the custom domain displays "[data-testid='domain-status-badge']" with "Pending", its TXT and CNAME records inside "[data-testid='dns-instructions']", and a disabled "[data-testid='set-primary-btn']" button

  Scenario: Live Verify DNS succeeds, updates status badge to Verified, and enables Set as Primary
    Given an unverified custom domain "events.grandviewmanor.com"
    And IDomainVerificationService.VerifyDomainAsync returns Verified = true, TxtVerified = true, CnameVerified = true, SslVerified = true, VerificationStatus = "Verified"
    When the administrator clicks "[data-testid='verify-domain-btn']" on "events.grandviewmanor.com"
    Then VerifyDomainAsync is invoked with the tenantId and domainId
    And a success status banner "[role='status']" is rendered
    And the custom domain's "[data-testid='domain-status-badge']" updates to "Verified" and "[data-testid='set-primary-btn']" is enabled

  Scenario: Failed Verify DNS surfaces actionable failure reason and observed DNS records
    Given an unverified custom domain "events.grandviewmanor.com"
    And IDomainVerificationService.VerifyDomainAsync returns Verified = false, TxtVerified = true, CnameVerified = false, ObservedTxtRecords = ["zcv-verify=abc"], ObservedCnameTargets = ["wrong.example.com"], and FailureReason = "CNAME record does not point to zerocoolvenue.com."
    When the administrator clicks "[data-testid='verify-domain-btn']"
    Then "[data-testid='domain-verification-error']" displays "CNAME record does not point to zerocoolvenue.com."
    And "[data-testid='observed-dns-records']" displays "wrong.example.com"
    And "[data-testid='set-primary-btn']" remains disabled

  Scenario: Promoting a verified custom domain to primary activates canonical 301 redirect summary
    Given a verified secondary custom domain "events.grandviewmanor.com" (IsPrimary = false, SslVerified = true, VerificationStatus = "Verified")
    And IDomainVerificationService.SetPrimaryDomainAsync succeeds and reloading returns "events.grandviewmanor.com" with IsPrimary = true
    When the administrator clicks "[data-testid='set-primary-btn']"
    Then SetPrimaryDomainAsync is invoked with the tenantId and domainId
    And "[data-testid='domain-routing-summary']" indicates canonical 301 redirect is active to "https://events.grandviewmanor.com/"

  Scenario: Resolver 503 error or initial load failure surfaces an alert banner
    Given IDomainVerificationService.GetTenantDomainsVerificationStateAsync fails with 500 "Unable to load domains."
    When SuperAdminDomainVerificationPanel renders
    Then "[role='alert']" displays "Unable to load domains."
    And when a loaded domain's VerifyDomainAsync returns 503 "DNS lookup timed out"
    Then "[role='alert']" displays "DNS lookup timed out"

  Scenario: Adding and removing domains invokes platform admin service and reloads verification state
    Given a tenant with two mapped domains
    And IPlatformAdminService.AddTenantDomainAsync succeeds for "www.grandviewmanor.com"
    And IPlatformAdminService.RemoveTenantDomainAsync succeeds for the custom domain
    When the administrator submits "www.grandviewmanor.com" in the Add Domain form and later submits Remove
    Then AddTenantDomainAsync and RemoveTenantDomainAsync are each called once with the tenantId
    And IDomainVerificationService.GetTenantDomainsVerificationStateAsync is called to refresh the domain list after each mutation
```

---

## 5. Subtasks

- [x] **Stage 2 (Spec)**: Slice 60 scoped (`SuperAdminDomainVerificationPanel` + `SuperAdminTenantDetail` integration, tokens, 6 bUnit Gherkin scenarios)
- [x] **Stage 3 (Red)**: Run local `qwen2.5-coder:7b` (`num_ctx: 8192`) to generate failing bUnit tests in `SuperAdminDomainVerificationPanelTests.cs`; confirm Red phase *(local 7B run + bUnit/PlatformResult alignment; Red confirmed `CS0246`)*
- [x] **Stage 4 (Green)**: Implement `SuperAdminDomainVerificationPanel.razor`, `SuperAdminDomainVerificationPanel.razor.css`, `SuperAdminTenantDetail.razor`, `SuperAdminTenantDetail.razor.css`, and update `SuperAdminTenantDetailTests.cs`
- [x] **Stage 5 (Verify & Repair)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-60.md -SkipVisual` (build `-warnaserror`, tests, ZC1001–ZC1005) and `.\.ai\ui\verify-ui.ps1 -SkipBuild` (stylelint 53 files green, `regressions=0` on locked Oasis routes)
- [x] **Stage 6 Pass-1**: Run local `qwen3:8b` (`-Stage Review`, `16384`, `PASS`) + `gemma4:e4b` (`-Stage Review2`, `16384`, `PASS`) with `-IncludeUiRules` on staged production diff
- [x] **Stage 6 Pass-2**: Deferred per `Risk: Low` (zero Stage 5 escalations, green deterministic & regression gates)
- [x] **Commit & Map**: Commit Slice 60 and run `.\.ai\update-repo-map.ps1`

## 6. Budget

- Local iterations <= 2 (no visual gate); stalled -> Expert Fix (`qwen3-coder:30b` Q2_K, memory-checked) -> one frontier escalation if still red, then `lessons.md` entry.
