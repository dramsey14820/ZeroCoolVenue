# Slice 16: Luxury Site Chrome, Google Fonts, Dynamic Design Tokens, Floating Glassmorphic Header & Emerald Footer

- **Status**: `Done`
- **Risk**: `Low` *(Shared CSS design tokens, Google Fonts, `MainLayout.razor` header/drawer/footer chrome, and lightweight progressive-enhancement JS; no auth, SQL, or external API changes -> Stage 6 Pass-1 local review sufficient)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Pass-1 Review)

---

## 1. Scope & Target Files

### In Scope
- **Google Fonts & Static Script (`App.razor`)**:
  - Add `<link rel="preconnect">` for Google Fonts and load `"Cormorant Garamond"` (500, 600, 700) and `"Inter"` (400, 500, 600, 700) plus curated luxury pairings (`Playfair Display`, `Plus Jakarta Sans`, `Lora`, `DM Sans`) with `display=swap`.
  - Load `_content/ZeroCoolVenue.Shared.UI/js/site-chrome.js` with `defer` so header scroll morphing, active-link sliding indicator, utility popover dismiss, and mobile drawer work across SSR, enhanced navigation (`Blazor.addEventListener('enhancedload', ...)`), and the Android `BlazorWebView` host.
- **Dynamic Design Tokens (`ThemeCssBuilder.cs` & `wwwroot/css/app.css`)**:
  - Update `:root` defaults in `wwwroot/css/app.css` to the Oasis Grand Hall luxury palette (`#093d2f`, `#faf7f2`, `#a98754`, `#c8a46c`, `#8e6d3f`, `#f4ede3`, `#600a0a`, `#000000`, `"Cormorant Garamond"`, `"Inter"`, `--btn-radius: 999px`, `--card-radius: 28px`, section background tokens) plus reusable pure CSS button primitives and `@media (prefers-reduced-motion: reduce)` / `.no-animations` rules.
  - Create pure static `ThemeCssBuilder` in `ZeroCoolVenue.Shared.UI.Features.Theming` to emit the `.venue-shell` inline CSS custom properties from `TenantThemeSnapshot` (including invariant-culture overlay opacities, `ButtonShape` -> `--btn-radius` mapping, and optional per-section background overrides).
- **Floating Glassmorphic Header & Mobile Drawer (`MainLayout.razor`, `MainLayout.razor.css`, `site-chrome.js`)**:
  - Brand lockup: optional tenant logo (`LogoUrl`), Venue Title, and uppercase tracked `HeaderByline` (`Luxury Wedding and Event Venue`); optional `<HeadContent><link rel="icon" href="@_theme.FaviconUrl" /></HeadContent>`.
  - Sleek 5-item primary nav (`Home`, `Weddings & Events`, `Gallery`, `Payment`, `About`) with `aria-current="page"` / `.is-active` on the active route and a sliding underline indicator (`.site-nav__indicator`).
  - Right actions: `Book a Tour` primary CTA (`/book-a-tour`), compact semantic `<details class="site-utility">` account/utility menu (`Availability`, `Portal`, `Sign In`), and glassmorphic mobile hamburger button (`<= 1080px`, `>= 44px` touch target) opening `<aside id="site-mobile-drawer" class="mobile-drawer">` + blurred backdrop.
  - Home route (`/` -> `.venue-shell.is-home`): fixed transparent header with white text over the hero; scrolls (`> 36px`) into centered rounded frosted-glass pill (`backdrop-filter: blur(14px) saturate(140%)`, warm cream `#f8f4eee0`, emerald text); auto-hides scrolling down past `160px` and reveals on upward scroll. Non-home routes reserve top clearance and start in readable glass/surface styling.
- **Emerald 3-Column Footer (`MainLayout.razor`, `MainLayout.razor.css`)**:
  - Uses `var(--section-footer-bg, var(--brand-primary))` background with white/cream typography and gold accents.
  - Column 1: Venue Title, Footer Tagline, Description, and optional `LegacyName` (e.g., `Formerly Northwest Event Center`).
  - Column 2: Company & utility links (`Home`, `Weddings & Events`, `Gallery`, `Payment`, `About`, `Book a Tour`, `Availability`, `Portal`, `Sign In`).
  - Column 3: Tenant contact details from `IHomePageService.GetPublicHomePageAsync` — Google Maps address link (`target="_blank" rel="noopener noreferrer"`), `tel:` phone link, and `mailto:` email link.
  - Bottom bar: Copyright (`© {Year} {VenueName}`) + optional `AttributionText`.
  - Graceful fallback to `TenantThemeSnapshot` if `IHomePageService.GetPublicHomePageAsync` returns a non-success result.

### Out of Scope
- Redesigning the 6-band `Home.razor` page content, scroll-reveal observer, or gallery parallax (Slice 17).
- `/admin/homepage` and `/superadmin` theme/homepage editor UIs (Slices 18–19).
- Adding Bootstrap, Tailwind, or switching `Routes.razor` to global `@rendermode="InteractiveServer"`.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/ThemeCssBuilder.cs`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/site-chrome.js`
  - `tests/ZeroCoolVenue.Tests/Features/Theming/ThemeCssBuilderTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Components/App.razor`
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Homepage`)*
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/css/app.css`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`
  - `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`

---

## 2. Data Contracts / Interfaces / CSS Token Contract

### Required Namespaces & Packages
- `System.Globalization`, `System.Text`, `System.Web` (or `Uri.EscapeDataString`)
- `Microsoft.AspNetCore.Components`, `Microsoft.AspNetCore.Components.Web`
- `ZeroCoolVenue.Shared.UI.Features.Theming`, `ZeroCoolVenue.Shared.UI.Features.Homepage`
- Tests: `Bunit`, `FluentAssertions`, `Microsoft.Extensions.DependencyInjection`, `NSubstitute`, `Xunit`

### Pure CSS Token Helper Contract
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Theming;

public static class ThemeCssBuilder
{
    public static string BuildShellStyle(TenantThemeSnapshot? theme);

    public static string ResolveButtonRadius(string? buttonShape);
    // ButtonShapes.Pill -> "999px"
    // ButtonShapes.Rounded -> "12px"
    // ButtonShapes.Square -> "2px"
    // fallback -> "999px"

    public static string BuildGoogleMapsUrl(string? addressLine, string? cityStateZip);
    // Returns "https://www.google.com/maps/search/?api=1&query={escaped}" or string.Empty if both blank

    public static string BuildTelHref(string? phone);
    // Keeps leading '+' and ASCII digits; returns "tel:{digits}" or string.Empty if no digits
}
```

### CSS Custom Properties Emitted by `ThemeCssBuilder.BuildShellStyle`
- Always emitted when `theme is not null`:
  - `--brand-primary: {PrimaryColor};`
  - `--brand-secondary: {SecondaryColor};`
  - `--brand-accent: {AccentColor};`
  - `--brand-text: {TextColor};`
  - `--surface-warm: {SurfaceWarmColor};`
  - `--brand-error: {ErrorColor};`
  - `--font-heading: {HeadingFont};`
  - `--font-body: {BodyFont};`
  - `--btn-radius: {ResolveButtonRadius(ButtonShape)};`
  - `--hero-overlay-opacity: {HeroOverlayOpacity.ToString("0.##", CultureInfo.InvariantCulture)};`
  - `--tour-banner-overlay-opacity: {TourBannerOverlayOpacity.ToString("0.##", CultureInfo.InvariantCulture)};`
- Conditionally emitted when non-whitespace:
  - `--section-film-bg: {FilmSectionBg};`
  - `--section-about-bg: {AboutSectionBg};`
  - `--section-experiences-bg: {ExperiencesSectionBg};`
  - `--section-gallery-bg: {GallerySectionBg};`
  - `--section-footer-bg: {FooterBg};`

### `MainLayout.razor` Service Injections & Shell Classes
- `@inject ITenantThemeService TenantThemeService`
- `@inject IHomePageService HomePageService`
- `@inject NavigationManager NavigationManager`
- `.venue-shell` CSS classes:
  - `is-home` when `NavigationManager.ToBaseRelativePath(NavigationManager.Uri)` (stripped of query/fragment and slashes) is empty (`"/"`).
  - `no-animations` when `_theme is not null && !_theme.EnableAnimations`.

### Progressive-Enhancement JS (`wwwroot/js/site-chrome.js`)
- IIFE with `initSiteChrome()` invoked on `DOMContentLoaded` and `Blazor.addEventListener('enhancedload', initSiteChrome)` (guarded against duplicate listeners on `window`).
- Scroll handler (passive listener, `requestAnimationFrame`-throttled):
  - Adds `.is-scrolled` to `.site-header` when `window.scrollY > 36` (always scrolled/readable on non-home pages).
  - Adds `.is-hidden` when `window.scrollY > 160` and scrolling down (unless drawer or utility `<details>` is open, or `.no-animations` / `prefers-reduced-motion: reduce` is active); removes `.is-hidden` on upward scroll.
- Desktop nav indicator: positions `.site-nav__indicator` under `.site-nav a.is-active` (and hovered links on pointer enter, snapping back on pointer leave).
- Mobile drawer: toggles `.is-open` on `#site-mobile-drawer` and `.mobile-drawer-backdrop`, updates `aria-expanded` / `aria-hidden`, locks body scroll while open, and closes on backdrop click, nav link click, or `Escape`.
- Utility menu: closes `<details class="site-utility">` on outside click or `Escape`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Luxury Site Chrome, Dynamic Design Tokens, Floating Header & Emerald Footer

  Scenario: Happy path - ThemeCssBuilder emits full dynamic design tokens and button radii
    Given a TenantThemeSnapshot with Oasis colors, ButtonShape "rounded", HeroOverlayOpacity 0.45, and FooterBg "#102820"
    When ThemeCssBuilder.BuildShellStyle is called
    Then the returned CSS string contains "--brand-primary: #093d2f", "--surface-warm: #f4ede3", "--brand-error: #600a0a", "--btn-radius: 12px", "--hero-overlay-opacity: 0.45", and "--section-footer-bg: #102820"
    And ButtonShape "pill" resolves to "999px" and "square" resolves to "2px"

  Scenario: Happy path - MainLayout renders brand lockup, sleek 5-item primary nav, utility menu, and mobile drawer
    Given ITenantThemeService returns Oasis Grand Hall with HeaderByline "Luxury Wedding and Event Venue"
    And the current route is "/"
    When MainLayout is rendered
    Then ".venue-shell" has class "is-home" and inline style tokens from ThemeCssBuilder
    And the header displays "Oasis Grand Hall" and "Luxury Wedding and Event Venue"
    And the primary nav contains exactly the 5 links "Home", "Weddings & Events", "Gallery", "Payment", and "About" with "Home" marked aria-current="page"
    And the header contains a "Book a Tour" CTA linking to "/book-a-tour", a compact utility menu with "Availability", "Portal", and "Sign In", and a mobile drawer toggle targeting "site-mobile-drawer"

  Scenario: Route and animation flags - Non-home route and disabled animations update shell classes
    Given ITenantThemeService returns EnableAnimations false
    And the current route is "/about"
    When MainLayout is rendered
    Then ".venue-shell" does not have class "is-home" and has class "no-animations"
    And the "About" link in the primary nav is marked aria-current="page"

  Scenario: Happy path - Emerald 3-column footer renders homepage footer config and clickable contact links
    Given IHomePageService.GetPublicHomePageAsync returns Oasis Grand Hall contact info and footer copy with LegacyName "Formerly Northwest Event Center" and AttributionText "Powered by ZeroCoolVenue"
    When MainLayout is rendered
    Then the footer displays the tagline, description, legacy name, and attribution text
    And the footer includes a Google Maps link for the address, a "tel:" link for the phone number, and a "mailto:" link for the email address

  Scenario: Fallback resilience - MainLayout renders cleanly when IHomePageService fails
    Given ITenantThemeService returns a valid TenantThemeSnapshot
    And IHomePageService.GetPublicHomePageAsync returns a 404 failure result
    When MainLayout is rendered
    Then MainLayout renders without throwing and displays the tenant VenueName and Tagline in the footer
```

---

## 4. Implementation Subtasks

- [x] **Red**: Create `tests/ZeroCoolVenue.Tests/Features/Theming/ThemeCssBuilderTests.cs` and update `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs` covering all 5 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Implement `ThemeCssBuilder.cs`, `wwwroot/js/site-chrome.js`, Google Fonts & script include in `App.razor`, `_Imports.razor` update, luxury design tokens in `wwwroot/css/app.css`, and redesigned `MainLayout.razor` + `MainLayout.razor.css` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` via `.\.ai\verify-slice.ps1` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Run local `qwen3.5:9b` review on `git diff --staged` via `.\.ai\run-stage.ps1 -Stage Review` (`Risk: Low` — eligible to commit after Pass-1 and update repo map via `.\.ai\update-repo-map.ps1`)
