# ZeroCoolVenue

Multi-tenant event venue SaaS platform built with **.NET 10 (LTS)**, **Blazor Web App (SSR + InteractiveServer)**, **PostgreSQL + EF Core 10**, **ASP.NET Core Identity**, pluggable cloud providers (Stripe, Google/Microsoft 365 Calendar, Azure Blob/S3/R2 Storage, ACS Email/SMS + MailDev), and a `.NET 10 MAUI` Android companion web-wrapper app (`ZeroCoolVenue.Android`).

## Quick Links

- **Local Development Setup Guide**: [docs/LOCAL_SETUP.md](docs/LOCAL_SETUP.md)
- **Production Deployment & Configuration Guide**: [docs/PRODUCTION_DEPLOYMENT.md](docs/PRODUCTION_DEPLOYMENT.md)
- **Business Requirements & Roadmap**: [.ai/requirements.md](.ai/requirements.md)

## Quick Start (Local)

```powershell
docker compose up -d
dotnet run --project src/ZeroCoolVenue.Web --launch-profile http
```

Open [http://localhost:5000](http://localhost:5000) for the storefront (Oasis Grand Hall reference tenant) and [http://localhost:1080](http://localhost:1080) for the local MailDev inbox. See [docs/LOCAL_SETUP.md](docs/LOCAL_SETUP.md) for seeded accounts and full instructions.

## License

Copyright (c) 2026 ZeroCoolVenue. All Rights Reserved. See [LICENSE](LICENSE) for full proprietary license terms.
