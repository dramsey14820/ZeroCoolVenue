# Slice 12: Pluggable Stripe Payments (Stripe Connect & Per-Tenant Encrypted API Keys) & Webhooks

- **Status**: `Done`
- **Risk**: `High` *(Adds `Payment` `ITenantEntity` table with unique indexes, `StripePaymentProvider` supporting `StripeConnect` and `StripeApiKeys`, `IDataProtector` encryption of Stripe secret/webhook keys in `Tenant.ProviderConfigJson`, constant-time HMAC-SHA256 `Stripe-Signature` verification, idempotent webhook processing transitioning `EventReservation` to `DateHeld` + sending `PaymentReceipt` notifications, `/api/payments/*` & `/api/admin/payments/*` endpoints, and `/payment` + `/admin/payments` UI -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Implementation & Verification) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Add `Payment` (`payments`) `ITenantEntity` entity and EF Core mapping in `AppDbContext` with automatic global `TenantId` query filter, unique index on `external_checkout_id`, and unique filtered index on `external_payment_id WHERE external_payment_id IS NOT NULL`.
- Implement pluggable payment provider infrastructure (`Infrastructure/Providers/Payments/`):
  - `IPaymentProvider` supporting **Stub** (local dev & automated test checkout + HMAC-SHA256 webhook verification), **StripeConnect** (platform Stripe key + per-tenant `Stripe-Account` header), and **StripeApiKeys** (per-tenant encrypted Stripe secret key & webhook secret).
  - `StripeSignatureVerifier`: constant-time (`CryptographicOperations.FixedTimeEquals`) HMAC-SHA256 verification of Stripe `Stripe-Signature` (`t=...,v1=...`) headers with 5-minute replay tolerance via injected `TimeProvider`.
  - `IPaymentProviderFactory`: resolves per-tenant provider from `Tenant.ProviderConfigJson` (`"Payments"` section), decrypting `ProtectedSecretKey` and `ProtectedWebhookSecret` via `IDataProtectionProvider.CreateProtector("ZeroCoolVenue.TenantPaymentSecrets.v1")`.
- Implement `IPaymentService` / `PaymentService` scoped strictly to `_tenantContext.TenantId`:
  - `GetPublicPaymentPolicyAsync` / `GetAdminConfigAsync` / `UpdateAdminConfigAsync` (redacted `HasSecretKey` & `HasWebhookSecret` flags; merges `"Payments"` into `Tenant.ProviderConfigJson` preserving `"Storage"`, `"Notifications"`, and `"Calendar"`).
  - `CreateCheckoutSessionAsync(CreateCheckoutRequest, CancellationToken)`: enforces `AcceptedNonRefundableTerms == true`, calculates server-side deposit/balance amount from tenant `PaymentRulesJson` / `EventReservation`, creates/links `Lead` + `PendingDeposit` `EventReservation` when needed, rejects already-held dates with `409 Conflict`, creates checkout session via `IPaymentProvider`, and persists `Payment` (`Status = Pending`).
  - `ProcessStripeWebhookAsync(string payload, string signatureHeader, CancellationToken)`: verifies signature (`400 Bad Request` on invalid signature), idempotently marks `Payment.Status = Succeeded` (`AlreadyProcessed = true` on duplicate delivery), transitions `EventReservation.Status = DateHeld` with `BalanceDueDate = EventDate.AddDays(-BalanceDueDaysBeforeEvent)`, updates `Lead.Status = Booked`, and dispatches `NotificationTemplates.PaymentReceipt` Email (+ optional E.164 SMS) post-commit via `INotificationService`.
  - `GetAdminPaymentHistoryAsync(int take, CancellationToken)`: tenant-scoped payment history ordered newest-first (`AsNoTracking()`).
- Expose `PaymentEndpoints`:
  - Public (`AllowAnonymous`): `GET /api/payments/policy`, `POST /api/payments/checkout`, `POST /api/payments/webhooks/stripe`.
  - Admin (`AppPolicies.RequireVenueAdmin`): `GET /api/admin/payments/config`, `PUT /api/admin/payments/config`, `GET /api/admin/payments/history`.
- Build Shared UI pages (pure CSS Grid/Flexbox, mobile-first, `min-height: 44px`, `I*Service` injection only):
  - `PaymentPage.razor` & `PaymentPage.razor.css` (`/payment`, `StorefrontSeoHead`)
  - `VenueAdminPayments.razor` & `VenueAdminPayments.razor.css` (`/admin/payments`, `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`)

### Out of Scope
- Recurring installment payment plans, saved payment methods, and automated dunning (post-v1).
- Customer self-service payment history & balance checkout inside `/portal` (Slice 13).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor` & `PaymentPage.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/VenueAdminPayments.razor` & `VenueAdminPayments.razor.css`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Payment.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/PaymentContracts.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/StripeSignatureVerifier.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/StubPaymentProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/StripePaymentProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Payments/PaymentProviderFactory.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentService.cs`
  - `src/ZeroCoolVenue.Web/Features/Payments/PaymentEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Providers/Payments/PaymentProviderTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Payments/PaymentUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs` *(add `DbSet<Payment> Payments` and entity config)*
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Payments`)*
  - `src/ZeroCoolVenue.Web/appsettings.json` *(add `Payments` config section)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(configure `PaymentOptions`, register Stripe `HttpClient`, `IPaymentProviderFactory`, `IPaymentService`, call `app.MapPaymentEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Pluggable Stripe Payments (Connect and Per-Tenant API Keys) and Webhooks

  Scenario: Checkout requires explicit AcceptedNonRefundableTerms = true and computes server-side deposit amount
    Given Oasis Grand Hall configured with DepositAmountCents = 50000 ($500) and Stub payment provider
    When a visitor posts to "/api/payments/checkout" with AcceptedNonRefundableTerms = false
    Then the response is 400 Bad Request and no Payment or Reservation is created
    When the visitor posts with AcceptedNonRefundableTerms = true for an open event date 2027-08-14
    Then the response is 201 Created with AmountCents = 50000, Status = "Pending", and a CheckoutUrl

  Scenario: Verified Stripe webhook idempotently marks Payment Succeeded, transitions Reservation to DateHeld, and sends PaymentReceipt
    Given a Pending deposit Payment for Oasis Grand Hall on 2027-08-14
    When POST "/api/payments/webhooks/stripe" is called with an invalid Stripe-Signature header
    Then the response is 400 Bad Request and the Payment remains Pending
    When POST "/api/payments/webhooks/stripe" is called with a valid signed checkout.session.completed payload
    Then the Payment becomes Succeeded, the Reservation transitions to DateHeld with BalanceDueDate = 2027-07-15, and a PaymentReceipt notification log is recorded
    When the exact same webhook payload is replayed a second time
    Then the response is 200 OK with AlreadyProcessed = true and DepositPaidCents is not double-counted

  Scenario: Per-tenant payment config encrypts Stripe keys and preserves Storage, Notifications, and Calendar sections
    Given an authenticated Oasis Grand Hall VenueAdmin
    When PUT "/api/admin/payments/config" is sent with Provider = "StripeApiKeys", SecretKey, and WebhookSecret
    Then GET "/api/admin/payments/config" returns HasSecretKey = true and HasWebhookSecret = true without plaintext secrets
    And raw Tenant.ProviderConfigJson does not contain plaintext keys and preserves existing provider sections

  Scenario: PaymentProviderFactory resolves Stub, StripeConnect (Stripe-Account header), and StripeApiKeys providers
    Given mocked Stripe HTTP handler and PaymentProviderFactory
    When CreateCheckoutSessionAsync is called on StripeConnect and StripeApiKeys providers
    Then StripeConnect sends platform Bearer key + Stripe-Account header, while StripeApiKeys sends tenant Bearer key

  Scenario: Anonymous and cross-tenant VenueAdmin callers are blocked from /api/admin/payments
    Given an anonymous client and a Grandview Manor VenueAdmin
    When each calls GET "/api/admin/payments/config" on host "oasisgrandhall.com"
    Then the anonymous client receives 401 Unauthorized and the Grandview Manor VenueAdmin receives 403 Forbidden

  Scenario: PaymentPage and VenueAdminPayments render deposit policy, terms checkbox, provider badge, and payment history
    Given mocked IPaymentService responses
    When PaymentPage and VenueAdminPayments are rendered in bUnit
    Then PaymentPage renders the $500 non-refundable policy and acceptance checkbox
    And VenueAdminPayments renders the active provider badge and payment history rows
```

---

## 4. Implementation Subtasks

- [x] **Schema**: Add `Payment` entity and `AppDbContext` mapping with unique indexes
- [x] **Providers**: Implement `PaymentModels`, `PaymentContracts`, `StripeSignatureVerifier`, `StubPaymentProvider`, `StripePaymentProvider`, `PaymentProviderFactory`
- [x] **Service & Endpoints**: Implement `PaymentService`, `PaymentEndpoints`, `appsettings.json`, and `Program.cs` wiring
- [x] **UI & Tests**: Build `PaymentPage.razor`, `VenueAdminPayments.razor`, `PaymentProviderTests`, `PaymentEndpointsTests`, and `PaymentUiTests`
- [x] **Verify & Audit**: Pass `dotnet build -warnaserror` (0 warnings/0 errors), `dotnet test` (91/91 passing), Stage 6 audit (**PASS**), mark Slice 12 `Done`, and refresh `.ai/repo-map.md`
