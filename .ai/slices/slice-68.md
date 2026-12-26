# Slice 68: Hamburger Utility Icon, Auth-Aware Header Menus with Sign Out, and Admin/SuperAdmin Chrome Cleanup (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(presentation only; reuses `POST /logout` and `AuthNavigationHelper` from slice 67; no new services, data access or auth rules)*
- **Track**: Hybrid UI. `/` locked Oasis header parity is protected because `.site-utility` stays in `ui.config.json` `hideSelectors` and anonymous rendering of the header is unchanged. Account/admin chrome has no reference site and is verified by bUnit + deterministic CSS checks (`verify-slice.ps1 -SkipVisual`).
- **Owner / Stage**: Stage 2 + Stage 4 in chat (Claude Sonnet, user-selected) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 Pass-1 local review

---

## 1. Scope & Target Files

### In Scope
1. Utility trigger in `SiteHeader` uses a 3-bar hamburger icon instead of a user silhouette (`site-utility__icon` class and `Account` sr-only text preserved).
2. Signed-in users (`Administrator`, `VenueAdmin`, `VenueCustomer`):
   - Utility menu and mobile drawer hide `Sign In` (`/login`, `/register`) and `/portal` links and instead show an account panel: display name, email, role label, dashboard link and a `Sign Out` form (`POST /logout`).
   - Anonymous rendering is unchanged (`Availability`, `Portal`, `Sign In`).
3. `Book a Tour` primary CTA (desktop header and mobile drawer) is hidden on `/admin*` and `/superadmin*`.
4. `PlatformHeader`: hides `Sign In` when signed in and hides `Request a Demo` when signed in or on `/superadmin*`; shows the account panel (name, role, dashboard link, `Sign Out`).

### Out of Scope
- Login/redirect logic (slice 67), storefront page content, footer, theming tokens.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Layout/AccountMenu.cs` *(new: `AccountMenuUser` + `AccountMenuHelper`)*
- `src/ZeroCoolVenue.Shared.UI/Layout/AccountPanel.razor` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Layout/AccountPanel.razor.css` *(new)*
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteHeader.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/PlatformHeader.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/PlatformHeader.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
- `tests/ZeroCoolVenue.Tests/Layout/AccountMenuUiTests.cs` *(new)*

---

## 2. Behavior

```gherkin
Feature: Auth-aware header chrome

  Scenario: Hamburger icon replaces the user icon
    Given the venue header renders
    Then the utility trigger svg contains three horizontal lines and no circle

  Scenario: Signed-in customer sees account info and Sign Out instead of Sign In
    Given a VenueCustomer is authenticated
    When the venue layout renders
    Then the utility menu shows the user's name and a "Sign Out" button posting to "/logout"
    And no "Sign In" link is present and a "My Portal" link points to "/portal"

  Scenario: Venue admin does not see Book a Tour on admin routes
    Given a VenueAdmin is authenticated and the route is "/admin/pages"
    Then the primary CTA "Book a Tour" is not rendered in the header or mobile drawer

  Scenario: Platform administrator on /superadmin sees account info, not Sign In or Request a Demo
    Given an Administrator is authenticated on the platform root at "/superadmin"
    Then the platform header shows the name, a "Sign Out" button and neither "Sign In" nor "Request a Demo"

  Scenario: Anonymous users are unchanged
    Given no user is authenticated
    Then the utility menu lists "Availability", "Portal", "Sign In" and the CTA is "Book a Tour"
```

---

## 4. Subtasks

- [x] Stage 3 (Red): bUnit tests
- [x] Stage 4: implement (Claude Sonnet)
- [x] Stage 5: `verify-slice.ps1 -SlicePath .ai\slices\slice-68.md -SkipVisual`
- [x] Pass-1 local review (`qwen3:8b` 0 High, `gemma4:e4b` PASS at `16384`)
- [x] Pass-2 audit (Gemini High — user switch: PASS)
