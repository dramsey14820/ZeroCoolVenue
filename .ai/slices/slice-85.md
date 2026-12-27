# Slice 85: Full Authorization Audit, Per-Venue Staff Roles Enforcement & Cross-Venue Security Tests

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(audits all admin pages, API endpoints, services, and background jobs; fixes `VendorComplianceService.DownloadDocumentAsync` stale-claim hole; splits all 16 admin API groups into per-venue `ReadOnly` / `Manager` / `Owner` policies; adds per-venue role management API; adds exhaustive cross-venue R/W security tests for Owner, Staff, and Vendor actors)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green -> Stage 5 (`verify-slice.ps1`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` + Pass-2 Gemini High Audit)

---

## 1. Scope & Target Files

### In Scope
- **Fix Multi-Venue / Stale-Claim Document Download Hole (`VendorComplianceService.cs`, `AdminVenueContextMiddleware.cs`)**:
  - Replace `_currentUserService.IsInRole(AppRoles.VenueAdmin) && _currentUserService.TenantId == _tenantContext.TenantId` and unguarded `IsInRole(AppRoles.Administrator)` in `VendorComplianceService.DownloadDocumentAsync` with `_currentUserService.IsAdministrator` OR `IVenueMembershipService.HasAccessAsync(userId, tenantId, VenueMembershipRoles.ReadOnly)`.
  - Extend `AdminVenueContextMiddleware` to honor `?venue={slug}` / `X-Venue-Slug` on `/api/vendor-documents/` **only for non-Vendor authenticated users** (keeping Vendor logins strictly host-scoped and unaffected).
- **Per-Venue Staff Role Policy Enforcement Across All Admin Endpoints**:
  - Apply `AppPolicies.RequireVenueReadOnly` (`Owner`, `Manager`, `ReadOnly`, `Administrator`) to all admin `GET` endpoints and keep `AppPolicies.RequireVenueAdmin` (`Owner`, `Manager`, `Administrator` — denying `ReadOnly` with `403`) on all operational mutating (`POST`/`PUT`/`PATCH`/`DELETE`) endpoints across:
    - `VenueAdminEndpoints.cs` (also elevate `POST /api/admin/team`, `PATCH /api/admin/team/{userId}/status`, and new `PUT /api/admin/team/{userId}/role` to `AppPolicies.RequireVenueOwner` so `Manager` staff cannot add/deactivate/promote team members)
    - `CalendarEndpoints.cs`, `CmsEndpoints.cs`, `GalleryEndpoints.cs`, `HomePageEndpoints.cs`, `NotificationEndpoints.cs`, `PaymentEndpoints.cs`, `PipelineEndpoints.cs`, `StorefrontEndpoints.cs`, `TourEndpoints.cs`, `VendorCatalogEndpoints.cs`, `VendorComplianceEndpoints.cs`, `VendorManagementEndpoints.cs`, `VendorOfferingEndpoints.cs`, `VendorSettlementEndpoints.cs`, `VenueRequirementRuleEndpoints.cs`.
- **Per-Venue Role Assignment in Team Management (`VenueAdminModels.cs`, `VenueAdminService.cs`, `VenueAdminEndpoints.cs`)**:
  - Add optional `string Role = VenueMembershipRoles.Manager` on `AddVenueAdminRequest` and optional `string Role = VenueMembershipRoles.Owner, bool IsPrimaryOwner = false` on `VenueTeamMemberResponse` (100% backwards-compatible defaults).
  - Add `UpdateVenueMemberRoleRequest(string Role)` and `IVenueAdminService.UpdateTeamMemberRoleAsync(Guid userId, UpdateVenueMemberRoleRequest request, CancellationToken)` exposed at `PUT /api/admin/team/{userId:guid}/role` (`RequireVenueOwner`), preventing demoting the last active `Owner` or changing a non-member's role.
- **Exhaustive Cross-Venue Authorization Security Test Suite (`Slice85AuthorizationAuditTests.cs`)**:
  - Cross-venue read & write denial tests for **Owner** (member of A & B, denied on C via Host and via `?venue=C` / `X-Venue-Slug: C`).
  - Per-venue staff role tests for **Staff** (`Manager` at A -> R/W allowed on A, team mutations denied with 403; `ReadOnly` at B -> GETs allowed on B including settings/pipeline/payments/vendors/doc download, ALL writes denied with 403; no access at C -> 403 on all reads & writes).
  - **Vendor** actor tests confirming Vendor approved at A cannot access B's portal/offerings/bookings/documents, cannot spoof `?venue=B`, and cannot access `/api/admin/*`.
  - **Platform Admin** cross-venue access retained across A, B, and C.
  - **Deactivated membership** cannot download private compliance documents at A even when `ApplicationUser.TenantId == A`.
  - **Cross-venue entity ID isolation**: editing or deleting Venue B's page/space/vendor/document ID while scoped to Venue A returns 404/403 and leaves Venue B completely untouched.

### Pre-Existing Scoping Audit Summary (Reported)
- **Fixed in Slice 85**:
  1. `VendorComplianceService.DownloadDocumentAsync` relied on single legacy `tenant_id` claim + unguarded `Administrator` role check.
  2. All 16 admin API groups used a single `RequireVenueAdmin` policy for reads, operational writes, and team management.
- **Flagged (Pre-existing, Outside Multi-Venue Scope)**:
  1. `POST /api/payments/checkout` (`PaymentService.CreateCheckoutSessionAsync`) validates tenant isolation for `ReservationId` via global query filter but does not check `reservation.CustomerUserId == currentUser.UserId` for `VenueCustomer` callers.
  2. `ILocalizationService` mutation methods accept an optional `Guid? tenantId` without internal caller authorization (safe today because only `@attribute [Authorize(Policy = AppPolicies.RequireVenueAdmin)]` Razor pages call them with `tenantId: null`; enforce caller auth if HTTP endpoints are added later).
- **Verified Safe**:
  - All 19 venue-owned entities implement `ITenantEntity` with global query filters in `AppDbContext`.
  - Both background jobs (`VendorHoldExpiryBackgroundService`, `VendorDocumentReminderBackgroundService`) iterate active `Tenants` with fresh scoped `ITenantContext` per venue.
  - All 22 `IgnoreQueryFilters()` calls explicitly filter by `TenantId` or platform tables.

### Target Files
- **Create**:
  - `tests/ZeroCoolVenue.Tests/Features/Auth/Slice85AuthorizationAuditTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/AdminVenueContextMiddleware.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorComplianceService.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminService.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Calendar/CalendarEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Cms/CmsEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Gallery/GalleryEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Pipeline/PipelineEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Storefront/StorefrontEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Tours/TourEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorCatalogEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorComplianceEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorManagementEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorOfferingEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorSettlementEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VenueRequirementRuleEndpoints.cs`

---

## 2. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Per-Venue Authorization Audit and Cross-Venue Security Enforcement

  Scenario: Owner cross-venue read and write attempts on non-member venue are denied
    Given an owner with memberships at Venue A and Venue B (not Venue C)
    When the owner attempts GET and PUT/POST admin endpoints targeting Venue C via Host, ?venue=C, or X-Venue-Slug: C
    Then every attempt returns 403 Forbidden and Venue C data is never returned or modified
    And referencing Venue B's entity IDs while scoped to Venue A returns 404 Not Found and leaves Venue B untouched

  Scenario: Per-venue staff roles enforce Manager write access at A, ReadOnly GET-only access at B, and denial at C
    Given a staff member who is Manager at Venue A, ReadOnly at Venue B, and has no membership at Venue C
    When the staff member calls GET and mutating endpoints across Venues A, B, and C
    Then at Venue A operational reads and writes return 200/201 while team-management writes return 403 Forbidden
    And at Venue B admin GET endpoints (settings, pipeline, payments, vendors, compliance doc download) return 200 OK while ALL mutating endpoints return 403 Forbidden
    And at Venue C all admin reads and writes return 403 Forbidden

  Scenario: Deactivated venue member cannot download compliance documents and multi-venue owner can download Venue B docs
    Given a compliance document uploaded for a vendor at Venue A and another at Venue B
    When a multi-venue owner logged into Venue A requests Venue B's document with ?venue=grandview-manor
    Then the download succeeds with 200 OK
    And when a deactivated Venue A member (still holding legacy tenant_id claim) requests Venue A's document
    Then the download fails with 403 Forbidden

  Scenario: Vendor logins remain strictly isolated per venue and unaffected by admin overrides
    Given a vendor approved at Venue A only (not Venue B)
    When the vendor requests Venue B's vendor endpoints or attempts ?venue=grandview-manor or /api/admin/settings
    Then all unauthorized attempts return 403 Forbidden while Venue A vendor endpoints continue to work

  Scenario: Owner can update per-venue staff roles while last active Owner protection holds
    Given Venue A with one primary Owner and one Manager
    When the Owner calls PUT /api/admin/team/{managerId}/role with ReadOnly
    Then the member's role at Venue A updates to ReadOnly and subsequent writes by that user return 403
    And attempting to demote the sole active Owner fails with 400 Bad Request
```

---

## 3. Implementation Subtasks

- [x] **Stage 2**: Slice 85 scoped (`slice-85.md`, `Type: Logic`, `Risk: High`, full auth audit, role-policy split, document download fix, cross-venue tests)
- [x] **Red**: Generate failing xUnit security tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Fix `VendorComplianceService`, update `AdminVenueContextMiddleware`, add per-venue role management, and split read/write/owner policies across all 16 admin endpoint groups
- [x] **Verify**: Pass `dotnet build -warnaserror` and full `dotnet test` (504/504 green)
- [x] **Pass-1 Review**: Run local `qwen3:8b` (`-Stage Review`) + `gemma4:e4b` (`-Stage Review2` PASS) on `git diff --staged`
- [x] **Pass-2 Audit**: Gemini High architectural & security audit (`Risk: High`) PASS, commit `slice-85`
