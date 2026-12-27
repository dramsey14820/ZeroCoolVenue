# Slice 76: Vendor Invitation, Accounts & Venue Approval (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(single-use expiring vendor invites, `ApplicationUser` creation/existing-vendor sign-in linking across venues, role isolation, venue approval state machine, venue-on-behalf editing, and `/admin/vendors` + `/vendor/invite` + `/vendor` Razor UI)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Vendor Invitation & Account Management Service (`IVendorManagementService` / `VendorManagementService`)**:
  - **Invite Flow (`InviteVendorAsync`, `RevokeInviteAsync`, `PreviewInviteAsync`, `AcceptInviteAsync`)**:
    - Venue admin invites a provider (`InviteeName`, `Category`, `Email`, `ExpiryDays` 1–30 default 7).
    - Creates a placeholder unlinked `VendorAccount` (`UserId = null`) + `VenueVendor` (`ApprovalStatus = Invited`, `IsVisibleOnStorefront = false`) if not already linked on this venue, plus a single-use `VendorInvite` storing only the SHA-256 hex hash of a 32-byte cryptographically random URL-safe token.
    - Dispatches `NotificationTemplates.VendorInvite` via existing `INotificationService` with the signed `/vendor/invite?token=...` link.
    - `PreviewInviteAsync` validates token existence, status (`Pending` only — rejects `Accepted`/`Revoked`), and expiry (`ExpiresAtUtc > utcNow`; marks expired invites `Expired` and returns `410 Gone`), returning venue name, invitee details, and whether a `Vendor` login account already exists for that email.
    - `AcceptInviteAsync` is single-use and supports both:
      - **New vendor**: creates `ApplicationUser` (`TenantId = null`, role `AppRoles.Vendor`), attaches `UserId` to the `VendorAccount`, populates business profile (`BusinessName`, `ContactName`, `Phone`, `WebsiteUrl`, `Description`), transitions `VenueVendor` to `PendingSetup`, marks invite `Accepted`, signs the vendor in via `SignInManager`, and notifies the venue (`NotificationTemplates.VendorProfileAwaitingApproval`).
      - **Existing vendor** (already holds `AppRoles.Vendor` with `TenantId = null`, e.g., approved at Venue A): verifies password via `SignInManager.CheckPasswordSignInAsync`, links Venue B's `VenueVendor` to their existing `VendorAccount` (deleting the unused placeholder `VendorAccount` and checking no duplicate `VenueVendor` exists on Venue B), transitions Venue B's `VenueVendor` to `PendingSetup`, marks invite `Accepted`, signs them in, and notifies Venue B.
      - Rejects emails belonging to non-vendor accounts (`Administrator`, `VenueAdmin`, `VenueCustomer`) with `409 Conflict` to prevent role hijacking.
  - **Venue Approval State Machine (`SetVendorApprovalStatusAsync`)**:
    - Venue admin can `Approve` (`Invited`/`PendingSetup`/`Suspended` → `Approved`, sets `ApprovedAtUtc` + `ApprovedByUserId`, default `IsVisibleOnStorefront = true`), `Suspend` (`→ Suspended`, sets `IsVisibleOnStorefront = false`, `SuspendedOrRemovedAtUtc`), or `Remove` (`→ Removed`, sets `IsVisibleOnStorefront = false`, `SuspendedOrRemovedAtUtc`, revokes pending invites; never alters existing `ReservationVendorLeg` / `SettlementLedgerEntry` history).
    - Nothing becomes visible publicly until the venue explicitly approves (`ApprovalStatus == Approved && IsVisibleOnStorefront`).
  - **Venue-on-Behalf Creation & Editing (`CreateVenueManagedVendorAsync`, `UpdateVenueVendorAsAdminAsync`)**:
    - Venue admin can create a vendor profile without a login (`ManagedByVenue = true`, `VendorAccount.UserId = null`) and edit any vendor's profile/venue overrides (display name override, description override, category, contact info, photo URLs, load-in notes, visibility).
  - **Vendor Self-Service Profile (`GetMyVendorProfileAsync`, `UpdateMyVendorProfileAsync`)**:
    - Scoped strictly to the authenticated `Vendor` user's own `VendorAccount` + resolved venue's `VenueVendor` (`ApprovalStatus != Removed`). Never returns another vendor's data or venue admin controls.
    - Updating profile never self-approves (`Invited` transitions to `PendingSetup` and notifies venue; `Approved` stays `Approved`; `Suspended` stays `Suspended`).
- **Notifications**: Add `NotificationTemplates.VendorInvite` and `NotificationTemplates.VendorProfileAwaitingApproval` to `NotificationModels.cs` and `NotificationTemplateRenderer.cs`.
- **Localization Interplay (`VenueVendor`)**:
  - Add `LocalizableEntityTypes.VenueVendor = "VenueVendor"` and `VenueVendorTranslationPayload(string? DisplayName, string? Description)` to `LocalizationModels.cs`, `LocalizationContentMerger.MergeVenueVendor`, and `ILocalizationService.ResolveVenueVendorAsync` (with English fallback and `MarkSourceUpdatedAsync` when display name/description changes).
- **Minimal API Endpoints (`VendorManagementEndpoints.cs`)**:
  - `/api/admin/vendors` (`RequireVenueAdmin`), `/api/vendors/invites` (`AllowAnonymous`), `/api/vendor` (`RequireVendor`).
- **Shared Razor UI Pages (pure CSS Grid/Flexbox + `app.css` tokens, ZC1001–ZC1005 compliant)**:
  - `VenueAdminVendors.razor` + `.razor.css` (`@page "/admin/vendors"`, `RequireVenueAdmin`): invite form, create-on-behalf form, vendor directory with status pills, Approve/Suspend/Remove actions, inline edit panel, copyable invite link display.
  - `VendorInviteAccept.razor` + `.razor.css` (`@page "/vendor/invite"`, anonymous): invite preview + new-vendor signup / existing-vendor sign-in acceptance form.
  - `VendorPortal.razor` + `.razor.css` (`@page "/vendor"`, `RequireVendor`): vendor portal shell with venue approval status badge, self-profile editor, and navigation placeholders for Offerings / Booking Requests / Documents.
  - Add `Vendors` (`/admin/vendors`) link to `VenueAdminNav.razor` and update the 12 existing `VenueAdminNav` count tests (`HaveCount(12)` → `HaveCount(13)`).

### Out of Scope
- Vendor offerings CRUD (Slice 77), public storefront add-on catalog & checkout (Slice 78), request-to-book legs (Slice 79), rules engine (Slice 80), compliance document uploads (Slice 81), settlement ledger (Slice 82).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorManagementModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorManagementService.cs`
  - `src/ZeroCoolVenue.Web/Features/Vendors/VendorManagementEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorInviteAccept.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorInviteAccept.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorPortal.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorPortal.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice76VendorInvitationAndAccountsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/LocalizationModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/LocalizationContentMerger.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/LocalizationService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - Existing `VenueAdminNav` count tests (`HaveCount(12)` → `HaveCount(13)` in 12 test files)

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin/vendors`, `/vendor/invite`, `/vendor` *(new marketplace routes not present on `oasisgrandhall.com`; existing Oasis storefront routes remain untouched; verified via deterministic CSS checks ZC1001–ZC1005 + bUnit)*
- **Scope blocks**: Admin vendor management shell, anonymous invite acceptance card, authenticated vendor portal shell
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (defined in `wwwroot/css/app.css`):
  - `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`
  - `--font-heading`, `--font-body`, `--font-script-heading`, `--font-script-body`
  - `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--container-max`, `--card-radius`, `--btn-radius`, `--transition-smooth`

### Service Contract (`VendorManagementModels.cs`)
- `IVendorManagementService`:
  - `GetVenueVendorsAsync(string? approvalStatus = null, CancellationToken cancellationToken = default)`
  - `GetVenueVendorByIdAsync(Guid venueVendorId, CancellationToken cancellationToken = default)`
  - `InviteVendorAsync(InviteVendorRequest request, CancellationToken cancellationToken = default)`
  - `RevokeInviteAsync(Guid inviteId, CancellationToken cancellationToken = default)`
  - `CreateVenueManagedVendorAsync(CreateVenueManagedVendorRequest request, CancellationToken cancellationToken = default)`
  - `UpdateVenueVendorAsAdminAsync(Guid venueVendorId, UpdateVenueVendorAdminRequest request, CancellationToken cancellationToken = default)`
  - `SetVendorApprovalStatusAsync(Guid venueVendorId, SetVendorApprovalStatusRequest request, CancellationToken cancellationToken = default)`
  - `PreviewInviteAsync(string token, CancellationToken cancellationToken = default)`
  - `AcceptInviteAsync(AcceptVendorInviteRequest request, CancellationToken cancellationToken = default)`
  - `GetMyVendorProfileAsync(CancellationToken cancellationToken = default)`
  - `UpdateMyVendorProfileAsync(UpdateVendorSelfProfileRequest request, CancellationToken cancellationToken = default)`

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Vendor Invitation, Accounts, Venue Approval, and Multi-Venue Isolation

  Scenario: Venue invites a new vendor, vendor accepts single-use link, and nothing is public until approved
    Given an authenticated VenueAdmin on Venue A
    When the admin invites "Sooner Catering" (Catering, chef@soonercatering.example)
    Then a single-use expiring invite is created with a hashed token and an invite notification is logged
    And when the vendor previews and accepts the invite with a password and business profile
    Then a Vendor ApplicationUser (TenantId = null) is created, VenueVendor enters PendingSetup (not visible on storefront), and the invite cannot be reused
    And when the VenueAdmin approves the vendor, ApprovalStatus becomes Approved and IsVisibleOnStorefront becomes true

  Scenario: Expired or revoked invite links are rejected cleanly
    Given a pending VendorInvite whose ExpiresAtUtc is in the past or that was revoked by the venue
    When a user previews or attempts to accept the invite token
    Then the request is rejected with 410 Gone (expired) or 409 Conflict (revoked/used) and no account is created

  Scenario: Existing vendor approved at Venue A can accept an invite at Venue B independently without cross-venue leakage
    Given a Vendor user already Approved at Venue A
    When Venue B sends an invite to the same email and the vendor accepts using their existing password
    Then Venue B's VenueVendor links to the same VendorAccount in PendingSetup while Venue A remains Approved
    And Venue B's admin list never exposes Venue A's private overrides or unapproved status

  Scenario: Venue creates and edits a vendor on their behalf, and suspend/remove hides vendor without altering existing orders
    Given an authenticated VenueAdmin on Venue A
    When the admin creates a venue-managed vendor (no login), edits their profile, approves them, and later removes them
    Then the vendor has ManagedByVenue = true and HasLoginAccount = false, and after removal IsVisibleOnStorefront is false and existing ReservationVendorLeg rows remain intact

  Scenario: Vendor portal isolates self-profile access and renders admin, invite, and vendor UI components cleanly
    Given two vendors at Venue A
    When Vendor 1 accesses GET/PUT /api/vendor/profile
    Then Vendor 1 sees and updates only their own profile, cannot self-approve, and cannot access /api/admin/vendors
    And VenueAdminVendors, VendorInviteAccept, and VendorPortal render with bUnit and localize VenueVendor content with English fallback
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 76 scoped (`slice-76.md`, `Type: UI`, `Risk: High`, service contracts, endpoints, Razor UI pages, Gherkin scenarios)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement service, endpoints, notification/localization hooks, and Razor UI + isolated CSS
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-76.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`qwen3:8b` `16384` + `gemma4:e4b`), Pass-2 audit (`Risk: High`), commit `slice-76`, and refresh `.ai/repo-map.md`
