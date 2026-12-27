# Slice 88: Owner-Level Rollup Reporting Across Locations

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(read-only GET reporting endpoints and Blazor page strictly gated by existing `RequireVenueReadOnly` authorization and `IVenueMembershipService` venue scoping; zero database schema changes or booking mutations)*
- **Owner / Stage**: Stage 2 (Gemini High override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full test suite) -> Stage 6 (`gemma4:e4b` Pass-1 review; `Risk: Low` gate)

---

## 1. Scope & Target Files

### In Scope
- **Shared Reporting Models & Single-Source-of-Truth Service (`OwnerRollupModels.cs`, `OwnerRollupService.cs`, `OwnerRollupEndpoints.cs`)**:
  - Single canonical metric calculation (`VenueReportingMetricsCalculator.ComputeForVenue`) shared identically by BOTH:
    - `GET /api/admin/reports/venue-summary?from=YYYY-MM-DD&to=YYYY-MM-DD` (`RequireVenueReadOnly`): active venue's own bookings and revenue figures.
    - `GET /api/admin/reports/owner-rollup?from=YYYY-MM-DD&to=YYYY-MM-DD` (`RequireVenueReadOnly`): per-venue breakdown + combined totals across all venues the caller is an active member of (or all active venues for Platform Admin).
  - Canonical figures (no second definition of revenue):
    - `BookingCount`: count of non-cancelled `EventReservations` with `EventDate` within `[fromDate, toDate]` (inclusive).
    - `ContractValueCents`: sum of `TotalContractCents` for those counted reservations.
    - `CollectedRevenueCents`: sum of `AmountCents` for `Payments` with `Status == PaymentStatuses.Succeeded` whose effective date (`Reservation.EventDate` when linked, else UTC `CreatedAtUtc` date) falls within `[fromDate, toDate]`.
  - Strict read-only guarantee: GET endpoints only; zero mutation actions on rollup UI or endpoints.
  - Strict staff scoping: `GetOwnerRollupAsync` loads venues exclusively from `IVenueMembershipService.GetUserVenuesAsync(userId)`; staff see only venues they are members of; single-venue users see only their single venue.
- **Read-Only Rollup UI (`VenueAdminRollup.razor`, `VenueAdminRollup.razor.css`, `VenueAdminNav.razor`, `VenueAdminNav.razor.css`)**:
  - `@page "/admin/rollup"` with `@attribute [Authorize(Policy = AppPolicies.RequireVenueReadOnly)]`.
  - Selectable `from` / `to` date-range `GET` filter form, combined totals summary cards, and per-venue read-only table/cards.
  - Explicit click-through links on each venue row (`/admin/pipeline?venue={slug}`, `/admin/payments?venue={slug}`, `/admin?venue={slug}`) that explicitly switch venue context to that location's admin.
  - Multi-venue admin chrome link (`All Locations Rollup`, `data-testid="owner-rollup-link"`) rendered inside `VenueAdminNav.razor`'s `.venue-context-bar` ONLY when `HasMultipleVenues` is true — keeping `[data-testid='venue-admin-nav']` at exactly 13 links and leaving single-venue owners 100% unchanged.

### Out of Scope
- Editing, cancelling, or refunding bookings from the rollup view.
- Cross-owner benchmarks or directory reporting.
- CSV export or custom scheduled email reports (follow-up).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/OwnerRollupModels.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/OwnerRollupService.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/OwnerRollupEndpoints.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminRollup.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminRollup.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/Slice88OwnerRollupTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor.css`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin/rollup` *(verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests; existing Oasis storefront routes untouched)*
- **Scope blocks**: Owner rollup summary cards, date-range filter bar, per-venue read-only table with explicit context-switch click-through links, and `.venue-rollup-link` inside `.venue-context-bar`
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`, `--transition-smooth`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Owner-Level Rollup Reporting Across Locations

  Scenario: Owner rollup combined totals match the exact sum of each location's own per-venue reporting over a selectable date range
    Given an owner with Location A (Oasis Grand Hall) and Location B (Grandview Manor)
    And Location A has bookings and succeeded payments inside Q2 2027 plus a cancelled booking and a Q4 2027 booking
    And Location B has bookings and succeeded payments inside Q2 2027
    When the owner calls GET /api/admin/reports/owner-rollup?from=2027-04-01&to=2027-06-30
    And compares each venue row against GET /api/admin/reports/venue-summary?from=2027-04-01&to=2027-06-30 for each location
    Then each venue row matches its own venue-summary figures identically (same BookingCount, ContractValueCents, CollectedRevenueCents)
    And the combined totals equal the exact sum of Location A and Location B
    And cancelled bookings and out-of-range bookings are excluded

  Scenario: Staff member sees rollup figures ONLY for venues they are a member of
    Given a staff user who is ReadOnly at Location A only (and has no membership at Location B or Location C)
    When the staff user calls GET /api/admin/reports/owner-rollup?from=2027-04-01&to=2027-06-30
    Then the rollup contains ONLY Location A and excludes Location B and Location C

  Scenario: Multi-venue users see the rollup link and explicit venue click-through links while single-venue users see no change
    Given VenueAdminNav rendered for a single-venue owner
    Then no owner-rollup-link is rendered and venue-admin-nav keeps its exact 13 links
    Given VenueAdminNav rendered for a multi-venue owner
    Then owner-rollup-link is rendered pointing to /admin/rollup
    Given VenueAdminRollup rendered with Location A and Location B metrics
    Then it displays read-only totals with explicit context-switch links (?venue=oasis-grand-hall and ?venue=grandview-manor) and zero booking-edit controls
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 88 scoped (`slice-88.md`, `Type: UI`, `Risk: Low`, shared single-source-of-truth venue/rollup metrics, read-only UI, staff scoping, explicit context-switch click-through, Gherkin)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement `OwnerRollupModels`, `OwnerRollupService`, `OwnerRollupEndpoints`, `VenueAdminRollup.razor/.css`, and `VenueAdminNav` multi-venue rollup link
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, deterministic CSS checks ZC1001–ZC1005, and full `dotnet test` (515/515 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local review (`gemma4:e4b` PASS), commit `slice-88`, and refresh `.ai/repo-map.md`
