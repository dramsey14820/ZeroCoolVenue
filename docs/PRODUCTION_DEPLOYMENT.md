# ZeroCoolVenue — Production Deployment & Configuration Guide

This guide covers everything required to deploy, secure, configure, and operate **ZeroCoolVenue** in production (single-node or multi-instance cloud hosting such as Azure App Service / Container Apps, AWS ECS/App Runner, or Linux VM behind Nginx/Caddy).

---

## 1. Production Architecture Overview

- **Web Application (`ZeroCoolVenue.Web`)**: .NET 10 Blazor Web App (SSR + InteractiveServer) + Minimal APIs.
- **Database**: Managed **PostgreSQL 16+** (Azure Database for PostgreSQL, AWS RDS, Neon, or Supabase) with TLS (`SslMode=Require`).
- **Data Protection Key Ring**: Persisted outside the container/instance (Azure Key Vault + Blob Storage, AWS KMS + S3, or shared encrypted volume) so auth cookies and **per-tenant encrypted provider secrets** remain readable across restarts and multiple replicas.
- **Reverse Proxy / TLS**: Nginx, Caddy, Azure Front Door, or Cloudflare forwarding the original `Host` header (`X-Forwarded-Host`, `X-Forwarded-Proto`) for multi-tenant domain resolution.
- **External Providers (Per-Tenant Configurable)**:
  - **Media Storage**: Azure Blob Storage, AWS S3, or Cloudflare R2 (`tenants/{slug}/...`)
  - **Email & SMS**: Azure Communication Services (ACS) Email & SMS
  - **Calendar Sync**: Google Calendar API v3 or Microsoft 365 / Graph API
  - **Payments**: Stripe Connect (platform key + per-tenant `acct_...`) or Per-Tenant Encrypted Stripe API Keys

---

## 2. Database Provisioning & EF Core Migrations

1. Provision a PostgreSQL 16+ database with TLS enforced.
2. Create a dedicated application role with least-privilege permissions on the `zerocoolvenue` database (avoid superuser in production).
3. Install the EF Core CLI tool (if not already installed) and generate/apply migrations from your build/release pipeline:

```powershell
dotnet tool install --global dotnet-ef --version 10.*
dotnet ef migrations add InitialCreate --project src/ZeroCoolVenue.Web --output-dir Infrastructure/Persistence/Migrations
```

4. Apply migrations during deployment (do **not** rely on `AutoMigrateOnStartup=true` in multi-replica production):

```powershell
$env:ConnectionStrings__DefaultConnection = "Host=<db-host>;Port=5432;Database=zerocoolvenue;Username=<user>;Password=<pass>;SslMode=Require"
dotnet ef database update --project src/ZeroCoolVenue.Web
```

> **Initial Platform Administrator Bootstrap**: For the very first deployment only, you may run one bootstrap invocation with `Bootstrap__AutoMigrateOnStartup=true`, `Bootstrap__SeedDemoUsers=true`, `Bootstrap__AdminEmail=<your-admin-email>`, and a strong `Bootstrap__AdminPassword=<strong-secret>`, then immediately disable all `Bootstrap__*` flags in production.

---

## 3. Critical Security Prerequisite: Data Protection Key Persistence

ZeroCoolVenue encrypts per-tenant secrets stored inside `tenants.provider_config_json` using **ASP.NET Core Data Protection**:
- `ZeroCoolVenue.TenantStorageSecrets.v1` (Azure Blob / S3 / R2 credentials)
- `ZeroCoolVenue.TenantNotificationSecrets.v1` (ACS connection strings)
- `ZeroCoolVenue.TenantCalendarSecrets.v1` (Google / Microsoft Graph OAuth tokens)
- `ZeroCoolVenue.TenantPaymentSecrets.v1` (Stripe secret keys & webhook secrets)

**Before going live**, configure persistent Data Protection key storage (e.g., `PersistKeysToAzureBlobStorage(...).ProtectKeysWithAzureKeyVault(...)` or a mounted encrypted directory on a single VM). If keys are ephemeral, restarting a container will invalidate all auth cookies and make previously encrypted tenant secrets unreadable until re-entered.

---

## 4. Production Environment Variables Reference

Configure all secrets via your cloud secret manager (Azure Key Vault, AWS Secrets Manager, Kubernetes Secrets, or systemd `EnvironmentFile`) — **never commit production secrets to `appsettings.json`**.

| Environment Variable | Required | Example / Production Value | Notes |
| :--- | :--- | :--- | :--- |
| `ASPNETCORE_ENVIRONMENT` | Yes | `Production` | Enables HSTS, `CookieSecurePolicy.Always`, disables dev errors |
| `ConnectionStrings__DefaultConnection` | Yes | `Host=...;Port=5432;Database=zerocoolvenue;Username=...;Password=...;SslMode=Require` | PostgreSQL 16+ connection string |
| `Tenancy__FallbackSlug` | Optional | `oasis-grand-hall` | Fallback tenant if host doesn't match a custom domain |
| `Bootstrap__AutoMigrateOnStartup` | Yes | `false` | Run migrations explicitly in release pipeline |
| `Bootstrap__SeedDemoUsers` | Yes | `false` | Never enable demo accounts in production |
| `MediaStorage__DefaultProvider` | Yes | `AzureBlob` / `AwsS3` / `CloudflareR2` | Avoid `LocalDisk` on ephemeral containers |
| `Notifications__DefaultEmailProvider` | Yes | `Acs` | Production email via Azure Communication Services |
| `Notifications__DefaultSmsProvider` | Yes | `Acs` | Production SMS via Azure Communication Services |
| `Notifications__DefaultFromEmail` | Yes | `noreply@yourdomain.com` | Must match a verified ACS Email domain |
| `Notifications__DefaultFromName` | Yes | `ZeroCoolVenue` | Default sender display name |
| `Notifications__DefaultFromPhoneNumber` | Yes | `+14055550199` | Verified E.164 ACS SMS phone number |
| `Calendar__DefaultProvider` | Optional | `Stub` | Tenants opt into `GoogleCalendar` or `MicrosoftGraph` in `/admin/calendar` |
| `Payments__DefaultProvider` | Yes | `StripeConnect` or `StripeApiKeys` | Never leave `Stub` in production |
| `Payments__PlatformStripeSecretKey` | If using `StripeConnect` | `sk_live_...` | Platform Stripe Connect secret key |
| `Payments__PlatformStripeWebhookSecret` | If using `StripeConnect` | `whsec_...` | Platform Stripe Connect webhook signing secret |
| `Payments__DefaultCurrency` | Optional | `usd` | Lowercase ISO-4217 currency code |

---

## 5. Multi-Tenant Domains, Reverse Proxy & HTTPS

ZeroCoolVenue resolves the active venue tenant from `HttpContext.Request.Host` via `TenantResolutionMiddleware`:
1. Point each venue's custom domain (e.g., `oasisgrandhall.com`) or platform subdomain (`oasis.zerocoolvenue.com`) via DNS `CNAME` / `A` record to your reverse proxy / load balancer.
2. Provision TLS certificates (Let's Encrypt / Caddy / Azure Managed Certificates / Cloudflare).
3. Ensure your reverse proxy preserves the original `Host` header and sets `X-Forwarded-Proto: https`:
   ```nginx
   proxy_set_header Host $host;
   proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
   proxy_set_header X-Forwarded-Proto $scheme;
   ```
4. For Blazor InteractiveServer SignalR WebSockets, enable WebSocket upgrade headers (`Upgrade`, `Connection "upgrade"`) and sticky sessions (ARR affinity) if running multiple replicas.
5. Map each venue's custom domain in `/superadmin` (`Tenant Domains`).

---

## 6. Per-Tenant Provider Configuration (Post-Deploy)

Once a venue tenant is provisioned in `/superadmin`, the venue's `VenueAdmin` configures each provider in `/admin`:

1. **Media Storage (`/admin/gallery`)**: Select `AzureBlob`, `AwsS3`, or `CloudflareR2`, enter container/bucket + encrypted credentials. All uploads are automatically isolated under `tenants/{tenantSlug}/...`.
2. **Email & SMS (`/admin/notifications`)**: Select `Acs`, enter verified `FromEmail`, E.164 `FromPhoneNumber`, and ACS connection string (encrypted at rest). Run **Send Test Notification** to verify delivery.
3. **Calendar Sync (`/admin/calendar`)**: Select `GoogleCalendar` or `MicrosoftGraph`, enter `CalendarId` / mailbox and OAuth access token (encrypted at rest), enable busy-slot blocking and confirmed-tour sync, and click **Test Calendar Connection**.
4. **Stripe Payments (`/admin/payments`)**:
   - **Stripe Connect**: Select `StripeConnect` and enter the venue's connected account ID (`acct_...`).
   - **Per-Tenant API Keys**: Select `StripeApiKeys` and enter the venue's live Publishable Key (`pk_live_...`), Secret Key (`sk_live_...`), and Webhook Signing Secret (`whsec_...`).
   - **Stripe Webhook Endpoint**: In the Stripe Dashboard, register `https://<venue-domain>/api/payments/webhooks/stripe` subscribed to `checkout.session.completed`.

---

## 7. Building & Publishing the Web App

```powershell
dotnet publish src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj -c Release -o ./publish/web
```

Run the published artifact:

```powershell
dotnet ./publish/web/ZeroCoolVenue.Web.dll
```

Verify health endpoint:

```powershell
curl https://<your-domain>/api/health
```

---

## 8. Building the Android Companion Release (`ZeroCoolVenue.Android`)

1. Set the production venue URL in `VenueWebViewPolicy.DefaultProductionUrl` (or per-tenant build config).
2. Generate an Android signing keystore (`keytool -genkeypair ...`) and store the keystore password outside Git.
3. Build a signed release Android App Bundle (`.aab`) for Google Play:

```powershell
dotnet publish src/ZeroCoolVenue.Android/ZeroCoolVenue.Android.csproj `
  -f net10.0-android `
  -c Release `
  -p:AndroidPackageFormat=aab `
  -p:AndroidKeyStore=true `
  -p:AndroidSigningKeyStore=<path-to-keystore.jks> `
  -p:AndroidSigningKeyAlias=<alias> `
  -p:AndroidSigningKeyPass=<key-pass> `
  -p:AndroidSigningStorePass=<store-pass>
```

---

## 9. Production Go-Live Checklist

- [ ] `ASPNETCORE_ENVIRONMENT=Production` verified (`HSTS` and `Secure` cookies active).
- [ ] PostgreSQL TLS (`SslMode=Require`), automated daily backups, and point-in-time recovery enabled.
- [ ] ASP.NET Core Data Protection key ring persisted and encrypted outside the app container.
- [ ] `Bootstrap__AutoMigrateOnStartup=false` and `Bootstrap__SeedDemoUsers=false`.
- [ ] All default `Stub` / `MailDev` providers switched to production `Acs`, `AzureBlob`/`AwsS3`/`CloudflareR2`, and `StripeConnect`/`StripeApiKeys`.
- [ ] Stripe webhook endpoint `https://<venue-domain>/api/payments/webhooks/stripe` verified with live signing secret.
- [ ] `/api/health`, `/sitemap.xml`, `/book-a-tour`, `/availability`, `/payment`, `/portal`, `/admin`, and `/superadmin` smoke-tested over HTTPS.
- [ ] Structured logs and error alerts forwarded to observability sink (Application Insights, OpenTelemetry, or Seq).
