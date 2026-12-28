# ZeroCoolVenue — Self-Serve Venue Owner Setup Requirements Brief (Stage 1)

- **Status**: `Approved` *(Approved by user; Option A Stripe Connect Standard Account Links confirmed)*
- **Feature**: Self-Serve Venue Owner Setup (Guided Onboarding, Go-Live Gate, Done-For-You Queue, & Time Instrumentation)
- **Reference Website**: `https://oasisgrandhall.com/` *(existing storefront routes preserve 100% visual parity; new setup, admin review/DFY, and instrumentation routes have no Oasis reference counterpart and are verified via deterministic CSS checks `ZC1001`–`ZC1005` + bUnit + xUnit)*
- **Starting Slice**: `slice-106.md` *(following `slice-105.md` `Done`)*

---

## 1. Business Goal & Guardrails

- **Core Problem**: Getting a new venue live takes too much of David's hands-on time. This feature moves onboarding to the venue owner via an opinionated, plain-language guided setup flow so David's involvement shrinks to review, exceptions, and paid done-for-you requests.
- **Target Metric**: **< 120 minutes (2 hours) of David's time per self-serve venue** from signup to go-live, instrumented per step/venue (owner active minutes, David minutes, support touches), with paid done-for-you time reported separately.
- **Explicitly NOT a General Website Builder**: No drag-and-drop layout builder, no raw CSS/custom code, no free-form page design, no custom fonts beyond preset/theme tokens. Guided structured forms, uploads, presets (when available), and live preview only.
- **Money Flow Guardrail**: The venue is always merchant of record, collecting 100% of customer payments through its own Stripe account. ZeroCoolVenue collects only its separate SaaS fee — **zero split payouts, zero `application_fee_amount`, zero commission**.

---

## 2. Inspect-First Findings (Codebase Audit Before Slice 106)

### 2.1 Onboarding Today & Half-Set-Up Venue State
- **What exists**: `VenueSelfRegistrationService` (`/register-venue`) already creates `Tenant` (`IsActive = true`, **`IsSitePublished = false`**), a verified `<slug>.zerocoolvenue.com` `TenantDomain`, the owner's `ApplicationUser` (`AppRoles.VenueAdmin`), `UserVenueMembership` (`Role = Owner`, `IsPrimaryOwner = true`), and a `Trialing` `VenueSubscription` via `ISaasBillingService`. It then directs the owner to `https://<slug>.zerocoolvenue.com/admin`.
- **What is missing**: There is no setup checklist, no guided onboarding steps, no packages/photos/contract/Stripe state tracking, and no go-live review gate.
- **Critical Unpublished-Venue Gap**: Today `Tenant.IsSitePublished = false` only renders a badge in `SitePublishingToolbar.razor` / `VenueAdminVersions.razor`. **Neither public storefront routes nor `PaymentService.CreateCheckoutSessionAsync` nor tour/pipeline booking endpoints currently block access when `IsSitePublished == false`.** Additionally, `SitePublishingService.PublishDraftAsync` currently lets any `RequireVenueAdmin` (`Manager`+) flip `IsSitePublished = true` directly with no review gate.
  - **Plan**: Enforce unpublished gating on public storefront + checkout/booking endpoints (allowing authorized preview via `SitePreviewMiddleware`), and route first-time go-live through the configurable go-live review gate (leaving existing live venues with `IsSitePublished = true` untouched and marked `Live`/`Complete`).

### 2.2 Auth, Per-Venue Roles, & Multi-Location Support
- **Status**: **Ready (Built in Slices 83–92).**
- **Actor & Role Mapping**:
  - Platform Admin (David): `AppRoles.Administrator` (no `tenant_id` claim).
  - Venue Owner: `UserVenueMembership.Role = Owner` (`AppPolicies.RequireVenueOwner`, per-venue across multiple locations).
  - Venue Staff: `UserVenueMembership.Role = Manager` (`AppPolicies.RequireVenueManager` / `RequireVenueAdmin`) and `ReadOnly` (`RequireVenueReadOnly`).
  - Vendor: `AppRoles.Vendor` (`AppPolicies.RequireVendor` / `RequireVendorAccount`, `TenantId = null`, per-venue `VenueVendor`).
- **Gaps to Tighten**:
  - Owner-only commitments (Stripe connect/disconnect, go-live request, done-for-you request, contract replacement, vendor approval in setup, team role management) must require `AppPolicies.RequireVenueOwner` (currently `/admin/payments` and `/api/admin/site-publishing/publish` allow `Manager`).
  - **No dedicated Audit Log table exists yet**: Add venue-scoped `SetupAuditEntry : ITenantEntity` plus an explicit **Audited Admin Assist Mode** (`Administrator` must enter assist mode on a venue; all changes are attributed to the admin actor, never silent impersonation).

### 2.3 Stripe Integration Today — ✅ Option A Approved (Stripe Connect Standard Account Links)
- **What exists**:
  - `StripePaymentProvider` supports `PaymentProviders.StripeConnect` (using platform `PaymentOptions.PlatformStripeSecretKey` + `Stripe-Account: <ConnectedAccountId>` header with **zero** `application_fee_amount` / split payouts) and `PaymentProviders.StripeApiKeys` (per-tenant DataProtection-encrypted secret + webhook key).
  - `ISaasBillingService` (`VenueSubscription`) is **100% separate** from customer payments (currently a `Stub` provider recording per-venue plan/status/price).
  - **HOWEVER, there is NO owner-safe Stripe Connect hosted onboarding flow yet.** Today `VenueAdminPayments.razor` is a manual form where someone pastes `ConnectedAccountId` (`acct_...`) or pastes `SecretKey` + `WebhookSecret` (`StripeApiKeys`). There is also no `GET /v1/accounts/{id}` status sync (`charges_enabled`, `payouts_enabled`, `requirements.currently_due`, `livemode`), no disconnect/deauthorize flow, and no Connect `account.updated` webhook handler matching `event.account` to the owning venue.
- **Options & Tradeoffs (Confirm Before Building Slice 113 / Slice 106 Schema)**:
  - **Option A (Recommended) — Stripe Connect Standard via Account Links (`/v1/accounts` + `/v1/account_links`) + Live Account Status Sync**:
    - Owner clicks "Connect with Stripe" → ZeroCoolVenue creates/reuses a Standard connected account (`type=standard`), creates an Account Link redirect URL, owner completes Stripe's hosted onboarding on `connect.stripe.com`, returns to callback → ZeroCoolVenue fetches `GET /v1/accounts/{id}` to record real `charges_enabled`, `payouts_enabled`, `requirements.currently_due`, and `livemode`. Webhooks verify platform Connect signature and scope strictly via `event.account == venue.StripeAccountId`. Deterministic `Stub` + Stripe Test-Mode path included with unmistakable Test vs Live UI badges. Zero secret keys ever pasted by owners; venue remains 100% merchant of record; SaaS fee stays separate.
    - *Tradeoff*: Requires David to enable Stripe Connect (Standard) on the ZeroCoolVenue platform Stripe account and configure `Payments:PlatformStripeSecretKey` + Connect webhook secret.
  - **Option B — Stripe Connect Standard OAuth (`/oauth/authorize` → `/oauth/token`)**:
    - Owner authorizes an existing (or newly created) Standard Stripe account via OAuth and returns with `stripe_user_id`; ZeroCoolVenue then calls `GET /v1/accounts/{id}` for live state and supports `/oauth/deauthorize` on disconnect.
    - *Tradeoff*: Very friendly for owners who already have a Stripe account, but uses Stripe's legacy Connect OAuth flow rather than Accounts/Account Links and requires a Connect `client_id` (`ca_...`). (Note: Option A can also coexist with OAuth if needed later.)
  - **Option C (Not Recommended) — Keep Manual Key Entry Behind SuperAdmin Only**:
    - Would violate self-serve onboarding and increase David's per-venue minutes.

### 2.4 Content, Media, Publishing, & Contracts
- **Content & Draft/Publish**: `Tenant.HomePageConfigJson`, `Tenant.ThemeJson`, `CmsPage` (structured blocks only), `Tenant.SiteDraftJson`, `SiteVersionSnapshot`, and `SitePreviewMiddleware` (`?preview=1` / preview cookie).
- **Media**: `IGalleryMediaService` (`LocalDisk` / Azure Blob / S3 / R2 via `IMediaStorageProviderFactory`), magic-byte validation (`MediaFileSignatureValidator`), `AltText`, `SortOrder`, `UsageScope`.
- **Gaps**:
  - Neither `GalleryMedia` nor `EventPackage` currently tracks `IsSample` / `IsPlaceholder` / `StockConfirmedAtUtc` or draft-vs-bookable package state (`EventPackage` only has `IsActive`). Add explicit sample/placeholder flags so samples are never bookable and never count toward completion without confirmation.
  - **Contracts**: No `ContractTemplate` entity or booking contract attachment exists yet. Store versioned contracts in **private storage** (reusing the private storage pattern from `VendorComplianceService`, never under `wwwroot`), retain superseded versions, record explicit deferral, show plain non-legal-advice disclaimer, and flag booking attachment as a follow-up.
  - **Deposit/Balance**: `TenantPaymentRules` already supports `DepositAmountCents`, `DepositNonRefundable`, and `BalanceDueDaysBeforeEvent` (venue-level, not per-package schedules). Guided packages form will reflect existing pricing + venue deposit rules without inventing custom payment schedules.

### 2.5 Dependency Features Status
| Dependency | Status | Entry Points / Reuse Strategy |
| :--- | :--- | :--- |
| **Multiple Locations** | **BUILT** (Slices 83–92) | Reuse `UserVenueMembership`, `IVenueMembershipService`, `IAdminVenueContextService`, `ISelfServeLocationService`, `IVenueCloneService`. Every setup entity is strictly `TenantId`-scoped with per-venue progress and roles. |
| **Curated Vendor Marketplace** | **BUILT** (Slices 75–82, 87, 100–103) | Reuse `IVendorManagementService` (expiring single-use invites, profile setup, approval states), `IVendorOfferingService` (offerings/pricing), `IVendorComplianceService` (private COI/license upload + expiry), and `/vendor` onboarding pages. Do not duplicate. |
| **Starter Presets (~12 full-site designs)** | **NOT BUILT YET** | Only 8 single-page CMS templates (`CmsPresetPageCatalog`) and color/font pickers (`VenueAdminDesignStudio`) exist. **Do NOT build Starter Presets here.** Introduce an `ISetupPresetProvider` seam so the Design step cleanly supports blank start + existing theme styling today (marking the preset gallery "Not available yet" / excluded from blocking until presets land, or plugging straight in once built). |

### 2.6 Shared RCL & Android/MAUI Architecture
- **Finding**: `ZeroCoolVenue.Android` is a **minimal `.NET MAUI` Android WebView wrapper** (`MainPage.xaml.cs` + `VenueWebViewPolicy.cs`) hosting the Blazor Server app (`ZeroCoolVenue.Web`) — there is no Windows/WiX MAUI target and no separate BlazorWebView DI host.
- **Implication**: All setup UI lives in `ZeroCoolVenue.Shared.UI` (automatically shared across web desktop/mobile and the Android app) using mobile-first CSS Grid/Flexbox and `app.css` tokens.
- **Platform Seam to Introduce**: Abstract external redirect / return-link / file-upload differences behind a small seam (`ISetupExternalNavigationPolicy` / `VenueWebViewPolicy` update) so Stripe Connect return URLs (`https://<slug>.zerocoolvenue.com/admin/setup/payments/callback`) and Android WebView file pickers behave cleanly without scattering `#if` directives in Razor components.

### 2.7 Email & Notifications
- **Status**: **BUILT** (`INotificationService`: MailDev / ACS / Stub, `NotificationLog`, `SendTemplatedEmailForTenantAsync`, `SendPlatformEmailAsync`).
- **Reuse**: Add new `NotificationTemplates` constants (`SetupStallReminder`, `SetupGoLiveRequested`, `SetupGoLiveApproved`, `SetupGoLiveChangesRequested`, `SetupDoneForYouRequested`) and templates inside the existing notification pipeline.

---

## 3. Configurable Policy Defaults (`SelfServeSetupPolicyOptions`)

All 9 defaults from the feature spec will be implemented behind `SelfServeSetupPolicyOptions` + database-seeded `SetupStepDefinition` records (editable by Platform Admin without code changes):

1. **Go-Live Gate**: Default `PlatformReviewRequiredForFirstGoLive` (Alpha); configurable platform-wide and per venue (`Required` / `FirstGoLiveOnly` / `AutoApprove`).
2. **Required vs Recommended vs Optional Steps** (reconciled with preset warnings: sample packages and unconnected Stripe block go-live, while remaining recommended placeholders warn):
   - *Required*: `venue-basics`, `starting-design` (preset or explicit blank), `photos-hero` (real or consciously confirmed stock), `packages` (≥1 real non-placeholder active package), `payments` (Stripe connected & able to take payments), `review-go-live`.
   - *Recommended*: `photos-gallery`, `addons`, `contract`, `vendors` (invited or attested-none), `languages`.
   - *Optional*: `logo` (in photos/branding), further translations.
3. **Contract & Vendors at Go-Live**: Neither blocks by default; contract deferral is explicitly recorded and surfaced in review; vendors step completes with invites pending or explicit "no outside vendors" attestation.
4. **Translation-Needed Flags**: Default warn (never block); English (`en-US`) fallback prevents blank sections; placeholder copy in any enabled language warns identically to English.
5. **Progress Formula**: Equal weight per applicable `Required` + `Recommended` step; `Optional` and `NotAvailableYet` steps are excluded from denominator; skipped `Recommended` steps count as addressed while displaying as `Skipped`. Re-evaluated dynamically from real data so deleting the only real package or disconnecting Stripe immediately drops progress and re-blocks go-live.
6. **Done-For-You**: Marker + work queue only, no in-product checkout or displayed price until configured by David; owner is never locked out; David's edits use audited assist mode with minutes tracked separately from self-serve support.
7. **Staff Permissions**: Staff (`Manager`) can edit drafts and work steps; Owner (`Owner`) commits Stripe connect/disconnect, vendor approval, go-live request, done-for-you request, contract replacement, and team roles.
8. **Reminders & Abandonment**: Stall reminders at **3 days** and **10 days**, then stop; opt-out honored; **14+ days** inactive and not live = `Abandoned` in reporting; reminder links require login before landing on the next step.
9. **Time Tracking**: Owner active minutes exclude idle gaps **> 15 minutes**; wall-clock signup→go-live days tracked separately; David minutes via start/stop timer, quick log, and automatic review-queue open→decision capture; **120-minute target** for self-serve venues; admin-only timing metadata (never keystrokes, form contents, or customer data).

---

## 4. Proposed Vertical-Slice Roadmap (`slice-106.md` – `slice-117.md`)

All schema changes follow the repository's additive, idempotent PostgreSQL DDL pattern in `DatabaseInitializer.cs` (zero EF migrations; existing live venues with `IsSitePublished = true` are backfilled as `Live` / never dropped into setup).

| Slice | Type | Risk | Capability |
| :--- | :--- | :--- | :--- |
| `slice-106.md` | `Logic` | `High` | Setup data model (`VenueSetupProgress`, `SetupStepDefinition`, `SetupStepState`, `ContractTemplate`, `StripeConnectionState`, `DoneForYouRequest`, `OnboardingTimeEntry`, `SupportTouch`, `GoLiveReview`, `SetupAuditEntry`), `GalleryMedia`/`EventPackage` sample flags, EF config + `ITenantEntity` global filters, idempotent DDL + step seeding, existing-live-venue backfill, `SelfServeSetupPolicyOptions` |
| `slice-107.md` | `UI` | `High` | Checklist engine, live data-driven auto-completion/reversion, configurable progress formula + unit tests, Shared RCL Setup Checklist Home (`/admin/setup`), resume landing, unpublished storefront/checkout guard |
| `slice-108.md` | `UI` | `Low` | Guided Venue Basics form + Guided Photos step (hero/gallery/logo slots, plain guidance, alt-text default, reorder, sample marking & conscious stock confirmation, incremental save) |
| `slice-109.md` | `UI` | `Low` | Starting Design step integration via `ISetupPresetProvider` seam (degrades cleanly to blank start + existing theme styling / "Presets gallery not available yet" until Starter Presets is built; unified placeholder tracking) |
| `slice-110.md` | `UI` | `High` | Guided Packages, Pricing & Add-Ons step (examples/defaults, draft saving, sample-package non-bookability enforcement, clear venue-vs-SaaS fee disclosure, venue-owned extras/add-ons) |
| `slice-111.md` | `UI` | `High` | Contract Template Upload step (private versioned upload/replace retaining prior versions, explicit recorded deferral, non-legal-advice disclaimer, owner-only replace) |
| `slice-112.md` | `UI` | `Low` | Languages & Translation-Needed step (enable platform languages, per-area translation status, countable "translation needed" flags, "I'll do it" / "needs help", side-by-side English source forms, RTL-safe CSS logical properties) |
| `slice-113.md` | `UI` | `High` | Stripe Self-Connect (hosted Standard Connect flow per approved Option A/B, live account status sync, test vs live clarity, owner-only connect/disconnect with audit, venue-scoped webhooks, Android WebView return seam) |
| `slice-114.md` | `UI` | `Low` | Vendors in Setup (reuse existing `IVendorManagementService` / `IVendorComplianceService` / `IVendorOfferingService`, per-vendor status summary, invite from checklist, attest-none, completes with vendors pending) |
| `slice-115.md` | `UI` | `High` | Go-Live Review Gate (full preview desktop/mobile/languages, explicit warnings summary, request go-live, `/superadmin` review queue, approve/request-changes with notes, configurable gate + snapshot decision log) |
| `slice-116.md` | `UI` | `High` | Done-For-You Flag & Audited Admin Assist Mode (owner request overlay, `/superadmin` DFY queue & status lifecycle, explicit audited admin assist banner & attribution, owner never locked out) |
| `slice-117.md` | `UI` | `High` | Onboarding-Time Instrumentation, Support-Touch Hook, Reporting & Stall Reminders (owner active minutes w/ >15m idle exclusion, David timer/log/review auto-capture, support-touch form & service hook, per-venue + cross-venue CSV reports, stalled/abandoned view, 3d/10d reminder job w/ opt-out) |
