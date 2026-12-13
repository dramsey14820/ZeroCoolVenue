# Slice 50: Non-Reference Public Pages UI Polish (`/availability`, `/login`, `/register`, `/access-denied`) (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: Standard UI pipeline (non-reference public routes — no Oasis Grand Hall reference capture). Stage 5 gate = `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-50.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, and deterministic CSS checks ZC1001–ZC1005).
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High, or local `16384`) -> Stage 5 (`verify-slice.ps1 -SkipVisual`, local fixer max 2 retries + Expert Fix) -> Stage 6 (`qwen3:8b` `16384` + optional `Review2`)

---

## 1. Scope & Target Files

### In Scope
- **Availability (`/availability`)**:
  - Upgrade `Availability.razor` and `Availability.razor.css` to match the Oasis Grand Hall editorial visual language using `app.css` tokens (`--brand-primary`, `--brand-secondary`, `--brand-accent`, `--surface-warm`, `--section-about-bg`, `--brand-error`, `--font-heading`, `--font-body`, `--card-radius`, `--btn-radius`, `--space-*`, `--transition-smooth`).
  - Replace legacy `.btn-primary` / `.btn-secondary` with `.btn-luxury`, `.btn-luxury--gold`, and `.btn-luxury--outline` (from `app.css`).
  - Remove all hard-coded hex colors (`#1b365d`, `#c5a059`, `#ecfdf5`, `#fef3c7`, `#cbd5e1`, etc.) and hard-coded `px` padding/margin/gap; derive tinted surfaces and borders with `color-mix()` against `app.css` tokens.
  - Style Blazor form inputs (`InputText`, `InputDate`, `InputTextArea`, `ValidationSummary`) via `::deep` selectors with `min-height: 44px`, consistent focus-visible rings (`var(--brand-accent)`), and responsive mobile-first CSS Grid layout.
  - Preserve existing query-string date checking (`?date=yyyy-MM-dd`), available/unavailable status cards, nearby date pills, `EditForm` bindings, and `StorefrontSeoHead`.
- **Auth Pages (`/login`, `/register`)**:
  - Add consistent editorial eyebrow (`Client & Venue Portal` / `Guest Registration`) and brief subtitle copy above the form fields on `Login.razor` and `Register.razor`.
  - Upgrade `.auth-card` in `Login.razor.css` and `Register.razor.css` to use `--section-about-bg`, `--card-radius`, `--space-*`, `color-mix()` border/shadow, and `--font-heading` display titles.
  - Replace `.auth-submit` with `.btn-luxury` (full-width pill submit button) and style Blazor `<InputText>`, `<InputCheckbox>`, and `<ValidationSummary>` via `::deep` selectors with `min-height: 44px` and accessible focus states.
  - Replace all hard-coded hex colors (`#ffffff`, `#cccccc`, `#a61c1c`) with `app.css` tokens (`--section-about-bg`, `--brand-error`, `color-mix(...)`).
  - Preserve all existing `FormName`, `EditForm`, `IAuthService` calls, `ReturnUrl` sanitization, `autocomplete` attributes, and label/input `id`/`for` pairings.
- **Access Denied (`/access-denied`)**:
  - Upgrade `AccessDenied.razor` and create `AccessDenied.razor.css` with a centered editorial card matching `/login` and `/register`, eyebrow (`Restricted Area`), heading (`Access Denied`), clear message, and `.btn-luxury` (`Return to Home`) + `.btn-luxury btn-luxury--outline` (`Sign In`) actions.
- **bUnit Coverage**:
  - Update `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineUiTests.cs` to verify available + unavailable states and `.btn-luxury` CTAs on `Availability`.
  - Add `tests/ZeroCoolVenue.Tests/Features/Auth/AuthPagesUiTests.cs` to verify `Login`, `Register`, and `AccessDenied` editorial markup, accessible labels/alerts, and navigation links.

### Out of Scope
- Any backend, `IAuthService`, `IPipelineService`, DTO, database, or authorization-policy changes.
- Changes to `MainLayout.razor`, `SiteHeader.razor`, `SiteFooter.razor`, or `wwwroot/css/app.css`.
- Authenticated portal pages (`/portal`, `/admin/*`, `/superadmin/*`).
- Playwright visual diffing against `oasisgrandhall.com` (none of these 4 routes exist on the reference site).

### Target Files
> Edit or create ONLY these files:
- `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/Availability.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/Availability.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Register.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Register.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AccessDenied.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AccessDenied.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/Pipeline/PipelineUiTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Auth/AuthPagesUiTests.cs`

---

## 2. Design Tokens & CSS Gate Rules

- **Non-Reference Routes**: `/availability`, `/login`, `/register`, `/access-denied` *(no reference capture; run `verify-slice.ps1 -SkipVisual`)*
- **Allowed `app.css` Tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`
  - Typography: `--font-heading`, `--font-body`
  - Layout & Radii: `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared button utilities from `app.css`: `.btn-luxury`, `.btn-luxury--gold`, `.btn-luxury--outline`
- **Deterministic CSS Gate Requirements**:
  - **ZC1001**: No inline `style="..."` attributes in `.razor` files.
  - **ZC1002**: No hard-coded hex colors (`#...`) in `.razor.css` files; use `var(--...)` or `color-mix(in srgb, var(--...) X%, transparent)`.
  - **ZC1003**: No hard-coded `px` values for `padding`, `margin`, or `gap`; use `var(--space-*)` or `rem`.
  - **ZC1004**: Every `var(--...)` must be defined in `wwwroot/css/app.css`.
  - **ZC1005**: No Bootstrap or Tailwind utility class names.
  - **Touch Targets & A11y**: All interactive controls `min-height: 44px`; visible `:focus-visible` outlines; `role="alert"` on error messages and `role="status"` on confirmations.

---

## 3. Behavior (Gherkin for bUnit)

```gherkin
Feature: Non-reference public pages UI consistency and accessibility

  Scenario: Availability page displays available date state with luxury CTAs
    Given IPipelineService reports the selected date is available
    When Availability renders
    Then the status card shows the date is available
    And the primary actions use ".btn-luxury" styling linking to "/book-a-tour" and "/register"

  Scenario: Availability page displays unavailable date state with nearby open date pills
    Given IPipelineService reports the selected date is reserved with nearby available dates
    When Availability renders
    Then the status card shows the date is unavailable and lists clickable nearby date pills
    And the inquiry form renders labeled inputs and a ".btn-luxury" submit button

  Scenario: Login and Register pages render editorial auth cards with accessible controls
    Given IAuthService is registered
    When Login and Register render
    Then each page renders an editorial eyebrow, h1 heading, labeled inputs with autocomplete, and a ".btn-luxury" submit button
    And cross-navigation links connect "/login" and "/register"

  Scenario: AccessDenied page renders styled card with recovery navigation
    Given a user navigates to "/access-denied"
    When AccessDenied renders
    Then it renders the "Access Denied" heading, explanation text, a ".btn-luxury" link to "/", and an outline link to "/login"
```

---

## 4. Subtasks

- [x] **Stage 2 (Spec)**: Scope routes, target files, `app.css` tokens, CSS gate constraints, and Gherkin scenarios
- [x] **Stage 3 (Red)**: Generate failing bUnit tests in `PipelineUiTests.cs` and `AuthPagesUiTests.cs` via `.\.ai\run-stage.ps1 -Stage Tests -SlicePath .ai\slices\slice-50.md -IncludeUiRules`
- [x] **Stage 4 (Green)**: Implement UI polish across the 8 target `.razor` / `.razor.css` files (Claude Sonnet 5.5 High, or local `16384`)
- [x] **Stage 5 (Verify & Repair)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-50.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, ZC1001–ZC1005 CSS checks); repair locally if red (max 2 retries + Expert Fix)
- [x] **Stage 6 (Review & Commit)**: Run Pass-1 local diff review (`.\.ai\run-stage.ps1 -Stage Review -SlicePath .ai\slices\slice-50.md -IncludeUiRules` -> `qwen3:8b` `16384`: PASS), mark `Done`, commit, and refresh `.ai/repo-map.md`

---

## 5. Budget

- Local repair cap: max 2 attempts (`qwen3:8b` / `qwen3.5:9b`) + 1 Expert Fix (`qwen3-coder:30b` Q2_K); if still red, escalate once to frontier with `.ai/last-error.txt` and `git diff`.
