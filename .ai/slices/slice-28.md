# Slice 28: Book a Tour (`/book-a-tour`) Visual Parity & Interactive Slot Selection

- **Status**: `Done`
- **Risk**: `Low` *(Storefront Razor & CSS UI slice in `BookTour.razor` / `BookTour.razor.css` using existing `ITourBookingService` and `IStorefrontCatalogService`; no auth, SQL, or `I*Service` contract changes -> Pass-1 local review sufficient)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- **Borderless Editorial Header (`BookTour.razor`, `BookTour.razor.css`)**:
  - Remove border, card background, and border-radius from `.tour-hero` so it renders cleanly on the page background.
  - Change the `<h1>` heading from `"Book a Private Tour"` to `"Choose a venue walkthrough that fits your schedule."`.
- **Rounded Original Card Borders (`BookTour.razor.css`)**:
  - Style `.panel` cards to match `oasisgrandhall.com`'s `.page-card`: `border-radius: var(--card-radius, 28px)` (`20px` on `<= 720px` mobile), `border: 1px solid rgba(10, 10, 10, 0.12)`, `background: #ffffff`, `box-shadow: 0 18px 46px rgba(0, 0, 0, 0.08)`, `padding: clamp(20px, 3vw, 28px)`.
- **Card 1 (`1. Choose Date & Time`)**:
  - Enable `@rendermode Microsoft.AspNetCore.Components.Web.RenderMode.InteractiveServer` on `BookTour.razor`.
  - Remove the `"Check Slots"` submit button; changing `<input id="tour-date" type="date">` immediately invokes `HandleDateChangedAsync` to load slots for the selected date (preserving `[SupplyParameterFromQuery(Name = "date")]` for deep links like `/book-a-tour?date=2026-12-07`).
  - Display the selected date with the **day of the week** (e.g., `Monday, December 7, 2026`) alongside the Tour Date picker.
  - Replace raw IANA timezone IDs such as `America/Chicago` with friendly labels (`Central Time`, `Eastern Time`, `Mountain Time`, `Pacific Time`) in both the slot rules note and the hero tour-hours summary.
  - Render each time slot as a clickable `<button type="button">` (`slot-chip`) with `.slot-chip--selected` active state and `aria-pressed` (unavailable slots stay `disabled`).
- **Card 2 (`2. Reserve Your Appointment`)**:
  - Remove the `<InputSelect id="tour-slot">` dropdown for Available Time Slot.
  - Render a **"Your Visit"** summary card (`.tour-selection-current`) displaying the selected date (with day of week) and selected time slot (e.g., `Monday, December 7, 2026 · 11:00 AM – 12:00 PM`).
  - Apply `oasisgrandhall.com` form styles using `::deep` for Blazor `InputText`/`InputDate`/`InputTextArea`: uppercase tracked labels (`0.82rem`, `letter-spacing: 0.08em`, `text-transform: uppercase`), `18px` rounded borders, `14px 16px` padding, `min-height: 48px`, `150px` textarea height, and `18px` form/grid gaps.
  - Add generous spacing (`.form-actions` with `margin-top: 0.75rem`) between the `Notes` field and the **`Confirm Private Tour`** submit button (`.btn-luxury`).
- **Automated Tests (`BookTourUiTests.cs`)**:
  - Update and expand bUnit + stylesheet assertions covering the new heading, friendly `Central Time` display, day-of-week readout, interactive slot selection updating `"Your Visit"`, absence of `"Check Slots"` and `<select id="tour-slot">`, and borderless hero / rounded card CSS rules.

### Out of Scope
- Modifying `ITourBookingService`, `TourBookingService`, or `TourSlotEngine`.
- Changing `VenueAdminTours.razor`.

### Target Files
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Tours/BookTourUiTests.cs`

---

## 2. Data Contracts / Technical Spec

### Required Namespaces & Packages
- `BookTour.razor`: `@using System.Globalization`, `@rendermode Microsoft.AspNetCore.Components.Web.RenderMode.InteractiveServer`.
- `BookTourUiTests.cs`: `Bunit`, `FluentAssertions`, `Microsoft.Extensions.DependencyInjection`, `NSubstitute`, `System.IO`, `Xunit`.

### Friendly Timezone Helper (`BookTour.razor`)
```csharp
private static string FormatTimeZoneLabel(string? timeZoneId)
{
    if (string.IsNullOrWhiteSpace(timeZoneId))
    {
        return "Local Time";
    }

    return timeZoneId.Trim() switch
    {
        "America/Chicago" or "Central Standard Time" => "Central Time",
        "America/New_York" or "Eastern Standard Time" => "Eastern Time",
        "America/Denver" or "Mountain Standard Time" => "Mountain Time",
        "America/Los_Angeles" or "Pacific Standard Time" => "Pacific Time",
        var other => other
    };
}
```
- Also normalize any IANA ID inside `_profile.TourHoursSummary` (e.g., replacing `America/Chicago` with `Central Time`).

### Interactive Slot Selection Contract (`BookTour.razor`)
- Private `_bookingInput = new BookTourInput();` (replace `[SupplyParameterFromForm]` and `method="post"` on `<EditForm>` since component uses `InteractiveServer`).
- `HandleDateChangedAsync(ChangeEventArgs args)`: parses `yyyy-MM-dd`, updates `_selectedDate`, clears previous selection, and awaits `LoadSlotsAsync()`.
- `SelectSlot(TourSlotResponse slot)`: if `slot.IsAvailable`, sets `_bookingInput.TourStartUtcIso = slot.StartUtc.ToString("O", CultureInfo.InvariantCulture)`.
- `SelectedSlot`: `_daySlots?.Slots.FirstOrDefault(s => s.IsAvailable && string.Equals(s.StartUtc.ToString("O", CultureInfo.InvariantCulture), _bookingInput.TourStartUtcIso, StringComparison.Ordinal))`.
- Card 2 `"Your Visit"` summary block (`.tour-selection-current`) displays:
  - Label: `Your Visit`
  - Selected date & time: `@_selectedDate.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture)` + `·` + `@($"{selectedSlot.LocalStartLabel} – {selectedSlot.LocalEndLabel}")`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Book a Tour Visual Parity and Interactive Slot Selection

  Scenario: Book a Tour renders borderless editorial header, friendly timezone, and day-of-week date display
    Given available tour slots on 2026-12-07 in America/Chicago
    When BookTour renders with date query 2026-12-07
    Then the heading reads "Choose a venue walkthrough that fits your schedule."
    And the Tour Date section displays "Monday, December 7, 2026"
    And the page displays "Central Time" instead of "America/Chicago"
    And there is no "Check Slots" button

  Scenario: Selecting a time slot in Card 1 updates the Your Visit summary in Card 2 without a dropdown
    Given available tour slots at 11:00 AM - 12:00 PM and 1:00 PM - 2:00 PM
    When BookTour renders and the user clicks the 1:00 PM - 2:00 PM slot button in Card 1
    Then there is no select dropdown with id "tour-slot"
    And the "Your Visit" summary in Card 2 displays "Monday, December 7, 2026" and "1:00 PM – 2:00 PM"

  Scenario: BookTour stylesheet uses borderless hero, rounded cards, original form styles, and button spacing
    Given BookTour.razor.css is compiled in ZeroCoolVenue.Shared.UI
    When inspecting BookTour.razor.css
    Then .tour-hero has no border
    And .panel uses var(--card-radius, 28px) rounded borders
    And form inputs use ::deep with 18px border-radius and uppercase labels
    And .form-actions adds top margin above the Confirm Private Tour button
```

---

## 4. Implementation Subtasks

- [x] **Red**: Update and expand bUnit & stylesheet tests in `BookTourUiTests.cs` (`qwen2.5-coder:7b`)
- [x] **Green**: Implement `BookTour.razor` and `BookTour.razor.css` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Escalated after staged diff exceeded 8192-token local ceiling; audited directly in Gemini (PASS)
- [x] **Pass-2 Audit**: PASS — verified borderless hero, rounded cards, InteractiveServer date/slot selection, Your Visit summary, friendly Central Time label, original form styling, and button spacing
