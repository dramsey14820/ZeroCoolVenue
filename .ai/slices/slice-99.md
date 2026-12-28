# Slice 99: Public Venue Self-Registration on Platform Root (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` (public multi-tenant provisioning, subdomain slug reservation/collision guards, Identity user/role + primary `Owner` membership creation, trial `VenueSubscription`, `TenantResolutionMiddleware` platform-root allowlist)
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High in chat) -> Stage 5 (`verify-slice.ps1` build, tests, CSS checks `ZC1001`-`ZC1005`) -> Stage 6 (`qwen3:8b` `16384` -> Gemini High Pass-2 Security Audit)

---

## 1. Scope & Target Files

### In Scope
1. **Platform Root Allowlist (`TenantResolutionMiddleware.cs`)**:
   - Allow `/register-venue`, `/api/platform/register-venue`, and `/api/platform/slug-availability` on Platform Root hosts (`zerocoolvenue.com`, `www.zerocoolvenue.com`, `zerocoolvenue.localtest.me`).
2. **Venue Self-Registration Backend (`IVenueSelfRegistrationService`, `VenueSelfRegistrationService`, `VenueSelfRegistrationEndpoints`)**:
   - Public `GET /api/platform/slug-availability?slug=...`: validates RFC-1123 DNS slug rules (3-63 chars, lowercase alphanumeric + single hyphens), blocks reserved platform/infrastructure slugs (`www`, `api`, `app`, `admin`, `superadmin`, `vendor`, `vendors`, `portal`, `login`, `register`, `register-venue`, `register-vendor`, `mail`, `smtp`, `cdn`, `static`, `assets`, `uploads`, `billing`, `support`, `status`, `docs`, `zerocoolvenue`, `localhost`, etc.), checks both `Tenants.Slug` and `TenantDomains.HostName` (`{slug}.{PlatformBaseDomain}`), returns `SlugAvailabilityResponse`.
   - Public `POST /api/platform/register-venue`: validates terms acceptance, venue name, slug, IANA timezone, owner full name, email, and Identity password rules; rejects duplicate email or slug/subdomain with `409 Conflict` and invalid/reserved inputs with `400 Bad Request`.
   - Atomically provisions:
     - Active `Tenant` (`IsActive = true`, **`IsSitePublished = false`** starting in **Draft** until published via Venue Admin, default theme/booking/payment JSON configs)
     - Verified primary subdomain `TenantDomain` (`{slug}.{PlatformBaseDomain}`, `IsPrimary = true`, `SslVerified = true`, `VerificationStatus = Verified`)
     - Owner `ApplicationUser` with `AppRoles.VenueAdmin`
     - Primary `UserVenueMembership` (`Role = Owner`, `IsPrimaryOwner = true`, `IsActive = true`)
     - Initial `Trialing` `VenueSubscription` via `ISaasBillingService`
     - Evicts `ITenantResolver` cache so `{slug}.{PlatformBaseDomain}` resolves immediately and the new owner can sign in on their new venue subdomain right away.
3. **Platform Landing, Header & Public Registration UI (`/register-venue`)**:
   - New [RegisterVenue.razor](file:///C:/_GIT/ZeroCoolVenue/src/ZeroCoolVenue.Shared.UI/Features/Platform/RegisterVenue.razor) (+ `.razor.cs` + `.razor.css`, pure `app.css` CSS tokens) with auto-slug suggestion from Venue Name, live subdomain availability check, `<TimeZoneSelect>`, owner credentials, terms checkbox, and instant onboarding confirmation card displaying subdomain URL, Draft status badge, Trial subscription summary, and Admin Sign-In link.
   - Add prominent **Register Your Venue** CTA (`href="/register-venue"`, `data-testid="platform-register-venue-cta"`) to `PlatformLanding.razor` and `Register Venue` link to `PlatformHeader.razor` without breaking existing `PlatformLandingTests` or `AccountMenuUiTests`.

### Out of Scope
- Open Platform Vendor Marketplace & Vendor Self-Registration (Slices 100–103).
- Web MFA (Slices 104–105).
- Paid Stripe Checkout during initial venue signup (starts on a free Trial subscription via `ISaasBillingService`).

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Platform/VenueSelfRegistrationModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Platform/RegisterVenue.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Platform/RegisterVenue.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Platform/RegisterVenue.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Platform/PlatformLanding.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/PlatformHeader.razor`
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`
- `src/ZeroCoolVenue.Web/Features/Platform/VenueSelfRegistrationService.cs`
- `src/ZeroCoolVenue.Web/Features/Platform/VenueSelfRegistrationEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `tests/ZeroCoolVenue.Tests/Features/Platform/Slice99VenueSelfRegistrationTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Platform/Slice99VenueSelfRegistrationUiTests.cs`

---

## 2. Contracts & Endpoints

- `GET /api/platform/slug-availability?slug={slug}` (`AllowAnonymous`) -> `200 OK` (`SlugAvailabilityResponse`)
- `POST /api/platform/register-venue` (`AllowAnonymous`) -> `201 Created` (`VenueSelfRegistrationResponse`) | `400 Bad Request` | `409 Conflict`

---

## 3. Behavior (Gherkin Acceptance Criteria)

```gherkin
Feature: Public Venue Self-Registration on Platform Root

  Scenario: Platform root serves venue self-registration page and slug availability endpoint
    Given a visitor navigates to the platform root host "zerocoolvenue.com"
    When they request "/register-venue" or "/api/platform/slug-availability?slug=emerald-gardens"
    Then the platform root middleware allows the request with 200 OK
    And reserved slugs such as "admin", "www", or "api" report IsAvailable = false with a clear reason

  Scenario: Self-registering a new venue provisions subdomain, primary Owner membership, trial subscription, and Draft site state
    Given a prospective venue owner submits a valid RegisterVenueRequest to "/api/platform/register-venue" on the platform root
    When provisioning completes
    Then the response is 201 Created with SubdomainHost "{slug}.zerocoolvenue.com", IsSitePublished = false, and Subscription.Status = "Trialing"
    And the owner has an active primary Owner UserVenueMembership and VenueAdmin role
    And the owner can immediately log in on "{slug}.zerocoolvenue.com" via "/api/auth/login" and access "/api/admin/site-publishing/status" showing IsSitePublished = false

  Scenario: Duplicate slug, reserved slug, duplicate email, or unaccepted terms are rejected cleanly without partial records
    Given an existing tenant slug or owner email already exists
    When a caller submits a reserved slug, duplicate slug, duplicate email, weak password, or AcceptedTerms = false
    Then the API rejects with 400 Bad Request or 409 Conflict
    And no partial Tenant, TenantDomain, or ApplicationUser record is persisted

  Scenario: RegisterVenue UI checks slug availability and displays instant onboarding confirmation
    Given a visitor opens "/register-venue"
    When they enter a venue name, check subdomain availability, complete owner details, accept terms, and submit
    Then the component calls IVenueSelfRegistrationService.RegisterVenueAsync and renders the onboarding confirmation card with subdomain, Draft badge, and Trial subscription details
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice 99 technical mini-spec written (`Type: UI`, `Risk: High`)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama (`qwen2.5-coder:7b`, `8192`)
- [x] **Stage 4 (Green)**: Implement `VenueSelfRegistrationService`, endpoints, middleware allowlist, and `/register-venue` UI
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -warnaserror`, full `dotnet test` (563/563), deterministic CSS checks (`ZC1001`-`ZC1005`) green
- [x] **Stage 6 (Review)**: Pass-1 local diff review (`qwen3:8b`, `16384`) + Pass-2 Gemini High security audit (hardened tenant-host `/register-venue` isolation, concurrent slug `DbUpdateException` -> `409 Conflict`, and explicit contact field length validation)
- [x] **Post-Commit**: Commit slice and run `.\.ai\update-repo-map.ps1`
