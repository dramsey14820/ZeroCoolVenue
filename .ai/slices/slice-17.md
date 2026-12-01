# Slice 17: Configurable 6-Band Luxury Homepage (`Home.razor`) & Motion Controls

- **Status**: `Done`
- **Risk**: `Low` *(Public storefront Razor component, co-located CSS Grid/Flexbox styles, and progressive-enhancement motion JS consuming existing `IHomePageService` + `ITenantThemeService` + `IStorefrontCatalogService`; no auth, SQL, or write endpoints -> Stage 6 Pass-1 local review sufficient)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Pass-1 Review)

---

## 1. Scope & Target Files

### In Scope
- Redesign `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor` and `Home.razor.css` to render all 6 configurable luxury editorial bands backed by `IHomePageService.GetPublicHomePageAsync`:
  1. **Band 1 — Full-Bleed Hero (`.home-hero`)**: Background image + scrim (`var(--hero-overlay-opacity, 0.45)`), kicker, `<h1>` headline, optional `FormerlyLine`, subheadline, event types line, Google Maps address link (`ThemeCssBuilder.BuildGoogleMapsUrl`), and primary CTA button (`.btn-luxury.btn-luxury--gold`).
  2. **Band 2 — Venue Film (`.home-film`)**: Conditionally rendered only when `VenueFilm.Enabled` is `true`; background `var(--section-film-bg, var(--brand-secondary))`; displays muted viewport-autoplay `<video>` with sound on/off pill & play fallback (and optional EN/ES toggle when both URLs exist) or clean poster image when no video URL is configured, paired with editorial eyebrow, headline, body, and CTA link.
  3. **Band 3 — About Us Editorial Split (`.home-about`)**: Background `var(--section-about-bg, #ffffff)`; 2-column CSS Grid with eyebrow, headline (`HeadlinePrefix` + optional gold `FormerlyCallout` + `HeadlineSuffix`), body copy, CTA link, and rounded lazy-loaded feature image.
  4. **Band 4 — "What You Can Do..." Experiences Mosaic (`.home-experiences`)**: Background `var(--section-experiences-bg, var(--brand-accent))`; eyebrow, headline, 4-column asymmetric bento grid (first card featured 2×2 on desktop), card image with `object-position` & hover lift/zoom, optional card link, and footer text (`and more!`).
  5. **Band 5 — Curated Gallery Preview Bento Grid (`.home-gallery`)**: Background `var(--section-gallery-bg, var(--brand-secondary))`; eyebrow, headline, intro, 3-column asymmetric bento grid supporting `hero`, `ceremony`, `suite`, `space`, `details`, and `standard` layout variants with desktop parallax + hover caption reveal (captions always visible on mobile `<= 720px`), and gallery CTA button.
  6. **Band 6 — Full-Bleed Tour Banner CTA (`.home-tour-banner`)**: Lazy-loaded background image + scrim (`var(--tour-banner-overlay-opacity, 0.42)`), eyebrow, headline, body copy, and primary CTA button.
- Preserve `<StorefrontSeoHead>` integration via `IStorefrontCatalogService` and provide a graceful fallback hero from `ITenantThemeService` when `IHomePageService.GetPublicHomePageAsync` fails.
- Add `src/ZeroCoolVenue.Shared.UI/wwwroot/js/home-effects.js` (loaded with `defer` in `App.razor`) hooked to `DOMContentLoaded` and `Blazor.addEventListener('enhancedload', ...)`:
  - Staggered scroll-reveal (`IntersectionObserver` on `[data-reveal]`), automatically bypassed on mobile (`<= 767px`), `.no-animations`, and `prefers-reduced-motion: reduce`.
  - Subtle desktop gallery parallax (`±18px` via `--parallax-y` on `[data-parallax-card]`), disabled on mobile and reduced motion.
  - Venue film muted viewport autoplay + sound/play/locale controls.

### Out of Scope
- `/admin/homepage` editor UI (Slice 18) and `/superadmin/tenants/{TenantId}` cross-tenant editor UI (Slice 19).
- Visual redesign of `/weddings-events`, `/gallery`, `/about`, `/book-a-tour`, or `/payment`.
- Video transcoding or streaming CDN integration.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/home-effects.js`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Components/App.razor` *(include `<script src="_content/ZeroCoolVenue.Shared.UI/js/home-effects.js" defer></script>`)*
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs`

---

## 2. Data Contracts / Interfaces / CSS Hooks

### Required Namespaces & Packages
- `ZeroCoolVenue.Shared.UI.Features.Homepage` (`IHomePageService`, `HomePageResponse`, `HomePageContentDto`, section DTOs)
- `ZeroCoolVenue.Shared.UI.Features.Storefront` (`IStorefrontCatalogService`, `StorefrontSnapshotResponse`)
- `ZeroCoolVenue.Shared.UI.Features.Theming` (`ITenantThemeService`, `TenantThemeSnapshot`, `ThemeCssBuilder`)
- Tests: `Bunit`, `FluentAssertions`, `Microsoft.Extensions.DependencyInjection`, `NSubstitute`, `Xunit`

### `Home.razor` Service Injections
```razor
@page "/"
@inject IHomePageService HomePageService
@inject ITenantThemeService TenantThemeService
@inject IStorefrontCatalogService StorefrontCatalogService
```

### Progressive-Enhancement DOM Hooks (`home-effects.js`)
- `data-reveal` + optional `data-reveal-delay="0..450"` -> adds `.is-revealed` when entering viewport (immediately revealed when `window.innerWidth <= 767`, `.venue-shell.no-animations`, or `prefers-reduced-motion: reduce`).
- `data-parallax-card` -> sets `--parallax-y` between `-18px` and `18px` on desktop scroll when animations are enabled.
- `data-autoplay-video`, `data-video-mute-toggle`, `data-video-play-toggle`, `data-video-lang` -> manages Venue Film playback and mute/locale toggles.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Configurable 6-Band Luxury Homepage

  Scenario: Happy path - Home renders all 6 Oasis Grand Hall bands from IHomePageService
    Given IHomePageService.GetPublicHomePageAsync returns the full Oasis Grand Hall HomePageResponse with VenueFilm enabled, 7 experience cards, and 6 gallery slots
    When Home is rendered
    Then the Hero section displays the kicker, H1 headline, formerly line, subheadline, event types, Google Maps address link, and primary CTA
    And the Venue Film section, About Us split with formerly callout, 7-card Experiences mosaic (first card featured), 6-slot Gallery bento grid, and Tour Banner CTA are all rendered

  Scenario: Optional Venue Film toggle - Disabled Venue Film section is omitted
    Given IHomePageService.GetPublicHomePageAsync returns a HomePageResponse with VenueFilm.Enabled set to false
    When Home is rendered
    Then no ".home-film" section is rendered in the DOM
    And the remaining 5 homepage bands render normally

  Scenario: Venue Film video mode - Configured MP4 URLs render video element and audio/play controls
    Given IHomePageService.GetPublicHomePageAsync returns VenueFilm.Enabled true with VideoUrlEn "/uploads/tenants/oasis-grand-hall/homepage/film-en.mp4"
    When Home is rendered
    Then ".home-film" renders a muted playsinline "<video>" with the poster image, a sound toggle button, and a play toggle button

  Scenario: Experience cards & Gallery variants - Focal points, optional links, and bento variant classes are applied
    Given Experience cards with custom ObjectPosition and LinkUrl, and Gallery slots with variants "hero" and "details"
    When Home is rendered
    Then the experience card image applies the custom object-position, renders an anchor when LinkUrl is set, and gallery cards receive "gallery-card--hero" and "gallery-card--details" classes with lazy-loaded images

  Scenario: Fallback resilience - Home renders fallback hero from ITenantThemeService when IHomePageService fails
    Given IHomePageService.GetPublicHomePageAsync returns a 404 failure result
    And ITenantThemeService returns a valid TenantThemeSnapshot for "Oasis Grand Hall"
    When Home is rendered
    Then Home renders without throwing and displays the H1 "Oasis Grand Hall", tagline, and a "/book-a-tour" CTA link
```

---

## 4. Implementation Subtasks

- [x] **Red**: Update `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs` with bUnit tests covering all 5 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Create `src/ZeroCoolVenue.Shared.UI/wwwroot/js/home-effects.js`, wire it in `src/ZeroCoolVenue.Web/Components/App.razor`, and implement `Home.razor` + `Home.razor.css` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Review diff against `.ai/constitution.md` and Gherkin scenarios, mark Slice 17 `Done`, and refresh `.ai/repo-map.md`
