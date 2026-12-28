# Slice 105: Account Security MFA Management UI (`/account/security`) & Two-Step Login Challenge UI (`Login.razor`)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` (modifies auth login UI, account security page, and Platform Root route allowlist)
- **Owner / Stage**: Stage 2 (Frontier) -> Stage 3 Red (Ollama `qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Frontier UI implementation) -> Stage 5 (`verify-slice.ps1` CSS checks + Release `-warnaserror` build + `dotnet test`) -> Stage 6 (Pass-1 `qwen3:8b` `16384` -> Pass-2 High Security Audit)

---

## 1. Scope & Target Files

### In Scope
- Allow `/account` routes on the Platform Root host (`TenantResolutionMiddleware.IsAllowedPlatformRootPath`) so Platform Administrators and Platform-Root Vendors can access `/account/security` alongside tenant-host Venue Admins and Venue Customers.
- Add a **"Security & MFA"** navigation link (`/account/security`) inside `AccountPanel.razor` (after the existing role dashboard link so existing `AccountMenuUiTests` selectors stay intact).
- Create the interactive **`/account/security`** page (`AccountSecurity.razor` + `AccountSecurity.razor.css`) accessible to all authenticated web roles (`[Authorize]`, `@rendermode InteractiveServer`):
  - Overall MFA status summary badge (`MFA Enabled` vs `MFA Off (Optional)`).
  - One-time Recovery Codes display banner immediately following initial MFA enrollment or recovery code regeneration (dismissible, clears plaintext codes from memory).
  - **Authenticator App (TOTP)** card: begin setup -> renders scannable QR `<img src="data:image/svg+xml;base64,...">`, copyable manual key, 6-digit verification form -> verify & enable; disable with current password.
  - **Email Verification Codes** card: send verification email -> 6-digit verification form -> verify & enable; disable with current password.
  - **SMS Verification Codes** card: enter E.164 phone number -> send SMS code -> 6-digit verification form -> verify & enable; disable with current password; disabled with clear explanation when Global SMS Opt-Out is active.
  - **Recovery Codes** card: displays remaining recovery codes count and allows password-confirmed regeneration when MFA is enabled.
  - **Global SMS Opt-Out** card: explains that opting out disables BOTH SMS MFA and transactional SMS notifications; allows one-click opt-out when SMS MFA is off, requires current password when SMS MFA is active, and allows opting back in.
- Upgrade **`Login.razor`** (+ `Login.razor.css`) for **SSR-compatible two-step MFA login**:
  - Preserves 100% of Step 1 markup, accessibility attributes, `ReturnUrl` handling, and existing `AuthPagesUiTests` contracts.
  - When `IAuthService.LoginAsync` returns `Succeeded == true && RequiresMfa == true`, transitions to Step 2 (`FormName="login-mfa"`) carrying the opaque `ChallengeToken`, `ReturnUrl`, available methods, and masked destinations via form state.
  - Supports selecting among available methods (`Authenticator`, `Email`, `Sms`, `RecoveryCode`), clicking **"Send / Resend Verification Code"** (`IMfaService.SendLoginChallengeCodeAsync`) for `Email` or `Sms`, and submitting the verification code (`IMfaService.VerifyLoginChallengeAsync`) during SSR POST so `SignInManager.SignInAsync` writes the `ZeroCoolVenue.Auth` cookie natively, followed by safe local redirection via `AuthNavigationHelper.ResolvePostLoginPath`.
- Add comprehensive bUnit + HTTP end-to-end tests in `Slice105MfaUiAndFlowTests.cs` covering all UI flows and cross-role tenant-host + Platform-Root verification.

### Out of Scope
- Backend MFA APIs, TOTP/QR generation, and SMS opt-out persistence (completed in `slice-104`).
- Mandatory MFA enforcement (MFA remains optional/opt-in for all roles).
- Vendor subscription or billing changes.

### Target Files
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/LanguageResolutionMiddleware.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Localization/LanguageRoutingModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Layout/AccountPanel.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AccountSecurity.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AccountSecurity.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor.css`
- `tests/ZeroCoolVenue.Tests/Features/Auth/Slice105MfaUiAndFlowTests.cs`

---

## 2. Design Tokens & Visual Standards (Greenfield UI — No External Reference Site)

- **Route(s)**: `/account/security`, `/login`
- **Tokens to use** (strictly from `src/ZeroCoolVenue.Shared.UI/wwwroot/css/app.css`, enforcing `ZC1001`–`ZC1005`):
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`
  - Typography: `--font-heading`, `--font-body`
  - Spacing & Radii: `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--card-radius`, `--btn-radius`, `--container-max`, `--transition-smooth`
- **Constraints**:
  - Zero inline `style="..."` attributes (`ZC1001`), zero raw hex colors (`ZC1002`), zero raw `px` spacing/radii (`ZC1003`), only defined `app.css` tokens (`ZC1004`), zero Bootstrap/Tailwind utility classes (`ZC1005`).
  - Mobile-first CSS Grid / Flexbox layout with `min-height: 44px` touch targets and semantic `data-testid` attributes.
  - Inject only `I*Service` interfaces (`IMfaService`, `IAuthService`, `ITenantThemeService`). Resolve `IMfaService` optionally via `IServiceProvider` in `Login.razor` so legacy bUnit tests registering only `IAuthService` + `ITenantThemeService` continue passing unchanged.

---

## 3. Gherkin Acceptance Criteria

```gherkin
Feature: Account Security MFA Management & Two-Step Login Challenge UI

  Scenario: Account Security page renders all MFA methods and SMS opt-out controls for authenticated users
    Given an authenticated user (Administrator, VenueAdmin, VenueCustomer, or Vendor) loads "/account/security"
    And IMfaService.GetStatusAsync returns their current MFA and SMS opt-out status
    When the AccountSecurity component renders
    Then it displays cards for Authenticator App, Email Verification, SMS Verification, Recovery Codes, and Global SMS Opt-Out
    And AccountPanel renders a link to "/account/security" labeled "Security & MFA"

  Scenario: Authenticator App setup wizard shows QR image, manual key, and one-time recovery codes
    Given an authenticated user with MFA disabled opens "/account/security"
    When they click "Set Up Authenticator App"
    Then IMfaService.BeginAuthenticatorSetupAsync is called and the QR image data URI and manual entry key are rendered
    When they submit a 6-digit verification code
    Then IMfaService.VerifyAuthenticatorSetupAsync is called
    And the one-time recovery codes banner displays the newly generated recovery codes
    And clicking "I have saved these codes" clears the plaintext codes from the DOM

  Scenario: Email and SMS MFA enrollment and password-confirmed disable flows work cleanly
    Given an authenticated user opens "/account/security"
    When they start Email MFA enrollment and verify the emailed 6-digit code
    Then IMfaService.BeginEmailEnrollmentAsync and VerifyEmailEnrollmentAsync are invoked and status updates to enabled
    When they submit their current password to disable Email MFA
    Then IMfaService.DisableEmailAsync is invoked with the entered password and status updates to disabled

  Scenario: Global SMS Opt-Out disables SMS enrollment and requires password when SMS MFA is active
    Given an authenticated user has SMS MFA enabled and SmsOptOut is false
    When they view the Global SMS Opt-Out card on "/account/security"
    Then the UI warns that opting out disables both SMS MFA and transactional SMS notifications and shows a current password field
    When they submit their password to opt out of SMS
    Then IMfaService.UpdateSmsOptOutAsync is called with SmsOptOut true and their password
    And once SmsOptOut is true, SMS MFA enrollment controls are disabled and an opt-back-in button is shown

  Scenario: Two-step SSR Login transitions to MFA challenge, supports resend, and completes sign-in preserving ReturnUrl
    Given a user submits valid credentials on "/login?ReturnUrl=/portal"
    And IAuthService.LoginAsync returns RequiresMfa true with ChallengeToken and available methods Authenticator, Email, RecoveryCode
    When the Login component renders Step 2
    Then it shows the MFA verification form with method selector, code input, and Send/Resend button
    When the user selects Email and requests a verification code
    Then IMfaService.SendLoginChallengeCodeAsync is called with the ChallengeToken and Email
    When the user submits a valid code
    Then IMfaService.VerifyLoginChallengeAsync is called
    And on success NavigationManager navigates safely to "/portal"

  Scenario: Platform Root and Tenant Host serve "/account/security" and complete SSR two-step MFA login end-to-end
    Given a live test web host with a Platform Administrator on the Platform Root host and a Venue Customer on a tenant host
    When an anonymous client requests "/account/security"
    Then they are shown sign-in guidance (not authorized)
    When an authenticated Platform Administrator requests "/account/security" on the Platform Root host
    Then HTTP 200 is returned (not 404 from TenantResolutionMiddleware)
    When an MFA-enabled user completes Step 1 and Step 2 via HTTP POST to "/login"
    Then an authentication cookie is issued and the user is redirected to their role landing path
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 105 mini-spec authored (routes, target files, design tokens, 6 Gherkin scenarios)
- [x] **Stage 3 (Red)**: Local Ollama test generation (`qwen2.5-coder:7b`, `num_ctx: 8192`) via `.\.ai\run-stage.ps1 -Stage Tests -SlicePath .ai\slices\slice-105.md -NonInteractive`
- [x] **Stage 4 (Green)**: Implement `TenantResolutionMiddleware.cs`, `LanguageResolutionMiddleware.cs`, `LanguageRoutingModels.cs`, `AccountPanel.razor`, `AccountSecurity.razor` + `.razor.css`, `Login.razor` + `.razor.css`, and `Slice105MfaUiAndFlowTests.cs`
- [x] **Stage 5 (Deterministic Gate)**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-105.md -CssChecksOnly`, Release `-warnaserror` build, and full `dotnet test` green (`600 / 600` passed)
- [x] **Stage 6 (Pass-1 Review)**: `.\.ai\run-stage.ps1 -Stage Review -SlicePath .ai\slices\slice-105.md -NumCtx 16384 -NonInteractive` (Pass-1a login/routing + Pass-1b `AccountSecurity.razor`)
- [x] **Stage 6 (Pass-2 Audit & Commit)**: High-risk security audit on `git diff --staged`, ledger update, commit, and `.ai/update-repo-map.ps1`
