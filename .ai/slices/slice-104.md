# Slice 104 — Web Multi-Factor Authentication Core (TOTP Authenticator, Email OTP, SMS OTP) & Global SMS Opt-Out

- **Type**: `Logic`
- **Risk**: `High`
- **Phase**: Phase 5 (Slice 12 of 13)
- **Depends On**: Slice 03 (`AuthService`/`AuthEndpoints`), Slice 09 (`NotificationService`), Slice 100 (`VendorAccount` & Platform-Root Auth)

---

## Objective

Implement opt-in **Multi-Factor Authentication (MFA)** for all web user roles (`Administrator`, `VenueAdmin`, `VenueCustomer`, `Vendor`) across both tenant hosts and Platform Root, supporting:
1. **Authenticator App (RFC 6238 TOTP)** with encrypted secret storage, scannable pure-SVG QR code data URI, manual Base32 key, ±1 step window, TOTP time-step replay protection, and single-use hashed recovery codes.
2. **Email OTP** (6-digit salted-SHA-256 verification codes delivered via `INotificationService`).
3. **SMS OTP** (6-digit salted-SHA-256 verification codes delivered via `INotificationService`).
4. **Global SMS Opt-Out** (`ApplicationUser.SmsOptOut`): opting out disables SMS MFA immediately, blocks re-enabling/challenging via SMS MFA, AND suppresses all transactional SMS notifications to that user's phone number(s) inside `NotificationService`.
5. **Two-Step Web Login Challenge**: when a user has MFA enabled, `IAuthService.LoginAsync` / `POST /api/auth/login` verifies password & host access **without** issuing an auth cookie and returns an opaque MFA challenge token (`RequiresMfa = true`). Completing `POST /api/auth/mfa/challenge/verify` atomically consumes the challenge and issues the authentication cookie. Users without MFA enabled continue signing in directly with zero breaking changes.

---

## Target Files

### Shared Contracts (`ZeroCoolVenue.Shared.UI`)
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthModels.cs` *(extend `AuthResult` with optional trailing MFA challenge fields)*
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/MfaModels.cs` *(new: `MfaMethods`, `MfaChallengePurposes`, DTOs, `MfaResult<T>`, `IMfaService`)*
- `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs` *(add `NotificationTemplates.MfaVerificationCode`, `SendPlatformEmailAsync`, `SendPlatformSmsAsync`)*

### Persistence & Schema (`ZeroCoolVenue.Web`)
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ApplicationUser.cs` *(add MFA & SMS opt-out columns)*
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/MfaChallenge.cs` *(new: platform-level `mfa_challenges` entity)*
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs` *(add `DbSet<MfaChallenge>` + `ApplicationUser` & `MfaChallenge` configuration)*
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs` *(add idempotent `NpgsqlMfaSchemaStatements`)*

### Notifications (`ZeroCoolVenue.Web`)
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs` *(add `MfaVerificationCode` renderer)*
- `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs` *(add `SendPlatformEmailAsync` / `SendPlatformSmsAsync` and Global SMS Opt-Out enforcement in SMS delivery)*

### MFA Engine, Service, Auth Integration & Endpoints (`ZeroCoolVenue.Web`)
- `src/ZeroCoolVenue.Web/Features/Auth/TotpHelper.cs` *(new: RFC 6238 TOTP, Base32, `otpauth://` URI, constant-time verify)*
- `src/ZeroCoolVenue.Web/Features/Auth/QrCodeSvgGenerator.cs` *(new: self-contained pure-C# QR Code SVG & `data:image/svg+xml;base64,...` generator)*
- `src/ZeroCoolVenue.Web/Features/Auth/MfaService.cs` *(new: `IMfaService` implementation)*
- `src/ZeroCoolVenue.Web/Features/Auth/MfaEndpoints.cs` *(new: `/api/auth/mfa/*` endpoints)*
- `src/ZeroCoolVenue.Web/Features/Auth/AuthService.cs` *(two-step login branch when user has active MFA)*
- `src/ZeroCoolVenue.Web/Features/Auth/AuthEndpoints.cs` *(return `MfaLoginChallengeResponse` when `result.RequiresMfa`)*
- `src/ZeroCoolVenue.Web/Program.cs` *(register `IMfaService` and call `app.MapMfaEndpoints()`)*

### Tests (`ZeroCoolVenue.Tests`)
- `tests/ZeroCoolVenue.Tests/Features/Auth/Slice104MfaCoreTests.cs` *(new: unit + integration tests covering all Gherkin scenarios)*

---

## Database Schema (EF Core + PostgreSQL Idempotent DDL)

### `users` (`ApplicationUser` additive columns)
- `mfa_enabled` (`boolean NOT NULL DEFAULT FALSE`)
- `mfa_authenticator_enabled` (`boolean NOT NULL DEFAULT FALSE`)
- `mfa_authenticator_key_protected` (`character varying(500) NULL`) — `IDataProtector`-encrypted Base32 secret
- `mfa_last_totp_step` (`bigint NULL`) — last accepted 30s TOTP step (replay guard)
- `mfa_email_enabled` (`boolean NOT NULL DEFAULT FALSE`)
- `mfa_sms_enabled` (`boolean NOT NULL DEFAULT FALSE`)
- `mfa_phone_number` (`character varying(32) NULL`) — verified E.164 number
- `mfa_recovery_codes_hash_json` (`jsonb` on Npgsql / `TEXT` on SQLite, `NOT NULL DEFAULT '[]'`) — JSON array of `{ Salt, Hash }` objects (salted SHA-256)
- `sms_opt_out` (`boolean NOT NULL DEFAULT FALSE`)
- `sms_opt_out_updated_at_utc` (`timestamp with time zone NULL`)

### `mfa_challenges` (`MfaChallenge`, platform-level, NOT `ITenantEntity`)
- `id` (`uuid PRIMARY KEY`)
- `user_id` (`uuid NOT NULL REFERENCES users("Id") ON DELETE CASCADE`)
- `tenant_id` (`uuid NULL`) — active tenant context when challenge was created (`null` on Platform Root)
- `purpose` (`character varying(24) NOT NULL`) — `Login` | `EnrollEmail` | `EnrollSms`
- `method` (`character varying(24) NOT NULL`) — `Authenticator` | `Email` | `Sms`
- `target_destination` (`character varying(254) NULL`) — verified destination for enrollment (e.g. pending E.164 phone)
- `challenge_token_hash` (`character varying(128) NOT NULL`, unique index `ux_mfa_challenges_token_hash`)
- `code_hash` (`character varying(128) NULL`) — SHA-256(challengeId + ":" + code)
- `remember_me` (`boolean NOT NULL DEFAULT FALSE`)
- `failed_attempts` (`integer NOT NULL DEFAULT 0`)
- `max_attempts` (`integer NOT NULL DEFAULT 5`)
- `resend_count` (`integer NOT NULL DEFAULT 0`)
- `expires_at_utc` (`timestamp with time zone NOT NULL`)
- `consumed_at_utc` (`timestamp with time zone NULL`)
- `created_at_utc` (`timestamp with time zone NOT NULL`)
- Index: `ix_mfa_challenges_user_purpose` on `(user_id, purpose)`

---

## Contracts & Endpoints

### `MfaMethods` & `MfaChallengePurposes`
- `MfaMethods`: `Authenticator`, `Email`, `Sms`, `RecoveryCode`
- `MfaChallengePurposes`: `Login`, `EnrollEmail`, `EnrollSms`

### `AuthResult` (Backward-Compatible Extension)
```csharp
public sealed record AuthResult(
    bool Succeeded,
    int StatusCode,
    string? ErrorMessage,
    AuthUserResponse? User,
    bool RequiresMfa = false,
    string? MfaChallengeToken = null,
    IReadOnlyList<string>? AvailableMfaMethods = null,
    string? DefaultMfaMethod = null,
    string? MfaMaskedEmail = null,
    string? MfaMaskedPhoneNumber = null);
```

### `IMfaService` & `/api/auth/mfa/*` Endpoints
All management endpoints require `.RequireAuthorization()` (valid for `Administrator`, `VenueAdmin`, `VenueCustomer`, `Vendor` on both tenant hosts and Platform Root). Challenge endpoints are `.AllowAnonymous()`.
1. `GET /api/auth/mfa/status` -> `MfaStatusResponse` (`MfaEnabled`, `AuthenticatorEnabled`, `EmailEnabled`, `SmsEnabled`, `MaskedEmail`, `MaskedPhoneNumber`, `SmsOptOut`, `RemainingRecoveryCodesCount`)
2. `POST /api/auth/mfa/authenticator/begin` -> `MfaAuthenticatorSetupResponse` (`ManualEntryKey`, `OtpAuthUri`, `QrCodeDataUri`)
3. `POST /api/auth/mfa/authenticator/verify` (`VerifyMfaCodeRequest`) -> `MfaEnrollmentCompletedResponse` (`Status`, `RecoveryCodes` returned ONCE when first generated or regenerated)
4. `POST /api/auth/mfa/authenticator/disable` (`DisableMfaMethodRequest` with `CurrentPassword`) -> `MfaStatusResponse`
5. `POST /api/auth/mfa/email/enable` -> `MfaChallengeStartedResponse` (`ChallengeToken`, `MaskedDestination`, `ExpiresAtUtc`) — sends 6-digit OTP via `INotificationService.SendPlatformEmailAsync`
6. `POST /api/auth/mfa/email/verify` (`VerifyEnrollmentChallengeRequest`) -> `MfaEnrollmentCompletedResponse`
7. `POST /api/auth/mfa/email/disable` (`DisableMfaMethodRequest` with `CurrentPassword`) -> `MfaStatusResponse`
8. `POST /api/auth/mfa/sms/enable` (`BeginSmsMfaEnrollmentRequest` with E.164 `PhoneNumber`) -> `409 Conflict` if `SmsOptOut == true`; otherwise sends 6-digit OTP via `INotificationService.SendPlatformSmsAsync` and returns `MfaChallengeStartedResponse`
9. `POST /api/auth/mfa/sms/verify` (`VerifyEnrollmentChallengeRequest`) -> `MfaEnrollmentCompletedResponse` (commits verified `TargetDestination` to `user.MfaPhoneNumber`)
10. `POST /api/auth/mfa/sms/disable` (`DisableMfaMethodRequest` with `CurrentPassword`) -> `MfaStatusResponse`
11. `POST /api/auth/mfa/recovery-codes/regenerate` (`RegenerateRecoveryCodesRequest` with `CurrentPassword`) -> `MfaRecoveryCodesResponse` (`RecoveryCodes` shown once)
12. `PUT /api/auth/mfa/sms-opt-out` (`UpdateSmsOptOutRequest(bool SmsOptOut, string? CurrentPassword = null)`) -> `MfaStatusResponse` (opting out requires `CurrentPassword` ONLY if `MfaSmsEnabled` is currently active; immediately sets `MfaSmsEnabled = false`, updates `MfaEnabled`, and persists `SmsOptOut = true`)
13. `POST /api/auth/mfa/challenge/send` (`SendLoginMfaChallengeRequest(string ChallengeToken, string Method)`) -> sends fresh OTP for `Email` or `Sms` (respects `SmsOptOut` and max 5 resends per challenge)
14. `POST /api/auth/mfa/challenge/verify` (`VerifyLoginMfaChallengeRequest(string ChallengeToken, string Method, string Code)`) -> verifies code, atomically consumes challenge (`ExecuteUpdateAsync`), re-checks user `IsActive` & host tenant boundary, signs in via `SignInManager`, returns `AuthUserResponse`

---

## Security Invariants

1. **No pre-MFA session**: When `MfaEnabled == true` (with >= 1 active non-opted-out method), `POST /api/auth/login` NEVER calls `SignInManager.SignInAsync` and NEVER sets `ZeroCoolVenue.Auth`.
2. **At-rest protection**: TOTP secret is encrypted via `IDataProtector`; OTP codes, challenge tokens, and recovery codes are stored exclusively as salted SHA-256 hashes verified with `CryptographicOperations.FixedTimeEquals`.
3. **No OTP leakage**: Plaintext OTP codes are never returned in HTTP responses or logged.
4. **Atomic single-use & replay protection**: Login challenges are consumed atomically (`ConsumedAtUtc == null` + `FailedAttempts < MaxAttempts`); TOTP tracks `MfaLastTotpStep`; recovery codes are removed immediately upon use.
5. **Attempt & resend caps**: Max 5 failed verification attempts (`429 TooManyRequests` on exhaustion) and max 5 resends per challenge.
6. **Tenant boundary preservation**: A login challenge created on tenant A (or Platform Root) can only be redeemed on the same tenant context (`challenge.TenantId == _tenantContext.TenantId`).
7. **Global SMS opt-out**: Opting out suppresses SMS delivery across BOTH MFA and transactional `NotificationService.SendTemplatedSmsAsync` / `SendPlatformSmsAsync` (provider `SendAsync` is never invoked; logged as `Status = "Suppressed"`).

---

## Gherkin Acceptance Scenarios

```gherkin
Feature: Web Multi-Factor Authentication Core and Global SMS Opt-Out

  Scenario: User enrolls Authenticator App TOTP, gets QR and recovery codes, and completes two-step login
    Given an authenticated user with MFA disabled
    When the user calls POST /api/auth/mfa/authenticator/begin
    Then the response includes a Base32 manual key, an otpauth URI, and an SVG QR data URI
    When the user submits a valid 6-digit TOTP code to POST /api/auth/mfa/authenticator/verify
    Then MFA and Authenticator are enabled and single-use recovery codes are returned once
    When the user signs out and calls POST /api/auth/login with valid credentials
    Then login returns RequiresMfa=true with a challenge token and does not issue an auth cookie
    When the user submits a valid TOTP code to POST /api/auth/mfa/challenge/verify
    Then the auth cookie is issued and GET /api/auth/me returns 200 OK
    And replaying the same challenge token fails with 401 Unauthorized

  Scenario: User enrolls Email OTP MFA and completes two-step login via Email code
    Given an authenticated user with MFA disabled
    When the user calls POST /api/auth/mfa/email/enable
    Then a 6-digit verification code is dispatched via email without exposing the code in the HTTP response
    When the user verifies the code via POST /api/auth/mfa/email/verify
    Then Email MFA is enabled
    When the user logs in with password and completes POST /api/auth/mfa/challenge/verify using the emailed login OTP
    Then authentication succeeds and the session cookie is issued

  Scenario: User enrolls SMS OTP MFA and Global SMS Opt-Out disables SMS MFA and suppresses transactional SMS
    Given an authenticated user with SmsOptOut=false
    When the user enrolls SMS MFA with a valid E.164 phone number and verifies the dispatched SMS OTP
    Then SMS MFA is enabled for that phone number
    When the user calls PUT /api/auth/mfa/sms-opt-out with SmsOptOut=true and valid current password
    Then SmsOptOut becomes true, MfaSmsEnabled becomes false, and POST /api/auth/mfa/sms/enable returns 409 Conflict
    And sending a transactional SMS via INotificationService to that phone number is suppressed without invoking the SMS provider

  Scenario: Recovery code signs in once and cannot be reused
    Given a user with Authenticator MFA enabled and single-use recovery codes
    When the user logs in and submits one recovery code to POST /api/auth/mfa/challenge/verify with method RecoveryCode
    Then authentication succeeds and remaining recovery codes decrease by 1
    When the user logs in again and submits the same recovery code
    Then verification fails with 401 Unauthorized

  Scenario: Brute-force challenge lockout after max failed attempts
    Given a user with MFA enabled who receives a login challenge token
    When 5 invalid codes are submitted to POST /api/auth/mfa/challenge/verify
    Then the 5th attempt returns 429 TooManyRequests
    And even a subsequently valid code for that challenge token is rejected

  Scenario: Platform Administrator and Vendor MFA works on Platform Root without an active venue tenant
    Given a Platform Administrator user on Platform Root with Email MFA enabled
    When the administrator logs in on the Platform Root host
    Then an email OTP is dispatched via platform notification defaults and login completes after verification
```

---

## Implementation Checklist

- [x] Extend `AuthModels.cs`, create `MfaModels.cs`, and extend `NotificationModels.cs`
- [x] Extend `ApplicationUser.cs`, create `MfaChallenge.cs`, configure `AppDbContext.cs` and `DatabaseInitializer.cs`
- [x] Add `MfaVerificationCode` template to `NotificationTemplateRenderer.cs` and platform dispatch + Global SMS Opt-Out enforcement to `NotificationService.cs`
- [x] Implement `TotpHelper.cs` and `QrCodeSvgGenerator.cs`
- [x] Implement `MfaService.cs` and `MfaEndpoints.cs`
- [x] Integrate two-step MFA login into `AuthService.cs`, `AuthEndpoints.cs`, and `Program.cs`
- [x] Generate failing tests with local Ollama (`Stage 3`) and refine `Slice104MfaCoreTests.cs`
- [x] Verify Release `-warnaserror` build + full `dotnet test` suite green
- [x] Complete Stage 6 Pass-1 (`qwen3:8b`) + Pass-2 High Security Audit and refresh `.ai/repo-map.md`
