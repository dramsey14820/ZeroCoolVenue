# Slice 135: Read-Only Share Link

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(new `IEventSheetShareService`, anonymous SHA-256 token lookup, strict `Shareable`-only data projection, venue + couple link generation/revocation/regeneration, and cross-scope/cross-tenant/revoked/expired security boundaries)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` `16384` -> Gemini High Pass-2 Audit)

---

## 1. Scope & Target Files

### In Scope
- **Strict Read-Only Projection Models (`EventSheetShareModels.cs`)**:
  - `ReadOnlyEventSheetViewDto`: `SheetId`, `State`, `EventDate`, `RentalStartLocal`, `RentalEndLocal`, `VenueTimeZoneId`, `PackageNameSnapshot`, `CustomerName`, `FinalGuestCount`, `AllDayNotes`, `LayoutNotes`, `TablesCount`, `TablesType`, `ChairsCount`, `HeadTableStageNotes`, `PrimaryDiagram`, `AdditionalDiagrams`, `UpdatedAtUtc`, `LinkExpiresAtUtc`, `TimelineItems` (`ReadOnlyTimelineItemDto`), `Contacts` (`ReadOnlyContactDto`), `Vendors` (`ReadOnlyVendorSummaryDto`).
  - **Zero `VenueOnly` items, zero non-`Shareable` contacts (excludes `VenueOnly`, `VenueAndCouple`, and `AllParticipants`), zero departed vendors, zero non-`Shareable` vendor day-of contacts, zero conflict warnings/acks, zero pricing/settlement fields, zero edit capabilities.**
  - Link management DTOs: `ReadOnlyShareLinkSummaryDto` (`Id`, `Label`, `CreatedByRole`, `ExpiresAtUtc`, `RevokedAtUtc`, `IsActive`, `CreatedAtUtc`, `CanRevoke`), `CreatedReadOnlyShareLinkDto` (`Id`, `Label`, `RawToken`, `RelativeUrl`, `ExpiresAtUtc`, `CreatedAtUtc`), `CreateReadOnlyShareLinkRequest` (`Label`).
- **Share Service & Endpoints (`EventSheetShareService.cs`, `EventSheetShareEndpoints.cs`)**:
  - **Public Read-Only Read** (`GET /api/event-sheet/share/{token}`): hashes raw token via `EventSheetTokenUtility.HashToken`, queries `EventSheetShareLinks` by `TokenHash`, `Scope == SheetShareLinkScopes.ReadOnly`, `TenantId == resolvedTenantId`, `RevokedAtUtc == null`, and evaluates `ExpiresAtUtc <= nowUtc` in C# (SQLite + PostgreSQL compatible). Returns uniform `404 Not Found` for invalid, empty/oversized, `CoupleEdit`-scoped, revoked, expired, or cross-tenant tokens (zero existence leak).
  - **Default Expiry**: `EventSheetTokenUtility.ComputeEndOfDayUtc(sheet.EventDate, Math.Max(1, ReadOnlyLinkExpiryDaysAfterEvent), sheet.VenueTimeZoneId)` (default 7 days post-event; fallback `nowUtc.AddDays(expiryDays)` if already elapsed). Stores only SHA-256 `TokenHash`; raw token returned once on create/regenerate.
  - **Venue Link Management** (`/api/admin/bookings/{reservationId:guid}/event-sheet/share-links`): `GET` (`RequireVenueReadOnly`) lists all `ReadOnly` links on the sheet; `POST` create, `DELETE /{linkId:guid}` revoke, and `POST /{linkId:guid}/regenerate` (atomically revokes old link preserving label + issues fresh token/expiry) require `RequireVenueAdmin` (`Owner`/`Manager` or PlatformAdmin; `ReadOnly` staff receives `403`). Creating/regenerating on an `Archived` sheet returns `409`; revoking an existing link is always permitted. Rejects `CoupleEdit` link IDs with `404`.
  - **Couple Link Management** (authenticated `VenueCustomer` at `/api/portal/bookings/{reservationId:guid}/event-sheet/share-links` and signed `CoupleEdit` token at `/api/event-sheet/couple/{token}/share-links`): couples can list, create, revoke, and regenerate **only** `ReadOnly` links they created (`CreatedByRole == EventSheetActorRoles.Couple` matching their actor ownership). Attempting to revoke/regenerate a venue-created `ReadOnly` link returns `403 Forbidden`; wrong scope or other booking returns `404 Not Found`.
  - Records `EventSheetChangeLog` (`ReadOnlyLinkCreated`, `ReadOnlyLinkRevoked`) on create/revoke/regenerate.
- **Shared RCL UI & 4-Locale Strings**:
  - `SharedEventSheet.razor`/`.cs`/`.css` at `/event-sheet/share/{Token}`: clearly badged read-only view with zero edit/delete forms, zero warnings, pure CSS Grid/Flexbox using shared design tokens (`ZC1001`–`ZC1005`), localized UI chrome (`en-US`, `es-US`, `bn`, `ne`).
  - Optional Read-Only Share Links panels in `VenueAdminEventSheet.razor`/`.cs` and `CoupleEventSheetView.razor`/`.cs` (resolved via `ServiceProvider.GetService(typeof(IEventSheetShareService))` so existing bUnit tests remain unaffected), visually and textually distinct from Couple Edit Links, supporting Create, Revoke, and Regenerate.

### Out of Scope
- Change log UI / quiet-hours digest emails (Slice 136), printable CSS view / day-of highlight (Slice 137), DST/localization/security audit sweep (Slice 138).

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetConstants.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/EventSheetShareModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetShareService.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetShareService.Couple.cs`
- `src/ZeroCoolVenue.Web/Features/EventSheets/EventSheetShareEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/SharedEventSheet.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/SharedEventSheet.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/SharedEventSheet.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/VenueAdminEventSheet.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/CoupleEventSheetView.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/EventSheets/CoupleEventSheetView.razor.cs`
- `tests/ZeroCoolVenue.Tests/Features/EventSheets/Slice135ReadOnlyShareLinkTests.cs`

---

## 2. Contracts & Endpoints

- **`IEventSheetShareService`**:
  - Public Read: `GetReadOnlySheetByTokenAsync(string token, CancellationToken)`
  - Venue Admin: `GetVenueReadOnlyLinksAsync(Guid reservationId, CancellationToken)`, `CreateVenueReadOnlyLinkAsync(Guid reservationId, CreateReadOnlyShareLinkRequest request, CancellationToken)`, `RevokeVenueReadOnlyLinkAsync(Guid reservationId, Guid linkId, CancellationToken)`, `RegenerateVenueReadOnlyLinkAsync(Guid reservationId, Guid linkId, CancellationToken)`
  - Authenticated Customer: `GetCoupleReadOnlyLinksAsCustomerAsync(Guid reservationId, CancellationToken)`, `CreateCoupleReadOnlyLinkAsCustomerAsync(Guid reservationId, CreateReadOnlyShareLinkRequest request, CancellationToken)`, `RevokeCoupleReadOnlyLinkAsCustomerAsync(Guid reservationId, Guid linkId, CancellationToken)`, `RegenerateCoupleReadOnlyLinkAsCustomerAsync(Guid reservationId, Guid linkId, CancellationToken)`
  - Signed CoupleEdit Token: `GetCoupleReadOnlyLinksByTokenAsync(string coupleToken, CancellationToken)`, `CreateCoupleReadOnlyLinkByTokenAsync(string coupleToken, CreateReadOnlyShareLinkRequest request, CancellationToken)`, `RevokeCoupleReadOnlyLinkByTokenAsync(string coupleToken, Guid linkId, CancellationToken)`, `RegenerateCoupleReadOnlyLinkByTokenAsync(string coupleToken, Guid linkId, CancellationToken)`
- **Verification**: `verify-slice.ps1 -SlicePath .ai\slices\slice-135.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, CSS checks `ZC1001`–`ZC1005`).

---

## 3. Gherkin Acceptance Criteria

```gherkin
Feature: Read-Only Share Link

  Scenario: Public read-only token returns strictly shared timeline, Shareable-only contacts, and active vendors without leaks
    Given a booking with a Shared item, a VenueOnly item, contacts with VenueOnly/VenueAndCouple/AllParticipants/Shareable visibilities, an active vendor with AllParticipants contact, an active vendor with Shareable contact, and a departed vendor
    When a venue manager creates a ReadOnly share link (SHA-256 TokenHash only, 7-day post-event default expiry) and an anonymous viewer calls GetReadOnlySheetByTokenAsync
    Then the response includes only Shared timeline items, ONLY Shareable contacts, active vendors with day-of contact populated ONLY for Shareable visibility, and zero VenueOnly/departed/warning/pricing data

  Scenario: Invalid, expired, revoked, cross-tenant, and CoupleEdit-scoped tokens all return uniform 404 Not Found
    Given a valid ReadOnly link, a CoupleEdit link on the same sheet, an expired ReadOnly link, a revoked ReadOnly link, and a ReadOnly link on another tenant
    When an anonymous caller requests GetReadOnlySheetByTokenAsync with an unknown token, CoupleEdit token, expired token, revoked token, or cross-tenant token
    Then every request returns 404 Not Found with the same generic error message

  Scenario: Venue regenerates and revokes ReadOnly links while enforcing ReadOnly staff restrictions and scope isolation
    Given a venue manager creates a ReadOnly link with label "Wedding Party"
    When the venue manager calls RegenerateVenueReadOnlyLinkAsync
    Then the old token immediately returns 404, a new active token with the same label succeeds, and attempting to revoke a CoupleEdit link ID via the ReadOnly endpoint returns 404
    When VenueReadOnly staff attempts to create, revoke, or regenerate a ReadOnly link
    Then the service returns 403 Forbidden

  Scenario: Couple generates, revokes, and regenerates only ReadOnly links they created (authenticated customer and CoupleEdit link)
    Given a venue-created ReadOnly link and a couple-created ReadOnly link on Booking 1
    When the authenticated VenueCustomer or CoupleEdit link holder lists ReadOnly links
    Then they see only the ReadOnly links they created and can revoke or regenerate their own link
    When the couple attempts to revoke or regenerate the venue-created ReadOnly link
    Then the service returns 403 Forbidden

  Scenario: SharedEventSheet, VenueAdminEventSheet, and CoupleEventSheetView render distinct read-only UI and 4-locale strings
    Given SharedEventSheet rendered via bUnit for a valid token and for an invalid token, plus VenueAdminEventSheet and CoupleEventSheetView with IEventSheetShareService registered
    Then SharedEventSheet displays the read-only badge with zero edit controls, VenueAdminEventSheet distinguishes Read-Only Share Links from Couple Edit Links, CoupleEventSheetView manages couple Read-Only links, and all new UI keys resolve across en-US, es-US, bn, and ne
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice mini-spec scoped (`slice-135.md`)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement models, share service, endpoints, `Program.cs`, localization keys, and Shared RCL views/panels
- [x] **Stage 5 (Gate)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-135.md -SkipVisual`
- [x] **Stage 6 (Review)**: Pass-1 multi-family local reviews (`qwen3:8b` + `gemma4:e4b`, `16384`) + Pass-2 Gemini High Security Audit
- [x] **Handoff**: Mark `Status: Done`, run `.\.ai\update-repo-map.ps1`, stage slice files + `.ai/repo-map.md` + `.ai/ledger.csv`, `git commit`, and `git push`
