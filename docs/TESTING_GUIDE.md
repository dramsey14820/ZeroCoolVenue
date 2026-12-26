# ZeroCoolVenue — Local Testing Guide (Logins, Hosts & Paths)

Reference guide for manually testing **ZeroCoolVenue** locally, including the Phase A & B features (Slices 57–66): **Platform Root isolation, wildcard subdomains, custom-domain DNS verification, dynamic navigation, unified media/video library, CMS page & block builder, Site-Wide Design Studio, and SuperAdmin cross-tenant CMS management**.

---

## 1. Quick Start

```powershell
# 1. Start PostgreSQL and MailDev
docker compose up -d --wait

# 2. Launch the web app (http://localhost:5000)
dotnet run --project src/ZeroCoolVenue.Web --launch-profile http
```

- **App (Default Oasis Tenant)**: [http://localhost:5000](http://localhost:5000)
- **App (Platform Root)**: [http://zerocoolvenue.localtest.me:5000](http://zerocoolvenue.localtest.me:5000)
- **MailDev Web Inbox**: [http://localhost:1080](http://localhost:1080)

> **Note:** Both `http` and `https` launch profiles set `Bootstrap__AutoMigrateOnStartup=true`, which automatically applies migrations/schema updates and seeds Oasis Grand Hall plus the 3 local dev accounts below.

---

## 2. Seeded Local Logins (Development)

Configured in `src/ZeroCoolVenue.Web/appsettings.Development.json` and seeded by `DatabaseInitializer`:

| Role | Email | Password | Where You Can Sign In | Primary Dashboard |
| :--- | :--- | :--- | :--- | :--- |
| **Platform Administrator** (`Administrator`) | `superadmin@zerocoolvenue.local` | `DevPassword123` | `http://zerocoolvenue.localtest.me:5000/login` **or** `http://localhost:5000/login` | `/superadmin` |
| **Venue Admin — Oasis Grand Hall** (`VenueAdmin`) | `admin@oasisgrandhall.com` | `DevPassword123` | `http://localhost:5000/login` (or any host mapped to `oasis-grand-hall`) | `/admin` |
| **Customer — Oasis Grand Hall** (`VenueCustomer`) | `customer@oasisgrandhall.com` | `DevPassword123` | `http://localhost:5000/login` (or any host mapped to `oasis-grand-hall`) | `/portal` |

### Auth & Tenant Isolation Rules
- **Tenant-scoped users (`VenueAdmin`, `VenueCustomer`)** can only sign in on a host that resolves to their own tenant. Attempting to sign in with `admin@oasisgrandhall.com` or `customer@oasisgrandhall.com` on `zerocoolvenue.localtest.me:5000/login` (or another venue's domain) is rejected with `Invalid email or password.`
- **Platform Administrators (`Administrator`)** have `TenantId = null` and can sign in on the Platform Root (`zerocoolvenue.localtest.me:5000/login`) as well as `localhost:5000/login`. They also satisfy `RequireVenueAdmin` on tenant hosts.
- **Self-registration** (`/register`) creates a new `VenueCustomer` scoped to the current tenant (not available on the Platform Root).

---

## 3. Hostnames & Multi-Tenant Routing

`*.localtest.me` resolves automatically to `127.0.0.1` without editing your `hosts` file.

| Host / URL | Resolved Mode | Behavior |
| :--- | :--- | :--- |
| `http://zerocoolvenue.localtest.me:5000` (or `www.zerocoolvenue.localtest.me:5000`) | **Platform Root** | Renders the ZeroCoolVenue platform landing page (`/`), `/login`, `/access-denied`, and `/superadmin/*`. Venue storefront/admin/portal routes return **404**. |
| `http://localhost:5000` (or `127.0.0.1:5000`) | **Oasis Grand Hall** (fallback tenant) | Resolves `FallbackSlug` (`oasis-grand-hall`). Also permits `/superadmin/*` locally for convenience. |
| `http://<custom>.localtest.me:5000` | **Mapped Tenant** | Resolves any tenant that has `<custom>.localtest.me` added under SuperAdmin → Domains. `/superadmin/*` returns **404** on non-localhost tenant hosts. |
| `http://<slug>.zerocoolvenue.localtest.me:5000` | **Wildcard Subdomain** *(optional local override)* | Works if you launch with `$env:Tenancy__PlatformBaseDomain="zerocoolvenue.localtest.me"` before `dotnet run` (by default `PlatformBaseDomain` is `zerocoolvenue.com`). |

---

## 4. Application Paths

Items marked **[NEW]** were added or substantially expanded in Phase A & B (Slices 57–66).

### A. Platform Root & SuperAdmin (`Administrator`)

Best tested on `http://zerocoolvenue.localtest.me:5000` (also accessible on `http://localhost:5000`):

| Path | Role Required | Description |
| :--- | :--- | :--- |
| `/` *(on Platform Root)* | Public | **[NEW]** Platform root landing page & shell (Slice 58) |
| `/login` | Public | Sign-in form |
| `/access-denied` | Any | Authorization failure page |
| `/superadmin` | `Administrator` | Platform overview metrics, tenant list, and provision-new-tenant form |
| `/superadmin/tenants/{TenantId}` | `Administrator` | **[NEW]** Tenant detail hub: status toggle, settings, **Mapped Domains & DNS Verification**, Homepage & Style Studio, and embedded **Cross-Tenant CMS Studio** (Slices 60, 66) |
| `/superadmin/tenants/{TenantId}/homepage` | `Administrator` | Dedicated cross-tenant Homepage, Style Studio & Media panel |
| `/superadmin/tenants/{TenantId}/cms` | `Administrator` | **[NEW]** Dedicated cross-tenant CMS panel with tabs for **CMS Pages**, **Navigation**, and **Design & Style** (Slice 66) |

### B. Venue Admin (`VenueAdmin` or `Administrator`)

Access on `http://localhost:5000` (or a mapped tenant host):

| Path | Description |
| :--- | :--- |
| `/admin` | Venue profile, branding basics, booking/payment rules, and team seat management |
| `/admin/homepage` | Homepage band editor (hero, venue film, about, experiences, gallery preview, tour banner) |
| `/admin/design` | **[NEW]** Site-Wide Design & Style Studio — brand palette, section colors, Google Font pairings, button shapes, header/footer layout variants, motion preferences, logos & live preview (Slice 66) |
| `/admin/navigation` | **[NEW]** Header links (up to 7), primary CTA, utility links (up to 6), and footer columns (up to 4) with Draft/Publish workflow (Slice 62) |
| `/admin/pages` | **[NEW]** CMS Pages manager — list built-in and custom pages, create new custom pages, toggle enabled/sitemap, publish/unpublish, delete custom pages (Slice 65) |
| `/admin/pages/{Id}` | **[NEW]** CMS Page & Block Builder — reorder/edit reusable content blocks with the unified Media Picker modal, save draft, and publish (Slice 65) |
| `/admin/catalog` | Venue spaces and event packages |
| `/admin/gallery` | **[NEW]** Unified Media & Video Library — upload images/videos (up to 50 MB), set usage scope (`Gallery`, `CmsAsset`, `Both`), add video posters, and register YouTube/Vimeo embeds (Slice 63) |
| `/admin/tours` | Scheduled private tours and cancellation controls |
| `/admin/pipeline` | Leads, inquiries, and reservations pipeline |
| `/admin/payments` | Stripe / Stub payment configuration and payment history |
| `/admin/calendar` | Google Calendar / Microsoft 365 / Stub calendar sync configuration |
| `/admin/notifications` | Email (MailDev / ACS) & SMS configuration, test send, and delivery logs |

### C. Public Venue Storefront & CMS Pages

Access on `http://localhost:5000` (or a mapped tenant host):

| Path | Description |
| :--- | :--- |
| `/` | Venue luxury homepage (6 configurable bands) |
| `/weddings-events` *(alias: `/pricing`)* | Spaces, suites, and Platinum/Gold/Silver/Bronze packages |
| `/gallery` | Public gallery (shows only published items with `UsageScope` = `Gallery` or `Both`; excludes `CmsAsset`-only items) |
| `/book-a-tour` | Live private tour slot picker and booking form (sends email to MailDev) |
| `/availability` | Event availability calendar and inquiry submission |
| `/payment` *(alias: `/pay-retainer`)* | Non-refundable deposit policy acceptance and Stub/Stripe checkout |
| `/about` | **[NEW]** CMS-backed built-in page (Slice 64) |
| `/faq` | **[NEW]** CMS-backed built-in page (Slice 64) |
| `/weddings` | **[NEW]** CMS-backed built-in page (Slice 64) |
| `/private-events` | **[NEW]** CMS-backed built-in page (Slice 64) |
| `/thank-you` | **[NEW]** CMS-backed built-in page (Slice 64) |
| `/{Slug}` | **[NEW]** Dynamic CMS page renderer for any published custom slug created in `/admin/pages` (Slice 64) |
| `/sitemap.xml` | **[NEW]** Dynamic XML sitemap reflecting enabled & published CMS pages marked `IncludeInSitemap` (Slice 61) |

### D. Customer Portal & Auth

| Path | Role Required | Description |
| :--- | :--- | :--- |
| `/login` | Public | Tenant-scoped sign-in |
| `/register` | Public | Self-service `VenueCustomer` registration for current tenant |
| `/portal` | `VenueCustomer` | Customer dashboard (inquiries, tour cancellations, reservation options, deposit payments) |

### E. Useful API & Health Endpoints

- `GET /api/health` — Health check (bypasses tenant resolution)
- `GET /api/auth/me` — Current authenticated user, roles, and tenant ID
- `GET /api/storefront/cms/navigation` — Published tenant navigation JSON
- `GET /api/storefront/cms/pages/{slug}` — Published CMS page blocks JSON
- `GET /api/gallery` — Published public gallery items

---

## 5. Smoke Test Checklist for New Functionality (Slices 57–66)

1. **Platform Root Isolation (Slices 57–58)**
   - Visit `http://zerocoolvenue.localtest.me:5000/` → confirm the ZeroCoolVenue platform landing page loads (not Oasis Grand Hall).
   - Visit `http://zerocoolvenue.localtest.me:5000/weddings-events` and `/admin` → confirm both return `404`.
   - Visit `http://zerocoolvenue.localtest.me:5000/login` → confirm `admin@oasisgrandhall.com` is rejected, and `superadmin@zerocoolvenue.local` succeeds.
2. **Custom Domains & DNS Verification (Slices 59–60)**
   - As SuperAdmin, open `/superadmin`, click **Manage Tenant** on Oasis Grand Hall (or provision a new tenant like `grandview-manor`).
   - In **Mapped Domains & DNS Verification**, add a domain (e.g., `oasis.localtest.me` or `grandview.localtest.me`), inspect the generated CNAME/TXT verification instructions, and click **Verify DNS**.
   - Visit `http://<mapped-domain>:5000` → confirm the tenant loads and `/superadmin` returns `404` on that non-localhost host.
3. **Dynamic Header/Footer Navigation (Slices 61–62)**
   - Sign in as `admin@oasisgrandhall.com` at `http://localhost:5000/login` and open `/admin/navigation`.
   - Add or reorder a header link / footer column, save as **Draft**, verify the public storefront hasn't changed yet, then click **Publish** and confirm `SiteHeader` / `SiteFooter` update immediately.
4. **Unified Media & Video Library (Slice 63)**
   - Open `/admin/gallery`.
   - Upload an image with `UsageScope = CmsAsset` → verify it does **not** appear on `/gallery` or homepage featured gallery, but **is** selectable inside the CMS page block media picker.
   - Add a YouTube or Vimeo embed URL (or upload a video + poster image) and confirm it appears in the media library.
5. **CMS Page & Block Builder + Dynamic Slug + Sitemap (Slices 64–65)**
   - Open `/admin/pages` → edit a built-in page like `about` or click **Create Page** (e.g., slug `vendors`).
   - In `/admin/pages/{Id}`, add content blocks, pick an image/video via the **Media Picker modal**, save draft, and click **Publish**.
   - Visit `http://localhost:5000/vendors` (or `/about`) to see the published blocks, and check `http://localhost:5000/sitemap.xml` to confirm the slug appears.
6. **Site-Wide Design Studio & SuperAdmin Cross-Tenant CMS (Slice 66)**
   - Open `/admin/design`, change a color token / font pairing / header or footer variant, preview live, save, and verify changes apply across `/` and CMS pages.
   - Sign in as `superadmin@zerocoolvenue.local` on `http://zerocoolvenue.localtest.me:5000/login`, open `/superadmin/tenants/{TenantId}` (or `/superadmin/tenants/{TenantId}/cms`), and switch between the **CMS Pages**, **Navigation**, and **Design & Style** tabs to manage a tenant directly from the platform root.
