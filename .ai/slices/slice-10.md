# Slice 10: Pluggable Calendar Sync Providers (Google Calendar & Microsoft 365 / Graph + Stub)

- **Status**: `Done`
- **Risk**: `High` *(Adds external HTTP calendar providers `GoogleCalendarProvider` & `MicrosoftGraphCalendarProvider`, `IDataProtector` token encryption in `Tenant.ProviderConfigJson`, new `ICalendarSyncService` contract, `/api/admin/calendar/*` RBAC endpoints, `/admin/calendar` UI, and live integration with `TourSlotEngine` / `TourBookingService` -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Implementation & Verification) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Implement pluggable calendar provider infrastructure (`Infrastructure/Providers/Calendar/`):
  - `ICalendarProvider` supporting **Stub** (deterministic in-memory busy-slot & event store for local dev and automated tests), **GoogleCalendar** (Google Calendar REST API v3 `freeBusy` & `events` via `IHttpClientFactory`), and **MicrosoftGraph** (Microsoft 365 Graph API v1.0 `calendarView` & `events` via `IHttpClientFactory`).
  - `ICalendarProviderFactory` resolving per-tenant providers from `Tenant.ProviderConfigJson` (`"Calendar"` section), decrypting `ProtectedAccessToken` via ASP.NET Core Data Protection (`ZeroCoolVenue.TenantCalendarSecrets.v1`), and falling back to platform `CalendarOptions`.
  - Platform-configured API base URLs in `CalendarOptions` (never tenant-supplied) and `Uri.EscapeDataString` path encoding to prevent SSRF/path injection.
- Implement `ICalendarSyncService` / `CalendarSyncService` scoped strictly to `_tenantContext.TenantId`:
  - Read redacted config (`HasAccessToken` boolean only; never returns plaintext tokens) and update per-tenant calendar config (merging `"Calendar"` into `Tenant.ProviderConfigJson` without disturbing `"Storage"` or `"Notifications"`).
  - Query external busy slots (`GetBusySlotsAsync`), sync confirmed tour events (`SyncTourBookedAsync`), remove cancelled tour events (`DeleteSyncedEventAsync`), and verify connectivity (`TestConnectionAsync`).
- Wire `ICalendarSyncService` into Slice 09 (`TourSlotEngine` & `TourBookingService`):
  - Slots overlapping external calendar busy intervals are marked `IsAvailable = false` with `UnavailableReason = "ExternalCalendarBusy"`.
  - Confirmed tour bookings post-commit sync to the tenant's calendar provider and persist `TourBooking.ExternalCalendarEventId` (gracefully degrading without rolling back the booking on external API failure).
  - Cancelling a tour booking removes the synced external calendar event (best-effort).
- Expose `CalendarEndpoints` (`/api/admin/calendar`, `AppPolicies.RequireVenueAdmin`): `GET /config`, `PUT /config`, `POST /test`.
- Build Shared UI Static SSR page `VenueAdminCalendar.razor` & `VenueAdminCalendar.razor.css` (`/admin/calendar`, `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`), pure CSS Grid/Flexbox, mobile-first, `ICalendarSyncService` injection only.

### Out of Scope
- Interactive OAuth 2.0 consent redirect flows and background refresh-token rotation workers (tokens/credentials are configured per tenant and encrypted at rest in v1).
- Event reservation calendar sync (wired in Slice 11/12 when `EventReservations` are introduced).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Calendar/CalendarModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Calendar/VenueAdminCalendar.razor` & `VenueAdminCalendar.razor.css`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Calendar/CalendarContracts.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Calendar/StubCalendarProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Calendar/GoogleCalendarProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Calendar/MicrosoftGraphCalendarProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Calendar/CalendarProviderFactory.cs`
  - `src/ZeroCoolVenue.Web/Features/Calendar/CalendarSyncService.cs`
  - `src/ZeroCoolVenue.Web/Features/Calendar/CalendarEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Providers/Calendar/CalendarProviderTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Calendar/CalendarEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Calendar/VenueAdminCalendarTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Tours/TourModels.cs` *(add `ExternalCalendarBusy` unavailable reason constant)*
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Calendar`)*
  - `src/ZeroCoolVenue.Web/Features/Tours/TourSlotEngine.cs` *(support optional `externalBusySlots` overlap checks)*
  - `src/ZeroCoolVenue.Web/Features/Tours/TourBookingService.cs` *(query external busy slots, sync booked tours -> `ExternalCalendarEventId`, delete on cancel)*
  - `src/ZeroCoolVenue.Web/appsettings.json` *(add `Calendar` config section)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(configure `CalendarOptions`, register `HttpClient`, `ICalendarProviderFactory`, `ICalendarSyncService`, call `app.MapCalendarEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / Validation Rules

### Shared UI Contracts (`ZeroCoolVenue.Shared.UI.Features.Calendar`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Calendar;

public static class CalendarProviders
{
    public const string Stub = "Stub";
    public const string GoogleCalendar = "GoogleCalendar";
    public const string MicrosoftGraph = "MicrosoftGraph";
}

public sealed record CalendarBusySlot(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string? Summary = null);

public sealed record CalendarEventRequest(
    string Title,
    string Description,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    string TimeZoneId,
    string? Location = null,
    string? AttendeeEmail = null,
    string? AttendeeName = null);

public sealed record CalendarConfigResponse(
    string Provider,
    string? CalendarId,
    bool SyncBusySlots,
    bool SyncConfirmedTours,
    bool HasAccessToken);

public sealed record UpdateCalendarConfigRequest(
    string Provider,
    string? CalendarId,
    bool SyncBusySlots,
    bool SyncConfirmedTours,
    string? AccessToken);

public sealed record CalendarSyncEventResponse(
    string Provider,
    bool Synced,
    string? ExternalEventId = null,
    string? ErrorMessage = null);

public sealed record CalendarTestConnectionResponse(
    string Provider,
    bool Succeeded,
    int BusySlotCount,
    string? ErrorMessage,
    DateTimeOffset TestedAtUtc);

public sealed record CalendarResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static CalendarResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static CalendarResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static CalendarResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static CalendarResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record CalendarResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ICalendarSyncService
{
    Task<CalendarResult<CalendarConfigResponse>> GetConfigAsync(CancellationToken cancellationToken = default);
    Task<CalendarResult<CalendarConfigResponse>> UpdateConfigAsync(UpdateCalendarConfigRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CalendarBusySlot>> GetBusySlotsAsync(DateTimeOffset rangeStartUtc, DateTimeOffset rangeEndUtc, CancellationToken cancellationToken = default);
    Task<CalendarSyncEventResponse> SyncTourBookedAsync(CalendarEventRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteSyncedEventAsync(string externalEventId, CancellationToken cancellationToken = default);
    Task<CalendarResult<CalendarTestConnectionResponse>> TestConnectionAsync(CancellationToken cancellationToken = default);
}
```

### Validation Rules
- `Provider` must be `Stub`, `GoogleCalendar`, or `MicrosoftGraph`.
- When `Provider` is `GoogleCalendar` or `MicrosoftGraph`, require non-empty `CalendarId` (max 256 chars, no CR/LF) and `AccessToken` (either supplied or already encrypted in `Tenant.ProviderConfigJson`).
- Encrypt `AccessToken` via `IDataProtectionProvider.CreateProtector("ZeroCoolVenue.TenantCalendarSecrets.v1")`. Never return plaintext tokens in API/UI responses or logs.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Pluggable Calendar Sync Providers (Google Calendar, Microsoft Graph, Stub)

  Scenario: Per-tenant calendar config encrypts access token and preserves Storage and Notifications sections
    Given an active tenant "Oasis Grand Hall" with existing "Storage" and "Notifications" sections in ProviderConfigJson and an authenticated VenueAdmin
    When the VenueAdmin sends PUT "/api/admin/calendar/config" with Provider = "GoogleCalendar", CalendarId = "oasis@group.calendar.google.com", and an AccessToken
    Then GET "/api/admin/calendar/config" returns Provider = "GoogleCalendar", CalendarId = "oasis@group.calendar.google.com", and HasAccessToken = true without the raw token
    And the raw Tenant.ProviderConfigJson does not contain the plaintext token and preserves "Storage" and "Notifications"

  Scenario: Invalid provider or missing credentials returns 400 Bad Request
    Given an authenticated VenueAdmin on host "oasisgrandhall.com"
    When the VenueAdmin sends PUT "/api/admin/calendar/config" with Provider = "MicrosoftGraph" and no AccessToken or an unsupported Provider "Yahoo"
    Then the response is 400 Bad Request and tenant configuration is not modified

  Scenario: GoogleCalendarProvider and MicrosoftGraphCalendarProvider parse busy slots and create/delete events over HTTP
    Given mocked HTTP handlers for Google Calendar API v3 and Microsoft Graph v1.0
    When GetBusySlotsAsync, CreateEventAsync, and DeleteEventAsync are called on each provider
    Then each provider sends properly authorized requests, parses busy time ranges in UTC, and returns the external event ID on creation

  Scenario: External calendar busy slots block overlapping tour slots and confirmed tours persist ExternalCalendarEventId
    Given Oasis Grand Hall configured with Stub calendar provider having an external busy block from 11:00 AM to 12:00 PM local time on Friday
    When GET "/api/tours/slots?date=2026-12-04" is called
    Then the 11:00 AM slot is marked IsAvailable = false with UnavailableReason = "ExternalCalendarBusy"
    When a visitor books the open 12:00 PM slot via POST "/api/tours/book"
    Then the saved TourBooking stores a non-empty ExternalCalendarEventId
    And cancelling the tour removes the synced event from the calendar provider

  Scenario: Anonymous, VenueCustomer, and cross-tenant VenueAdmin callers are blocked from /api/admin/calendar
    Given an anonymous client and a VenueAdmin of Grandview Manor
    When each calls GET "/api/admin/calendar/config" on host "oasisgrandhall.com"
    Then the anonymous client receives 401 Unauthorized and the Grandview Manor VenueAdmin receives 403 Forbidden

  Scenario: VenueAdminCalendar renders active provider badge, config form, and saved-token indicator via ICalendarSyncService
    Given ICalendarSyncService returns Provider = "GoogleCalendar", CalendarId = "oasis@group.calendar.google.com", HasAccessToken = true
    When VenueAdminCalendar is rendered in bUnit
    Then it renders the "GoogleCalendar" badge, calendar ID, encrypted saved indicator, and Test Calendar Connection button
```

---

## 4. Implementation Subtasks

- [x] **Red/Green**: Implement `CalendarModels`, `CalendarContracts`, `StubCalendarProvider`, `GoogleCalendarProvider`, `MicrosoftGraphCalendarProvider`, `CalendarProviderFactory`, `CalendarSyncService`, `CalendarEndpoints`, `TourSlotEngine`/`TourBookingService` sync integration, `VenueAdminCalendar.razor`, `appsettings.json`, and `Program.cs` wiring
- [x] **Tests**: Add `CalendarProviderTests`, `CalendarEndpointsTests`, and `VenueAdminCalendarTests` covering all 6 Gherkin scenarios
- [x] **Verify**: Pass `dotnet build -warnaserror` (0 warnings/0 errors) and `dotnet test` (80/80 passing)
- [x] **Audit & Post-Commit**: Reviewed diff (`Risk: High` — **PASS**), marked Slice 10 `Done`, and refreshed `.ai/repo-map.md`
