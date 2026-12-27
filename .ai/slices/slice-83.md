# Slice 83: Multi-Venue Ownership Membership Model, Backfill Migration & Per-Venue Role Resolution

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(introduces `user_venue_memberships` join table, idempotent backfill migration from `users.tenant_id`, per-venue role evaluation `Owner | Manager | ReadOnly`, membership-backed `SameTenantAuthorizationHandler` / `VenueRoleAuthorizationHandler`, and multi-venue login resolution)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (`qwen2.5-coder:7b`, `8192`) -> Stage 5 (`verify-slice.ps1`) -> Stage 6 (`qwen3:8b` + `gemma4:e4b` + Pass-2 Gemini High Audit)

---

## 1. Scope & Target Files

### In Scope
- **Policy Config Seam (`MultiVenueOptions`)**:
  - Add configurable `MultiVenueOptions` (`SectionName = "MultiVenue"`) recording the three policy defaults: `AllowSelfServeVenueCreation = false` (platform-admin-assisted default) and `EnableOwnerPublicLanding = false` (off default), bound in `Program.cs`.
- **Shared Membership Constants, Roles, Policies & Contracts (`AuthConstants.cs`, `VenueMembershipModels.cs`)**:
  - `VenueMembershipRoles`: `Owner`, `Manager`, `ReadOnly` with `All`, `IsValid(role)`, `CanRead(role)`, `CanWrite(role)`, `IsOwner(role)`, `GetRank(role)`.
  - `AppPolicies`: add `RequireVenueReadOnly`, `RequireVenueManager`, `RequireVenueOwner` (preserving existing policies).
  - DTOs: `UserVenueSummaryDto`, `VenueMembershipDto`, `UpsertVenueMembershipRequest`, `VenueMembershipResult`, `VenueMembershipResult<T>`.
  - `IVenueMembershipService` interface for querying a user's accessible venues, effective per-venue role, access check by minimum role, upserting/transferring primary owner, and deactivating memberships (with last-owner / last-venue protection).
- **Entity, EF Core Mapping & Idempotent Migration (`UserVenueMembership.cs`, `AppDbContext.cs`, `DatabaseInitializer.cs`, `VenueMembershipBackfiller.cs`)**:
  - `UserVenueMembership` entity (`Id`, `UserId`, `TenantId`, `Role`, `IsPrimaryOwner`, `IsActive`, `CreatedAtUtc`, `UpdatedAtUtc`, navigation `User`, `Tenant`). Intentionally platform-level (not `ITenantEntity`, matching `TenantDomain` and `ApplicationUser`) so cross-venue membership queries work cleanly without `IgnoreQueryFilters()`.
  - Unique index on `(user_id, tenant_id)`, filtered unique index for at most one active primary owner per tenant (`ux_user_venue_memberships_tenant_primary_owner`), plus lookup indexes on `(tenant_id, is_active, role)` and `(user_id, is_active)`.
  - Idempotent PostgreSQL DDL (`DatabaseInitializer.NpgsqlMultiVenueMembershipSchemaStatements`) and idempotent `VenueMembershipBackfiller.BackfillFromLegacyUsersAsync(...)` invoked in `DatabaseInitializer.InitializeAsync`: creates `Owner` memberships from existing `VenueAdmin` users (`IsPrimaryOwner = true` for the earliest active admin per tenant when none exists yet); running multiple times creates zero duplicates and never overwrites customized roles/statuses.
- **Membership-Backed Auth & Per-Venue Role Evaluation (`VenueMembershipService.cs`, `VenueRoleRequirement.cs`, `SameTenantGuard.cs`, `AuthService.cs`, `IdentitySeeder.cs`, `VenueAdminService.cs`, `PlatformAdminService.cs`, `Program.cs`)**:
  - `VenueMembershipService` implements `IVenueMembershipService`:
    - When a user has any row in `user_venue_memberships`, membership rows are strictly authoritative (deactivated or missing venue row = denied, never falls back to `ApplicationUser.TenantId`).
    - When a user has zero rows in `user_venue_memberships` and holds `AppRoles.VenueAdmin` with `user.TenantId == tenantId` and `user.IsActive`, treats them as implicit single-venue `Owner` for backwards compatibility with pre-backfill tests/seeds.
    - Deactivating a membership blocks removing the last active `Owner` of a venue and blocks removing a user's last active venue unless `allowRemoveLastVenue: true` (platform-admin override).
  - `VenueRoleRequirement` + `VenueRoleAuthorizationHandler`: grants global `Administrator`, otherwise enforces `IVenueMembershipService.HasAccessAsync(userId, _tenantContext.TenantId.Value, requirement.MinimumRole)`.
  - `SameTenantAuthorizationHandler`: accepts optional `IVenueMembershipService? membershipService = null` (keeping 1-arg constructor compatible with existing unit tests); evaluates active venue membership for `VenueAdmin`/members while keeping `VenueCustomer` tenant-claim checks intact.
  - `AuthService.LoginAsync`: allows login on any active venue where the user holds an active `UserVenueMembership` (even when `user.TenantId` points to a different sibling venue or is null), while denying venues where they have no active membership.
  - `VenueAdminService` & `PlatformAdminService`: write `UserVenueMembership` rows when provisioning tenants (`Owner`, `IsPrimaryOwner = true`) or adding venue team members (`Manager`), and read/count team members across both `user_venue_memberships` and legacy un-backfilled `VenueAdmin` users without double-counting.
  - `IdentitySeeder.EnsureVenueMemberAsync(...)` helper for cleanly seeding multi-venue users in tests and bootstrap.

### Out of Scope
- Admin UI changes, venue switcher chrome, `/admin/v/{slug}/...` routing (Slice 84).
- Per-endpoint read-only vs write policy split audit across all 18 admin controllers/services (Slice 85).
- Platform-admin add/link additional venue UI & SaaS subscription billing (Slice 86).
- Shared vendor sibling-venue approval UI & owner rollup reporting (Slices 87–88).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/VenueMembershipModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/UserVenueMembership.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/VenueMembershipBackfiller.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/VenueMembershipService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Identity/VenueRoleRequirement.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Auth/Slice83VenueMembershipTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthConstants.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Identity/SameTenantGuard.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Identity/IdentitySeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/AuthService.cs`
  - `src/ZeroCoolVenue.Web/Features/VenueAdmin/VenueAdminService.cs`
  - `src/ZeroCoolVenue.Web/Features/PlatformAdmin/PlatformAdminService.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `using Microsoft.AspNetCore.Authorization;`
- `using Microsoft.AspNetCore.Http;`
- `using Microsoft.AspNetCore.Identity;`
- `using Microsoft.EntityFrameworkCore;`
- `using ZeroCoolVenue.Shared.UI.Features.Auth;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence;`
- `using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;`
- `using ZeroCoolVenue.Web.Infrastructure.Tenancy;`

### DTOs & Contracts (`src/ZeroCoolVenue.Shared.UI/Features/Auth/VenueMembershipModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Auth;

public static class VenueMembershipRoles
{
    public const string Owner = "Owner";
    public const string Manager = "Manager";
    public const string ReadOnly = "ReadOnly";

    public static readonly IReadOnlyList<string> All = [Owner, Manager, ReadOnly];

    public static bool IsValid(string? role) =>
        !string.IsNullOrWhiteSpace(role) && All.Contains(role.Trim(), StringComparer.Ordinal);

    public static int GetRank(string? role) => role?.Trim() switch
    {
        Owner => 3,
        Manager => 2,
        ReadOnly => 1,
        _ => 0
    };

    public static bool CanRead(string? role) => GetRank(role) >= 1;
    public static bool CanWrite(string? role) => GetRank(role) >= 2;
    public static bool IsOwner(string? role) => GetRank(role) >= 3;
    public static bool MeetsMinimum(string? actualRole, string minimumRole) =>
        GetRank(actualRole) > 0 && GetRank(minimumRole) > 0 && GetRank(actualRole) >= GetRank(minimumRole);
}

public sealed class MultiVenueOptions
{
    public const string SectionName = "MultiVenue";

    /// <summary>Policy default: platform-admin-assisted venue creation (false). Enable when self-serve pricing is finalized.</summary>
    public bool AllowSelfServeVenueCreation { get; set; }

    /// <summary>Policy default: owner-level public landing page / cross-venue links OFF (false).</summary>
    public bool EnableOwnerPublicLanding { get; set; }
}

public sealed record UserVenueSummaryDto(
    Guid TenantId,
    string Slug,
    string Name,
    string CityStateZip,
    string Role,
    bool IsPrimaryOwner,
    bool TenantIsActive);

public sealed record VenueMembershipDto(
    Guid Id,
    Guid UserId,
    string FullName,
    string Email,
    Guid TenantId,
    string VenueName,
    string VenueSlug,
    string Role,
    bool IsPrimaryOwner,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertVenueMembershipRequest(
    Guid UserId,
    Guid TenantId,
    string Role,
    bool IsPrimaryOwner = false,
    bool IsActive = true);

public sealed record VenueMembershipResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static VenueMembershipResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static VenueMembershipResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
}

public sealed record VenueMembershipResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value)
{
    public static VenueMembershipResult<T> Ok(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static VenueMembershipResult<T> Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public interface IVenueMembershipService
{
    Task<IReadOnlyList<UserVenueSummaryDto>> GetUserVenuesAsync(
        Guid userId,
        bool includeInactiveTenants = false,
        CancellationToken cancellationToken = default);

    Task<VenueMembershipDto?> GetMembershipAsync(
        Guid userId,
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<string?> GetEffectiveRoleAsync(
        Guid userId,
        Guid tenantId,
        CancellationToken cancellationToken = default);

    Task<bool> HasAccessAsync(
        Guid userId,
        Guid tenantId,
        string minimumRole = VenueMembershipRoles.ReadOnly,
        CancellationToken cancellationToken = default);

    Task<VenueMembershipResult<VenueMembershipDto>> UpsertMembershipAsync(
        UpsertVenueMembershipRequest request,
        CancellationToken cancellationToken = default);

    Task<VenueMembershipResult> DeactivateMembershipAsync(
        Guid userId,
        Guid tenantId,
        bool allowRemoveLastVenue = false,
        CancellationToken cancellationToken = default);
}
```

### SQL Schema (`DatabaseInitializer.NpgsqlMultiVenueMembershipSchemaStatements`)
```sql
CREATE TABLE IF NOT EXISTS user_venue_memberships (
    id uuid NOT NULL PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES users("Id") ON DELETE CASCADE,
    tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
    role character varying(32) NOT NULL DEFAULT 'Owner',
    is_primary_owner boolean NOT NULL DEFAULT FALSE,
    is_active boolean NOT NULL DEFAULT TRUE,
    created_at_utc timestamp with time zone NOT NULL,
    updated_at_utc timestamp with time zone NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_user_venue_memberships_user_tenant ON user_venue_memberships (user_id, tenant_id);
CREATE INDEX IF NOT EXISTS ix_user_venue_memberships_tenant_active ON user_venue_memberships (tenant_id, is_active, role);
CREATE INDEX IF NOT EXISTS ix_user_venue_memberships_user_active ON user_venue_memberships (user_id, is_active);
CREATE UNIQUE INDEX IF NOT EXISTS ux_user_venue_memberships_tenant_primary_owner ON user_venue_memberships (tenant_id) WHERE is_primary_owner = TRUE AND is_active = TRUE;
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Multi-Venue Ownership Membership Model, Idempotent Backfill & Per-Venue Roles

  Scenario: Idempotent backfill migrates existing single-venue admins without duplicates or overwriting roles
    Given an existing venue with two legacy VenueAdmin users having TenantId set and zero membership rows
    When VenueMembershipBackfiller.BackfillFromLegacyUsersAsync runs twice
    Then each VenueAdmin gets exactly one UserVenueMembership row with Role Owner
    And the earliest active admin is marked IsPrimaryOwner = true while the second has IsPrimaryOwner = false
    And if the second user's role is later updated to Manager, re-running backfill preserves Manager and creates no duplicate rows

  Scenario: One owner account holds memberships across two venues and logs into both
    Given an owner user linked to Venue A (Owner, primary) and Venue B (Owner, primary) and not linked to Venue C
    When the owner calls IVenueMembershipService.GetUserVenuesAsync
    Then both Venue A and Venue B are returned and Venue C is excluded
    And the owner can authenticate via AuthService.LoginAsync on Venue A and on Venue B with the same credentials
    And authentication on Venue C is rejected with 401 Unauthorized

  Scenario: Per-venue staff roles evaluate against the active venue membership, not a global role
    Given a staff member with Manager role at Venue A, ReadOnly role at Venue B, and no membership at Venue C
    When RequireVenueManager, RequireVenueReadOnly, and RequireVenueOwner policies are evaluated
    Then at Venue A RequireVenueManager and RequireVenueReadOnly succeed while RequireVenueOwner fails
    And at Venue B RequireVenueReadOnly succeeds while RequireVenueManager and RequireVenueOwner fail
    And at Venue C all venue policies fail

  Scenario: Deactivated membership denies access even when legacy ApplicationUser.TenantId still matches
    Given a user whose legacy ApplicationUser.TenantId equals Venue A and whose UserVenueMembership for Venue A is deactivated
    When SameTenantAuthorizationHandler and VenueRoleAuthorizationHandler evaluate access on Venue A
    Then access is denied (never falling back to the legacy TenantId claim)

  Scenario: Primary owner uniqueness and last-owner / last-venue protections are enforced
    Given a venue with one active primary Owner who owns only that venue
    When attempting to deactivate that membership without platform-admin override
    Then deactivation fails with 400 Bad Request protecting both the last active owner and the user's last venue
    And when a second user is promoted with IsPrimaryOwner = true on the same venue
    Then the previous primary owner has IsPrimaryOwner cleared atomically so at most one active primary owner exists
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 83 scoped (`slice-83.md`, `Type: Logic`, `Risk: High`, `user_venue_memberships` entity, backfill, `IVenueMembershipService`, per-venue role handlers, Gherkin)
- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute tests covering all Gherkin scenarios (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Implement contracts, entity, backfill, `VenueMembershipService`, auth handlers, login/team/platform updates, and DI registration
- [x] **Verify**: Pass `dotnet build -warnaserror` and full `dotnet test` (484/484 green)
- [x] **Pass-1 Review**: Run local `qwen3:8b` (`-Stage Review`) + `gemma4:e4b` (`-Stage Review2`) on `git diff --staged` (3/3 `gemma4:e4b` PASS)
- [x] **Pass-2 Audit**: Gemini High architectural & security audit (`Risk: High`) PASS, commit `slice-83`, and refresh `.ai/repo-map.md`
