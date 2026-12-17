# Slice 56: Router Fallback States (`SignInRequired` & `PageNotFound`) (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: Standard UI pipeline (`verify-slice.ps1 -SlicePath .ai\slices\slice-56.md -SkipVisual` — `dotnet build -warnaserror`, `dotnet test`, and deterministic CSS checks ZC1001–ZC1005), followed by a Playwright regression check on locked reference routes.
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (bUnit) -> Stage 4 Green (`.razor` + `.razor.css`) -> Stage 5 (`verify-slice.ps1 -SkipVisual` + locked-route regression) -> Stage 6 (Diff review & commit)

---

## 1. Scope & Target Files

### In Scope
- **Unauthenticated Router Fallback (`SignInRequired` — `Features/Auth`)**:
  - Create a reusable `SignInRequired` component with isolated stylesheet using shared design tokens, editorial warm hero card styling (`data-testid="signin-required-hero"`, `--surface-warm`, `--card-radius`, `.eyebrow`, `--font-heading` display `<h1>`, `--brand-text-soft` body copy), `role="alert"`, `<PageTitle>Sign In Required | ZeroCoolVenue</PageTitle>`, and `.btn-luxury` actions linking to `/login` (primary) and `/` (outline).
- **Branded 404 Router Fallback (`PageNotFound` — `Layout`)**:
  - Create a reusable `PageNotFound` component with isolated stylesheet using shared design tokens, editorial warm hero card styling (`data-testid="not-found-hero"`, `--surface-warm`, `--card-radius`, `.eyebrow`, `--font-heading` display `<h1>`, `--brand-text-soft` body copy), `<PageTitle>Page Not Found | ZeroCoolVenue</PageTitle>`, and `.btn-luxury` actions linking to `/` (primary) and `/login` (outline).
- **Router Wiring (`Routes`)**:
  - Replace the inline unauthenticated `<section class="auth-prompt">` markup inside `<NotAuthorized>` with `<SignInRequired />`.
  - Add a `<NotFound>` branch wrapped in `<LayoutView Layout="typeof(MainLayout)">` rendering `<PageNotFound />`.
- **bUnit Coverage**:
  - Add `RouterFallbackUiTests.cs` asserting both `SignInRequired` and `PageNotFound` render their editorial hero cards, `.eyebrow`, semantic `<h1>`, accessible landmarks, and `.btn-luxury` links to `/login` and `/`.

### Out of Scope
- Any backend, service interface, DTO, endpoint, database, or authorization-policy changes.
- Changes to the shared stylesheet, main layout shell, or existing storefront pages.

### Target Files
> Edit or create ONLY these files:
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/SignInRequired.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/SignInRequired.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/PageNotFound.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/PageNotFound.razor.css`
- `src/ZeroCoolVenue.Web/Components/Routes.razor`
- `tests/ZeroCoolVenue.Tests/Features/Auth/RouterFallbackUiTests.cs`

---

## 2. Design Tokens & CSS Gate Rules

- **Non-Reference / Skipped-Visual Routes**: router fallback states (`<NotAuthorized>`, `<NotFound>`) *(run `verify-slice.ps1 -SlicePath .ai\slices\slice-56.md -SkipVisual`, then verify locked reference routes via `.ai\ui\verify-ui.ps1`)*
- **Allowed Design Tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`
  - Typography: `--font-heading`, `--font-body`
  - Layout & Radii: `--container-max`, `--header-height`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared button utilities: `.btn-luxury`, `.btn-luxury--gold`, `.btn-luxury--outline`
- **Deterministic CSS Gate Requirements**:
  - **ZC1001**: No inline `style="..."` attributes in Razor files.
  - **ZC1002**: No hard-coded hex colors (`#...`) in isolated stylesheets; use `var(--...)` or `color-mix(in srgb, var(--...) X%, transparent)`.
  - **ZC1003**: No hard-coded `px` values for `padding`, `margin`, `gap`, `inset`, or `border-radius`; use `var(--space-*)`, `var(--card-radius)`, `var(--btn-radius)`, or `rem`.
  - **ZC1004**: Every `var(--...)` must be defined in the shared stylesheet (or locally in the same isolated stylesheet).
  - **ZC1005**: No Bootstrap or Tailwind utility class names.
  - **Touch Targets & A11y**: All interactive controls `min-height: 44px`; visible `:focus-visible` outlines.

---

## 3. Behavior (Gherkin for bUnit)

```gherkin
Feature: Blazor router fallback states

  Scenario: SignInRequired renders editorial warm hero card with login and home luxury actions
    When SignInRequired renders
    Then it renders an alert section with "[data-testid='signin-required-hero']", an editorial ".eyebrow", a semantic "h1#signin-required-heading", a ".btn-luxury" link to "/login", and a ".btn-luxury.btn-luxury--outline" link to "/"

  Scenario: PageNotFound renders branded 404 editorial warm hero card with home and login luxury actions
    When PageNotFound renders
    Then it renders "[data-testid='not-found-hero']", an editorial ".eyebrow" indicating 404, a semantic "h1#not-found-heading", a ".btn-luxury" link to "/", and a ".btn-luxury.btn-luxury--outline" link to "/login"
```

---

## 4. Subtasks

- [x] **Stage 2 (Spec)**: Write Slice 56 spec scoping `SignInRequired`, `PageNotFound`, router wiring, and bUnit tests
- [x] **Stage 3 (Red)**: Add bUnit tests in `RouterFallbackUiTests.cs` for both fallback views
- [x] **Stage 4 (Green)**: Implement `SignInRequired`, `PageNotFound`, their isolated stylesheets, and wire `Routes.razor`
- [x] **Stage 5 (Verify & Repair)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-56.md -SkipVisual` and Playwright regression check on locked reference routes
- [x] **Stage 6 (Review & Commit)**: Run diff review, commit Slice 56, and refresh `.ai/repo-map.md`
