# Slice 38: Book a Tour Page (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

---

## 1. Scope & Target Files

### In Scope
- Match the `/book-a-tour` page sections (`Book a Tour` Hero and `At a Glance / Find Your Tour Date` booking section) across:
  - **mobile (375px)**: Hero `y=84 h=530`, Booking section `y=614 h=1953`
  - **tablet (768px)**: Hero `y=118 h=387`, Booking section `y=505 h=1695`
  - **desktop (1280px)**: Hero `y=118 h=516`, Booking section `y=634 h=858`
- Keep target files scoped to the Book a Tour component, its isolated stylesheet, and `MainLayout` subpage shell framing so local `ui-loop.ps1` calls stay well within the 8,192-token budget.
- Preserve existing `<StorefrontSeoHead>` (`CanonicalPath="/book-a-tour"`, `IncludeEventVenueJsonLd="false"`), interactive slot selection & booking `EditForm`, graceful error state (`role="alert"`), confirmation card (`role="status"`), and all `BookTourUiTests` expectations:
  - `h1#book-tour-heading` text `"Choose a venue walkthrough that fits your schedule."`
  - Friendly timezone label (`Central Time`, never raw `America/Chicago`), full day-of-week date label, no `"Check Slots"` button, no `select#tour-slot` dropdown
  - Clickable `button.slot-chip--available` slots updating `.tour-selection-current` (`Your Visit` summary)
  - Existing CSS assertions in `BookTourUiTests`: `.tour-hero` (`border: none;`), `border-radius: var(--card-radius, 28px);`, `::deep input`, `border-radius: 18px;`, `.form-field label` (`text-transform: uppercase;`), `.form-actions`.

### Out of Scope
- Site header (`SiteHeader`), site footer (`SiteFooter`), Home (`/`), other storefront routes (`/about`, `/gallery`, `/weddings-events`, `/payment`), and backend services (`ITourBookingService`, `TourSlotEngine`) or DTOs.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/book-a-tour`
- **Scope blocks**: `2,3` (desktop; blocks `3,4` on mobile/tablet due to mobile nav overlay button)
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens**: `--color-white`, `--color-emerald-green`, `--color-burgundy-wine`, `--color-champagne-gold`, `--color-black`, `--color-ink-soft`, `--color-line`, `--color-line-soft`, `--color-surface-gold`, `--color-surface-cream`, `--font-heading`, `--font-body`, `--shadow-soft`, `--radius-card`, `--radius-pill`, `--shell`, `--shell-gutter`

---

## 3. Behavior *(preserved interactive bUnit scenarios)*

```gherkin
Feature: Book a Tour Interactive Flow
  Scenario: Initial render shows friendly schedule and available/booked slots
    Given available and booked tour slots for a selected date in America/Chicago
    When the user visits /book-a-tour
    Then the page displays "Choose a venue walkthrough that fits your schedule." with "Central Time" and slot chips

  Scenario: Selecting an available slot updates the Your Visit summary
    Given multiple available tour slot chips are rendered
    When the user clicks another available slot chip
    Then the ".tour-selection-current" summary updates to show the newly selected time window
```

---

## 4. Subtasks

- [x] **U2**: slice scoped (route `/book-a-tour`, blocks `2,3` desktop / `3,4` mobile & tablet, target files)
- [x] **U3/U4**: `ui-loop.ps1` + T2 escalation brought `/book-a-tour` (`-Scope '2,3'`) to `score=292.9`, `regressions=0`, `stylelint` clean, `0` critical a11y issues (hero matched across mobile/tablet/desktop; dark-emerald `At a Glance / Find Your Tour Date.` interactive month calendar added with exact pill/day geometry and colors)
- [x] **Tests**: `dotnet build ZeroCoolVenue.slnx -warnaserror` + `dotnet test ZeroCoolVenue.slnx` passes (175/175)
- [x] **Pass-1 review**: `qwen3.5:9b` (`PASS` on Razor/C#/Layout diff and `BookTour.razor.css` diff)
- [x] **Lessons**: `.ai/lessons.md` updated after escalation

## 5. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).
