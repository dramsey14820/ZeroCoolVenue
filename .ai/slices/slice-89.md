# Slice 89: Pre-Existing Scoping Hardening (Checkout Customer Ownership & Localization Tenant Guard)

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(hardens payment checkout authorization against same-tenant customer IDOR and adds defense-in-depth tenant-override & role guards on `ILocalizationService`)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`dotnet build -warnaserror` + full `dotnet test`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` Pass-1 + Gemini Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
1. **Checkout Customer Ownership Enforcement (`PaymentService.CreateCheckoutSessionAsync`)**:
   - When `request.ReservationId.HasValue`, enforce caller authorization before creating a checkout session or exposing remaining balance:
     - Platform Admin (`_currentUserService.IsAdministrator`) -> allowed.
     - Active venue `Manager` or `Owner` (evaluated via `IVenueMembershipService.HasAccessAsync(userId, tenant.Id, VenueMembershipRoles.Manager)`, with fallback to `VenueAdmin` + matching `TenantId` if membership service is absent) -> allowed (including multi-venue owners acting on a sibling venue).
     - Owning `VenueCustomer` (`IsInRole(AppRoles.VenueCustomer)` + matching `TenantId` + `reservation.CustomerUserId.HasValue && reservation.CustomerUserId.Value == _currentUserService.UserId.Value`) -> allowed.
     - Any other authenticated caller (different `VenueCustomer` in the same tenant, `VenueCustomer` targeting a reservation with `CustomerUserId == null`, `ReadOnly` staff member, or `Vendor`) -> log structured warning and return `403 Forbidden`.
     - Unauthenticated caller -> return `401 Unauthorized`.
   - Keep `IVenueMembershipService? membershipService = null` optional in `PaymentService` constructor for backwards compatibility; DI resolves it automatically.
2. **Localization Service Defense-in-Depth Guards (`LocalizationService`)**:
   - Inject optional `ICurrentUserService?`, `IVenueMembershipService?`, `IHttpContextAccessor?`, `ICircuitUserAccessor?`, and `ILogger<LocalizationService>?` (preserving the 3-arg constructor used by existing unit tests).
   - **Cross-tenant `tenantId` override guard**:
     - On `UpdateTenantEnabledLanguagesAsync(request, tenantId)`: if `tenantId.HasValue` differs from an active `_tenantContext.TenantId`, deny with `403 Forbidden` (and log) unless caller is Platform Admin (`_currentUserService?.IsAdministrator == true`).
     - On `GetTenantEnabledLanguagesAsync(tenantId)`: if `tenantId.HasValue` differs from an active `_tenantContext.TenantId` (or an authenticated non-admin passes `tenantId` without an active tenant context), deny with `403 Forbidden` (and log) unless caller is Platform Admin or holds at least `ReadOnly` membership at `tenantId.Value`.
   - **Caller authorization on all localization mutation methods** (`UpdateTenantEnabledLanguagesAsync`, `SaveDraftTranslationAsync`, `PublishTranslationAsync`, `MarkSourceUpdatedAsync`):
     - When an external caller context is active (HTTP request, Blazor Interactive Server circuit, or unit test passing `ICurrentUserService`):
       - Unauthenticated caller -> `401 Unauthorized`.
       - Authenticated caller lacking Platform Admin or `Manager`+ membership at the target tenant (e.g. `ReadOnly` staff, `VenueCustomer`, `Vendor`, or another venue's owner) -> log warning and return `403 Forbidden`.
     - Raw server-internal DI scopes (startup seeders / integration test setup scopes where `HttpContext == null` and `CircuitUserAccessor.User == null` and `!IsAuthenticated`) continue to operate for matching tenant contexts.

### Out of Scope
- Changing public storefront anonymous read behavior (`GetTenantEnabledLanguagesAsync` for active resolved tenant on public pages).
- New UI pages or localization schema changes.

### Target Files
- **Modify**:
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/LocalizationService.cs`
- **Create**:
  - `tests/ZeroCoolVenue.Tests/Features/Auth/Slice89ScopingHardeningTests.cs`

---

## 2. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Checkout Customer Ownership and Localization Tenant Override Hardening

  Scenario: Same-tenant VenueCustomer cannot create a checkout session for another customer's or unowned reservation
    Given Customer A and Customer B are both VenueCustomer accounts on Oasis Grand Hall
    And Customer A owns a DateHeld reservation with a remaining balance
    And an admin-created reservation exists with CustomerUserId = null
    When Customer B calls POST /api/payments/checkout with Customer A's ReservationId
    Then the response is 403 Forbidden and no Payment record is created
    When Customer B calls POST /api/payments/checkout with the unowned reservation's ReservationId
    Then the response is 403 Forbidden
    When Customer A calls POST /api/payments/checkout with their own ReservationId for Balance
    Then the response is 201 Created

  Scenario: ReadOnly venue staff cannot check out a customer reservation while Manager, Owner, and PlatformAdmin can
    Given a ReadOnly staff member and a Manager/Owner at Oasis Grand Hall
    When the ReadOnly staff member calls POST /api/payments/checkout with Customer A's ReservationId
    Then the response is 403 Forbidden
    When the Owner or PlatformAdmin calls POST /api/payments/checkout with Customer A's ReservationId
    Then the response is 201 Created

  Scenario: LocalizationService rejects cross-tenant tenantId overrides and unauthorized mutation callers
    Given Venue A (Oasis Grand Hall) and Venue B (Grandview Manor)
    And Owner A is Owner of Venue A only, and ReadOnly A is ReadOnly at Venue A
    When Owner A calls UpdateTenantEnabledLanguagesAsync or GetTenantEnabledLanguagesAsync passing Venue B's tenantId
    Then the call fails with 403 Forbidden and Venue B's localization config is unchanged
    When ReadOnly A or VenueCustomer A calls UpdateTenantEnabledLanguagesAsync, SaveDraftTranslationAsync, PublishTranslationAsync, or MarkSourceUpdatedAsync on Venue A
    Then each call fails with 403 Forbidden
    When an unauthenticated HTTP/circuit caller invokes UpdateTenantEnabledLanguagesAsync
    Then the call fails with 401 Unauthorized
    When Owner A calls UpdateTenantEnabledLanguagesAsync on Venue A (active context) or PlatformAdmin passes Venue B's tenantId
    Then the call succeeds
```

---

## 3. Implementation Subtasks

- [x] **Stage 2**: Slice 89 scoped (`slice-89.md`, `Type: Logic`, `Risk: High`, checkout customer ownership + localization `tenantId` override & mutation caller guards, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement guards in `PaymentService.cs` and `LocalizationService.cs`
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror` and full `dotnet test` (517/517 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local review (`qwen3:8b` + `gemma4:e4b` PASS), Pass-2 Audit (`Risk: High` PASS), commit `slice-89`, refresh `.ai/repo-map.md`, and push
