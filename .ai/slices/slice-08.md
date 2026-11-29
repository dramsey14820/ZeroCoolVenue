# Slice 08: Pluggable Email & SMS Notifications (MailDev + ACS)

- **Status**: `Done`
- **Risk**: `High` *(Adds `NotificationLog` `ITenantEntity` table, `IEmailProvider` / `ISmsProvider` / `INotificationProviderFactory` for MailDev SMTP, ACS Email & SMS, and In-Memory Stubs, Data Protection secret encryption in `Tenant.ProviderConfigJson`, new `INotificationService` contract, `/api/admin/notifications/*` RBAC endpoints, and `/admin/notifications` -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Add `NotificationLog` entity (`ITenantEntity`) and `notification_logs` EF Core mapping in `AppDbContext` with automatic global `TenantId` query filter.
- Implement pluggable notification provider infrastructure (`Infrastructure/Providers/Notifications/`):
  - `IEmailProvider` supporting **MailDev** (SMTP `localhost:1025`, Web UI `http://localhost:1080` via `npx maildev` for local dev), **Acs** (Azure Communication Services Email), and **Stub** (deterministic in-memory/logged provider for automated tests).
  - `ISmsProvider` supporting **Stub** (deterministic console/in-memory stub for local dev & automated tests) and **Acs** (Azure Communication Services SMS).
  - `INotificationProviderFactory` resolving per-tenant Email and SMS providers from `Tenant.ProviderConfigJson` (`"Notifications"` section), decrypting `ProtectedAcsConnectionString` via ASP.NET Core Data Protection (`IDataProtector`), and falling back to platform `NotificationOptions`.
  - `INotificationTemplateRenderer` / `NotificationTemplateRenderer` producing XSS-safe HTML (all dynamic tokens `WebUtility.HtmlEncode`d), plain-text email, and concise SMS bodies for structured templates: `AccountActivation`, `TourConfirmation`, `ReservationUpdate`, `PaymentReceipt`, and `TestNotification`.
- Implement `INotificationService` / `NotificationService` scoped strictly to `_tenantContext.TenantId`:
  - Read redacted notification config (`HasAcsConnectionString` flag only; never returns plaintext secrets) and update per-tenant notification config (merging `"Notifications"` into `Tenant.ProviderConfigJson` without disturbing `"Storage"` or other provider sections).
  - Dispatch templated emails (`SendTemplatedEmailAsync`) and SMS (`SendTemplatedSmsAsync`) for downstream slices (Slices 09, 11, 12, 13) and admin test sends (`SendTestNotificationAsync`), recording each delivery attempt in `notification_logs` using injected `TimeProvider`.
  - Read recent tenant-scoped delivery logs (`GetRecentLogsAsync`, `AsNoTracking()`).
- Expose `NotificationEndpoints` (`/api/admin/notifications`, `AppPolicies.RequireVenueAdmin`): config GET/PUT, test send POST, and recent logs GET.
- Build Shared UI Static SSR page `VenueAdminNotifications.razor` (`/admin/notifications`) with `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, pure CSS Grid/Flexbox mobile-first styling, MailDev local dev hint, config form, test dispatch form, recent delivery log table, and strict `INotificationService` injection only.

### Out of Scope
- Arbitrary tenant-supplied external SMTP hosts/credentials (post-v1; MailDev SMTP host/port are platform-configured via `NotificationOptions` to prevent SSRF), third-party providers (SendGrid, Resend, Twilio), background retry queues/webhooks, and wiring automatic triggers into tour booking (Slice 09) or Stripe webhooks (Slice 12).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/NotificationModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Notifications/VenueAdminNotifications.razor` & `VenueAdminNotifications.razor.css`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/NotificationLog.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationContracts.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/MailDevSmtpEmailProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/AcsEmailProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/StubEmailProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/AcsSmsProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/StubSmsProvider.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationProviderFactory.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Providers/Notifications/NotificationTemplateRenderer.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationService.cs`
  - `src/ZeroCoolVenue.Web/Features/Notifications/NotificationEndpoints.cs`
  - `tests/ZeroCoolVenue.Tests/Infrastructure/Providers/Notifications/NotificationProviderFactoryAndTemplateTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Notifications/NotificationEndpointsTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Notifications/VenueAdminNotificationsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj` *(add `Azure.Communication.Email` `1.*` and `Azure.Communication.Sms` `1.*`)*
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs` *(add `DbSet<NotificationLog> NotificationLogs` and `notification_logs` entity config)*
  - `src/ZeroCoolVenue.Web/appsettings.json` *(add `Notifications` config section)*
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.Notifications`)*
  - `src/ZeroCoolVenue.Web/Program.cs` *(configure `NotificationOptions`, register `INotificationProviderFactory`, `INotificationTemplateRenderer`, `INotificationService`, call `app.MapNotificationEndpoints()`; preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- Packages: `Azure.Communication.Email` (`1.*`), `Azure.Communication.Sms` (`1.*`); built-in `System.Net.Mail` (`SmtpClient`, `MailMessage`, `MailAddress`), `Microsoft.AspNetCore.DataProtection`.
- Namespaces: `Azure`, `Azure.Communication.Email`, `Azure.Communication.Sms`, `Microsoft.AspNetCore.DataProtection`, `Microsoft.AspNetCore.Http`, `Microsoft.EntityFrameworkCore`, `System.Net`, `System.Net.Mail`, `System.Text.Json`, `System.Text.Json.Nodes`, `System.Text.RegularExpressions`.

### Shared UI Contracts (`ZeroCoolVenue.Shared.UI.Features.Notifications`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Notifications;

public static class EmailProviders
{
    public const string MailDev = "MailDev";
    public const string Acs = "Acs";
    public const string Stub = "Stub";
}

public static class SmsProviders
{
    public const string Stub = "Stub";
    public const string Acs = "Acs";
}

public static class NotificationChannels
{
    public const string Email = "Email";
    public const string Sms = "Sms";
}

public static class NotificationTemplates
{
    public const string AccountActivation = "AccountActivation";
    public const string TourConfirmation = "TourConfirmation";
    public const string ReservationUpdate = "ReservationUpdate";
    public const string PaymentReceipt = "PaymentReceipt";
    public const string TestNotification = "TestNotification";
}

public sealed record NotificationConfigResponse(
    string EmailProvider,
    string SmsProvider,
    string? FromEmail,
    string? FromName,
    string? ReplyToEmail,
    string? FromPhoneNumber,
    bool HasAcsConnectionString,
    string MailDevWebUiUrl);

public sealed record UpdateNotificationConfigRequest(
    string EmailProvider,
    string SmsProvider,
    string? FromEmail,
    string? FromName,
    string? ReplyToEmail,
    string? FromPhoneNumber,
    string? AcsConnectionString);

public sealed record SendTemplatedEmailRequest(
    string ToEmail,
    string TemplateType,
    IReadOnlyDictionary<string, string> Tokens,
    string? ToName = null);

public sealed record SendTemplatedSmsRequest(
    string ToPhoneNumber,
    string TemplateType,
    IReadOnlyDictionary<string, string> Tokens);

public sealed record SendTestNotificationRequest(
    string Channel,
    string Recipient,
    string TemplateType = NotificationTemplates.TestNotification);

public sealed record NotificationDispatchResponse(
    Guid LogId,
    string Channel,
    string Provider,
    string TemplateType,
    string Recipient,
    string Status,
    string? ExternalMessageId,
    string? ErrorMessage,
    DateTimeOffset CreatedAtUtc);

public sealed record NotificationLogResponse(
    Guid Id,
    string Channel,
    string Provider,
    string TemplateType,
    string Recipient,
    string Subject,
    string Status,
    string? ExternalMessageId,
    string? ErrorMessage,
    DateTimeOffset CreatedAtUtc);

public sealed record NotificationResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static NotificationResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static NotificationResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static NotificationResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static NotificationResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record NotificationResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface INotificationService
{
    Task<NotificationResult<NotificationConfigResponse>> GetConfigAsync(CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationConfigResponse>> UpdateConfigAsync(UpdateNotificationConfigRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedEmailAsync(SendTemplatedEmailRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendTemplatedSmsAsync(SendTemplatedSmsRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<NotificationDispatchResponse>> SendTestNotificationAsync(SendTestNotificationRequest request, CancellationToken cancellationToken = default);
    Task<NotificationResult<IReadOnlyList<NotificationLogResponse>>> GetRecentLogsAsync(int take = 25, CancellationToken cancellationToken = default);
}
```

### Notification Provider Contracts (`ZeroCoolVenue.Web.Infrastructure.Providers.Notifications`)
```csharp
namespace ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;

public sealed record EmailMessagePayload(
    string FromEmail,
    string FromName,
    string ToEmail,
    string? ToName,
    string? ReplyToEmail,
    string Subject,
    string PlainTextBody,
    string HtmlBody);

public sealed record SmsMessagePayload(
    string FromPhoneNumber,
    string ToPhoneNumber,
    string Body);

public sealed record ProviderDeliveryResult(
    string ProviderName,
    bool Succeeded,
    string? ExternalMessageId = null,
    string? ErrorMessage = null);

public sealed record RenderedNotificationTemplate(
    string Subject,
    string PlainTextBody,
    string HtmlBody,
    string SmsBody);

public sealed record TenantNotificationConfig(
    string EmailProvider,
    string SmsProvider,
    string? FromEmail = null,
    string? FromName = null,
    string? ReplyToEmail = null,
    string? FromPhoneNumber = null,
    string? ProtectedAcsConnectionString = null);

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";
    public string DefaultEmailProvider { get; set; } = "MailDev";
    public string DefaultSmsProvider { get; set; } = "Stub";
    public string SmtpHost { get; set; } = "localhost";
    public int SmtpPort { get; set; } = 1025;
    public string MailDevWebUiUrl { get; set; } = "http://localhost:1080";
    public string DefaultFromEmail { get; set; } = "noreply@zerocoolvenue.local";
    public string DefaultFromName { get; set; } = "ZeroCoolVenue";
    public string DefaultFromPhoneNumber { get; set; } = "+15550000000";
}

public interface IEmailProvider
{
    string ProviderName { get; }
    Task<ProviderDeliveryResult> SendAsync(EmailMessagePayload message, CancellationToken cancellationToken = default);
}

public interface ISmsProvider
{
    string ProviderName { get; }
    Task<ProviderDeliveryResult> SendAsync(SmsMessagePayload message, CancellationToken cancellationToken = default);
}

public interface INotificationProviderFactory
{
    IEmailProvider CreateEmailProvider(TenantNotificationConfig? tenantConfig);
    ISmsProvider CreateSmsProvider(TenantNotificationConfig? tenantConfig);
}

public interface INotificationTemplateRenderer
{
    RenderedNotificationTemplate Render(string templateType, string venueName, IReadOnlyDictionary<string, string> tokens);
}
```

### API Endpoints (`NotificationEndpoints`)
- Admin group `endpoints.MapGroup("/api/admin/notifications").RequireAuthorization(AppPolicies.RequireVenueAdmin)`:
  - `GET /api/admin/notifications/config` -> `200 OK` (`NotificationConfigResponse`) or `404`
  - `PUT /api/admin/notifications/config` -> `200 OK` (`NotificationConfigResponse`), `400`, or `404`
  - `POST /api/admin/notifications/test` -> `200 OK` (`NotificationDispatchResponse`), `400`, or `404`
  - `GET /api/admin/notifications/logs?take=25` -> `200 OK` (`IReadOnlyList<NotificationLogResponse>`) or `404`

### SQL Schema & Validation Rules
```sql
CREATE TABLE notification_logs (
    id                  uuid PRIMARY KEY,
    tenant_id           uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    channel             varchar(16)  NOT NULL, -- 'Email' | 'Sms'
    provider            varchar(30)  NOT NULL, -- 'MailDev' | 'Acs' | 'Stub'
    template_type       varchar(60)  NOT NULL,
    recipient           varchar(256) NOT NULL,
    subject             varchar(250) NOT NULL,
    status              varchar(20)  NOT NULL, -- 'Sent' | 'Failed'
    external_message_id varchar(200) NULL,
    error_message       varchar(500) NULL,
    created_at_utc      timestamptz  NOT NULL
);
CREATE INDEX ix_notification_logs_tenant_created ON notification_logs (tenant_id, created_at_utc DESC);
```
- **Secret Protection**: Store tenant notification config under `"Notifications"` in `Tenant.ProviderConfigJson` (preserving `"Storage"` and other sections). Encrypt `AcsConnectionString` via `IDataProtectionProvider.CreateProtector("ZeroCoolVenue.TenantNotificationSecrets.v1")`. Never return plaintext connection strings in any API/UI response or log output.
- **Validation**:
  - `EmailProvider` must be `MailDev`, `Acs`, or `Stub`; `SmsProvider` must be `Stub` or `Acs`.
  - When `EmailProvider == "Acs"`, require valid `FromEmail` and `AcsConnectionString` (new or existing encrypted).
  - When `SmsProvider == "Acs"`, require E.164 `FromPhoneNumber` (`^\+[1-9]\d{7,14}$`) and `AcsConnectionString` (new or existing encrypted).
  - Email addresses validated with `MailAddress.TryCreate` (max 254 chars, no CR/LF header injection); SMS recipient numbers validated against E.164 (`^\+[1-9]\d{7,14}$`).
  - `TemplateType` must be one of the 5 `NotificationTemplates` constants; `take` clamped to `1..100`.
- **Provider Notes**:
  - `MailDevSmtpEmailProvider`: uses `System.Net.Mail.SmtpClient(_options.SmtpHost, _options.SmtpPort)` with `EnableSsl = false`, `DeliveryMethod = SmtpDeliveryMethod.Network`, and `SendMailAsync(mailMessage, cancellationToken)`.
  - `AcsEmailProvider`: uses `Azure.Communication.Email.EmailClient(connectionString)` and `SendAsync(WaitUntil.Started, emailMessage, cancellationToken)` returning `operation.Id`.
  - `AcsSmsProvider`: uses `Azure.Communication.Sms.SmsClient(connectionString)` and `SendAsync(from, to, body, cancellationToken)` returning `response.Value.MessageId`.
  - `StubEmailProvider` & `StubSmsProvider`: log structured delivery info and return `Succeeded = true` with deterministic `stub-email-{guid:N}` / `stub-sms-{guid:N}` IDs.
- **Template XSS Safety**: `NotificationTemplateRenderer` MUST HTML-encode `venueName` and every token value via `WebUtility.HtmlEncode` when building `HtmlBody`, and strip CR/LF from `Subject`.
- **UI**: Static SSR `<EditForm>`s in `VenueAdminNotifications.razor`, pure CSS Grid/Flexbox in `VenueAdminNotifications.razor.css`, `min-height: 44px` controls, inject `INotificationService` only.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Pluggable Email and SMS Notifications (MailDev + ACS)

  Scenario: Per-tenant notification config encrypts ACS connection string and preserves Storage config
    Given an active tenant "Oasis Grand Hall" with existing "Storage" config in ProviderConfigJson and an authenticated VenueAdmin
    When the VenueAdmin sends PUT "/api/admin/notifications/config" with EmailProvider = "Acs", SmsProvider = "Acs", FromEmail = "events@oasisgrandhall.com", FromPhoneNumber = "+14055550199", and a valid AcsConnectionString
    Then GET "/api/admin/notifications/config" returns EmailProvider "Acs", SmsProvider "Acs", and HasAcsConnectionString = true without the raw connection string
    And the raw Tenant.ProviderConfigJson does not contain the plaintext connection string and still preserves the "Storage" section

  Scenario: Invalid provider selection, missing ACS credentials, or invalid E.164 phone returns 400 Bad Request
    Given an authenticated VenueAdmin on host "oasisgrandhall.com"
    When the VenueAdmin sends PUT "/api/admin/notifications/config" with EmailProvider = "Acs" and no AcsConnectionString, or an invalid FromPhoneNumber "405-555-0199"
    Then the response is 400 Bad Request and the tenant configuration is not modified

  Scenario: Sending test Email and SMS notifications dispatches via resolved provider and records tenant-scoped logs
    Given Tenant A ("oasisgrandhall.com") configured with EmailProvider = "Stub" and SmsProvider = "Stub", and Tenant B ("grandviewmanor.com")
    When Tenant A sends POST "/api/admin/notifications/test" for Channel = "Email" ("guest@example.com") and Channel = "Sms" ("+14055550101")
    Then both return 200 OK with Status = "Sent" and non-empty ExternalMessageId
    And GET "/api/admin/notifications/logs" for Tenant A returns both delivery logs ordered newest-first
    And GET "/api/admin/notifications/logs" for Tenant B returns 0 logs (strict tenant isolation)

  Scenario: NotificationProviderFactory resolves MailDev, Acs, and Stub providers and template renderer HTML-encodes dynamic tokens
    Given a NotificationProviderFactory and NotificationTemplateRenderer
    When CreateEmailProvider is called for "MailDev", "Acs", and "Stub", and CreateSmsProvider is called for "Stub" and "Acs"
    Then each resolves the matching provider implementation (and throws InvalidOperationException if "Acs" lacks credentials)
    And rendering "TourConfirmation" with token GuestName = "<script>alert(1)</script>" escapes HTML tags in HtmlBody while preserving venue branding

  Scenario: Anonymous, VenueCustomer, and cross-tenant VenueAdmin callers are blocked from /api/admin/notifications
    Given an anonymous client, a VenueCustomer of Oasis Grand Hall, and a VenueAdmin of Grandview Manor
    When each calls GET "/api/admin/notifications/config" on host "oasisgrandhall.com"
    Then the anonymous client receives 401 Unauthorized
    And the VenueCustomer and Grandview Manor VenueAdmin receive 403 Forbidden

  Scenario: VenueAdminNotifications renders active providers, MailDev hint, and delivery logs via INotificationService
    Given INotificationService returns EmailProvider = "MailDev", SmsProvider = "Stub", MailDevWebUiUrl = "http://localhost:1080", and 2 delivery logs (1 Sent, 1 Failed)
    When VenueAdminNotifications is rendered in bUnit
    Then it displays the "MailDev" and "Stub" provider badges, the MailDev UI URL, and both delivery log rows with status badges
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute + bUnit tests covering all 6 Gherkin scenarios (`qwen2.5-coder:7b` + Gemini test-harness alignment)
- [x] **Green**: Implement `NotificationLog` entity, `AppDbContext` mapping, pluggable Email/SMS providers + factory + template renderer, `NotificationService`, `NotificationEndpoints`, `VenueAdminNotifications`, `appsettings.json`, and `Program.cs` wiring (`qwen2.5-coder:7b` timed out >240s -> Gemini escalation)
- [x] **Verify**: Pass `dotnet build -warnaserror` (0 warnings/0 errors) and `dotnet test` (62/62 passing)
- [x] **Pass-1 Review**: Consolidated into Pass-2 Gemini full-diff audit (Stage 4 escalated + `Risk: High`)
- [x] **Pass-2 Audit**: Full Slice 08 diff passed Gemini architectural & security sign-off (`Risk: High`) — **PASS**
