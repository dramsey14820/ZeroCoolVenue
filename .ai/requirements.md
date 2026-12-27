# ZeroCoolVenue — Business Requirements & Architecture Brief (Stage 1)

- **Status**: `Approved`
- **Project**: `ZeroCoolVenue` — Multi-Tenant Event Venue SaaS Platform
- **Reference / Seed Tenant**: **Oasis Grand Hall** (`oasisgrandhall.com` — 6009 Northwest Expy, Oklahoma City, OK 73132)
- **Target Stack**: .NET 10 (LTS), C#, Blazor Web App (SSR + Interactive), ASP.NET Core Web API, ASP.NET Core Identity, EF Core 10 + PostgreSQL (`Npgsql`), Android wrapper app serving the web application

---

## 1. Core Business Objectives

1. **Multi-Tenant Venue SaaS Platform**: Enable multiple independent event venue companies (Tenants) to register/be onboarded on a single Azure deployment (`*.zerocoolvenue.com` subdomains + verified custom domains like `www.oasisgrandhall.com`) and run their venue website and operations from a single platform without per-customer Azure infrastructure.
2. **Strict Tenant Isolation & White-Label Branding**: Isolate all data, users, storage prefixes, browser origins, and payment/calendar configurations per `TenantId`, while locking platform administration (`/superadmin`) strictly to the ZeroCoolVenue root domain (`zerocoolvenue.com` / `www.zerocoolvenue.com`) with zero tenant branding or public customer directory.
3. **Full Multi-Tenant Venue CMS**: Empower `VenueAdmin` users (and `Administrator` support staff) to edit text, navigation menu buttons/links, built-in and custom pages via structured content blocks, safe design/style tokens, and images/videos (direct Blob Storage uploads + YouTube/Vimeo embeds) using a safe **Draft -> Preview -> Publish** workflow.
4. **Self-Service Customer & Venue Workflows**:
   - Give prospective clients (`Public`) a fast, SEO-friendly storefront to browse spaces/packages, check date availability, and book private tours.
   - Give registered event hosts (`VenueCustomer`) a self-service portal scoped to their venue to manage their venue requests, tour bookings, event reservations, package options, and deposit/balance payments.
   - Give venue operators (`VenueAdmin`) an intuitive portal to manage storefront branding, navigation, CMS pages, catalog, media/videos, leads, tours, reservations, team seats, and provider integrations.
   - Give platform owners (`Administrator`) cross-tenant oversight on the root domain to onboard, configure custom domains, suspend, and support all venue instances.
5. **Oasis Grand Hall Reference Implementation & Migration Parity**: Seed Oasis Grand Hall as a full reference venue tenant for testing and migration off Astro/Cloudflare Pages, preserving URL structure, SEO metadata, `EventVenue` JSON-LD, visual parity, tour rules, and deposit policies.

---

## 2. Target Platforms & Solution Architecture

### Platforms
- **Web Application (`ZeroCoolVenue.Web`)**:
  - Public multi-tenant storefronts using Blazor SSR with interactive components for SEO-critical pages (`/`, `/weddings-events`, `/gallery`, `/about`) and interactive flows (`/book-a-tour`, `/availability`, `/payment`).
  - Authenticated portals: **VenueCustomer Portal** (`/portal/*`), **VenueAdmin Portal** (`/admin/*`), and **Administrator Portal** (`/superadmin/*`).
  - ASP.NET Core Web API endpoints for public storefront actions, webhooks, customer self-service, venue admin management, and platform administration.
- **Android Application (`ZeroCoolVenue.Android`)**:
  - Lightweight `.NET MAUI` (Android-only) wrapper application serving the web application so mobile users/venue operators can access the responsive mobile-first web experience natively on Android.
  - *No Windows desktop / WiX MSI target.*

### Solution Layout (Vertical-Slice Modular Monolith)
- `src/ZeroCoolVenue.Web` — Explicit `Program.Main`, `TenantResolutionMiddleware`, Vertical Slices (`Features/<Feature>/<Action>/`), EF Core 10 + PostgreSQL `AppDbContext`, ASP.NET Core Identity, and pluggable provider implementations (`Infrastructure/Providers/`).
- `src/ZeroCoolVenue.Shared.UI` — Shared Razor Class Library (`.razor`, `.razor.cs`, `.razor.css`) using pure **CSS Grid** & **CSS Flexbox**, mobile-first design, dynamic per-tenant CSS custom properties (`--brand-*`, `--font-*`), and strict `I*Service` injection only.
- `src/ZeroCoolVenue.Android` — Minimal Android shell hosting the web app URL.
- `tests/ZeroCoolVenue.Tests` — `xUnit` + `FluentAssertions` + `NSubstitute` + `bUnit` + integration tests (`WebApplicationFactory<Program>`).

---

## 3. User Roles & Access Control (ASP.NET Core Identity)

`ApplicationUser : IdentityUser<Guid>` adds `TenantId` (`Guid?`, `NULL` for platform `Administrator`, `NOT NULL` for `VenueAdmin` and `VenueCustomer`), `FullName`, `IsActive`, and `CreatedAtUtc`.

| Role | Scope | Capabilities |
| :--- | :--- | :--- |
| **`Administrator`** | Global (cross-tenant, `TenantId = NULL`) | 2+ platform owner logins. Provision, configure, or suspend venue tenants; map domains/subdomains; set `MaxAdminSeats` per tenant; create initial `VenueAdmin` accounts; view platform-wide metrics and perform audited support access. |
| **`VenueAdmin`** | Single Venue Tenant (`TenantId`) | Manage venue profile, branding/CSS theme, logos/media, spaces, packages, tour scheduling rules, deposit/balance policies, Stripe/Calendar/Storage/Messaging provider settings, leads, tours, event reservations, customer requests, and additional `VenueAdmin` logins up to the tenant's seat quota (e.g., 3–5 seats). |
| **`VenueCustomer`** | Single Venue Tenant (`TenantId`) + Own Records (`UserId`) | Registers with a specific venue business (or links from an inquiry/tour/deposit). Signs in to manage their own venue requests/inquiries, tour bookings, event date reservation, selected spaces & package/add-on options, and online payments/receipts. |
| **`Public`** | Resolved Tenant Storefront (Anonymous) | Resolves venue via hostname/domain; browses spaces, packages, gallery, and venue details; checks event date availability; books private tours; submits inquiries; registers as a `VenueCustomer`. |

**Authorization Guardrails**:
- Every tenant-owned entity implements `ITenantEntity { Guid TenantId { get; set; } }` enforced by EF Core Global Query Filters (`e => e.TenantId == _tenantContext.TenantId`).
- Authenticated tenant routes/APIs verify the user's `tenant_id` claim matches the resolved `ITenantContext.TenantId` (unless the user holds `Administrator`).
- `VenueCustomer` endpoints additionally scope reads and writes strictly to records owned by the authenticated `UserId`.

---

## 4. Core Functional Workflows (v1)

### 4.1 Multi-Tenant Resolution, ZeroCool Root Domain & Dynamic White-Label Storefront
- **Single Azure Deployment**: One Azure App Service / Container App and one PostgreSQL database serves the platform root, wildcard customer subdomains, and verified custom domains (using `UseForwardedHeaders` for Azure Front Door / App Service / Cloudflare `X-Forwarded-Host` and `X-Forwarded-Proto`).
- **Platform Root (`zerocoolvenue.com` / `www.zerocoolvenue.com`)**:
  - Resolves in **Platform Root mode** (`ITenantContext.IsPlatformRoot = true`, `TenantId = null`) — never falls back to Oasis Grand Hall or any customer tenant.
  - Serves a **ZeroCoolVenue-branded** platform landing page, SuperAdmin login entry, and `/superadmin/*` portal only. Never exposes a public tenant directory or tenant storefront routes.
- **Wildcard Customer Subdomains (`{slug}.zerocoolvenue.com`)**:
  - Automatically resolves active venues by `Tenant.Slug` under `PlatformBaseDomain` (`zerocoolvenue.com`) with zero per-customer Azure setup.
  - Browser origin isolation ensures cookies, sessions, SignalR circuits, and storage never cross between tenants.
  - Blocks `/superadmin` and `/api/superadmin/*` (`404 Not Found`) on all tenant subdomains and custom domains.
- **Custom Domains & Canonical Redirect (`www.oasisgrandhall.com`)**:
  - Resolves via `TenantDomains` (cached via `IMemoryCache` with immediate invalidation on settings update).
  - Once a tenant has a verified primary custom domain (`IsPrimary = true`, `SslVerified = true`), `GET`/`HEAD` requests to `{slug}.zerocoolvenue.com/*` issue a `301 Moved Permanently` redirect to `https://{primaryCustomDomain}/*`.
  - Extended SuperAdmin domain management (`/superadmin/tenants/{TenantId}`) displays the default subdomain, manages custom domains (`www` + apex), provides DNS `CNAME`/`TXT` instructions, and performs live DNS verification.
- **White-Label Storefront**:
  - Inject per-tenant CSS custom properties (`--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--font-heading`, `--font-body`) in the root layout.
  - Dynamic storefront pages per tenant: Home (`/`), Weddings & Events / Pricing (`/weddings-events`, `/pricing`), Gallery (`/gallery`), Book a Tour (`/book-a-tour`), Availability (`/availability`), Payment (`/payment`), About (`/about`), FAQ (`/faq`), Weddings (`/weddings`), Private Events (`/private-events`), Thank You (`/thank-you`), plus tenant-created custom CMS pages (`/{slug}`), dynamic `/sitemap.xml`, and `EventVenue` JSON-LD metadata.

### 4.6 Multi-Tenant Venue Content Management System (CMS)
- **Workflow (`Draft -> Preview -> Publish`)**: VenueAdmins edit pages safely in `Draft`, preview changes on their tenant domain in authenticated preview mode, and click `Publish` to make updates live.
- **Navigation & Menu Management (`SiteNavigationJson`)**: VenueAdmins configure header navigation buttons/links (label, target page/route/URL, visibility toggle, sort order, layout-safe item cap), header primary CTA button, utility links (`Availability`, `Portal`, `Sign In`), and footer columns/links.
- **Structured Block-Based Pages (`CmsPages`, `ITenantEntity`)**:
  - Supports both **built-in editable pages** (`/about`, `/faq`, `/weddings`, `/private-events`, `/thank-you`) and **tenant-created custom pages** (`/{slug}`) with enable/disable toggles and reserved-slug protection (`/admin`, `/portal`, `/superadmin`, `/login`, `/api`, `/_framework`).
  - Uses typed, responsive, token-driven blocks (`PageHero`, `SplitTextMedia`, `FeatureCards`, `FaqAccordion`, `VideoShowcase`, `GalleryStrip`, `CtaBanner`, and safe structured `RichText`) — never raw arbitrary HTML/JS injection.
  - Oasis Grand Hall's existing pages and navigation are seeded into the CMS store so reference visual parity remains intact.
- **Unified Media & Video Library**:
  - Extends `GalleryMedia` / `IMediaStorageProvider` (`tenants/{slug}/...`) with `UsageScope` (`Gallery` | `CmsAsset` | `Both`) so CMS page media stays separated from the public `/gallery` when desired.
  - Supports **both** direct validated MP4/WebM uploads to Blob Storage/S3/R2 (with optional poster thumbnails) **and** validated YouTube/Vimeo embed URLs.
- **Site-Wide Design & Style Studio (`/admin/design`)**:
  - Expands existing `ThemeJson` style controls into a dedicated studio (colors, Google Font pairings, button shapes, header/footer variants, animations, logo/favicon, and reset-to-defaults) with cross-tenant SuperAdmin support access.

### 4.2 Venue Onboarding & Administration (`Administrator` & `VenueAdmin`)
- `Administrator` creates a new venue tenant (name, slug, domain/subdomain, timezone, admin seat quota) with default theme/scheduling rules and seeds the initial `VenueAdmin` account.
- `VenueAdmin` manages venue branding, media gallery uploads (tenant-prefixed object storage), spaces, packages/add-ons, scheduling rules, payment/provider configs, operational pipeline (leads, tours, reservations), and team logins within seat quota.

### 4.3 Private Venue Tour Scheduling (Per-Tenant Rules)
- Configurable per tenant: IANA timezone, allowed days of week, operating hours, slot duration, and minimum advance notice hours.
- **Oasis Grand Hall Reference Defaults**: `America/Chicago`, Monday–Saturday, hourly start times 11:00 AM–7:00 PM, 60-minute slots, 48-hour minimum advance notice, Sundays closed.
- Atomic server-side slot verification inside a PostgreSQL transaction + unique filtered index on `(TenantId, TourStartUtc) WHERE Status = 'Confirmed'` returning `409 Conflict` on race conditions.
- Syncs confirmed tours to the venue's configured calendar provider and sends Email/SMS confirmation notifications.

### 4.4 Event Date Availability & Customer Self-Service Portal (`VenueCustomer`)
- Visitors check target event dates against `EventReservations` (`DateHeld`, `Contracted`) and synced external calendar events.
  - Available date -> CTAs to Book a Tour, Hold Date (Deposit), or Submit Request / Register.
  - Unavailable date -> displays nearby available dates + fallback CTAs.
- Registered `VenueCustomer` signs in to `/portal` to:
  - View and update their venue request details (event type, preferred date, guest count range, notes).
  - View/reschedule/cancel their tour bookings (within venue notice rules).
  - View their event reservation, select or adjust space & package options (subject to venue lock/contract rules).
  - Initiate deposit or balance payments and view payment history/receipts.

### 4.5 Tenant-Specific Online Payments
- Supports tenant-configurable deposit & balance policies (**Oasis Grand Hall baseline**: $500 non-refundable deposit applied to total balance, final balance due 30 days prior to the event).
- Requires explicit acceptance of non-refundable terms (`AcceptedNonRefundableTerms == true`) before checkout session creation.
- Verified webhook processing idempotently marks `Payment.Status = Succeeded`, transitions `EventReservation.Status = DateHeld` with calculated `BalanceDueDate = EventDate.AddDays(-BalanceDueDaysBeforeEvent)`, and triggers Email/SMS receipts.

---

## 5. Pluggable Provider Architecture

All external integrations are isolated behind vertical-slice-friendly interfaces and provider factories configurable per tenant (or platform default), with deterministic fakes/stubs for local development and automated tests:

| Capability | Abstraction | v1 Supported Providers | Notes |
| :--- | :--- | :--- | :--- |
| **Payments** | `IPaymentProvider` / `IPaymentProviderFactory` | **Stripe** (supports **both** Stripe Connect *and* per-tenant encrypted Stripe API keys) | Per-tenant mode selection (`StripeConnect` vs `StripeApiKeys`); encrypted secret storage via ASP.NET Core Data Protection. |
| **Calendar Sync** | `ICalendarProvider` / `ICalendarProviderFactory` | **Google Calendar** & **Microsoft 365 / Graph API** (+ NoOp/Stub) | Per-tenant calendar selection for busy-slot queries and confirmed tour/event sync. |
| **Media Storage** | `IMediaStorageProvider` / `IMediaStorageProviderFactory` | **Azure Blob Storage**, **AWS S3**, **Cloudflare R2** (+ Local Dev Disk) | Enforces tenant storage prefix (`tenants/{tenantSlug}/...`) for logos, hero assets, and gallery media. |
| **Email & SMS** | `IEmailProvider` & `ISmsProvider` (with provider factories) | **MailDev (SMTP `localhost:1025`, Web UI `localhost:1080`)** for local dev email; **Azure Communication Services (ACS) Email & SMS** for production (+ Console/In-Memory Stub for local SMS & automated tests) | Structured notification templates for account activation, tour confirmations, reservation updates, and payment receipts; `npm` MailDev captures all local dev emails without requiring an Azure subscription. |

---

## 6. Core Data Entities (PostgreSQL + EF Core 10)

All timestamps stored in UTC (`DateTimeOffset`); business rules evaluated in each tenant's IANA timezone via `TimeZoneInfo` + injected `TimeProvider`.

- **Platform-Level**:
  - `Tenants` (`Id`, `Name`, `Slug` unique, `IsActive`, `MaxAdminSeats`, `TimeZoneId`, contact/address fields, `ThemeJson` `jsonb`, `BookingRulesJson` `jsonb`, `PaymentRulesJson` `jsonb`, `ProviderConfigJson` `jsonb` with encrypted secrets)
  - `TenantDomains` (`Id`, `TenantId`, `HostName` unique, `IsPrimary`, `SslVerified`)
- **Tenant-Scoped (`ITenantEntity`)**:
  - `ApplicationUser` (ASP.NET Core Identity, `TenantId?`, `FullName`, `IsActive`, `CreatedAtUtc`)
  - `VenueSpaces` (`Id`, `TenantId`, `Slug`, `Name`, `CapacityMin`, `CapacityMax`, `Description`, `AmenitiesJson`, `SortOrder`, `IsActive`)
  - `EventPackages` (`Id`, `TenantId`, `Slug`, `Name`, `GuestTierLabel`, `IncludedSpacesJson`, `FeaturesJson`, `PriceDisplay`, `PriceCents`, `SortOrder`, `IsActive`)
  - `GalleryMedia` (`Id`, `TenantId`, `Title`, `Category`, `MediaType`, `StorageProvider`, `StorageKey`, `PublicUrl`, `ThumbnailUrl`, `AltText`, `SortOrder`, `IsPublished`)
  - `Leads` / `VenueRequests` (`Id`, `TenantId`, `CustomerUserId?`, `FullName`, `Email`, `Phone`, `EventType`, `PreferredEventDate`, `GuestCountRange`, `Notes`, `Source`, `Status`, `CreatedAtUtc`)
  - `TourBookings` (`Id`, `TenantId`, `LeadId`, `CustomerUserId?`, `TourStartUtc`, `TourEndUtc`, `Status`, `ExternalCalendarEventId?`, `CreatedAtUtc`) — unique filtered index on `(TenantId, TourStartUtc) WHERE Status = 'Confirmed'`
  - `EventReservations` (`Id`, `TenantId`, `LeadId`, `CustomerUserId?`, `EventDate`, `SelectedSpaceIdsJson`, `PackageId?`, `PackageName`, `SelectedOptionsJson`, `Status`, `TotalContractCents`, `DepositPaidCents`, `BalanceDueDate`, `ExternalCalendarEventId?`)
  - `Payments` (`Id`, `TenantId`, `ReservationId?`, `CustomerUserId?`, `LeadId?`, `Provider`, `ExternalCheckoutId` unique, `ExternalPaymentId` unique, `PaymentType`, `AmountCents`, `Currency`, `Status`, `TermsAcceptedAtUtc`, `CreatedAtUtc`)

---

## 7. Non-Functional Requirements

- **Strict Multi-Tenant Isolation**: Global EF Core `TenantId` query filter + tenant claim verification on every authenticated endpoint + `VenueCustomer` ownership checks.
- **Concurrency & Timezone Safety**: UTC storage, IANA timezone slot evaluation, PostgreSQL transactions + unique filtered indexes preventing double-booked tours and duplicate webhook processing.
- **SEO & Migration Parity (Oasis Grand Hall)**: Blazor SSR `<HeadContent>`, canonical URLs, OpenGraph tags, `EventVenue` JSON-LD, `/sitemap.xml`, and route parity for `oasisgrandhall.com`.
- **Code Quality Gates**: `.NET 10`, `<Nullable>enable</Nullable>`, `dotnet build -warnaserror`, explicit `Program.Main` (no top-level statements), parameterized queries/EF LINQ, `CancellationToken` propagation, `xUnit` + `FluentAssertions` + `NSubstitute` + `bUnit`.

---

## 8. Out of Scope for v1 (Post-v1 Roadmap)

The following capabilities are **explicitly deferred past v1** and tracked in the post-v1 roadmap:
1. **SaaS Tenant Subscription Billing**: Automated venue subscription plans, trials, invoicing, and seat-quota enforcement via Stripe Billing.
2. **Automated Custom-Domain DNS & TLS/SSL Provisioning**: Self-service DNS CNAME/TXT verification and automated ACME/Let's Encrypt certificate lifecycle management.
3. **Digital Contracts & E-Signatures**: Generating venue rental agreements and capturing legally binding electronic signatures in the `VenueCustomer` portal.
4. **Automated Recurring Payment Plans**: Scheduled installment billing, saved payment methods, and automated reminder/dunning workflows.
5. **Additional Future Providers**: Non-v1 payment gateways (e.g., Square, PayPal), notification providers (e.g., SendGrid, Resend, Twilio, SMTP), and calendar/CRM integrations.

---

## 9. Approved v1 Vertical-Slice Roadmap

1. **Slice 01** — Walking Skeleton (`.NET 10` solution, Blazor SSR/Interactive shell, `ITenantThemeService`, `/api/health`, smoke/bUnit tests)
2. **Slice 02** — PostgreSQL Persistence, Multi-Tenant Resolution & Oasis Grand Hall Seed
3. **Slice 03** — ASP.NET Core Identity, Roles (`Administrator`, `VenueAdmin`, `VenueCustomer`) & Cross-Tenant Guards
4. **Slice 04** — Platform Administrator Portal & Tenant Provisioning
5. **Slice 05** — Venue Admin Branding, Settings & Team Quota Management
6. **Slice 06** — Pluggable Media Storage (Azure Blob, AWS S3, Cloudflare R2, Local Dev) & Gallery Management
7. **Slice 07** — Spaces, Packages & Public SSR/SEO Storefront (Oasis Grand Hall Parity)
8. **Slice 08** — Pluggable Email & SMS Notifications (**MailDev npm SMTP** for local dev email + **ACS Email & SMS** + local SMS stub)
9. **Slice 09** — Private Tour Slot Engine & Atomic Booking (`409 Conflict` race protection)
10. **Slice 10** — Pluggable Calendar Sync Providers (Google Calendar & Microsoft 365 / Graph + Stub)
11. **Slice 11** — Event Date Availability Checker, Inquiries & Venue Admin Pipeline
12. **Slice 12** — Pluggable Stripe Payments (Stripe Connect & Per-Tenant Encrypted API Keys) & Webhooks
13. **Slice 13** — VenueCustomer Self-Service Portal (`/portal`)
14. **Slice 14** — Android Companion Web-Wrapper App (`ZeroCoolVenue.Android`)

---

## 10. Approved Phase 2 Roadmap (`content-management-system` branch — Slices 57–66)

### Phase A: Azure Subdomains, ZeroCool Root Domain & SuperAdmin Custom Domains
- **Slice 57** (`Logic`, `Risk: High`) — Platform-root vs. `{slug}.zerocoolvenue.com` wildcard resolution, `UseForwardedHeaders`, `/superadmin` root-only lockdown, canonical `301` redirect to verified primary custom domain, and ZeroCool platform theme fallback.
- **Slice 58** (`UI`, `Risk: Low`) — ZeroCoolVenue-branded platform root layout, landing page (`/`), and SuperAdmin login entry (zero tenant branding).
- **Slice 59** (`Logic`, `Risk: High`) — SuperAdmin custom-domain DNS verification (`CNAME`/`TXT`), verification tokens, apex/www canonical options, and Azure/Cloudflare deployment runbook updates.
- **Slice 60** (`UI`, `Risk: Low`) — Extended `/superadmin/tenants/{TenantId}` Domains panel (subdomain display, DNS setup instructions, live "Verify DNS" action, canonical redirect toggle, status badges).

### Phase B: Multi-Tenant Venue CMS (`Draft -> Preview -> Publish`)
- **Slice 61** (`Logic`, `Risk: High`) — `CmsPages` entity + `SiteNavigationJson`, Oasis Grand Hall seed migration, reserved-slug guards, `ICmsService` + APIs (draft save, preview, publish), and dynamic `/sitemap.xml`.
- **Slice 62** (`UI`, `Risk: Low`) — Dynamic `SiteHeader`/`SiteFooter` wired to tenant navigation config + VenueAdmin Menu Editor (`/admin/navigation`).
- **Slice 63** (`Logic`, `Risk: Low`) — Unified Media & Video Library (`UsageScope` separation, validated direct MP4/WebM uploads + poster thumbnails, and validated YouTube/Vimeo embed support).
- **Slice 64** (`UI`, `Risk: Low`) — Reusable CMS block components + dynamic `/{Slug}` renderer + migrate built-in pages (`/about`, `/faq`, `/weddings`, `/private-events`, `/thank-you`) with Oasis visual parity preserved.
- **Slice 65** (`UI`, `Risk: Low`) — VenueAdmin Page & Block Builder (`/admin/pages`, `/admin/pages/{Id}` with Draft/Preview/Publish) + reusable Image/Video Media Picker modal.
- **Slice 66** (`UI`, `Risk: Low`) — Dedicated Site-Wide Style Studio (`/admin/design`) + SuperAdmin cross-tenant CMS management access.

---

## 11. Approved Phase 4 Roadmap — Multiple Venue Locations Under One Owner (Slices 83–88)

### Inspect-First Architectural Decisions (Approved)
1. **Ownership & Per-Venue Roles (Option 1A)**: Additive `user_venue_memberships` join table (`UserId`, `TenantId`, `Role`: `Owner | Manager | ReadOnly`, `IsPrimaryOwner`, `IsActive`) with idempotent backfill from existing `VenueAdmin` users (`users.tenant_id` -> `Owner`). All venue admin/staff authorization evaluates against `user_venue_memberships` for the active `ITenantContext.TenantId`; `ApplicationUser.TenantId` remains for `VenueCustomer` and backwards compatibility.
2. **Admin Venue Context & Single-Login Switching (Option 2A)**: URL-scoped admin context on the current origin (`/admin/v/{slug}/...` + `X-Venue-Slug` / `?venue=` for `/api/admin/*`) while keeping `/admin/*` unchanged for single-venue owners. Supports single login across separate custom domains (`www.venue-a.com` and `www.venue-b.com`), bookmarked admin links, explicit `403` / Access Denied (never silent redirect) for unauthorized venues, and 100% Host-driven public sites.
3. **Marketplace Shared Vendor Relationships (Option 3A)**: Curated vendor marketplace (Slices 75–82) is already built. Keep `VenueVendor` and `VendorOffering` per-venue; add a sibling-venue pre-fill shortcut when approving at Location B reusing the vendor's existing `VendorAccount` (no re-registration), expose vendor documents across their linked venues, and keep approval and document verification explicitly per-venue.

### Policy Defaults (Configurable Seams — Not Hardcoded Product Decisions)
1. **Billing Model (`SaasBillingOptions`)**: Default **per-venue SaaS subscription** — each venue has its own `VenueSubscription` record behind a pricing configuration seam keyed by plan code / venue count (enabling future multi-location bundles/discounts without schema or checkout rework). One venue's lapsed subscription suspends only that venue, never sibling venues.
2. **Owner Public Landing Page**: Default **OFF** (`MultiVenueOptions.EnableOwnerPublicLanding = false`). No public cross-links or owner directory between locations.
3. **Who Can Add a Venue**: Default **platform-admin-assisted** (`MultiVenueOptions.AllowSelfServeVenueCreation = false`). Platform Admin creates/links an additional venue to an existing owner from `/superadmin`; data model and switcher do not assume admin-assisted creation so self-serve can be enabled later without rework.

### Vertical-Slice Roadmap (Slices 83–88)
- **Slice 83** (`Logic`, `Risk: High`) — Membership Data Model (`user_venue_memberships`), Idempotent Backfill Migration & Per-Venue Role Resolution (`IVenueMembershipService`, `VenueRoleAuthorizationHandler`, `SameTenantGuard`, `AuthService`). No UI change; single-venue behavior identical.
- **Slice 84** (`UI`, `Risk: High`) — Admin Venue Context Routing (`/admin/v/{slug}/...`), Multi-Venue Switcher Chrome, Persistent Current-Venue Indicator & Explicit Denial on Unauthorized Venues.
- **Slice 85** (`Logic`, `Risk: High`) — Full Authorization Audit Across Admin Pages/Endpoints/Jobs, Per-Venue Staff Roles (`Owner` / `Manager` / `ReadOnly`) Enforcement & Cross-Venue Security Tests (Owner, Staff, Vendor).
- **Slice 86** (`UI`, `Risk: High`) — Platform-Admin Add/Link Venue Flow (Fresh Defaults, Public Routing Identity, Last-Venue Protection) & Per-Venue SaaS Subscription Billing Seam (`SaasBillingOptions`, `VenueSubscription`, `ISaasBillingService`).
- **Slice 87** (`UI`, `Risk: High`) — Shared Vendor Relationships Across an Owner's Locations (Sibling Approval Pre-Fill Shortcut, `VendorAccount` Reuse, Cross-Venue Vendor Document Visibility with Per-Venue Verification).
- **Slice 88** (`UI`, `Risk: Low`) — Read-Only Owner Rollup Reporting Across Locations (Shared Bookings/Revenue Definition, Selectable Date Range, Staff Venue Scoping, Explicit Click-Through Context Switch).

---

## 12. Phase 5 Requirements & Vertical-Slice Roadmap — Admin UX, Site Draft/Versioning, Public Package Modeler, Open Vendor Marketplace, Venue Self-Registration & Web MFA (Slices 93–105)

### Approved Phase 5 Design Decisions (Stage 1)
1. **Vendor Registration & Venue-Managed Coexistence**: Vendor self-registration into the Platform Vendor Marketplace is **free** (no paid vendor subscription plan at this time). Venues can also continue creating/maintaining **venue-managed vendors** who do not need to register or log in.
2. **Domain Hosting & Routing**: Public **Venue Self-Registration** (`/register-venue`), Public **Vendor Self-Registration** (`/register-vendor`), and the cross-venue **Vendor Business Dashboard** (`/vendor/*`) live on the **ZeroCoolVenue Platform Root** (`zerocoolvenue.com`), with clear sign-in/onboarding links from venue storefronts.
3. **Venue Self-Registration Activation**: Newly self-registered venues activate **immediately** on `{slug}.zerocoolvenue.com` with an active/trial `VenueSubscription` (via `ISaasBillingService`), starting in **Draft** mode until the owner explicitly publishes their site.
4. **Web MFA & SMS Opt-Out Policy**: MFA (**Authenticator App TOTP**, **Email OTP**, and **SMS OTP**) is **optional (opt-in)** for all web roles (`Administrator`, `VenueAdmin`, `VenueCustomer`, `Vendor`). All users can set up any combination of methods and can **opt out of SMS** — opting out disables both **SMS MFA** and **transactional SMS notifications** (`INotificationService`).
5. **Non-Destructive Site Draft, Preview & 10-Version History**: Venue admins edit styles, fonts, homepage, settings, and media selections in **Draft**, preview the full draft site live while authenticated, publish when ready, and keep the **last 10 published snapshots**. Rolling back restores styles, fonts, settings, homepage, navigation, and media selections/visibility non-destructively (uploaded storage blobs are never deleted on rollback).
6. **Model Routing**: Continue the hybrid pipeline — local Ollama for Stage 3 Tests, Logic Implementation, Stage 5 Fixes, and Stage 6 Pass-1 Reviews, with Gemini in chat for Stage 1/2 specs, UI Stage 4 Green, and Stage 6 Pass-2 Audits (logged to `.ai/ledger.csv`).

### Phase 5 Vertical-Slice Roadmap (`slice-93` – `slice-105`)
- **Slice 93** (`UI`, `Risk: Low`) — Platform Admin Languages Scroll-to-UI-Strings & Clickable SuperAdmin Metric Cards (Drill-Down Tables & Record Detail Views for Total/Active/Suspended Tenants, Venue Admins, and Venue Customers).
- **Slice 94** (`UI`, `Risk: Low`) — Venue Admin UX Polish: Color Pickers & Swatches, IANA Timezone & Font Dropdowns (`/admin`, `/admin/homepage`, `/admin/design`), and Thumbnail + Hover-Zoom Media Library Picker (`HomePageImageField`).
- **Slice 95** (`UI`, `Risk: Low`) — CMS Preset Pages Picker (`/admin/pages`) & Oasis Grand Hall Seeded Example Vendors (Caterers, Elotes Bar, Bartenders & Event Security, Boba Tea Bar, DJ & Floral).
- **Slice 96** (`Logic`, `Risk: High`) — Site-Wide Draft, Authenticated Live Preview, Publish & Rolling 10-Version Snapshot History Backend (`ISitePublishingService`, `site_version_snapshots`, non-destructive media state restoration).
- **Slice 97** (`UI`, `Risk: Low`) — Venue Admin Draft/Preview/Publish Toolbar, Authenticated Preview Banner & 10-Version History Restore UI (`/admin/versions`).
- **Slice 98** (`UI`, `Risk: High`) — Public Tour Guided Self-Registration (`/book-a-tour`), Payment Login Gate Hardening (`/payment`), and Anonymous Event Package Modeler with Register-to-Save (`/weddings-events`, `/package-builder`, `/portal`).
- **Slice 99** (`UI`, `Risk: High`) — Public Venue Self-Registration on Platform Root (`/register-venue`: instant `{slug}.zerocoolvenue.com` provisioning, primary `Owner` membership, trial `VenueSubscription`, initial Draft state).
- **Slice 100** (`Logic`, `Risk: High`) — Open Platform Vendor Marketplace Model, Free Vendor Self-Registration, Vendor Portfolio Media Uploads & Marketplace-Persistent Vendor Auth (vendors remain listed and able to log in even if unapproved/removed by a venue).
- **Slice 101** (`Logic`, `Risk: High`) — Two-Way Venue <-> Vendor Connection Workflow (`VendorToVenue` applications & `VenueToVendor` marketplace invites) with Secure Single-Use Email Approval/Acceptance Links.
- **Slice 102** (`Logic`, `Risk: High`) — Vendor Availability Calendar Engine (Weekly Schedule, Blackout/Override Dates, Cross-Venue Booked-Leg Sync) & Package Modeler / Checkout Date Availability Integration.
- **Slice 103** (`UI`, `Risk: Low`) — Public Vendor Self-Registration (`/register-vendor`), Comprehensive Vendor Business Dashboard (`/vendor/*`: Overview, Profile & Media, Availability Calendar, Venues & Connections), Venue Admin Marketplace Browser (`/admin/vendors/marketplace`), and Email Approval/Acceptance Pages.
- **Slice 104** (`Logic`, `Risk: High`) — Web Multi-Factor Authentication Core: Authenticator App (TOTP + QR + Recovery Codes), Email OTP, SMS OTP, Global SMS Opt-Out Enforcement (`AuthService` & `INotificationService`), and Two-Step Login Challenge API.
- **Slice 105** (`UI`, `Risk: High`) — Account Security MFA Management UI (`/account/security`), Two-Step Web Login MFA Challenge UI (`Login.razor`), and End-to-End Cross-Role Security Verification.



