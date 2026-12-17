# Slice 55: Platform SuperAdmin & Public Payment Checkout UI Polish (`/superadmin`, `/superadmin/tenants/{TenantId:guid}`, `/payment`) (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: Standard UI pipeline (`verify-slice.ps1 -SlicePath .ai\slices\slice-55.md -SkipVisual` — `dotnet build -warnaserror`, `dotnet test`, and deterministic CSS checks ZC1001–ZC1005).
- **Owner / Stage**: Stage 2 (Spec) -> Stage 3 Red (bUnit) -> Stage 4 Green (`.razor` + `.razor.css`) -> Stage 5 (`verify-slice.ps1 -SkipVisual`)

---

## 1. Scope & Target Files

### In Scope
- **Platform SuperAdmin Dashboard (`/superadmin` — `SuperAdminDashboard.razor`, `SuperAdminDashboard.razor.css`)**:
  - Add `<PageTitle>Platform Administration | ZeroCoolVenue</PageTitle>`.
  - Upgrade `.superadmin-header` to the editorial warm hero card (`data-testid="superadmin-dashboard-hero"`, `--surface-warm`, `--card-radius`, `.eyebrow` `Platform Administration`, `--font-heading` display `<h1>`, `--brand-text-soft` subtitle, and tenant count badge).
  - Replace `.btn-secondary` ("Manage Tenant") with `.btn-luxury.btn-luxury--outline` and `.btn-primary` ("Provision Tenant") with `.btn-luxury`.
  - Upgrade metrics cards, panels, tenant cards, status badges, and banners to `app.css` design tokens and `color-mix()`.
  - Style Blazor `<InputText>`, `<InputNumber>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` outline) and remove all hard-coded hex colors and `px` spacing/radii.
- **Platform SuperAdmin Tenant Detail (`/superadmin/tenants/{TenantId:guid}` — `SuperAdminTenantDetail.razor`, `SuperAdminTenantDetail.razor.css`)**:
  - Add `<PageTitle>` reflecting the loaded tenant name (or `Tenant Not Found`).
  - Upgrade `.detail-header` to the editorial warm hero card (`data-testid="superadmin-tenant-detail-hero"`) with `.eyebrow` `Platform Administration`, `.status-badge`, and a `.btn-luxury.btn-luxury--outline` link back to `/superadmin`.
  - Replace `.btn-secondary` ("Update Status") with `.btn-luxury.btn-luxury--outline`, `.btn-primary` ("Save Settings", "Add Domain") with `.btn-luxury`, and `.btn-danger` ("Remove") with `.btn-luxury.btn-luxury--outline.btn-luxury--danger`.
  - Style Blazor `<InputText>`, `<InputNumber>`, `<InputCheckbox>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` outline) and remove all hard-coded hex colors and `px` spacing/radii.
- **Platform SuperAdmin Tenant Homepage Panel (`/superadmin/tenants/{TenantId:guid}/homepage` & embedded — `SuperAdminTenantHomepagePanel.razor`, `SuperAdminTenantHomepagePanel.razor.css`)**:
  - Wrap in `.tenant-homepage-panel` (`data-testid="superadmin-tenant-homepage-panel"`) with isolated `SuperAdminTenantHomepagePanel.razor.css` styling `.tenant-homepage-panel__error` using `app.css` tokens (`--brand-error`, `--card-radius`, `--space-*`, `color-mix()`).
- **Public Payment Checkout (`/payment`, `/pay-retainer` — `PaymentPage.razor`, `PaymentPage.razor.css`)**:
  - Upgrade `.payment-intro` to the editorial warm hero card (`data-testid="payment-page-hero"`, `--surface-warm`, `--card-radius`, `.eyebrow` / `.payment-eyebrow`, semantic `<h1 id="payment-heading" class="payment-heading">`, `--brand-text-soft` lead).
  - Upgrade "Pay Now" submit button to `.btn-luxury.payment-submit-btn` (keeping `title="Proceed to Payment"`) and "Continue to Secure Checkout" link to `.btn-luxury.checkout-link`.
  - Style Blazor `<InputText>`, `<InputDate>`, `<InputSelect>`, `<InputNumber>`, and `<ValidationSummary>` via `::deep` selectors (`min-height: 44px`, `:focus-visible` outline).
  - Convert all hard-coded hex colors and `px` spacing/radii in `PaymentPage.razor.css` to `app.css` tokens (`--section-about-bg`, `--surface-warm`, `--brand-secondary`, `--brand-primary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--card-radius`, `--btn-radius`, `--space-*`, `rem`, `color-mix()`).
- **bUnit Coverage**:
  - Extend `SuperAdminDashboardTests.cs`, `SuperAdminTenantHomepagePanelTests.cs`, and `PaymentUiTests.cs`, and add `SuperAdminTenantDetailTests.cs` to assert editorial hero headers, `.eyebrow`, `.btn-luxury` action controls, and panel/error rendering.

### Out of Scope
- Any backend, service interface, DTO, endpoint, database, or authorization-policy changes.
- Changes to `wwwroot/css/app.css`, `MainLayout.razor`, or `HomePageEditorPanel.razor`.

### Target Files
> Edit or create ONLY these files:
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantHomepagePanel.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantHomepagePanel.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminDashboardTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminTenantDetailTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/SuperAdminTenantHomepagePanelTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentUiTests.cs`

---

## 2. Design Tokens & CSS Gate Rules

- **Non-Reference / Skipped-Visual Routes**: `/superadmin`, `/superadmin/tenants/{TenantId:guid}`, `/payment` *(run `verify-slice.ps1 -SlicePath .ai\slices\slice-55.md -SkipVisual`)*
- **Allowed `app.css` Tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`
  - Typography: `--font-heading`, `--font-body`
  - Layout & Radii: `--container-max`, `--header-height`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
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
Feature: Platform SuperAdmin & Public Payment Checkout UI polish

  Scenario: SuperAdminDashboard renders editorial hero and luxury tenant/provision actions
    Given IPlatformAdminService returns a platform overview with active and suspended tenants
    When SuperAdminDashboard renders
    Then it renders "[data-testid='superadmin-dashboard-hero']", the editorial ".eyebrow", ".btn-luxury.btn-luxury--outline" Manage Tenant links, and a ".btn-luxury" Provision Tenant submit button

  Scenario: SuperAdminTenantDetail renders editorial hero, back link, and luxury management actions
    Given IPlatformAdminService returns a tenant detail with multiple mapped domains
    When SuperAdminTenantDetail renders
    Then it renders "[data-testid='superadmin-tenant-detail-hero']", the editorial ".eyebrow", a ".btn-luxury.btn-luxury--outline" Back to Platform Administration link, ".btn-luxury.btn-luxury--outline" Update Status button, ".btn-luxury" Save Settings and Add Domain buttons, and ".btn-luxury.btn-luxury--outline.btn-luxury--danger" Remove buttons

  Scenario: SuperAdminTenantHomepagePanel wraps editor and styled error alert
    Given IHomePageService returns a failure or tenant homepage configuration
    When SuperAdminTenantHomepagePanel renders
    Then it renders "[data-testid='superadmin-tenant-homepage-panel']" and displays an accessible alert banner on load failure

  Scenario: PaymentPage renders editorial warm hero, semantic h1, and luxury submit button
    Given IPaymentService returns public payment policy
    When PaymentPage renders
    Then it renders "[data-testid='payment-page-hero']", an "h1#payment-heading", and a "button.btn-luxury[type='submit']" Pay Now control with title "Proceed to Payment"
```

---

## 4. Subtasks

- [x] **Stage 2 (Spec)**: Scope `/superadmin`, `/superadmin/tenants/{TenantId:guid}`, `SuperAdminTenantHomepagePanel`, and `/payment` UI polish and bUnit scenarios
- [x] **Stage 3 (Red)**: Add bUnit assertions for `SuperAdminDashboard`, `SuperAdminTenantDetail`, `SuperAdminTenantHomepagePanel`, and `PaymentPage`
- [x] **Stage 4 (Green)**: Upgrade `.razor` and `.razor.css` to `app.css` tokens, editorial warm hero headers, `.btn-luxury` buttons, `::deep` Blazor form/validation styling, and ZC1001–ZC1005 compliance
- [x] **Stage 5 (Verify & Repair)**: Run `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-55.md -SkipVisual` (`dotnet build -warnaserror`, `dotnet test`, ZC1001–ZC1005: 100% green)
