# Slice 54: Remaining Venue Admin Subpages UI Polish (`/admin/homepage`, `/admin/payments`, `/admin/calendar`, `/admin/notifications`) (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: Standard UI pipeline (non-reference authenticated venue admin routes — no Oasis Grand Hall reference capture). Stage 5 gate = `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-54.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, and deterministic CSS checks ZC1001–ZC1005).
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (bUnit) -> Stage 4 Green (`.razor` + `.razor.css`) -> Stage 5 (`verify-slice.ps1 -SkipVisual`)

---

## 1. Scope & Target Files

### In Scope
- **Homepage & Style Studio (`/admin/homepage` — `VenueAdminHomepage.razor`, `VenueAdminHomepage.razor.css`, `HomePageEditorPanel.razor`, `HomePageEditorPanel.razor.css`)**:
  - Add `<PageTitle>Venue Admin | Homepage &amp; Style Studio</PageTitle>`.
  - Create `VenueAdminHomepage.razor.css` and upgrade `.venue-homepage-admin__header` to the editorial warm hero card (`--surface-warm`, `--card-radius`, `.eyebrow` `Venue Administration`, `--font-heading` display `<h1>`, `--brand-text-soft` subtitle, `.btn-luxury.btn-luxury--outline` Back to Admin link).
  - Upgrade `HomePageEditorPanel.razor` buttons to `.btn-luxury` / `.btn-luxury.btn-luxury--outline` / `.btn-luxury.btn-luxury--outline.btn-luxury--danger`.
  - Upgrade `HomePageEditorPanel.razor.css` to `app.css` design tokens (`--section-about-bg`, `--surface-warm`, `--brand-secondary`, `--card-radius`, `--btn-radius`, `--space-*`, `color-mix()`), removing all hard-coded hex colors and `px` spacing/radii, and adding `:focus-visible` outlines.
- **Stripe Payments & History (`/admin/payments` — `VenueAdminPayments.razor` & `VenueAdminPayments.razor.css`)**:
  - Add `<PageTitle>Venue Admin | Stripe Payments &amp; History</PageTitle>`.
  - Upgrade `.payments-header` to the editorial warm hero card with `.eyebrow` `Venue Administration` and refined `.provider-badge`.
  - Replace `.btn-primary` with `.btn-luxury` and standardize payment status chips on `.status-badge` using token-derived `color-mix()` palettes.
  - Style Blazor `<InputText>`, `<InputSelect>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` outline) and remove all hard-coded hex colors and `px` spacing/radii.
- **Calendar Sync Integration (`/admin/calendar` — `VenueAdminCalendar.razor` & `VenueAdminCalendar.razor.css`)**:
  - Add `<PageTitle>Venue Admin | Calendar Sync Integration</PageTitle>`.
  - Upgrade `.calendar-header` to the editorial warm hero card with `.eyebrow` `Venue Administration` and refined `.provider-badge`.
  - Replace `.btn-primary` with `.btn-luxury` and `.btn-secondary` with `.btn-luxury.btn-luxury--outline`.
  - Style Blazor `<InputText>`, `<InputSelect>`, `<InputCheckbox>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` outline) and remove all hard-coded hex colors and `px` spacing/radii.
- **Email & SMS Notifications (`/admin/notifications` — `VenueAdminNotifications.razor` & `VenueAdminNotifications.razor.css`)**:
  - Add `<PageTitle>Venue Admin | Email &amp; SMS Notifications</PageTitle>`.
  - Upgrade `.notifications-header` to the editorial warm hero card with `.eyebrow` `Venue Administration` and refined `.provider-badge` pills.
  - Replace `.btn-primary` submit buttons with `.btn-luxury`.
  - Style Blazor `<InputText>`, `<InputSelect>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` outline) and polish `.maildev-hint`, `.logs-table`, and `.status-badge--*` using `app.css` tokens and `color-mix()`.
- **bUnit Coverage**:
  - Extend `VenueAdminHomepageTests.cs`, `PaymentUiTests.cs`, `VenueAdminCalendarTests.cs`, and `VenueAdminNotificationsTests.cs` to assert editorial eyebrow, `<VenueAdminNav />` (`[data-testid='venue-admin-nav']`), and `.btn-luxury` action controls on all four subpages.

### Out of Scope
- Any backend, service interface, DTO, endpoint, database, or authorization-policy changes.
- Changes to `wwwroot/css/app.css`, `VenueAdminNav.razor`, or `MainLayout.razor`.

### Target Files
> Edit or create ONLY these files:
- `src/ZeroCoolVenue.Shared.UI/Features/Homepage/VenueAdminHomepage.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Homepage/VenueAdminHomepage.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorPanel.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorPanel.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/VenueAdminPayments.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/VenueAdminPayments.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Calendar/VenueAdminCalendar.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Calendar/VenueAdminCalendar.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Notifications/VenueAdminNotifications.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Notifications/VenueAdminNotifications.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/Homepage/VenueAdminHomepageTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentUiTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Calendar/VenueAdminCalendarTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Notifications/VenueAdminNotificationsTests.cs`

---

## 2. Design Tokens & CSS Gate Rules

- **Non-Reference Routes**: `/admin/homepage`, `/admin/payments`, `/admin/calendar`, `/admin/notifications` *(no reference capture; run `verify-slice.ps1 -SkipVisual`)*
- **Allowed `app.css` Tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`
  - Typography: `--font-heading`, `--font-body`
  - Layout & Radii: `--container-max`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared button utilities from `app.css`: `.btn-luxury`, `.btn-luxury--gold`, `.btn-luxury--outline`
- **Deterministic CSS Gate Requirements**:
  - **ZC1001**: No inline `style="..."` attributes in `.razor` files.
  - **ZC1002**: No hard-coded hex colors (`#...`) in `.razor.css` files; use `var(--...)` or `color-mix(in srgb, var(--...) X%, transparent)`.
  - **ZC1003**: No hard-coded `px` values for `padding`, `margin`, `gap`, `inset`, or `border-radius`; use `var(--space-*)`, `var(--card-radius)`, `var(--btn-radius)`, or `rem`.
  - **ZC1004**: Every `var(--...)` must be defined in `wwwroot/css/app.css` (or locally in the same `.razor.css`).
  - **ZC1005**: No Bootstrap or Tailwind utility class names.
  - **Touch Targets & A11y**: All interactive controls `min-height: 44px`; visible `:focus-visible` outlines.

---

## 3. Behavior (Gherkin for bUnit)

```gherkin
Feature: Remaining Venue Admin subpages UI polish

  Scenario: VenueAdminHomepage renders editorial hero, shared nav, and luxury studio actions
    Given IHomePageService returns a tenant homepage configuration
    When VenueAdminHomepage renders
    Then it renders the editorial eyebrow, "[data-testid='venue-admin-nav']", a ".btn-luxury.btn-luxury--outline" link to "/admin", a ".btn-luxury.btn-luxury--outline" Reset to Oasis Preset button, and ".btn-luxury" Save Homepage & Style submit buttons

  Scenario: VenueAdminPayments renders editorial hero, shared nav, and luxury config submit
    Given IPaymentService returns Stripe config and payment history
    When VenueAdminPayments renders
    Then it renders the editorial eyebrow, "[data-testid='venue-admin-nav']", the payment provider badge, and a ".btn-luxury" Save Payment Configuration submit button

  Scenario: VenueAdminCalendar renders editorial hero, shared nav, and luxury calendar actions
    Given ICalendarSyncService returns calendar provider configuration
    When VenueAdminCalendar renders
    Then it renders the editorial eyebrow, "[data-testid='venue-admin-nav']", a ".btn-luxury" Save Calendar Settings submit button, and a ".btn-luxury.btn-luxury--outline" Test Calendar Connection submit button

  Scenario: VenueAdminNotifications renders editorial hero, shared nav, and luxury notification actions
    Given INotificationService returns notification config and delivery logs
    When VenueAdminNotifications renders
    Then it renders the editorial eyebrow, "[data-testid='venue-admin-nav']", provider badges, and ".btn-luxury" submit buttons for Save Notification Settings and Send Test Notification
```

---

## 4. Subtasks

- [x] **Stage 2 (Spec)**: Scope `/admin/homepage`, `/admin/payments`, `/admin/calendar`, and `/admin/notifications` UI polish and bUnit scenarios
- [x] **Stage 3 (Red)**: Add bUnit assertions for all four remaining admin subpages
- [x] **Stage 4 (Green)**: Upgrade `.razor` and `.razor.css` for all four subpages (including `HomePageEditorPanel.razor` and `HomePageEditorPanel.razor.css`) to `app.css` tokens, `.btn-luxury` buttons, and ZC1001–ZC1005 compliance
- [x] **Stage 5 (Verify & Repair)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-54.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, ZC1001–ZC1005: 100% green)
