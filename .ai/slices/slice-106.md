# Slice 106: Self-Serve Owner Setup Data Model, Policy Seams & Schema Bootstrap

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High`
- **Owner / Stage**: Stage 2 (Gemini High) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- `SelfServeSetupConstants.cs`: setup constants + `SelfServeSetupPolicyOptions` (`SectionName = "SelfServeSetup"`) encoding all 9 policy defaults.
- 11 new EF Core entities: 1 platform-global (`SetupStepDefinition`) + 10 `ITenantEntity` (`VenueSetupProgress`, `VenueSetupStepState`, `VenueAddOn`, `ContractTemplate`, `VenueStripeConnection`, `DoneForYouRequest`, `OnboardingTimeEntry`, `SupportTouch`, `GoLiveReview`, `SetupAuditEntry`).
- Additive columns on `Tenant`, `GalleryMedia`, and `EventPackage` with safe defaults.
- `AppDbContext` mappings + automatic `ITenantEntity` global query filters.
- `DatabaseInitializer.NpgsqlSelfServeSetupSchemaStatements` (idempotent DDL, `{}` escaped as `{{}}`) + `SelfServeSetupSeeder` (idempotent 12-step seed preserving admin edits + backfill existing `IsSitePublished == true` venues as `Live`).
- Register `SelfServeSetupPolicyOptions` in `Program.cs` and run `SelfServeSetupSeeder` in `DatabaseInitializer.InitializeAsync`.

### Out of Scope
- Checklist services, UI pages, Stripe HTTP calls, go-live endpoints, admin queues, reminder jobs (Slices 107–117).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Setup/SelfServeSetupConstants.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/SetupStepDefinition.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueSetupProgress.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueSetupStepState.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueAddOn.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ContractTemplate.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VenueStripeConnection.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/DoneForYouRequest.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/OnboardingTimeEntry.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/SupportTouch.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/GoLiveReview.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/SetupAuditEntry.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/SelfServeSetupSeeder.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Setup/Slice106SetupDataModelTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/GalleryMedia.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/EventPackage.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

---

## 2. Contracts & Schema

### Constants & Options (`ZeroCoolVenue.Shared.UI.Features.Setup`)
- `SetupProgressStates`: `NotStarted`, `InSetup`, `AwaitingReview`, `ChangesRequested`, `Live`
- `SetupStepKeys`: `VenueBasics = "venue-basics"`, `StartingDesign = "starting-design"`, `PhotosHero = "photos-hero"`, `PhotosGallery = "photos-gallery"`, `PhotosLogo = "photos-logo"`, `Packages = "packages"`, `AddOns = "addons"`, `Contract = "contract"`, `Vendors = "vendors"`, `Languages = "languages"`, `Payments = "payments"`, `ReviewGoLive = "review-go-live"`
- `SetupStepStatuses`: `NotStarted`, `InProgress`, `Complete`, `Skipped`, `Blocked`, `NotAvailableYet`
- `SetupStepClassifications`: `Required`, `Recommended`, `Optional`, `All`, `IsValid(string?)`
- `SetupDependencyFeatures`: `None`, `Presets`, `Marketplace`
- `SetupCompletionSources`: `Automatic`, `ManualAttestation`
- `GoLiveGateModes`: `ReviewRequired`, `FirstGoLiveOnly`, `AutoApprove`, `All`, `IsValid(string?)`
- `GoLiveReviewDecisions`: `Pending`, `Approved`, `ChangesRequested`
- `StripeConnectionStates`: `NotConnected`, `Incomplete`, `Connected`, `ActionNeeded`, `Disconnected`
- `DoneForYouScopes`: `WholeSetup`, `SpecificSteps`
- `DoneForYouStatuses`: `Requested`, `Quoted`, `AcceptedPaid`, `InProgress`, `Done`, `Declined`
- `OnboardingActorTypes`: `Owner`, `Staff`, `Admin`, `Vendor`
- `OnboardingTimeSources`: `Automatic`, `Manual`, `ReviewQueue`
- `SupportTouchChannels`: `Call`, `Text`, `Email`, `InPerson`, `System`
- `SupportTouchInitiators`: `Owner`, `Platform`, `System`
- `SetupMediaSlots`: `Hero`, `Gallery`, `Logo`
- `SelfServeSetupPolicyOptions` (`SectionName = "SelfServeSetup"`):
  - `DefaultGoLiveGateMode = GoLiveGateModes.FirstGoLiveOnly`
  - `RecommendedGalleryPhotoCount = 5`
  - `AllowDeferredContractAtGoLive = true`
  - `AllowPendingVendorsAtGoLive = true`
  - `BlockGoLiveOnMissingTranslations = false`
  - `ProgressFormula = "EqualWeightRequiredAndRecommended"`
  - `DoneForYouEnabled = true`
  - `DoneForYouDisplayPriceCents = (int?)null`
  - `StaffCanCommitOwnerActions = false`
  - `StallReminderDays = [3, 10]`
  - `AbandonedAfterDays = 14`
  - `IdleGapExclusionMinutes = 15`
  - `TargetPlatformMinutesPerVenue = 120`

### Entities & Tables (`ZeroCoolVenue.Web.Infrastructure.Persistence.Entities`)
- `SetupStepDefinition` -> `setup_step_definitions` (global, NOT `ITenantEntity`): `Id`, `StepKey` (unique), `TitleKey`, `DescriptionKey`, `EstimatedMinutes`, `Classification`, `SortOrder`, `DependencyFeature`, `IsActive`, `CreatedAtUtc`, `UpdatedAtUtc`
- `VenueSetupProgress : ITenantEntity` -> `venue_setup_progress`: `Id`, `TenantId` (unique), `State`, `ProgressPercent`, `HasActiveDoneForYou`, `GateModeApplied`, `StartedAtUtc`, `LastActivityAtUtc`, `GoLiveAtUtc`, `RemindersSentCount`, `LastReminderSentAtUtc`, `RemindersOptedOut`, `ContractDeferred`, `ContractDeferredAtUtc`, `ContractDeferredByUserId`, `CreatedAtUtc`, `UpdatedAtUtc`
- `VenueSetupStepState : ITenantEntity` -> `venue_setup_step_states`: `Id`, `TenantId`, `StepKey` (unique `(TenantId, StepKey)`), `Status`, `CompletionSource`, `CompletedAtUtc`, `CompletedByUserId`, `CompletedByRole`, `AttestationNote`, `BlockedReason`, `FirstOpenedAtUtc`, `VisitCount`, `ActiveMinutes`, `UpdatedAtUtc`
- `VenueAddOn : ITenantEntity` -> `venue_add_ons`: `Id`, `TenantId`, `Name`, `Description`, `PricingModel`, `UnitPriceCents`, `IsSample`, `IsDraft`, `IsActive`, `SortOrder`, `CreatedAtUtc`, `UpdatedAtUtc`
- `ContractTemplate : ITenantEntity` -> `contract_templates`: `Id`, `TenantId`, `VersionNumber` (unique `(TenantId, VersionNumber)`), `FileName`, `ContentType`, `StorageProvider`, `StorageKey`, `FileSizeBytes`, `UploadedByUserId`, `UploadedAtUtc`, `SupersededByTemplateId`, `IsCurrent`
- `VenueStripeConnection : ITenantEntity` -> `venue_stripe_connections`: `Id`, `TenantId` (unique), `StripeAccountId` (filtered unique `IS NOT NULL`), `State`, `ChargesEnabled`, `PayoutsEnabled`, `DetailsSubmitted`, `RequirementsDueJson`, `IsLiveMode`, `ConnectedByUserId`, `ConnectedAtUtc`, `DisconnectedByUserId`, `DisconnectedAtUtc`, `LastRefreshedAtUtc`, `UpdatedAtUtc`
- `DoneForYouRequest : ITenantEntity` -> `done_for_you_requests`: `Id`, `TenantId`, `RequestedByUserId`, `RequestedAtUtc`, `Scope`, `StepKeysJson`, `ContactPreference`, `ContactValue`, `Status`, `QuoteAmountCents`, `QuoteNote`, `PlatformNotes`, `UpdatedAtUtc`
- `OnboardingTimeEntry : ITenantEntity` -> `onboarding_time_entries`: `Id`, `TenantId`, `ActorType`, `ActorUserId`, `StepKey`, `StartedAtUtc`, `EndedAtUtc`, `ActiveMinutes`, `Source`, `IsDoneForYou`, `Note`, `CreatedAtUtc`
- `SupportTouch : ITenantEntity` -> `support_touches`: `Id`, `TenantId`, `OccurredAtUtc`, `Channel`, `StepKey`, `Topic`, `Minutes`, `InitiatedBy`, `IsResolved`, `Note`, `LoggedByUserId`, `CreatedAtUtc`
- `GoLiveReview : ITenantEntity` -> `go_live_reviews`: `Id`, `TenantId`, `RequestedByUserId`, `RequestedAtUtc`, `Decision`, `DecidedByUserId`, `DecidedAtUtc`, `Note`, `GateModeApplied`, `ChecklistSnapshotJson`
- `SetupAuditEntry : ITenantEntity` -> `setup_audit_entries`: `Id`, `TenantId`, `ActorUserId`, `ActorRole`, `IsAdminAssist`, `Action`, `TargetType`, `TargetKey`, `Summary`, `MetadataJson`, `CreatedAtUtc`
- Additive columns:
  - `Tenant`: `GoLiveGateModeOverride`, `MaxGuestCapacity`, `BusinessHoursSummary`, `ShortDescription`
  - `GalleryMedia`: `IsSample` (false), `StockConfirmedAtUtc`, `StockConfirmedByUserId`, `MediaSlot`
  - `EventPackage`: `IsSample` (false), `IsDraft` (false), `DurationLabel`, `Description`

### Seeder (`SelfServeSetupSeeder`)
- `SeedDefaultStepDefinitionsAsync(AppDbContext db, TimeProvider timeProvider, CancellationToken ct)`: idempotently seeds 12 steps (`venue-basics` Req/10, `starting-design` Req/20/Presets, `photos-hero` Req/30, `photos-gallery` Rec/35, `photos-logo` Opt/38, `packages` Req/40, `addons` Rec/50, `contract` Rec/60, `vendors` Rec/70/Marketplace, `languages` Rec/80, `payments` Req/90, `review-go-live` Req/100) without overwriting existing rows.
- `BackfillExistingLiveVenuesAsync(AppDbContext db, TimeProvider timeProvider, CancellationToken ct)`: idempotently inserts `VenueSetupProgress` (`State = Live`, `ProgressPercent = 100`, `GoLiveAtUtc = SitePublishedAtUtc ?? CreatedAtUtc`) for `Tenant` rows where `IsSitePublished == true` and no progress exists.

---

## 3. Gherkin Acceptance Criteria

```gherkin
Feature: Self-Serve Owner Setup Data Model, Seeding, and Tenant Isolation

  Scenario: Tenant query filters isolate every new setup entity strictly by TenantId
    Given Venue A and Venue B each have rows in all 10 tenant-scoped setup DbSets and global SetupStepDefinitions exist
    When AppDbContext queries run under Venue A's TenantContext
    Then only Venue A's rows are returned for all 10 tenant-scoped DbSets and SetupStepDefinitions returns global rows

  Scenario: Default setup step definitions seed idempotently without overwriting admin edits
    Given an empty SetupStepDefinitions table
    When SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync runs twice with a manual reclassification of "contract" to Required between runs
    Then exactly 12 default rows exist and "contract" preserves Classification = "Required"

  Scenario: Existing live venues backfill as Live while unpublished venues are not marked Live
    Given Venue Live (IsSitePublished = true) and Venue Draft (IsSitePublished = false) without VenueSetupProgress
    When SelfServeSetupSeeder.BackfillExistingLiveVenuesAsync runs twice
    Then Venue Live has one VenueSetupProgress row with State = "Live", ProgressPercent = 100, and non-null GoLiveAtUtc
    And Venue Draft has no Live VenueSetupProgress row

  Scenario: Existing GalleryMedia, EventPackage, and Tenant rows persist with backward-compatible defaults
    Given a Tenant, GalleryMedia, and EventPackage created without specifying new setup columns
    When saved and loaded back from AppDbContext
    Then GalleryMedia.IsSample is false, EventPackage.IsSample is false, EventPackage.IsDraft is false, and Tenant.GoLiveGateModeOverride is null

  Scenario: SelfServeSetupPolicyOptions exposes all 9 approved policy defaults
    Given a default-constructed SelfServeSetupPolicyOptions instance
    Then all 9 policy defaults match the approved specification values

  Scenario: PostgreSQL self-serve setup DDL statements build cleanly without raw SQL format errors
    Given DatabaseInitializer.NpgsqlSelfServeSetupSchemaStatements
    When every statement is validated through EF Core IRawSqlCommandBuilder
    Then every statement builds without throwing FormatException and covers all 11 new tables plus additive columns
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions tests in `Slice106SetupDataModelTests.cs` (`qwen2.5-coder:7b`, `8192`)
- [x] **Green**: Implement constants/options, 11 entities, additive columns, `AppDbContext`, `SelfServeSetupSeeder`, `DatabaseInitializer`, `Program.cs`
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-106.md -SkipVisual` (Release `-warnaserror` build + `606 / 606` tests passed)
- [x] **Pass-1 Review**: Local `qwen3:8b` (`Review` Pass-1a + Pass-1b at `16384` ctx; verified false positives)
- [x] **Pass-2 Audit**: Gemini High architectural & security sign-off (`PASS`: tenant isolation across all 10 `ITenantEntity` tables, zero secret keys in `VenueStripeConnection`, idempotent DDL + live-venue backfill verified), committed, and `.\.ai\update-repo-map.ps1` refreshed
