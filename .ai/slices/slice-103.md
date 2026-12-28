# Slice 103: Vendor Self-Registration, Vendor Business Dashboard, Venue Marketplace Browser & Email Approval Pages (UI)

- **Type**: `UI` (no production reference page exists for these new platform pages -> standard Stages 2-6 with bUnit + deterministic CSS checks, same path as Slice 99)
- **Status**: `Done`
- **Risk**: `Low` (pure Blazor UI over the already-audited Slice 100/101/102 services; no new data, auth, or endpoints)
- **Owner / Stage**: Stage 2 (Sonnet 5.5 High) -> Stage 3 (`qwen2.5-coder:7b`) -> Stage 4 (Sonnet 5.5 High) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + build + tests) -> Stage 6 Pass-1 (`qwen3:8b`)

---

## 1. Scope & Target Files

### In Scope
1. **`/register-vendor`** (`RegisterVendor`, static SSR form like `VendorInviteAccept` so the auth cookie is issued): business/contact/email/password/category/service-area/price-tier, calls `IVendorMarketplaceService.RegisterVendorAsync`, redirects to `/vendor/dashboard`.
2. **Vendor Business Dashboard** (`[Authorize(Policy = AppPolicies.RequireVendorAccount)]`, `InteractiveServer`, shared `VendorBusinessNav`):
   - `/vendor/dashboard` Overview: stats (approved venues, pending invites, portfolio items, marketplace listing) + upcoming booked events (`IVendorAvailabilityService.GetMyCalendarMonthAsync`).
   - `/vendor/dashboard/profile`: marketplace profile form (`UpdateMyProfileAsync`, listing toggle) + portfolio gallery upload/delete (`UploadPortfolioMediaAsync`/`DeletePortfolioMediaAsync`).
   - `/vendor/dashboard/availability`: weekly schedule editor (`UpdateMyWeeklyScheduleAsync`) + month calendar grid with per-day state, prev/next month, date override editor (`UpsertMyOverrideAsync`/`DeleteMyOverrideAsync`).
   - `/vendor/dashboard/connections`: browse active venues (`BrowseActiveVenuesAsync`), apply to selected venues (`ApplyToVenuesAsync`), list connections, accept/decline incoming invites (`RespondAsVendorAsync`), cancel pending applications (`CancelConnectionRequestAsync`).
3. **Email token response page** (`ConnectionTokenRespond`, `AllowAnonymous`, `InteractiveServer`, routes `/vendor/connections/respond` and `/admin/vendors/connections/respond`): `PreviewConnectionTokenAsync` then Approve/Decline via `RespondByTokenAsync`; shows 404/409/410/403 messages.
4. **Venue Admin Marketplace Browser** (`/admin/vendors/marketplace`, `RequireVenueAdmin`, `InteractiveServer`): filters (category/search/city/state) via `BrowseMarketplaceVendorsAsync`, vendor cards with portfolio thumbnails + invite (`InviteMarketplaceVendorAsync`), venue connection list with approve/decline (`RespondAsVenueAdminAsync`) and cancel invite.
5. **Entry points**: `PlatformLanding` hero + `PlatformHeader` "Join as Vendor" links, `VenueAdminVendors` "Browse Vendor Marketplace" link (not in `VenueAdminNav`), `VendorPortal` error callout linking to `/vendor/dashboard`.

### Out of Scope
- MFA (Slices 104-105), new endpoints/services, vendor offerings/pricing authoring, iCal sync.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/MarketplacePageShell.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/MarketplacePageShell.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/RegisterVendor.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/RegisterVendor.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorBusinessNav.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorBusinessNav.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorBusinessDashboard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorMarketplaceProfile.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorMarketplaceProfile.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorAvailabilityCalendar.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorAvailabilityCalendar.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorConnections.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorConnections.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/ConnectionTokenRespond.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/ConnectionTokenRespond.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorMarketplace.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendorMarketplace.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice103VendorBusinessUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Platform/PlatformLanding.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/PlatformHeader.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VenueAdminVendors.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorPortal.razor`

---

## 2. Contracts Used (all already exist; inject interfaces only)
`IVendorMarketplaceService`, `IVendorConnectionService`, `IVendorAvailabilityService` (`ZeroCoolVenue.Shared.UI.Features.Vendors`), `TimeProvider`, `NavigationManager`. DTOs: `VendorSelfRegisterRequest`, `VendorMarketplaceProfileDto`, `VendorPortfolioMediaDto`, `MarketplaceVendorDirectoryItemDto`, `MarketplaceVenueOptionDto`, `VendorConnectionRequestDto`, `VendorConnectionTokenPreviewDto`, `VendorAvailabilityScheduleResponse`, `VendorCalendarMonthResponse`, `VendorCalendarDayDto`. Results are `VendorResult<T>` (`Succeeded`, `StatusCode`, `ErrorMessage`, `Value`).

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Vendor marketplace UI

  Scenario: Vendor self-registers from /register-vendor
    Given the register-vendor form is rendered
    When the vendor fills required fields, accepts terms and submits
    Then RegisterVendorAsync is called with the entered business, email and category
    And the page navigates to /vendor/dashboard
    And a failed registration shows the service error in an alert

  Scenario: Vendor dashboard overview shows business status
    Given a vendor with 1 approved venue, 1 pending invite and 2 portfolio items
    When /vendor/dashboard renders
    Then the stat tiles show those counts and the nav links to Profile, Availability and Connections

  Scenario: Vendor manages availability
    Given the availability page is rendered for the current month
    When the vendor unchecks Monday and saves the weekly schedule
    Then UpdateMyWeeklyScheduleAsync receives Monday IsAvailable = false
    And calendar days render with data-state from the service reasons
    And saving a date override calls UpsertMyOverrideAsync, removing it calls DeleteMyOverrideAsync

  Scenario: Vendor applies to venues and answers invites
    Given active venues and one incoming venue invite exist
    When the vendor selects a venue and submits the application
    Then ApplyToVenuesAsync receives the selected TenantId
    And accepting the invite calls RespondAsVendorAsync with Approve = true

  Scenario: Email approval link page
    Given a valid VendorToVenue token
    When ConnectionTokenRespond renders and the owner clicks Approve
    Then RespondByTokenAsync is called with the token and Approve = true and the result message is shown
    And a 410 preview shows an expired-link message with no action buttons

  Scenario: Venue admin browses the marketplace and invites a vendor
    Given listed marketplace vendors and a pending vendor application
    When the venue admin opens /admin/vendors/marketplace and clicks Invite
    Then InviteMarketplaceVendorAsync is called with that vendor id
    And Approve on the application calls RespondAsVenueAdminAsync with Approve = true
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 103 mini-spec written (`Type: UI`, `Risk: Low`)
- [x] **Stage 3 (Red)**: bUnit tests via local Ollama (`qwen2.5-coder:7b`)
- [x] **Stage 4 (Green)**: Implement pages, nav, entry-point links, pure-CSS token styles
- [x] **Stage 5 (Verify)**: `verify-slice.ps1 -CssChecksOnly` (21/21 green), Release `-warnaserror` build (0 warnings), full `dotnet test` (584/584 green)
- [x] **Stage 6 (Review)**: Pass-1 `qwen3:8b` (`0 High findings`); Low risk -> no Pass-2 required
- [x] **Post-Commit**: commit + `.\.ai\update-repo-map.ps1`
