# Slice 27: Home, Header & Footer Visual Parity with Oasis Grand Hall

- **Status**: `Done`
- **Risk**: `Low` *(Storefront Razor & CSS visual polish in `Home.razor`, `Home.razor.css`, `MainLayout.razor`, `MainLayout.razor.css`; no auth, SQL, or `I*Service` contract changes -> Pass-1 local review sufficient)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- **Home Hero & Tour Banner (`Home.razor`, `Home.razor.css`)**:
  - Change `.hero-kicker` text color from `var(--brand-accent-light)` to `#ffffffe0` (matching `oasisgrandhall.com`).
  - Add `text-transform: uppercase;` to `.hero-events` so `"Weddings | Grads | Quinceaneras | Private Events | Corporate Events"` renders in all caps.
  - Change the Band 6 bottom `"Book a Tour"` CTA (`section.home-tour-banner a`) from `class="btn-luxury btn-luxury--gold"` to `class="btn-luxury"` so it renders in the emerald primary color (`var(--brand-primary)` / `#093d2f`) at rest and transitions to the brand accent gradient on `:hover` / `:focus-visible`.
- **Header Book a Tour CTA & Account Icon (`MainLayout.razor`, `MainLayout.razor.css`)**:
  - Remove the `.site-header:not(.is-scrolled) .site-cta` gold gradient override so the header `"Book a Tour"` button (`.site-cta.btn-luxury`) renders in emerald green (`var(--brand-primary)` / `#093d2f`) at rest (including unscrolled on Home) and transitions to the brand accent gradient on `:hover` / `:focus-visible`.
  - Replace the `"Account"` text inside `summary.site-utility__trigger` with a clean inline SVG user icon (`viewBox="0 0 24 24"`, `aria-hidden="true"`) plus `<span class="sr-only">Account</span>`, styled as a circular `44px × 44px` icon button that opens the exact same `.site-utility__menu` (`Availability`, `Portal`, `Sign In`).
- **Footer Parity with `oasisgrandhall.com` (`MainLayout.razor`, `MainLayout.razor.css`)**:
  - Align `.site-footer` structure and CSS with `oasisgrandhall.com`:
    - 3-column grid: `grid-template-columns: minmax(0, 0.82fr) auto auto; justify-content: space-between; column-gap: 30px; row-gap: 24px; align-items: start;`.
    - Column 1 (`.site-footer__brand`): clickable brand lockup (`<a class="site-footer__brand-link" href="/">` with `<strong>@VenueName</strong>` + `<small>@FooterTagline</small>` uppercase `#ffffffb8` tracking `0.28em`), description paragraph, and italic serif legacy line (`font-family: var(--font-heading); font-style: italic; text-transform: none; color: rgba(200, 164, 108, 0.82);`).
    - Column 2: serif white `<h3>Company</h3>` heading with the 5 company links: `Home` (`/`), `Gallery` (`/gallery`), `Pricing` (`/weddings-events`), `Book a Tour` (`/book-a-tour`), and `About` (`/about`).
    - Column 3: serif white `<h3>Contact Us</h3>` heading with a 2-line Google Maps address block (`AddressLine` + `<br />` + `CityStateZip`) and a grouped phone + email block (`Tel` + `<br />` + `Email`) with subtle hover underline transition (`.site-footer__contact-link`).
    - Bottom bar (`.site-footer__bottom`): copyright on left + attribution on right above `border-top: 1px solid rgba(255, 255, 255, 0.14)`.
- **Automated Tests (`HomeTests.cs`, `MainLayoutTests.cs`)**:
  - Add bUnit and stylesheet assertions covering all 6 changes above.

### Out of Scope
- Changes to `/book-a-tour` (scheduled for **Slice 28**).
- Changes to backend services, seeders, or database entities.
- Adding icon font libraries or third-party CSS frameworks.

### Target Files
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs`
  - `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`

---

## 2. Data Contracts / Technical Spec

### Required Namespaces & Packages
- Existing namespaces in `HomeTests.cs` and `MainLayoutTests.cs`: `Bunit`, `FluentAssertions`, `Microsoft.AspNetCore.Components`, `Microsoft.Extensions.DependencyInjection`, `NSubstitute`, `System.IO`, `Xunit`.

### Markup & CSS Contracts
- **`Home.razor`**:
  - Band 6 Tour Banner CTA:
    ```razor
    <a class="btn-luxury" href="@ResolveHref(tourBanner.CtaUrl, "/book-a-tour")">
        @tourBanner.CtaLabel
    </a>
    ```
  - Band 1 Hero primary CTA (`Reserve Your Private Tour`) retains `btn-luxury btn-luxury--gold hero-cta`.
- **`Home.razor.css`**:
  - `.hero-kicker`: `color: #ffffffe0;`
  - `.hero-events`: `text-transform: uppercase;`
- **`MainLayout.razor`**:
  - Utility menu trigger:
    ```razor
    <details class="site-utility">
        <summary class="site-utility__trigger" aria-label="Account and utility menu" title="Account">
            <svg class="site-utility__icon" viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                <circle cx="12" cy="8" r="4" />
                <path d="M4 20c0-3.8 3.6-6.5 8-6.5s8 2.7 8 6.5" />
            </svg>
            <span class="sr-only">Account</span>
        </summary>
        <div class="site-utility__menu" role="menu">
            <a href="/availability" role="menuitem">Availability</a>
            <a href="/portal" role="menuitem">Portal</a>
            <a href="/login" role="menuitem">Sign In</a>
        </div>
    </details>
    ```
  - Footer structure (`id="contact"`):
    - `.site-footer__brand`: `<a class="site-footer__brand-link" href="/">` wrapping `<span class="site-footer__lockup"><strong class="site-footer__title">@VenueName</strong>...<small class="site-footer__tagline">@FooterTagline</small></span></a>`, `<p class="site-footer__description">`, `<p class="site-footer__legacy">`.
    - Column 2: `<h3 class="site-footer__heading">Company</h3>` + `<ul class="site-footer__links">` with `Home` (`/`), `Gallery` (`/gallery`), `Pricing` (`/weddings-events`), `Book a Tour` (`/book-a-tour`), `About` (`/about`).
    - Column 3: `<h3 class="site-footer__heading">Contact Us</h3>` + `<p class="site-footer__contact-group">` for 2-line Google Maps link (`AddressLine` + `<br />` + `CityStateZip`, handling single-part fallback cleanly) + `<p class="site-footer__contact-group">` for `tel:` link + `<br />` + `mailto:` link.
- **`MainLayout.razor.css`**:
  - Remove `.site-header:not(.is-scrolled) .site-cta` background override so `.site-cta.btn-luxury` inherits emerald green (`var(--brand-primary)`) at rest and gold gradient on hover/focus from `app.css`.
  - `.site-utility__trigger`: `width: 44px; height: 44px; padding: 0; border-radius: 999px;`.
  - Add `.sr-only` utility rule inside `MainLayout.razor.css`.
  - Update `.site-footer`, `.site-footer__grid`, `.site-footer__heading`, `.site-footer__tagline`, `.site-footer__legacy`, `.site-footer__contact-link`, and `.site-footer__bottom` to match `oasisgrandhall.com` while preserving CSS variables (`--section-footer-bg`, `--brand-primary`, `--font-heading`, `--font-body`) for multi-tenant theming.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Home, Header, and Footer Visual Parity with Oasis Grand Hall

  Scenario: Home hero kicker, event types, and bottom tour CTA match reference styling
    Given the Oasis Grand Hall homepage renders
    When inspecting Home.razor markup and Home.razor.css
    Then .hero-kicker uses color #ffffffe0
    And .hero-events applies text-transform uppercase
    And the bottom tour banner CTA uses class btn-luxury without btn-luxury--gold

  Scenario: Header Book a Tour CTA uses emerald default with accent gradient hover and Account trigger uses a user icon
    Given MainLayout renders on the Home route
    When inspecting header markup and MainLayout.razor.css
    Then MainLayout.razor.css does not override .site-cta with a gold gradient when unscrolled
    And summary.site-utility__trigger renders an inline SVG user icon with screen-reader text "Account"
    And details.site-utility still contains the Availability, Portal, and Sign In menu links

  Scenario: Footer matches Oasis Grand Hall 3-column Company and Contact Us structure
    Given MainLayout renders with Oasis Grand Hall homepage data
    When inspecting the footer element
    Then the footer displays the clickable brand lockup with venue name, tagline, description, and italic legacy name
    And the second column heading is "Company" with links Home, Gallery, Pricing (/weddings-events), Book a Tour, and About
    And the third column heading is "Contact Us" with a 2-line Google Maps address link, phone tel link, and mailto link
    And the footer bottom bar displays copyright and attribution text
```

---

## 4. Implementation Subtasks

- [x] **Red**: Add failing bUnit & stylesheet assertions in `HomeTests.cs` and `MainLayoutTests.cs` (`qwen2.5-coder:7b`)
- [x] **Green**: Update `Home.razor`, `Home.razor.css`, `MainLayout.razor`, and `MainLayout.razor.css` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Escalated after staged diff + slice exceeded 8192-token local ceiling; audited directly in Gemini (PASS)
- [x] **Pass-2 Audit**: PASS — verified all 6 Oasis visual parity criteria, CSS Grid/Flexbox isolation, 44x44 SVG accessibility, and multi-tenant CSS variables
