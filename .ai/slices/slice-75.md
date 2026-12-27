# Slice 75: Curated Vendor Marketplace Data Model, Auth Seam & Schema Bootstrap

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` *(introduces `Vendor` role/authorization policy, multi-venue `VendorAccount` + tenant-scoped `VenueVendor` model, 10 new persistence entities, additive `EventReservation`/`Tenant` columns, and idempotent PostgreSQL DDL)*
- **Owner / Stage**: Stage 2 (Gemini High) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- **Shared Vendor Marketplace Constants & Configurable Policy Seams** (`VendorMarketplaceConstants.cs`):
  - Domain constants for categories, approval statuses, invite statuses, pricing models, per-leg statuses, compliance statuses, rule trigger/requirement/severity types, document types/statuses, credential scopes, and settlement entry types.
  - Configurable policy seams (`VendorMarketplacePolicyOptions` & `VendorCancellationPolicyTemplate`) encoding the three approved policy defaults so they can be changed via config or per-venue `Tenant.VendorPolicyJson` without a rewrite:
    1. `PartialFailurePolicy = "VenueConfirmedVendorLegsPending"`, `VendorConfirmationHoldHours = 48`
    2. `CredentialPolicyMode = "CompanyAndNamedIndividual"`
    3. `DefaultCancellationPolicy`: >30 days = 100%, 14–30 days = 50%, <14 days = 0%, vendor-initiated = always 100%
- **Persistence Entities & EF Core Configuration**:
  - Platform-level (non-`ITenantEntity`): `VendorAccount` (nullable `UserId` FK to `ApplicationUser` with unique filtered index so one vendor login can serve multiple venues and venues can create profiles on a vendor's behalf without a login).
  - Tenant-scoped (`ITenantEntity`, auto-filtered by `AppDbContext.ApplyTenantQueryFilters`): `VenueVendor`, `VendorInvite`, `VendorOffering`, `ReservationVendorLeg`, `VenueRequirementRule`, `ReservationRequirementWaiver`, `VendorDocument`, `VendorRosterPerson`, `SettlementLedgerEntry`.
  - Additive columns on `EventReservation` (`GuestCount`, `EventDurationHours`, `ComplianceStatus`, `ComplianceSummary`, `AcceptedRuleSetVersion`, `RuleAcknowledgmentsJson`) and `Tenant` (`VendorPolicyJson`) with safe defaults so existing venues and bookings with 0 legs behave identically to today.
  - Idempotent PostgreSQL DDL (`DatabaseInitializer.NpgsqlVendorMarketplaceSchemaStatements`, escaping JSON `{}` as `{{}}` for EF `ExecuteSqlRawAsync`) executed in `DatabaseInitializer.InitializeAsync`.
- **Vendor Actor Auth & Navigation Seam**:
  - Add `AppRoles.Vendor = "Vendor"` and `AppPolicies.RequireVendor = "RequireVendor"` to `AuthConstants.cs`.
  - Add `AppRoles.Vendor` to `IdentitySeeder.AllRoles` and enforce `TenantId = null` for `Vendor` users in `IdentitySeeder.EnsureUserAsync`.
  - Add `VendorAccessRequirement` and `VendorAccessAuthorizationHandler` (`VendorAccessGuard.cs`): succeeds only for authenticated `Vendor` users (with no `tenant_id` claim) on a resolved tenant where their `VendorAccount` has a `VenueVendor` row with `ApprovalStatus != "Removed"`.
  - Update `AuthService.LoginAsync` so `Vendor` users can sign in on a venue host only when they have a non-removed `VenueVendor` relationship for the resolved tenant (otherwise returns generic 401 `Invalid email or password.`).
  - Update `AuthNavigationHelper.cs` and `AccountMenu.cs` so `Vendor` routes default to `/vendor`, `/vendor` is restricted to `AppRoles.Vendor`, and `AccountMenuHelper` displays `"Vendor"` / `"Vendor Portal"`.
  - Register `VendorMarketplacePolicyOptions`, `VendorAccessAuthorizationHandler`, and `AppPolicies.RequireVendor` in `Program.cs`.

### Out of Scope
- Invite creation/acceptance endpoints, vendor profile CRUD, offering CRUD, checkout/payment changes, rules evaluation logic, document uploads, or Razor UI pages (covered in Slices 76–82).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorMarketplaceConstants.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorAccount.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueVendor.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorInvite.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorOffering.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ReservationVendorLeg.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueRequirementRule.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ReservationRequirementWaiver.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorDocument.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorRosterPerson.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/SettlementLedgerEntry.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Identity/VendorAccessGuard.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice75VendorMarketplaceDataModelTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthConstants.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthNavigationHelper.cs`
  - `src/ZeroCoolVenue.Shared.UI/Layout/AccountMenu.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Identity/IdentitySeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/Auth/AuthService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventReservation.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces
- `ZeroCoolVenue.Shared.UI.Features.Auth`
- `ZeroCoolVenue.Shared.UI.Features.Vendors`
- `ZeroCoolVenue.Web.Infrastructure.Identity`
- `ZeroCoolVenue.Web.Infrastructure.Persistence`
- `ZeroCoolVenue.Web.Infrastructure.Persistence.Entities`
- `ZeroCoolVenue.Web.Infrastructure.Tenancy`

### Shared Constants & Policy Options (`VendorMarketplaceConstants.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public static class VendorCategories
{
    public const string Catering = "Catering";
    public const string Bartending = "Bartending";
    public const string Security = "Security";
    public const string Decorating = "Decorating";
    public const string Rentals = "Rentals";
    public const string Retail = "Retail";
    public const string Other = "Other";
}

public static class VenueVendorApprovalStatuses
{
    public const string Invited = "Invited";
    public const string PendingSetup = "PendingSetup";
    public const string Approved = "Approved";
    public const string Suspended = "Suspended";
    public const string Removed = "Removed";
}

public static class VendorInviteStatuses
{
    public const string Pending = "Pending";
    public const string Accepted = "Accepted";
    public const string Expired = "Expired";
    public const string Revoked = "Revoked";
}

public static class VendorPricingModels
{
    public const string Flat = "Flat";
    public const string PerHour = "PerHour";
    public const string PerGuest = "PerGuest";
    public const string Quantity = "Quantity";
}

public static class VendorLegStatuses
{
    public const string PendingVendorConfirmation = "PendingVendorConfirmation";
    public const string Confirmed = "Confirmed";
    public const string Declined = "Declined";
    public const string Expired = "Expired";
    public const string Cancelled = "Cancelled";
}

public static class ReservationComplianceStatuses
{
    public const string NotApplicable = "NotApplicable";
    public const string Compliant = "Compliant";
    public const string ActionRequired = "ActionRequired";
    public const string NonCompliant = "NonCompliant";
    public const string Waived = "Waived";
}

public static class RequirementRuleTriggerTypes
{
    public const string CategorySelected = "CategorySelected";
    public const string GuestCountExceeds = "GuestCountExceeds";
    public const string Always = "Always";
}

public static class RequirementRuleRequirementTypes
{
    public const string RequireCategory = "RequireCategory";
    public const string RequireDocument = "RequireDocument";
    public const string RequireAttestation = "RequireAttestation";
}

public static class RequirementRuleSeverities
{
    public const string HardBlock = "HardBlock";
    public const string Deadline = "Deadline";
}

public static class VendorDocumentTypes
{
    public const string CertificateOfInsurance = "CertificateOfInsurance";
    public const string LiquorLiability = "LiquorLiability";
    public const string BartenderLicense = "BartenderLicense";
    public const string OtherLicense = "OtherLicense";
}

public static class VendorDocumentStatuses
{
    public const string Missing = "Missing";
    public const string Uploaded = "Uploaded";
    public const string Verified = "Verified";
    public const string Rejected = "Rejected";
    public const string Expired = "Expired";
}

public static class VendorCredentialScopes
{
    public const string Company = "Company";
    public const string NamedIndividual = "NamedIndividual";
}

public static class SettlementEntryTypes
{
    public const string LegCharge = "LegCharge";
    public const string LegRefund = "LegRefund";
    public const string FinalCountAdjustment = "FinalCountAdjustment";
    public const string ManualAdjustment = "ManualAdjustment";
}

public static class PartialFailurePolicies
{
    public const string VenueConfirmedVendorLegsPending = "VenueConfirmedVendorLegsPending";
    public const string HoldAllUntilConfirmed = "HoldAllUntilConfirmed";
}

public static class CredentialPolicyModes
{
    public const string CompanyAndNamedIndividual = "CompanyAndNamedIndividual";
    public const string CompanyOnly = "CompanyOnly";
}

public sealed record VendorCancellationPolicyTemplate(
    int FullRefundMinDaysBeforeEvent = 30,
    int PartialRefundMinDaysBeforeEvent = 14,
    int PartialRefundPercent = 50,
    int InsideWindowRefundPercent = 0,
    bool VendorInitiatedAlwaysFullRefund = true);

public sealed class VendorMarketplacePolicyOptions
{
    public const string SectionName = "VendorMarketplace";

    public string PartialFailurePolicy { get; set; } = PartialFailurePolicies.VenueConfirmedVendorLegsPending;
    public int VendorConfirmationHoldHours { get; set; } = 48;
    public string CredentialPolicyMode { get; set; } = CredentialPolicyModes.CompanyAndNamedIndividual;
    public VendorCancellationPolicyTemplate DefaultCancellationPolicy { get; set; } = new();
    public int[] DocumentReminderDaysBeforeEvent { get; set; } = [45, 30, 14, 7];
    public int DefaultFinalCountDeadlineDaysBeforeEvent { get; set; } = 14;
}
```

### Auth Seam Contracts
- `AppRoles.Vendor = "Vendor"`, `AppPolicies.RequireVendor = "RequireVendor"`.
- `VendorAccessRequirement : IAuthorizationRequirement`
- `VendorAccessAuthorizationHandler(ITenantContext tenantContext, IDbContextFactory<AppDbContext> dbContextFactory) : AuthorizationHandler<VendorAccessRequirement>`:
  - Requires authenticated user, `IsInRole(AppRoles.Vendor)`, `!HasClaim(AppClaimTypes.TenantId)`, valid `ClaimTypes.NameIdentifier` Guid, and resolved `_tenantContext.TenantId`.
  - Queries `dbContext.VenueVendors.AsNoTracking().AnyAsync(v => v.VendorAccount != null && v.VendorAccount.UserId == userId && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed)` (relies on global tenant filter for `v.TenantId == CurrentTenantId`).
- `AuthService` constructor adds `IDbContextFactory<AppDbContext> dbContextFactory`; in `LoginAsync`, if `roles.Contains(AppRoles.Vendor)`:
  - Must have `!user.TenantId.HasValue`, resolved `_tenantContext.TenantId`, and an existing `VenueVendor` for that tenant linked to `VendorAccount.UserId == user.Id` with `ApprovalStatus != VenueVendorApprovalStatuses.Removed`.

### Entity Table Names & Key Constraints (`AppDbContext` + `DatabaseInitializer.NpgsqlVendorMarketplaceSchemaStatements`)
- `vendor_accounts`: PK `id`, unique filtered index on `user_id` (`user_id IS NOT NULL`), index on `email`. *(No `tenant_id` — global vendor login identity.)*
- `venue_vendors` (`ITenantEntity`): PK `id`, unique index `(tenant_id, vendor_account_id)`, index `(tenant_id, approval_status, is_visible_on_storefront)`.
- `vendor_invites` (`ITenantEntity`): PK `id`, unique index `token_hash`, index `(tenant_id, venue_vendor_id, status)`.
- `vendor_offerings` (`ITenantEntity`): PK `id`, index `(tenant_id, venue_vendor_id, is_active, is_visible_on_storefront)`.
- `reservation_vendor_legs` (`ITenantEntity`): PK `id`, index `(tenant_id, reservation_id)`, index `(tenant_id, venue_vendor_id, leg_status)`, index `(tenant_id, leg_status, hold_expires_at_utc)`, unique filtered index `response_token_hash` (`response_token_hash IS NOT NULL`).
- `venue_requirement_rules` (`ITenantEntity`): PK `id`, index `(tenant_id, is_active)`.
- `reservation_requirement_waivers` (`ITenantEntity`): PK `id`, index `(tenant_id, reservation_id, rule_id)`.
- `vendor_documents` (`ITenantEntity`): PK `id`, index `(tenant_id, venue_vendor_id, document_type, verification_status)`.
- `vendor_roster_people` (`ITenantEntity`): PK `id`, index `(tenant_id, venue_vendor_id, is_active)`.
- `settlement_ledger_entries` (`ITenantEntity`): PK `id`, index `(tenant_id, reservation_id, venue_vendor_id)`.
- Additive columns:
  - `tenants.vendor_policy_json` (`jsonb NOT NULL DEFAULT '{{}}'::jsonb`)
  - `event_reservations`: `guest_count integer NULL`, `event_duration_hours numeric(5,2) NULL`, `compliance_status varchar(30) NOT NULL DEFAULT 'NotApplicable'`, `compliance_summary varchar(500) NULL`, `accepted_rule_set_version integer NULL`, `rule_acknowledgments_json jsonb NOT NULL DEFAULT '[]'::jsonb`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Curated Vendor Marketplace Data Model, Auth Seam, and Schema Bootstrap

  Scenario: Tenant query filters isolate all venue-scoped vendor entities between venues
    Given a single VendorAccount linked to Venue A and Venue B with separate VenueVendor, VendorOffering, ReservationVendorLeg, VendorDocument, VendorRosterPerson, VenueRequirementRule, and SettlementLedgerEntry records
    When AppDbContext queries are executed under Venue A's TenantContext
    Then only Venue A's vendor records, offerings, legs, documents, rules, and settlement entries are returned
    And no Venue B records leak into Venue A queries

  Scenario: Existing reservations with zero vendor legs persist and load with backward-compatible defaults
    Given an EventReservation created without any vendor legs or marketplace fields
    When the reservation is saved and queried back from AppDbContext
    Then ComplianceStatus defaults to "NotApplicable", RuleAcknowledgmentsJson defaults to "[]", GuestCount and EventDurationHours are null, and VendorLegs is empty

  Scenario: VendorAccessAuthorizationHandler grants RequireVendor only to non-removed vendors of the resolved venue and blocks other roles and venues
    Given a Vendor user with TenantId = null who has an Approved VenueVendor at Venue A, a Removed VenueVendor at Venue B, and no relationship at Venue C
    When RequireVendor is evaluated on Venue A, Venue B, and Venue C
    Then Venue A succeeds, Venue B fails, and Venue C fails
    And the Vendor user fails RequireAdministrator, RequireVenueAdmin, RequireVenueCustomer, and RequireTenantAccess on Venue A

  Scenario: Vendor role seeding, policy option defaults, and navigation helpers work cleanly
    Given IdentitySeeder seeds roles and VendorMarketplacePolicyOptions uses defaults
    Then AppRoles.Vendor exists in Identity roles
    And VendorMarketplacePolicyOptions defaults to VenueConfirmedVendorLegsPending (48h hold), CompanyAndNamedIndividual, and 30d/14d/50%/0% cancellation tiers with vendor-initiated full refund
    And AuthNavigationHelper routes AppRoles.Vendor to "/vendor" and restricts "/vendor" away from VenueCustomer and VenueAdmin

  Scenario: PostgreSQL vendor marketplace DDL statements format cleanly without raw SQL placeholder errors
    Given DatabaseInitializer.NpgsqlVendorMarketplaceSchemaStatements
    When every statement is validated through EF Core IRawSqlCommandBuilder
    Then every statement builds without throwing FormatException and includes all 10 vendor marketplace tables plus additive EventReservation and Tenant columns
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 75 scoped (`slice-75.md`, `Type: Logic`, `Risk: High`, contracts, Gherkin scenarios)
- [x] **Stage 3 (Red)**: Generate xUnit + FluentAssertions tests covering all Gherkin scenarios (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement constants/options, 10 entities, `AppDbContext`, `DatabaseInitializer`, `VendorAccessGuard`, `AuthService`, `IdentitySeeder`, `AuthConstants`, `AuthNavigationHelper`, `AccountMenu`, and `Program.cs`
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-75.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`Review` `qwen3:8b` + `Review2` `gemma4:e4b`), Pass-2 Gemini High audit (`Risk: High`), commit `slice-75`, and refresh `.ai/repo-map.md`
