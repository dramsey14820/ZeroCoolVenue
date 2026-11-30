# ZeroCoolVenue — Local Development Setup Guide

This guide walks you step-by-step through running **ZeroCoolVenue** locally, including PostgreSQL, MailDev (local email inbox), the Blazor Web App (`ZeroCoolVenue.Web`), and the Android companion app (`ZeroCoolVenue.Android`).

---

## 1. Prerequisites

| Tool | Version / Requirement | Verify Command |
| :--- | :--- | :--- |
| **.NET SDK** | `.NET 10` (LTS) | `dotnet --version` |
| **PostgreSQL** *(via Docker or local install)* | PostgreSQL 16+ | `docker --version` or `psql --version` |
| **MailDev** *(via Docker or Node.js)* | Included in `docker-compose.yml` or `npx maildev` | `node --version` *(optional if using Docker)* |
| **Android Workload** *(only for Android app)* | `.NET MAUI Android` (`maui-android`) + Android Emulator | `dotnet workload list` |

---

## 2. Start Local Infrastructure (PostgreSQL + MailDev)

### Option A — Docker Compose (Recommended)
From the repository root (`ZeroCoolVenue`), start PostgreSQL 16 and MailDev in one command:

```powershell
docker compose up -d
```

Verify both containers are healthy:

```powershell
docker compose ps
```

- **PostgreSQL**: `localhost:5432` (`Database=zerocoolvenue`, `Username=postgres`, `Password=postgres`)
- **MailDev SMTP**: `localhost:1025`
- **MailDev Web Inbox**: [http://localhost:1080](http://localhost:1080)

### Option B — Native PostgreSQL + `npx maildev` (No Docker)
1. Install PostgreSQL 16+ locally and create a database named `zerocoolvenue`:
   ```sql
   CREATE DATABASE zerocoolvenue;
   ```
2. Update `ConnectionStrings:DefaultConnection` in `src/ZeroCoolVenue.Web/appsettings.Development.json` (or via `dotnet user-secrets`) if your local PostgreSQL username/password differs from `postgres` / `postgres`.
3. In a separate terminal, start MailDev:
   ```powershell
   npx maildev
   ```
   - SMTP listens on `localhost:1025`
   - Web inbox opens at [http://localhost:1080](http://localhost:1080)

---

## 3. Build & Verify Automated Tests

From the repository root:

```powershell
dotnet build -warnaserror
dotnet test tests/ZeroCoolVenue.Tests/ZeroCoolVenue.Tests.csproj --no-build
```

You should see **0 warnings, 0 errors**, and all tests passing.

---

## 4. Run the Web Application Locally

Start `ZeroCoolVenue.Web` (uses `src/ZeroCoolVenue.Web/Properties/launchSettings.json` and `appsettings.Development.json`):

```powershell
dotnet run --project src/ZeroCoolVenue.Web --launch-profile http
```

*(Or use `--launch-profile https` to listen on `https://localhost:5001` and `http://localhost:5000`.)*

### What Happens Automatically on First Startup (`Development` Environment)
Because `Bootstrap:AutoMigrateOnStartup`, `SeedOasisReferenceTenant`, and `SeedDemoUsers` are enabled in `appsettings.Development.json`, the app automatically:
1. Creates the PostgreSQL schema (or applies any pending EF Core migrations).
2. Seeds the reference venue tenant **Oasis Grand Hall** (`oasis-grand-hall`) with 3 spaces, 3 packages, tour rules (`America/Chicago`, Mon–Sat, 11:00 AM–7:00 PM, 60-minute slots, 48-hour notice), and `$500` non-refundable deposit policy.
3. Seeds the Identity roles (`Administrator`, `VenueAdmin`, `VenueCustomer`) and 3 local development accounts.

---

## 5. Local Development Accounts & URLs

Open **[http://localhost:5000](http://localhost:5000)** in your browser. On `localhost`, `TenantResolutionMiddleware` automatically falls back to **Oasis Grand Hall**.

### Seeded Local Dev Accounts (Development Only)

| Role | Email | Password | Portal URL |
| :--- | :--- | :--- | :--- |
| **Platform Administrator** | `superadmin@zerocoolvenue.local` | `DevPassword123` | [http://localhost:5000/superadmin](http://localhost:5000/superadmin) |
| **VenueAdmin (Oasis Grand Hall)** | `admin@oasisgrandhall.com` | `DevPassword123` | [http://localhost:5000/admin](http://localhost:5000/admin) |
| **VenueCustomer (Oasis Grand Hall)** | `customer@oasisgrandhall.com` | `DevPassword123` | [http://localhost:5000/portal](http://localhost:5000/portal) |

### Key Pages to Explore
- **Public Storefront**: `/`, `/weddings-events`, `/gallery`, `/about`, `/availability`, `/book-a-tour`, `/payment`, `/sitemap.xml`
- **Authentication**: `/login`, `/register`
- **Customer Portal (`VenueCustomer`)**: `/portal`
- **Venue Admin (`VenueAdmin`)**: `/admin`, `/admin/catalog`, `/admin/gallery`, `/admin/tours`, `/admin/pipeline`, `/admin/payments`, `/admin/calendar`, `/admin/notifications`
- **Platform Admin (`Administrator`)**: `/superadmin`

---

## 6. Testing Local Integrations

### A. Local Email (MailDev) & SMS (Stub)
1. Sign in as `admin@oasisgrandhall.com` and visit [http://localhost:5000/admin/notifications](http://localhost:5000/admin/notifications).
2. Send a test email (or book a private tour at `/book-a-tour`).
3. Open **[http://localhost:1080](http://localhost:1080)** to inspect the rendered HTML and plain-text email captured by MailDev.
4. Local SMS messages are handled by `StubSmsProvider` and logged to both the console and the **Recent Delivery Logs** table.

### B. Testing Multi-Tenant Hostnames Locally
To test multiple venues on separate hostnames locally:
1. Sign in at `/superadmin` and provision a second venue tenant (e.g., slug `grandview-manor`, domain `grandview.localtest.me`).
2. `*.localtest.me` resolves to `127.0.0.1` automatically without editing your `hosts` file!
3. Visit `http://grandview.localtest.me:5000` to see the second tenant's white-label storefront and isolated data.

### C. Testing Payments & Webhooks Locally
By default in `Development`, `Payments:DefaultProvider` is `Stub` with signing secret `whsec_stub_zerocoolvenue_local`:
1. Visit [http://localhost:5000/payment](http://localhost:5000/payment), accept the non-refundable terms, and create a deposit checkout session.
2. To test real Stripe Checkout & webhooks locally:
   - Configure Stripe test keys at `/admin/payments` (or set `Payments:PlatformStripeSecretKey` via `dotnet user-secrets`).
   - Run the Stripe CLI:
     ```powershell
     stripe listen --forward-to http://localhost:5000/api/payments/webhooks/stripe
     ```

---

## 7. Running the Android Companion App (`ZeroCoolVenue.Android`)

1. Start an Android Emulator (API 24+) via Android Studio or Visual Studio.
2. Ensure `ZeroCoolVenue.Web` is running on `http://localhost:5000` (reachable from the Android Emulator at `http://10.0.2.2:5000`).
3. Build and deploy the Android app:
   ```powershell
   dotnet build src/ZeroCoolVenue.Android/ZeroCoolVenue.Android.csproj -t:Run -f net10.0-android
   ```
   > **Note**: In `AndroidManifest.xml`, `android:usesCleartextTraffic="false"` is enforced by default for security. When pointing the emulator at local HTTP (`http://10.0.2.2:5000`), either run `ZeroCoolVenue.Web` over HTTPS with a dev tunnel / ngrok, or temporarily enable a Debug-only `network_security_config.xml` allowing `10.0.2.2`.

---

## 8. Stopping & Resetting Local Data

- **Stop containers (keep data)**:
  ```powershell
  docker compose down
  ```
- **Reset database completely (wipe volume)**:
  ```powershell
  docker compose down -v
  docker compose up -d
  ```
