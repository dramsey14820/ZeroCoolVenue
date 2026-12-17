# Slice 23: Home Video Sound Icon & Route-Aware Navigation Styling

- **Status**: `Done`
- **Risk**: `Low` *(Storefront CSS/Razor/JS UI polish; no auth, SQL, or `I*Service` contract changes)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Update the Band 2 Venue Film mute toggle button (`button.film-sound`) on `/` so it displays the speaker icon to the left of the label (`🔇 Sound off` initially when muted, toggling to `🔊 Sound on` when unmuted), matching `oasisgrandhall.com`.
- Keep the brand-accent underline indicator (`.site-nav__indicator`) anchored **only** to the selected/active nav item (`a.is-active` / `a[aria-current="page"]`) — remove hover/focus underline sliding in `site-chrome.js`.
- On the **Home tab** (`.venue-shell.is-home`), keep the selected nav item's text in its inherited color (not `--brand-accent`) while underlining only the selected item in `--brand-accent`, and enlarge nav item text smoothly on hover/focus (`transform: scale(1.08)`).
- On **non-Home tabs** (`.venue-shell:not(.is-home)`), style the selected nav item's text in `--brand-accent` alongside its `--brand-accent` underline, and enlarge nav item text smoothly on hover/focus (`transform: scale(1.08)`).
- Add bUnit and CSS/JS contract tests in `HomeTests.cs` and `MainLayoutTests.cs`.

### Out of Scope
- Modifying the Weddings & Events (`/weddings-events`) page layout or calendar (covered in Slices 24–25).
- Changing mobile drawer navigation behavior or utility menu links.
- Modifying any C# service interfaces, EF Core entities, or API endpoints.

### Target Files
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/home-effects.js`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/site-chrome.js`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs`
  - `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`

---

## 2. Data Contracts / Interfaces / Technical Spec

### Required Namespaces & Packages
- No new NuGet packages or C# interfaces required.
- Existing test namespaces: `Bunit`, `FluentAssertions`, `System.IO`, `Xunit`.

### Home Film Sound Button Contract (`Home.razor`, `Home.razor.css`, `home-effects.js`)
- `Home.razor` Band 2 mute toggle button markup:
  ```html
  <button type="button"
          class="film-sound"
          data-video-mute-toggle
          aria-label="Turn commercial sound on"
          aria-pressed="true">
      <span class="film-sound__label" aria-hidden="true" data-video-mute-label>🔇 Sound off</span>
  </button>
  ```
- `Home.razor.css`:
  - `.film-sound` uses `display: inline-flex; align-items: center; justify-content: center; gap: 0.4rem;` while preserving existing positioning, `min-height: 44px`, pill radius, and responsive breakpoint rules.
  - `.film-sound__label` uses `display: inline-flex; align-items: center; gap: 0.35rem;`.
- `home-effects.js` (`syncButtons`):
  - Update `[data-video-mute-label]` (falling back to `muteBtn.textContent`) with `'🔇 Sound off'` when `video.muted` is `true` and `'🔊 Sound on'` when `video.muted` is `false`.

### Navigation Active & Hover Contract (`MainLayout.razor.css`, `site-chrome.js`)
- `site-chrome.js` (`bindNavIndicator`):
  - Position `.site-nav__indicator` strictly on `getActiveLink()` (`nav.querySelector('a.is-active, a[aria-current="page"]')`) on init, Blazor `enhancedload`, and window `resize`.
  - Remove `pointerenter`, `focus`, and `pointerleave` event listeners that previously moved `.site-nav__indicator` to hovered/focused links.
- `MainLayout.razor.css`:
  - `.site-nav a`: include `transform-origin: center;` and `transition: color 0.2s ease, opacity 0.2s ease, transform 0.2s ease;`.
  - Remove the blanket `.site-nav a:hover, .site-nav a:focus-visible, .site-nav a.is-active { color: var(--brand-accent); }` rule.
  - Add route-aware active & hover rules:
    ```css
    .site-nav a:hover,
    .site-nav a:focus-visible {
      transform: scale(1.08);
    }

    .venue-shell.is-home .site-nav a.is-active,
    .venue-shell.is-home .site-nav a:hover,
    .venue-shell.is-home .site-nav a:focus-visible {
      color: inherit;
    }

    .venue-shell:not(.is-home) .site-nav a.is-active {
      color: var(--brand-accent);
    }
    ```
  - Respect `.venue-shell.no-animations` and `@media (prefers-reduced-motion: reduce)` by disabling the transform transition (`transition: none;`).

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Home Video Sound Icon and Route-Aware Navigation Styling

  Scenario: Home film mute toggle renders speaker-off icon and toggles label text
    Given the homepage Band 2 venue film is enabled with a configured MP4 video
    When the Home component renders
    Then button.film-sound contains a [data-video-mute-label] span with text "🔇 Sound off"
    And home-effects.js toggles the label between "🔇 Sound off" and "🔊 Sound on" based on video.muted

  Scenario: Home tab navigation keeps active text color unchanged and underlines only the selected item
    Given the user is on the Home route "/" where .venue-shell has class "is-home"
    When MainLayout renders the primary navigation
    Then the active Home nav link keeps inherited text color instead of --brand-accent
    And only the active nav link has the --brand-accent underline indicator

  Scenario: Non-Home tab navigation highlights active link text in brand accent color
    Given the user is on a non-Home route such as "/about" or "/weddings-events"
    When MainLayout renders the primary navigation
    Then .venue-shell does not have class "is-home"
    And .venue-shell:not(.is-home) .site-nav a.is-active uses color var(--brand-accent)

  Scenario: Hovering primary navigation items enlarges text instead of moving the underline
    Given primary navigation links are rendered in MainLayout
    When a user hovers or focuses any nav link on Home or another tab
    Then MainLayout.razor.css enlarges the hovered nav link via transform: scale(...)
    And site-chrome.js does not bind pointerenter or focus listeners to move .site-nav__indicator
```

---

## 4. Implementation Subtasks

- [x] **Red**: Add failing bUnit and CSS/JS contract tests in `HomeTests.cs` and `MainLayoutTests.cs` (`qwen2.5-coder:7b`)
- [x] **Green**: Update `Home.razor`, `Home.razor.css`, `home-effects.js`, `MainLayout.razor.css`, and `site-chrome.js` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1` (`dotnet build -warnaserror` + `dotnet test`, max 2 local `qwen3.5:9b` retries)
- [x] **Pass-1 Review**: Run local `qwen3.5:9b` review on `git diff --staged`
- [x] **Pass-2 Audit**: Low-risk UI/CSS slice (Pass-1 local review + green deterministic gate sufficient; zero Stage 5 escalations)
