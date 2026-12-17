# Slice 25: Luxury Weddings & Events Page (`/weddings-events`) Redesign & Interactive Calendar

- **Status**: `Done`
- **Risk**: `Low` *(Storefront Razor/CSS/JS UI slice using existing `IStorefrontCatalogService` and `/api/availability` endpoints; no auth, SQL, or `I*Service` contract changes)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Rebuild `WeddingsEvents.razor` and `WeddingsEvents.razor.css` using pure CSS Grid & Flexbox (no Bootstrap/Tailwind) to match `https://oasisgrandhall.com/pricing` while staying dynamically driven by the resolved tenant's `StorefrontSnapshotResponse` and CSS custom properties (`--brand-primary`, `--brand-secondary`, `--brand-accent`, `--font-heading`, `--font-body`).
- Deliver all 6 editorial bands:
  1. **Pricing Hero Split**: Left white glass editorial card (headline, intro, 3 overview stats, `"Please call us for pricing."` note) + Right emerald dark **"Find Your Date."** interactive availability calendar card (custom Year/Month pickers, 7-column `Sun–Sat` day grid, selected-date card, `Check Availability` button).
  2. **Expandable Live Availability Response Section** (`#pricing-availability-response`): Smooth reveal below the hero for **Available** (`"Good news, your date is available!"` with `Book a Tour`, `Reserve This Date`, `Inquire About This Date` CTAs) and **Unavailable** (`"That date has been reserved."` with clickable `"Nearby available dates"` pills + fallback CTAs).
  3. **Getting Ready Suites** (`section.getting-ready-section`): Full-width horizontal `.suite-card` layout for `SpaceCategories.Suite` entries (`Bridal Suite`, `Groom's Room`) with room photography, availability eyebrow (`Available beginning at 9 am`), pill tag (`Included with select events`), summary, and champagne-gold bullet list.
  4. **Event Spaces Showcase** (`section.event-spaces-section`): Full-bleed atmospheric `.venue-card` stack with frosted-glass right-aligned detail panels (`Guest count`, `Best for`, `Included with this space`), supporting single room photos (`Rock Garden Room`, `Fireside Room`, `Intimate Gathering Space`), 2-photo split gallery (`Both Rooms`), and graceful gradient fallback when a tenant has no room images.
  5. **Packages 4-Column Comparison Grid**: 4-column `.comparison-grid` displaying guest tier eyebrow, package name (`Platinum`, `Gold`, `Silver`, `Bronze`), optional price badge (only when `PriceCents.HasValue`), fit summary, included amenities list, and `"Please call us for pricing."` footer note when packages are call-for-pricing.
  6. **Booking Terms (2-Step Cards)** & **Closing CTA Panel (`Next Step`)**: Dynamically reflects tenant deposit amount, non-refundable flag, and balance due days, followed by the closing `Book a Tour` CTA panel.
- Add `src/ZeroCoolVenue.Shared.UI/wwwroot/js/weddings-availability.js` (loaded via `App.razor`) wired to ZeroCoolVenue's live tenant-scoped endpoints (`GET /api/availability/month?year=Y&month=M` and `GET /api/availability?date=YYYY-MM-DD`) with Blazor `enhancedload` re-initialization and reduced-motion support.
- Update and expand `StorefrontPagesTests.cs` to verify all 6 bands, suite/event-space separation, dual-image gallery rendering, dynamic pricing/terms rendering, and `weddings-availability.js` API wiring.

### Out of Scope
- Changing backend `IPipelineService` or `IStorefrontCatalogService` contracts (completed in Slice 24).
- Modifying `/book-a-tour`, `/availability`, or `/payment` pages.
- Adding third-party calendar or CSS libraries.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/weddings-availability.js`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/WeddingsEvents.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/WeddingsEvents.razor.css`
  - `src/ZeroCoolVenue.Web/Components/App.razor`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/StorefrontPagesTests.cs`

---

## 2. Data Contracts / Interfaces / Technical Spec

### Required Namespaces & Packages
- `@using System.Globalization`
- `@inject IStorefrontCatalogService StorefrontCatalogService`
- Existing test namespaces: `Bunit`, `FluentAssertions`, `NSubstitute`, `System.IO`, `Xunit`.

### Interactive Availability Calendar JS Contract (`weddings-availability.js`)
- Initializes on `DOMContentLoaded` and `window.Blazor.addEventListener('enhancedload', ...)`.
- Targets `#pricing-availability-checker` (guarded with `dataset.calendarBound === 'true'`).
- Queries:
  - `GET /api/availability/month?year={year}&month={month}` when loading or changing Year/Month to mark reserved dates (`is-unavailable`) on the 7-column day grid.
  - `GET /api/availability?date={YYYY-MM-DD}` when clicking `#pricing-check-availability` (or a nearby-date pill) to populate `#pricing-availability-available` or `#pricing-availability-unavailable` + `#nearby-date-options`.
- Updates CTA links on reveal:
  - `#available-book-tour` -> `/book-a-tour?date={dateKey}`
  - `#available-reserve-date` -> `/payment?date={dateKey}`
  - `#available-inquire-date` -> `/availability?date={dateKey}`
  - `#availability-tour-anyway` -> `/book-a-tour?date={dateKey}`
  - `#availability-inquire-anyway` -> `/availability?date={dateKey}`
- Keyboard accessible Year/Month custom pickers (`ArrowDown`, `ArrowUp`, `Enter`, `Escape`, click outside to close) with `min-height: 44px` touch targets on mobile.
- Respects `.venue-shell.no-animations` and `(prefers-reduced-motion: reduce)` for `.venue-card` scroll-in reveal.

### Multi-Tenant Dynamic Rendering Rules (`WeddingsEvents.razor`)
- Suites = `_snapshot.Spaces.Where(s => string.Equals(s.Category, SpaceCategories.Suite, StringComparison.OrdinalIgnoreCase)).ToList()`.
- EventSpaces = `_snapshot.Spaces.Where(s => !string.Equals(s.Category, SpaceCategories.Suite, StringComparison.OrdinalIgnoreCase)).ToList()`.
- If `Suites.Count > 0`, render `section.getting-ready-section`.
- Render `section.event-spaces-section` for `EventSpaces`; if an event space has `ImageUrls.Count >= 2`, render `.venue-card__gallery` (2-column split frames); if `ImageUrls.Count == 1`, render single `.venue-card__image`; otherwise render styled `.venue-card__placeholder`.
- In `.comparison-grid`, show `.price-badge` only when `package.PriceCents.HasValue`; show `Please call us for pricing.` note when any package has `!package.PriceCents.HasValue`.
- Preserve `StorefrontSeoHead` with `IncludeEventVenueJsonLd="true"` and canonical `/weddings-events`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Luxury Weddings & Events Page and Interactive Availability Calendar

  Scenario: Oasis Grand Hall renders all 6 editorial bands matching oasisgrandhall.com/pricing
    Given a tenant snapshot with Oasis suites, 4 event spaces (including Both Rooms with 2 photos), and 4 call-for-pricing packages
    When WeddingsEvents renders
    Then the pricing hero renders the headline, 3 overview stats, "Please call us for pricing.", and the "Find Your Date." calendar panel
    And Getting Ready renders Bridal Suite and Groom's Room horizontal suite cards
    And Event Spaces renders full-bleed venue cards including a 2-photo gallery for Both Rooms
    And Packages renders a 4-column comparison grid for Platinum, Gold, Silver, and Bronze
    And Booking Terms renders Step 1 and Step 2 with the tenant's $500 non-refundable deposit and 30-day balance timeline
    And Next Step renders the closing Book a Tour CTA panel

  Scenario: Multi-tenant storefront with explicit package prices and no suites renders gracefully
    Given a tenant snapshot with no Suite-category spaces and priced packages (PriceCents = 350000)
    When WeddingsEvents renders
    Then the Getting Ready section is omitted
    And priced packages display their PriceDisplay badge (e.g., "$3,500")
    And event spaces without uploaded images render cleanly with fallback styling

  Scenario: Availability calendar script wires to live tenant availability endpoints and Blazor enhancedload
    Given weddings-availability.js is bundled in ZeroCoolVenue.Shared.UI and referenced in App.razor
    When inspecting the script and App.razor
    Then weddings-availability.js calls /api/availability/month and /api/availability?date=
    And weddings-availability.js binds to Blazor enhancedload and respects prefers-reduced-motion
```

---

## 4. Implementation Subtasks

- [x] **Red**: Update and expand bUnit + script contract tests in `StorefrontPagesTests.cs` (`qwen2.5-coder:7b`)
- [x] **Green**: Implement `WeddingsEvents.razor`, `WeddingsEvents.razor.css`, `weddings-availability.js`, and `App.razor` script tag (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Verified CSS Grid/Flexbox isolation, XSS-safe DOM creation, ARIA/keyboard accessibility, reduced-motion, and `enhancedload` wiring
- [x] **Pass-2 Audit**: Low-risk storefront UI slice (green deterministic gate + review complete; zero Stage 5 escalations)
