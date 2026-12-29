# Slice 113: Guided Stripe Self-Connect (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` *(adds `ISetupPaymentsService` & `IStripeConnectClient`, owner-only auth checks, external Stripe Connect HTTP calls, HMAC-verified Connect webhooks, and Android WebView return seam)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High / Gemini High fallback) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High / Gemini High fallback) -> Stage 5 (`verify-slice.ps1` build, tests, CSS checks) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b` + `llama3.1:8b` -> Claude Opus 5.5 High / Gemini High Pass-2 audit)

---

## 1. Scope & Target Files

### In Scope
- Hosted Standard Stripe Connect onboarding via Account Links (Option A: Standard accounts + Account Links + live account status sync), backed by a pluggable Stripe Connect client supporting both real Stripe HTTP API calls and deterministic local Stub mode (no secret keys ever pasted by owners; zero split payouts; zero application fee; venue is 100% merchant of record; SaaS fee stays completely separate).
- Live Stripe account status synchronization recording charges enabled, payouts enabled, details submitted, currently-due requirements, and Test vs Live mode into the existing venue Stripe connection entity and tenant payment provider config.
- Unmistakable Test Mode vs Live Mode badges, warnings, and plain-language merchant-of-record disclosure in the guided setup UI.
- Owner-only connect, continue onboarding, refresh, and disconnect/deauthorize actions (respecting the configurable staff-can-commit policy option) with full setup audit logging; non-owner staff can view status read-only and receive 403 on mutations.
- Dynamic checklist reversion: disconnecting Stripe or having charges disabled immediately marks the payments setup step incomplete and blocks go-live.
- Venue-scoped Stripe Connect webhook endpoint verifying platform Connect webhook signatures and strictly matching the event account ID to the owning venue's connected Stripe account ID (rejecting forged, unknown, or cross-tenant events).
- Android WebView external navigation and callback return seam so hosted Stripe onboarding opens externally and returns cleanly to the setup payments callback route.
- Updating the setup checklist catalog route for payments to the new guided setup payments page.

### Out of Scope
- Modifying existing customer checkout flows, refund flows, or SaaS subscription billing (which remain separate).
- Replacing the legacy advanced payments history admin page (which stays intact for payment history).
- Building Starter Presets, Vendors setup step (Slice 114), or Go-Live review queue (Slice 115).
- Adding new PostgreSQL tables or columns (the venue Stripe connections table already exists from Slice 106).

### Target Files
> Only these files may be created or modified in this slice.
- `src/ZeroCoolVenue.Shared.UI/Features/Mobile/VenueWebViewPolicy.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupChecklistModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/SetupPaymentsModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupPayments.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Setup/VenueAdminSetupPayments.razor.css`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/PaymentContracts.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/StripeConnectClient.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupPaymentsService.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupPaymentsService.Webhooks.cs`
- `src/ZeroCoolVenue.Web/Features/Setup/SetupPaymentsEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `tests/ZeroCoolVenue.Tests/Setup/Slice113SetupPaymentsTests.cs`

---

## 2. Reference, Routes & Design Tokens

- **Route(s)**: `/admin/setup/payments`, `/admin/setup/payments/callback`
- **Reference Website Note**: Internal admin setup route with no public Oasis reference counterpart. Verified via deterministic CSS checks (`ZC1001`–`ZC1005`), bUnit component tests, and SQLite/HTTP integration tests.
- **Tokens to use** (defined in shared stylesheet): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--brand-error`, `--section-about-bg`, `--font-heading`, `--font-body`, `--btn-radius`, `--card-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--transition-smooth`
- **CSS Guardrails**: Pure CSS Grid & Flexbox, mobile-first with `min-height: 2.75rem` touch targets, zero inline styles, zero hard-coded hex colors or px spacing, zero Bootstrap/Tailwind classes.

---

## 3. Contracts & Security Invariants

### Shared Contracts (SetupPaymentsModels)
- `SetupStripeStatusDto`:
  - `TenantId`, `VenueName`, `VenueSlug`, `State`, `StripeAccountId`
  - `ChargesEnabled`, `PayoutsEnabled`, `DetailsSubmitted`, `RequirementsDue` (`IReadOnlyList<string>`)
  - `IsLiveMode`, `IsStubMode`, `EnvironmentModeLabel`, `EnvironmentWarning`, `MoneyFlowDisclosure`
  - `CanManageConnection`, `IsOwner`, `CanEdit`, `BlocksGoLive`, `StatusGuidance`
  - `ConnectedAtUtc`, `DisconnectedAtUtc`, `LastRefreshedAtUtc`
- `StartStripeConnectRequest(string? ReturnBaseUrl = null)`
- `StartStripeConnectResponse(string StripeAccountId, string OnboardingUrl, string State, bool IsLiveMode, bool IsStubMode, DateTimeOffset ExpiresAtUtc)`
- `DisconnectStripeRequest(string? Reason = null)`
- `StripeConnectWebhookResultDto(bool Processed, string EventType, string? StripeAccountId, Guid? TenantId, string? NewState, bool ChargesEnabled)`
- `ISetupPaymentsService`:
  - `GetStatusAsync(CancellationToken)`
  - `StartOrContinueConnectAsync(StartStripeConnectRequest? request = null, CancellationToken)`
  - `SyncStatusAsync(bool fromCallback = false, CancellationToken)`
  - `DisconnectAsync(DisconnectStripeRequest? request = null, CancellationToken)`
  - `ProcessConnectWebhookAsync(string payload, string signatureHeader, CancellationToken)`

### Android / Mobile Navigation Seam (VenueWebViewPolicy)
- `ISetupExternalNavigationPolicy`:
  - `EvaluateExternalSetupUri(Uri? targetUri, Uri baseVenueUri)` -> `WebViewNavigationDecision`
  - `IsStripeConnectCallbackUri(Uri? targetUri, Uri baseVenueUri)` -> `bool`
  - `BuildReturnUrl(Uri baseVenueUri, string relativeCallbackPath, string? activeVenueSlug = null)` -> `string`
- `DefaultSetupExternalNavigationPolicy` delegating to `VenueWebViewPolicy` so hosted Stripe onboarding opens externally and callback URLs on the venue origin or platform subdomain stay in the WebView.

### Pluggable Stripe Connect Client (StripeConnectClient)
- `IStripeConnectClient`:
  - `IsStubMode`, `IsLiveKeyMode`
  - `CreateStandardAccountAsync(string venueName, string? contactEmail, Guid tenantId, CancellationToken)`
  - `CreateAccountLinkAsync(string accountId, string returnUrl, string refreshUrl, CancellationToken)`
  - `GetAccountStatusAsync(string accountId, CancellationToken)`
  - `DeauthorizeOrDisconnectAsync(string accountId, CancellationToken)`
- Real HTTP mode calls Stripe Standard Accounts, Account Links, and Account Retrieval endpoints using the platform secret key; never passes any application fee or split transfer parameter.
- Local Stub mode activates automatically when no platform secret key is configured, generating a deterministic test account ID and local callback URL with Test/Stub mode clearly flagged.

### API Endpoints
- `GET /api/admin/setup/payments` (venue read-only+) -> returns `SetupStripeStatusDto`
- `POST /api/admin/setup/payments/connect` (venue admin route + owner-only service guard) -> starts or resumes Stripe onboarding
- `POST /api/admin/setup/payments/refresh` (venue admin route + owner-only service guard) -> syncs live account status from Stripe
- `POST /api/admin/setup/payments/disconnect` (venue admin route + owner-only service guard) -> disconnects Stripe account and writes audit entry
- `POST /api/payments/webhooks/stripe-connect` (anonymous, HMAC-SHA256 verified) -> processes `account.updated` strictly scoped to the matching venue's `StripeAccountId`

---

## 4. Behavior (Gherkin Scenarios)

```gherkin
Feature: Guided Stripe Self-Connect in Venue Setup

  Scenario: Owner starts Stripe Standard Connect onboarding and syncs live account readiness on callback
    Given an unpublished venue with no Stripe connection and an authenticated Venue Owner
    When the Owner starts Stripe Connect onboarding and returns to the payments callback
    Then a Standard Stripe account and hosted onboarding link are created without requesting any secret keys
    And syncing live status records charges enabled, payouts enabled, requirements due, and Test or Live mode
    And the tenant payment provider config switches to StripeConnect with the connected account ID
    And a SetupAuditEntry records the connection and the payments setup step becomes Complete

  Scenario: Non-owner staff can view Stripe status but cannot connect, refresh, or disconnect
    Given a venue with a Manager and a ReadOnly staff member
    When the Manager or ReadOnly member requests the setup payments status
    Then status, Test or Live badge, and merchant-of-record disclosure are returned with CanManageConnection false
    When the Manager attempts to start Stripe Connect, refresh status, or disconnect Stripe
    Then the service rejects each mutation with 403 Forbidden and leaves the Stripe connection unchanged

  Scenario: Owner disconnects Stripe and setup checklist immediately re-blocks go-live
    Given a venue with a Connected Stripe account whose charges are enabled and payments step Complete
    When the Venue Owner disconnects the Stripe account with a reason
    Then the connection state becomes Disconnected with ChargesEnabled false and PayoutsEnabled false
    And the tenant payment provider config clears the connected account ID
    And a SetupAuditEntry records the disconnect with actor attribution
    And the setup checklist immediately reverts the payments step to NotStarted and blocks go-live

  Scenario: Connect webhook verifies signature and strictly scopes updates to matching venue account
    Given Venue A connected to Stripe account acct_venue_a and Venue B connected to acct_venue_b
    When a signed account.updated webhook arrives for acct_venue_a with requirements currently due and charges disabled
    Then Venue A updates to ActionNeeded with the due requirements recorded and a SetupAuditEntry logged
    And Venue B remains completely untouched
    When a webhook arrives with an invalid signature, mismatched account/object ID, or unknown account ID
    Then the service rejects the webhook with 400 or 404 and modifies no venue records

  Scenario: Android WebView navigation policy opens Stripe Connect externally and allows callback return in WebView
    Given a venue hosted at a custom domain or platform subdomain
    When navigation targets hosted Stripe Connect onboarding on connect.stripe.com
    Then the policy decides OpenExternally
    When navigation returns to the venue payments callback path on the venue domain or platform subdomain
    Then the policy decides AllowInWebView and identifies the URL as a Stripe Connect callback

  Scenario: Guided Setup Payments UI renders Test vs Live clarity, merchant-of-record disclosure, and owner-only controls
    Given the VenueAdminSetupPayments Blazor component rendered in bUnit
    When an Owner views a Test Mode venue with ActionNeeded requirements due
    Then the UI renders an unmistakable Test Mode badge and warning, the 100% merchant-of-record zero-commission notice, the due requirements list, and active Connect and Disconnect actions
    When a non-owner views the same page
    Then the UI displays the owner-only permission notice and omits Connect and Disconnect mutation buttons
```

---

## 5. Subtasks

- [x] **Stage 2**: Slice 113 mini-spec finalized with contracts, security invariants, and Gherkin scenarios
- [x] **Stage 3 (Red)**: Failing xUnit/bUnit tests generated (`qwen2.5-coder:7b`, `num_ctx: 8192`) covering all 6 Gherkin scenarios
- [x] **Stage 4 (Green)**: Implemented target files adhering to C# and Blazor UI standards (`app.css` tokens, pure CSS Grid/Flexbox)
- [x] **Stage 5 (Verify)**: `dotnet build -warnaserror`, full `dotnet test`, and `verify-slice.ps1 -CssChecksOnly` all green
- [x] **Stage 6 Pass-1**: Local multi-family diff review (`Review`, `Review2`, `Review3`) green
- [x] **Stage 6 Pass-2**: Architectural & security audit on `git diff --staged` (webhook signature + account scoping, owner-only auth, zero secret leakage, zero split payouts, tenant isolation)
- [x] **Post-Commit**: Update `.ai/slices/slice-113.md` to `Status: Done`, log ledger rows, commit, and refresh `.ai/repo-map.md`
