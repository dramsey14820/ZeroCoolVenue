# Slice 101: Two-Way Venue <-> Vendor Connection Workflow & Single-Use Email Approval/Acceptance Links (Logic)

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` (new `vendor_connection_requests` table, cross-tenant email dispatch via `INotificationService.SendTemplatedEmailForTenantAsync`, single-use cryptographic SHA-256 token approval/acceptance with atomic replay protection, `VenueVendor` activation/re-activation, strict direction & tenant/vendor authorization)
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (`qwen2.5-coder:7b` / Gemini High) -> Stage 5 (`dotnet build -warnaserror` + `dotnet test`) -> Stage 6 (`qwen3:8b` -> Gemini High Pass-2 Security Audit)

---

## 1. Scope & Target Files

### In Scope
1. **Persistence (`VendorConnectionRequest` / `vendor_connection_requests`)**:
   - New platform-level entity `VendorConnectionRequest` (not `ITenantEntity` because it spans Platform Root vendor workflows and single-use email token actions; venue-scoped queries always filter explicitly by active `TenantId`):
     - `Id`, `TenantId` (FK -> `tenants.id` cascade), `VendorAccountId` (FK -> `vendor_accounts.id` cascade), `Direction` (`VendorToVenue` | `VenueToVendor`), `Status` (`Pending` | `Approved` | `Declined` | `Expired` | `Cancelled`), `ProposedCategory` (max 40), `Message` (max 1000), `ResponseNote` (max 1000), `TokenHash` (SHA-256 hex, max 128, unique index; raw token is never persisted), `ExpiresAtUtc`, `RespondedAtUtc`, `RespondedByUserId`, `CreatedByUserId`, `CreatedAtUtc`, `UpdatedAtUtc`.
   - Configure in `AppDbContext.cs` and add idempotent `NpgsqlVendorConnectionRequestsSchemaStatements` in `DatabaseInitializer.cs`.
2. **Notification Templates & Cross-Tenant Email Dispatch**:
   - Add `NotificationTemplates.VendorMarketplaceApplication`, `NotificationTemplates.VenueMarketplaceInvite`, and `NotificationTemplates.VendorConnectionDecision` in `NotificationModels.cs` and renderers in `NotificationTemplateRenderer.cs` (HTML-encoded, header-sanitized).
   - Add `INotificationService.SendTemplatedEmailForTenantAsync(Guid tenantId, SendTemplatedEmailRequest request, CancellationToken cancellationToken = default)` implemented in `NotificationService.cs` (not exposed over HTTP) so Platform Root vendor applications can dispatch and log emails under the target venue's `TenantId`.
3. **Two-Way Connection Service & Endpoints (`IVendorConnectionService`, `VendorConnectionService`, `VendorConnectionEndpoints`)**:
   - **Vendor -> Venue Application (`POST /api/marketplace/connections/apply`, `RequireVendorAccount`)**:
     - Self-registered marketplace vendor selects 1–25 active venue `TenantId`s they want to serve.
     - Creates `Pending` `VendorConnectionRequest` (`Direction = VendorToVenue`) per eligible venue with a 256-bit cryptographic random token (stored as SHA-256 hex `TokenHash`), emails the venue owner (primary active `Owner` membership email, falling back to active `Owner`/`Admin` member or `Tenant.ContactEmail`) with a direct approval link (`/admin/vendors/connections/respond?token=...`).
     - Skips already-approved or already-pending venues cleanly in multi-venue requests; returns `409 Conflict` if zero new requests can be created because all selected venues are already approved or have an active pending request; returns `404 Not Found` if none of the requested venues exist/are active.
   - **Venue -> Vendor Marketplace Invite (`POST /api/admin/vendors/marketplace/{vendorAccountId:guid}/invite`, `RequireVenueAdmin`)**:
     - Venue Admin selects a listed marketplace vendor (`VendorAccount.IsListedInMarketplace == true`), even if previously unapproved, declined, or removed from this venue.
     - Verifies active venue tenant + caller venue membership; rejects if vendor is already `Approved` at this venue or already has an active non-expired `Pending` `VenueToVendor` invite (`409 Conflict`).
     - Creates `Pending` `VendorConnectionRequest` (`Direction = VenueToVendor`) with SHA-256 hashed single-use token and emails the vendor with a direct acceptance link (`/vendor/connections/respond?token=...`).
   - **Single-Use Token Preview & Atomic Action (`GET /api/marketplace/connections/preview?token=...`, `POST /api/marketplace/connections/respond`, `AllowAnonymous`)**:
     - Preview validates raw token by SHA-256 lookup and returns safe non-PII metadata (direction, venue name/slug, vendor business name/category/city/state/description, message, status, expiry). Returns `404` for unknown token, `410 Gone` if expired (persisting `Status = Expired`), `409 Conflict` if already processed/cancelled.
     - Respond consumes the token atomically (`ExecuteUpdateAsync` guarded by `Status == Pending && ExpiresAtUtc > now`) to prevent double-spend / replay races.
     - On `Approve = true`: idempotently creates or reactivates `VenueVendor` (using `IgnoreQueryFilters()` keyed by `(TenantId, VendorAccountId)`) with `ApprovalStatus = Approved`, `IsVisibleOnStorefront = true`, `ApprovedAtUtc = now`, `SuspendedOrRemovedAtUtc = null`, `ManagedByVenue = false`, `PrimaryCategory = req.ProposedCategory`, and cancels any superseded opposite-direction pending requests for the same `(TenantId, VendorAccountId)`.
     - On `Approve = false`: marks request `Declined` and leaves `VendorAccount.IsListedInMarketplace` untouched so the vendor remains in the marketplace.
   - **Authenticated In-App List, Respond & Cancel Endpoints**:
     - `GET /api/marketplace/connections` (`RequireVendorAccount`): vendor's outgoing applications & incoming venue invites.
     - `POST /api/marketplace/connections/{id:guid}/respond` (`RequireVendorAccount`): vendor accepts/declines an incoming `VenueToVendor` invite (cannot self-approve their own `VendorToVenue` application -> `403`).
     - `DELETE /api/marketplace/connections/{id:guid}` (`RequireVendorAccount`): vendor cancels their own pending `VendorToVenue` application.
     - `GET /api/admin/vendors/connections` (`RequireVenueAdmin`): venue's incoming vendor applications & outgoing invites.
     - `POST /api/admin/vendors/connections/{id:guid}/respond` (`RequireVenueAdmin`): venue admin approves/declines an incoming `VendorToVenue` application (cannot self-accept their own `VenueToVendor` invite -> `403`).
     - `DELETE /api/admin/vendors/connections/{id:guid}` (`RequireVenueAdmin`): venue admin cancels their own pending `VenueToVendor` invite.

### Out of Scope
- Vendor availability calendar engine (Slice 102).
- Blazor UI pages for `/register-vendor`, `/vendor/*`, `/admin/vendors/marketplace`, and token response pages (Slice 103).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorConnectionModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorConnectionRequest.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorConnectionService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorConnectionEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice101VendorConnectionWorkflowTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Key Contracts (`ZeroCoolVenue.Shared.UI.Features.Vendors`)
- `VendorConnectionDirections`: `VendorToVenue`, `VenueToVendor`
- `VendorConnectionStatuses`: `Pending`, `Approved`, `Declined`, `Expired`, `Cancelled`
- `IVendorConnectionService`:
  - `ApplyToVenuesAsync(ApplyToVenuesRequest, CancellationToken)`
  - `InviteMarketplaceVendorAsync(Guid vendorAccountId, InviteMarketplaceVendorRequest, CancellationToken)`
  - `GetMyVendorConnectionsAsync(string? status, CancellationToken)`
  - `GetVenueConnectionsAsync(string? status, CancellationToken)`
  - `PreviewConnectionTokenAsync(string token, CancellationToken)`
  - `RespondByTokenAsync(RespondToConnectionTokenRequest, CancellationToken)`
  - `RespondAsVenueAdminAsync(Guid connectionRequestId, RespondToConnectionRequest, CancellationToken)`
  - `RespondAsVendorAsync(Guid connectionRequestId, RespondToConnectionRequest, CancellationToken)`
  - `CancelConnectionRequestAsync(Guid connectionRequestId, CancellationToken)`

### SQL Schema (`vendor_connection_requests`)
```sql
CREATE TABLE IF NOT EXISTS vendor_connection_requests (
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    vendor_account_id uuid NOT NULL REFERENCES vendor_accounts(id) ON DELETE CASCADE,
    direction varchar(24) NOT NULL,
    status varchar(24) NOT NULL,
    proposed_category varchar(40) NOT NULL,
    message varchar(1000) NULL,
    response_note varchar(1000) NULL,
    token_hash varchar(128) NOT NULL,
    expires_at_utc timestamptz NOT NULL,
    responded_at_utc timestamptz NULL,
    responded_by_user_id uuid NULL,
    created_by_user_id uuid NULL,
    created_at_utc timestamptz NOT NULL,
    updated_at_utc timestamptz NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_vendor_connection_requests_token_hash
    ON vendor_connection_requests (token_hash);
CREATE INDEX IF NOT EXISTS ix_vendor_connection_requests_tenant_status
    ON vendor_connection_requests (tenant_id, status);
CREATE INDEX IF NOT EXISTS ix_vendor_connection_requests_vendor_status
    ON vendor_connection_requests (vendor_account_id, status);
CREATE INDEX IF NOT EXISTS ix_vendor_connection_requests_tenant_vendor_status
    ON vendor_connection_requests (tenant_id, vendor_account_id, status);
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Two-Way Venue <-> Vendor Connection Workflow & Single-Use Email Approval Links

  Scenario: Vendor applies to serve a venue and the venue owner approves via single-use email link
    Given a self-registered marketplace vendor on the platform root and an active venue Oasis Grand Hall
    When the vendor submits "POST /api/marketplace/connections/apply" for Oasis Grand Hall
    Then a Pending VendorToVenue request is created with a hashed token (raw token never stored)
    And a VendorMarketplaceApplication notification email is dispatched for Oasis Grand Hall
    When the approval token is previewed via "GET /api/marketplace/connections/preview" and approved via "POST /api/marketplace/connections/respond"
    Then the request becomes Approved and an Approved storefront-visible VenueVendor link exists for Oasis Grand Hall
    And replaying the same token a second time returns 409 Conflict

  Scenario: Venue admin invites a previously removed marketplace vendor and the vendor accepts via single-use email link
    Given a listed marketplace vendor who was previously Removed from Oasis Grand Hall
    When Oasis Grand Hall VenueAdmin calls "POST /api/admin/vendors/marketplace/{vendorAccountId}/invite"
    Then a Pending VenueToVendor invite is created and a VenueMarketplaceInvite email is dispatched to the vendor
    When the vendor accepts the token via "POST /api/marketplace/connections/respond"
    Then the existing VenueVendor row is reactivated to Approved and IsVisibleOnStorefront = true
    And replaying the same token returns 409 Conflict

  Scenario: Declining a connection request keeps the vendor listed in the marketplace
    Given a Pending VendorToVenue application from a marketplace vendor to Oasis Grand Hall
    When Oasis Grand Hall VenueAdmin declines it via "POST /api/admin/vendors/connections/{id}/respond" with Approve = false
    Then the request status becomes Declined and no Approved VenueVendor is created
    And the vendor remains listed in the open marketplace ("GET /api/marketplace/vendors")

  Scenario: Direction authorization and expired token enforcement prevent abuse
    Given a Pending VendorToVenue application and a Pending VenueToVendor invite
    When the vendor tries to approve their own VendorToVenue application via "POST /api/marketplace/connections/{id}/respond"
    Then the server rejects the request with 403 Forbidden
    When the venue admin tries to accept their own VenueToVendor invite via "POST /api/admin/vendors/connections/{id}/respond"
    Then the server rejects the request with 403 Forbidden
    And previewing or responding to an expired token returns 410 Gone

  Scenario: Duplicate pending or already-approved applications and unlisted vendor invites are rejected
    Given a marketplace vendor already has a Pending application or Approved VenueVendor at Oasis Grand Hall
    When the vendor applies again to Oasis Grand Hall alone
    Then the server returns 409 Conflict
    And a venue admin attempting to invite an unlisted vendor account receives 404 Not Found
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 101 technical mini-spec written (`Type: Logic`, `Risk: High`)
- [x] **Stage 3 (Red)**: Generate failing xUnit integration tests via local Ollama (`qwen2.5-coder:7b`, `8192`)
- [x] **Stage 4 (Green)**: Implement `VendorConnectionRequest`, notification templates + `SendTemplatedEmailForTenantAsync`, `VendorConnectionService`, and `VendorConnectionEndpoints`
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -warnaserror` + full `dotnet test` (572/572) green
- [x] **Stage 6 (Review)**: Pass-1 local diff review (`qwen3:8b`, `16384`) + Pass-2 Gemini High security audit (removed raw token `ActionUrl` from initiator HTTP responses so tokens are delivered strictly via email, added authenticated actor-direction guard on token redemption, and blocked inactive/suspended tenants)
- [x] **Post-Commit**: Commit slice and run `.\.ai\update-repo-map.ps1`
