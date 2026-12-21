# Slice 59: Live DNS `CNAME`/`TXT` Custom Domain Verification Service & Endpoints

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(adds `IDomainVerificationService` & `IDnsRecordLookup` contracts, persists verification columns on `tenant_domains`, calls external DNS-over-HTTPS resolver, and governs canonical custom-domain `SslVerified` / primary promotion -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- **Domain Verification Persistence (`TenantDomain`, `AppDbContext`, `DatabaseInitializer`)**:
  - Add 5 columns to `TenantDomain` (`tenant_domains`):
    - `VerificationToken` (`verification_token`, `varchar(128)`, non-null default `""`)
    - `VerificationStatus` (`verification_status`, `varchar(32)`, non-null default `"Pending"`)
    - `LastVerificationAttemptUtc` (`last_verification_attempt_utc`, nullable `timestamptz`)
    - `VerifiedAtUtc` (`verified_at_utc`, nullable `timestamptz`)
    - `LastVerificationError` (`last_verification_error`, nullable `varchar(500)`)
  - Add `DatabaseInitializer.NpgsqlDomainVerificationColumnStatements` (5 `ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS ...` statements executed on Npgsql startup; keep existing `NpgsqlPresentationColumnStatements` untouched at count 2).
- **Tenancy Options (`TenantSettingsModels.cs`, `appsettings.json`)**:
  - Add `CustomDomainCnameTarget` (default `"zerocoolvenue.com"`) and `DnsOverHttpsEndpoint` (default `"https://cloudflare-dns.com/dns-query"`) to `TenancyOptions` and `appsettings.json`.
- **DNS-over-HTTPS Lookup (`DnsRecordLookup.cs`)**:
  - Define `DnsLookupResult` and `IDnsRecordLookup` (`GetCnameRecordsAsync`, `GetTxtRecordsAsync`).
  - Implement `DohDnsRecordLookup` using named `HttpClient` (`"DnsOverHttps"`, 10s timeout, `Accept: application/dns-json`, zero extra NuGet packages):
    - Validate DNS hostname characters (`[a-z0-9_.-]`, 1..255 chars, no whitespace/scheme/path/colon) before issuing any request (SSRF guard).
    - Parse RFC 8484 JSON (`Status == 0` extracts `Answer` entries for type `5` CNAME [strip trailing `.`, lowercase] or type `16` TXT [unquote & join RFC 1035 quoted chunks]; `Status == 3` `NXDOMAIN` returns `Succeeded = true` with empty list; other statuses or HTTP/JSON/timeout failures return `Succeeded = false` with an error message).
- **Domain Verification Service (`DomainVerificationModels.cs`, `DomainVerificationService.cs`)**:
  - Define `DomainVerificationStatuses` (`Pending`, `Verified`, `Failed`), `DomainDnsRecordInstruction`, `DomainVerificationStateResponse`, `DomainVerificationCheckResponse`, and `IDomainVerificationService` in `ZeroCoolVenue.Shared.UI`.
  - Implement `DomainVerificationService`:
    - `GetTenantDomainsVerificationStateAsync(tenantId, ct)`: returns `404` if tenant missing; lazily generates & persists a 32-char lowercase hex CSPRNG `VerificationToken` (`RandomNumberGenerator.GetHexString(32, lowercase: true)`) for any domain lacking one; returns ordered states with TXT (`_zerocoolvenue-verify.{host}` -> `zcv-verify={token}`) and CNAME (`{host}` -> `CustomDomainCnameTarget`) instructions for custom domains (and `null` DNS instructions with `IsPlatformManaged = true` for `*.{PlatformBaseDomain}`).
    - `VerifyDomainAsync(tenantId, domainId, ct)`:
      - Scopes query to `d.Id == domainId && d.TenantId == tenantId` (`404` if missing).
      - **Platform-managed subdomain (`*.{PlatformBaseDomain}`)**: marks `SslVerified = true`, `VerificationStatus = Verified`, `LastVerificationAttemptUtc = now`, `VerifiedAtUtc ??= now`, `LastVerificationError = null`, evicts tenant cache, skips external DNS lookup, returns `200 OK` with `Verified = TxtVerified = CnameVerified = true`.
      - **Custom domain**: queries TXT (`_zerocoolvenue-verify.{host}`) and CNAME (`{host}`).
        - On resolver error (`!txtResult.Succeeded || !cnameResult.Succeeded`): records `LastVerificationAttemptUtc = now` and `LastVerificationError`, preserves existing `SslVerified` if already verified (sets `Failed` only if not already verified), saves, returns `503 Service Unavailable`.
        - On resolver success: `TxtVerified` matches exact `zcv-verify={token}`; `CnameVerified` matches either `CustomDomainCnameTarget` (falling back to `PlatformBaseDomain`) OR `{tenant.Slug}.{PlatformBaseDomain}` (case-insensitive, trailing `.` ignored). If both pass: `SslVerified = true`, `VerificationStatus = Verified`, `VerifiedAtUtc = now`, `LastVerificationError = null`. If either fails: `SslVerified = false`, `VerificationStatus = Failed`, `VerifiedAtUtc = null`, `LastVerificationError = <actionable reason>`. Always persists, evicts `_tenantResolver.EvictHost(host)` and `_tenantResolver.EvictSlug(tenant.Slug)`, and returns `200 OK` with observed records & booleans.
    - `SetPrimaryDomainAsync(tenantId, domainId, ct)`:
      - Scopes to `tenantId` (`404` if missing).
      - Rejects promoting an unverified custom domain (`!isPlatformManaged && !domain.SslVerified`) with `400 Bad Request`.
      - Promotes target domain to `IsPrimary = true`, demotes other tenant domains, saves, evicts all tenant host caches + slug cache, returns `200 OK`.
- **Domain Creation Token Initialization (`PlatformAdminService.cs`)**:
  - Initialize `VerificationToken` (`RandomNumberGenerator.GetHexString(32, lowercase: true)`) and `VerificationStatus` (`SslVerified ? Verified : Pending`) when creating `TenantDomain` rows in `ProvisionTenantAsync` and `AddTenantDomainAsync`.
- **SuperAdmin API Endpoints (`PlatformAdminEndpoints.cs`)** *(under `/api/superadmin`, `RequireAdministrator`, Platform-Root locked by Slice 57)*:
  - `GET /api/superadmin/tenants/{tenantId:guid}/domains/verification`
  - `POST /api/superadmin/tenants/{tenantId:guid}/domains/{domainId:guid}/verify`
  - `PATCH /api/superadmin/tenants/{tenantId:guid}/domains/{domainId:guid}/primary`
- **DI Registration (`Program.cs`)**:
  - Register named `HttpClient` (`DohDnsRecordLookup.HttpClientName`), `IDnsRecordLookup -> DohDnsRecordLookup`, and `IDomainVerificationService -> DomainVerificationService`.

### Out of Scope
- SuperAdmin Blazor UI panel for viewing DNS instructions, triggering live verification, and promoting primary domains (deferred to **Slice 60**).
- Automated Azure App Service / ACME certificate provisioning API calls.
- Background periodic DNS re-verification scheduler.
- Changes to `IPlatformAdminService` or `TenantDomainResponse` signatures (keeps all existing SuperAdmin unit/bUnit tests untouched).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/DomainVerificationModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/DnsRecordLookup.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/DomainVerificationService.cs`
  - `tests/ZeroCoolVenue.Tests/Features/PlatformAdmin/DomainVerificationTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/TenantDomain.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminService.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Web/appsettings.json`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `using System.Security.Cryptography;` (`RandomNumberGenerator.GetHexString`)
- `using System.Text.Json;` / `using System.Text.Json.Serialization;`
- `using Microsoft.AspNetCore.Http;` (`StatusCodes`, `Results`)
- `using Microsoft.EntityFrameworkCore;`
- `using Microsoft.Extensions.Options;`
- `using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;`
- `using ZeroCoolVenue.Web.Infrastructure.Tenancy;`

### DTOs & Shared Service Contract (`DomainVerificationModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

public static class DomainVerificationStatuses
{
    public const string Pending = "Pending";
    public const string Verified = "Verified";
    public const string Failed = "Failed";
}

public sealed record DomainDnsRecordInstruction(
    string RecordType,
    string HostName,
    string ExpectedValue,
    bool IsVerified);

public sealed record DomainVerificationStateResponse(
    Guid DomainId,
    Guid TenantId,
    string HostName,
    bool IsPrimary,
    bool SslVerified,
    bool IsPlatformManaged,
    string VerificationStatus,
    DomainDnsRecordInstruction? TxtRecord,
    DomainDnsRecordInstruction? CnameRecord,
    DateTimeOffset? LastVerificationAttemptUtc,
    DateTimeOffset? VerifiedAtUtc,
    string? LastVerificationError);

public sealed record DomainVerificationCheckResponse(
    DomainVerificationStateResponse Domain,
    bool Verified,
    bool TxtVerified,
    bool CnameVerified,
    IReadOnlyList<string> ObservedTxtRecords,
    IReadOnlyList<string> ObservedCnameTargets,
    string? FailureReason = null);

public interface IDomainVerificationService
{
    Task<PlatformResult<IReadOnlyList<DomainVerificationStateResponse>>> GetTenantDomainsVerificationStateAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<DomainVerificationCheckResponse>> VerifyDomainAsync(
        Guid tenantId,
        Guid domainId,
        CancellationToken cancellationToken = default);

    Task<PlatformResult<DomainVerificationStateResponse>> SetPrimaryDomainAsync(
        Guid tenantId,
        Guid domainId,
        CancellationToken cancellationToken = default);
}
```

### Internal DNS Lookup Contract (`DnsRecordLookup.cs`)
```csharp
namespace ZeroCoolVenue.Web.Infrastructure.Tenancy;

public sealed record DnsLookupResult(
    bool Succeeded,
    IReadOnlyList<string> Records,
    string? ErrorMessage = null);

public interface IDnsRecordLookup
{
    Task<DnsLookupResult> GetCnameRecordsAsync(string hostName, CancellationToken cancellationToken = default);
    Task<DnsLookupResult> GetTxtRecordsAsync(string hostName, CancellationToken cancellationToken = default);
}
```

### SQL Schema (PostgreSQL Upgrade Statements in `DatabaseInitializer.cs`)
```sql
ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS verification_token character varying(128) NOT NULL DEFAULT '';
ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS verification_status character varying(32) NOT NULL DEFAULT 'Pending';
ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS last_verification_attempt_utc timestamp with time zone NULL;
ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS verified_at_utc timestamp with time zone NULL;
ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS last_verification_error character varying(500) NULL;
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Live DNS CNAME and TXT custom domain verification

  Scenario: Happy path - custom domain passes TXT and CNAME verification and can be promoted to primary
    Given a tenant "starlight-pavilion" with an unverified custom domain "events.starlightpavilion.com"
    And GET /api/superadmin/tenants/{tenantId}/domains/verification returns a TXT host "_zerocoolvenue-verify.events.starlightpavilion.com" with value "zcv-verify={token}" and CNAME target "zerocoolvenue.com"
    And IDnsRecordLookup returns matching TXT and CNAME records
    When Administrator calls POST /api/superadmin/tenants/{tenantId}/domains/{domainId}/verify on the platform root host
    Then the response is 200 OK with Verified = true, TxtVerified = true, CnameVerified = true, SslVerified = true, and VerificationStatus = "Verified"
    And PATCH /api/superadmin/tenants/{tenantId}/domains/{domainId}/primary returns 200 OK with IsPrimary = true
    And subsequent GET requests on "starlight-pavilion.zerocoolvenue.com" 301-redirect to "https://events.starlightpavilion.com/"

  Scenario: Partial or missing DNS records fail verification without enabling SslVerified
    Given an unverified custom domain "events.starlightpavilion.com"
    And IDnsRecordLookup returns a matching TXT record but a CNAME pointing to "otherhost.example.com"
    When Administrator calls VerifyDomainAsync
    Then the response is 200 OK with Verified = false, TxtVerified = true, CnameVerified = false, and a non-empty FailureReason
    And the domain remains SslVerified = false with VerificationStatus = "Failed"
    And SetPrimaryDomainAsync returns 400 Bad Request

  Scenario: Platform-managed subdomain verifies immediately without external DNS lookup
    Given a tenant with domain "starlight-pavilion.zerocoolvenue.com"
    When Administrator calls VerifyDomainAsync
    Then IDnsRecordLookup is never called
    And the response is 200 OK with IsPlatformManaged = true, Verified = true, and SslVerified = true

  Scenario: Resolver transport error returns 503 and preserves previously verified domain state
    Given an already verified custom domain "oasisgrandhall.com"
    And IDnsRecordLookup returns Succeeded = false ("DNS lookup timed out")
    When Administrator calls VerifyDomainAsync
    Then the result fails with status 503 Service Unavailable
    And the domain retains SslVerified = true while recording LastVerificationAttemptUtc and LastVerificationError

  Scenario: DoH DNS lookup parses CNAME trailing dot, quoted/chunked TXT, NXDOMAIN, and rejects invalid hostnames
    Given DohDnsRecordLookup backed by a mock HttpMessageHandler
    When querying CNAME with Answer "zerocoolvenue.com.", TXT with "\"zcv-verify=\" \"abc123\"", NXDOMAIN (Status 3), and an invalid host "bad host/path"
    Then CNAME returns ["zerocoolvenue.com"], TXT returns ["zcv-verify=abc123"], NXDOMAIN returns Succeeded = true with empty records, and invalid host fails without issuing an HTTP request

  Scenario: Cross-tenant domain isolation and authorization
    Given a domain belonging to Tenant B and an authenticated Administrator (or non-Admin user)
    When VerifyDomainAsync is called with Tenant A's ID and Tenant B's domainId
    Then the response is 404 Not Found
    And a VenueAdmin calling POST /api/superadmin/tenants/{tenantId}/domains/{domainId}/verify receives 403 Forbidden
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute tests in `DomainVerificationTests.cs` covering all 6 Gherkin scenarios *(local `qwen2.5-coder:7b` + `qwen3:8b` attempted, finalized in chat; Red confirmed `CS0246`)*
- [x] **Green**: Implement `DomainVerificationModels.cs`, `DnsRecordLookup.cs`, `DomainVerificationService.cs`, entity/DbContext/initializer/options/endpoint/DI wiring *(local `qwen2.5-coder:7b` + surgical wiring)*
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-59.md` (`dotnet build -warnaserror`, `dotnet test`; attempts 1–2 `qwen3:8b` + attempt 3 expert fallback `qwen3:8b` -> Stage 5 frontier escalation on `DnsRecordLookup.cs` & `DomainVerificationService.cs`; 100% green)
- [x] **Pass-1 Review**: Run local `qwen3:8b` (`-Stage Review`, triaged + hardened 2 findings) + `gemma4:e4b` (`-Stage Review2`, `PASS`) on staged production diff (`16384`)
- [x] **Pass-2 Audit**: Gemini architectural & security audit on `git diff --staged` — **PASS** *(hardened `HttpRequestException` message redaction, 64 KB DoH response cap, and `PlatformHosts`/`www` single-label subdomain exclusion; `verify-slice.ps1` re-verified 100% green)*
- [x] **Commit & Map**: Commit Slice 59 and run `.\.ai\update-repo-map.ps1`
