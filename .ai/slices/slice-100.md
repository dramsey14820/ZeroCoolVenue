# Slice 100: Open Platform Vendor Marketplace Model, Free Vendor Self-Registration, Portfolio Media & Marketplace-Persistent Auth (Logic)

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High` (additive `vendor_accounts` schema + `vendor_portfolio_media` table, free vendor self-registration, platform-root vendor login persistence, `VendorAccessGuard` & `RequireVendorAccount` policy, validated portfolio image/video uploads)
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (`qwen2.5-coder:7b` / Gemini High) -> Stage 5 (`dotnet build -warnaserror` + `dotnet test`) -> Stage 6 (`qwen3:8b` -> Gemini High Pass-2 Security Audit)

---

## 1. Scope & Target Files

### In Scope
1. **Additive Open Marketplace Schema (`VendorAccount` & `VendorPortfolioMedia`)**:
   - Extend `VendorAccount` (`vendor_accounts`) with additive columns: `PrimaryCategory`, `ServiceAreaCity`, `ServiceAreaState`, `ServiceAreaZip`, `ServiceRadiusMiles`, `YearsInBusiness`, `PriceTier`, `IsListedInMarketplace`, `IsSelfRegistered`, `Bio`.
   - New platform-level entity `VendorPortfolioMedia` (`vendor_portfolio_media`, FK -> `vendor_accounts.id` cascade delete) storing portfolio images/videos (`Title`, `Caption`, `MediaKind`, `StorageProvider`, `StorageKey`, `PublicUrl`, `ContentType`, `FileSizeBytes`, `SortOrder`, `IsCover`, `CreatedAtUtc`).
   - Configure both in `AppDbContext.cs` and add idempotent `NpgsqlOpenVendorMarketplaceSchemaStatements` in `DatabaseInitializer.cs`.
2. **Vendor-Scoped Media Storage (`vendors/{vendorAccountId:N}/...`)**:
   - Extend `MediaStorageKeyBuilder` with `BuildVendorKey(Guid vendorAccountId, string folder, string fileName)` and update `ValidateStorageKey` to allow `tenants/` and `vendors/` prefixes while blocking traversal.
   - Add optional `ExplicitStorageKey` to `MediaStorageUploadRequest` and support it across `LocalDiskMediaStorageProvider`, `AzureBlobMediaStorageProvider`, and `S3CompatibleMediaStorageProvider`.
3. **Marketplace-Persistent Vendor Auth & Platform Root Allowlist**:
   - Allow `/register-vendor`, `/vendor`, and `/api/marketplace` in `TenantResolutionMiddleware.IsAllowedPlatformRootPath`.
   - Add `AppPolicies.RequireVendorAccount` (`VendorAccountRequirement` + `VendorAccountAuthorizationHandler`) granting access to any authenticated `Vendor` user (`TenantId == null`) with a linked `VendorAccount`, even with 0 approved venues or after removal from a venue.
   - Update `VendorAccessAuthorizationHandler` (`AppPolicies.RequireVendor`) to grant access on Platform Root when a linked `VendorAccount` exists, while keeping strict per-venue non-removed `VenueVendor` enforcement on resolved tenant hosts (preserving all Slice 75–87 tenant isolation guarantees).
   - Update `AuthService.LoginAsync` so `Vendor` users can log in on Platform Root (`_tenantContext.IsPlatformRoot`) whenever their `VendorAccount` exists — even with 0 venues or after removal by a venue — while keeping venue-managed vendors without logins intact.
4. **Open Vendor Marketplace Service & Endpoints (`IVendorMarketplaceService`, `VendorMarketplaceService`, `VendorMarketplaceEndpoints`)**:
   - `POST /api/marketplace/register` (`AllowAnonymous`): free vendor self-registration; validates business/contact/email/password/category/website URL; creates `ApplicationUser` (`TenantId = null`, `Vendor` role) + `VendorAccount` (`IsListedInMarketplace = true`, `IsSelfRegistered = true`); signs user in; returns `201 Created`.
   - `GET /api/marketplace/me` & `PUT /api/marketplace/me` (`RequireVendorAccount`): reads/updates the logged-in vendor's marketplace profile, service area, and `IsListedInMarketplace` flag; lists their portfolio media and all venue relationships.
   - `POST /api/marketplace/me/media` & `DELETE /api/marketplace/me/media/{mediaId:guid}` (`RequireVendorAccount`): uploads portfolio image/video with extension + magic-byte signature verification + size cap (`MaxImageBytes`/`MaxVideoBytes`) + max 20 items per vendor; enforces strict `VendorAccountId` ownership on delete (`404` for other vendors).
   - `GET /api/marketplace/vendors` & `GET /api/marketplace/vendors/{vendorAccountId:guid}` (authenticated `VenueAdmin` or `Administrator`): browses listed marketplace vendors (filterable by `category`, `search`, `city`, `state`) including vendors unapproved or removed from a venue.
   - `GET /api/marketplace/venues` (`RequireVendorAccount`): lets registered vendors discover active venues in their area (filterable by `search`, `city`, `state`) with their current relationship status at each venue.

### Out of Scope
- Two-way Venue <-> Vendor connection requests & email approval/acceptance tokens (Slice 101).
- Vendor Availability Calendar engine (Slice 102).
- Vendor Self-Registration & Dashboard Blazor UI (Slice 103).

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthConstants.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Vendors/VendorMarketplaceModels.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorAccount.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/VendorPortfolioMedia.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/MediaStorageContracts.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/LocalDiskMediaStorageProvider.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/AzureBlobMediaStorageProvider.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Providers/Storage/S3CompatibleMediaStorageProvider.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Identity/VendorAccessGuard.cs`
- `src/ZeroCoolVenue.Web/Features/Auth/AuthService.cs`
- `src/ZeroCoolVenue.Web/Features/Vendors/VendorMarketplaceService.cs`
- `src/ZeroCoolVenue.Web/Features/Vendors/VendorMarketplaceEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `tests/ZeroCoolVenue.Tests/Features/Vendors/Slice100OpenVendorMarketplaceTests.cs`

---

## 2. Behavior (Gherkin Acceptance Criteria)

```gherkin
Feature: Open Platform Vendor Marketplace & Free Vendor Self-Registration

  Scenario: Vendor self-registers for free into the platform marketplace with zero venues and can log in on platform root
    Given a prospective vendor submits valid details to "POST /api/marketplace/register" on the platform root
    When registration completes
    Then the response is 201 Created with IsListedInMarketplace = true and IsSelfRegistered = true
    And the vendor can log in via "POST /api/auth/login" on the platform root and call "GET /api/marketplace/me" even with zero venue relationships

  Scenario: Vendor removed from a venue stays listed in the marketplace and retains platform-root login
    Given a self-registered vendor is approved at Oasis Grand Hall and later removed by Oasis Grand Hall
    When the vendor logs in on the platform root and calls "GET /api/marketplace/me"
    Then login succeeds and their marketplace profile remains listed
    And a venue admin browsing "GET /api/marketplace/vendors" still sees the vendor in the marketplace
    And tenant-scoped "RequireVendor" on Oasis Grand Hall remains denied for the removed vendor

  Scenario: Vendor uploads validated portfolio media under vendors/{vendorAccountId} and cross-vendor deletion is blocked
    Given Vendor A and Vendor B are self-registered marketplace vendors
    When Vendor A uploads a valid PNG portfolio photo to "POST /api/marketplace/me/media"
    Then the upload succeeds with 201 Created and StorageKey starts with "vendors/"
    And uploading a spoofed file with invalid magic bytes is rejected with 400 Bad Request
    And Vendor B attempting "DELETE /api/marketplace/me/media/{mediaId}" receives 404 Not Found

  Scenario: Vendors can browse active venues in their area and venue admins can filter the marketplace directory
    Given multiple active venues and listed marketplace vendors exist
    When a vendor calls "GET /api/marketplace/venues?search=Oasis"
    Then active matching venues are returned without exposing private tenant secrets
    And a venue admin calling "GET /api/marketplace/vendors?category=Catering" receives matching listed vendors and their portfolio media
    And anonymous or customer callers to "GET /api/marketplace/vendors" are rejected with 401 or 403
```

---

## 3. Subtasks

- [x] **Stage 2**: Slice 100 technical mini-spec written (`Type: Logic`, `Risk: High`)
- [x] **Stage 3 (Red)**: Generate failing xUnit integration tests via local Ollama (`qwen2.5-coder:7b`, `8192`)
- [x] **Stage 4 (Green)**: Implement schema, storage keys, persistent vendor auth, `VendorMarketplaceService`, and endpoints
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -warnaserror` + full `dotnet test` (567/567) green
- [x] **Stage 6 (Review)**: Pass-1 local diff review (`qwen3:8b`, `16384`) + Pass-2 Gemini High security audit (hardened bounded upload stream read against memory DoS, orphan user rollback on VendorAccount insert failure, and VenueMembership verification for VenueAdmin directory browsing)
- [x] **Post-Commit**: Commit slice and run `.\.ai\update-repo-map.ps1`
