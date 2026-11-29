# ZeroCoolVenue — Business Requirements & Architecture Brief (Stage 1)

- **Status**: `Approved`
- **Project**: `ZeroCoolVenue` — Multi-Tenant Event Venue SaaS Platform
- **Reference / Seed Tenant**: **Oasis Grand Hall** (`oasisgrandhall.com` — 6009 Northwest Expy, Oklahoma City, OK 73132)
- **Target Stack**: .NET 10 (LTS), C#, Blazor Web App (SSR + Interactive), ASP.NET Core Web API, ASP.NET Core Identity, EF Core 10 + PostgreSQL (`Npgsql`), Android wrapper app serving the web application

---

## 1. Core Business Objectives

1. **Multi-Tenant Venue SaaS Platform**: Enable multiple independent event venue companies (Tenants) to register/be onboarded, operate on their own custom domain or platform subdomain, and run their venue website and operations from a single platform.
2. **Strict Tenant Isolation & White-Label Branding**: Isolate all data, users, storage prefixes, and payment/calendar configurations per `TenantId`, while letting each venue customize brand colors, fonts, logos, favicon, hero media, spaces, packages, gallery media, policies, and scheduling rules without code changes.
3. **Self-Service Customer & Venue Workflows**:
   - Give prospective clients (`Public`) a fast, SEO-friendly storefront to browse spaces/packages, check date availability, and book private tours.
   - Give registered event hosts (`VenueCustomer`) a self-service portal scoped to their venue to manage their venue requests, tour bookings, event reservations, package options, and deposit/balance payments.
   - Give venue operators (`VenueAdmin`) an intuitive portal to manage storefront branding, catalog, media, leads, tours, reservations, team seats, and provider integrations.
   - Give platform owners (`Administrator`) cross-tenant oversight to onboard, configure, suspend, and support all venue instances.
4. **Oasis Grand Hall Reference Implementation & Migration Parity**: Seed Oasis Grand Hall as a full reference venue tenant for testing and migration off Astro/Cloudflare Pages, preserving URL structure, SEO metadata, `EventVenue` JSON-LD, tour rules, and deposit policies.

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

### 4.1 Multi-Tenant Resolution & Dynamic White-Label Storefront
- Resolve active tenant from `HttpContext.Request.Host` (custom domain like `oasisgrandhall.com` or platform subdomain like `oasis.zerocoolvenue.com`), cached via `IMemoryCache` / distributed cache with immediate invalidation on settings update.
- Inject per-tenant CSS custom properties (`--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--font-heading`, `--font-body`) in the root layout.
- Dynamic storefront pages per tenant: Home (`/`), Weddings & Events / Pricing (`/weddings-events`), Gallery (`/gallery`), Book a Tour (`/book-a-tour`), Availability (`/availability`), Payment (`/payment`), About (`/about`), plus dynamic `/sitemap.xml` and `EventVenue` JSON-LD metadata.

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

