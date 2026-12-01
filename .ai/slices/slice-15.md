# Slice 15: Theme/Style & Homepage CMS Data Model, Oasis Seed & Tenant Asset Bootstrap

- **Status**: `Done`
- **Risk**: `High` *(Adds PostgreSQL `jsonb` column `home_page_config_json`, extends `TenantThemeConfig` / `TenantThemeSnapshot`, introduces `IHomePageService` + `/api/admin/homepage` authenticated writes with tenant cache eviction, and bootstraps tenant-scoped seed media -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Extend `TenantThemeSnapshot` and `TenantThemeConfig` (using trailing defaulted parameters so all existing callers/tests stay backward-compatible) with full configurable style tokens:
  - `HeaderByline` (e.g., `"Luxury Wedding and Event Venue"`)
  - `SurfaceWarmColor` (`"#f4ede3"`), `ErrorColor` (`"#600a0a"`)
  - `ButtonShape` (`"pill"` | `"rounded"` | `"square"`)
  - `EnableAnimations` (`bool`, default `true`)
  - `HeroOverlayOpacity` (`double`, `0.0`–`0.95`, default `0.45`) & `TourBannerOverlayOpacity` (`double`, `0.0`–`0.95`, default `0.42`)
  - Per-section background color overrides (`FilmSectionBg`, `AboutSectionBg`, `ExperiencesSectionBg`, `GallerySectionBg`, `FooterBg` — nullable `#RRGGBB` overrides; `null` uses theme default)
- Add `HomePageConfigJson` (`jsonb` in PostgreSQL, `TEXT` in SQLite tests) to `Tenant` entity and `AppDbContext`.
- Define `ZeroCoolVenue.Shared.UI.Features.Homepage` contracts (`HomePageConfigDto`, section DTOs, `HomePageThemeStyleDto`, `HomePageUpdateRequest`, `HomePageResponse`, `HomePageResult`, `IHomePageService`).
- Implement `HomePageService` + `HomePageEndpoints`:
  - `GET /api/storefront/homepage` (`AllowAnonymous`) — returns resolved tenant's merged theme/style + homepage config (auto-falling back to sensible defaults if `HomePageConfigJson` is empty `"{}"`).
  - `GET /api/admin/homepage` (`AppPolicies.RequireVenueAdmin`) — returns editable payload for the current tenant.
  - `PUT /api/admin/homepage` (`AppPolicies.RequireVenueAdmin`) — validates title/byline, `#RRGGBB` hex colors, button shape, overlay opacities (`0.0`–`0.95`), safe media URLs (only relative `/...` or `https://...`, rejecting `javascript:`/`data:`), persists `Name`, `ThemeJson`, and `HomePageConfigJson` for the current tenant, and evicts tenant slug + domain keys from `ITenantResolver`.
- Update `OasisGrandHallSeeder` to seed:
  - Authentic Oasis Grand Hall theme (`#093d2f`, `#faf7f2`, `#a98754`, `#000000`, `#f4ede3`, `#600a0a`, `"Cormorant Garamond", Georgia, serif`, `"Inter", "Segoe UI", sans-serif`, `HeaderByline = "Luxury Wedding and Event Venue"`, phone `"(405) 506-0289"`).
  - Full `HomePageConfigJson` matching all 6 sections + footer of `https://oasisgrandhall.com/` (including all 7 experience cards using extracted Oasis photos for the 4 Unsplash placeholder slots, and all 6 curated gallery bento cards).
  - All 11 tenant-scoped `GalleryMedia` rows (`TenantId = oasisTenantId`, `Category = "Homepage"`, `StorageKey = "tenants/oasis-grand-hall/homepage/<file>"`, `PublicUrl = "/uploads/tenants/oasis-grand-hall/homepage/<file>"`).
- Add idempotent `OasisSeedAssetBootstrapper` called from `DatabaseInitializer` to copy `assets/oasis-grand-hall/*` into `{LocalRootPath}/tenants/oasis-grand-hall/homepage/` when source files exist on disk (never overwriting existing files).

### Out of Scope
- Blazor UI layout/header/footer redesign (Slice 16) and `Home.razor` redesign (Slice 17).
- `/admin/homepage` Blazor editor UI (Slice 18) and `/superadmin` cross-tenant homepage endpoints/UI (Slice 19).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageModels.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageDefaults.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageService.cs`
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageEndpoints.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisSeedAssetBootstrapper.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Homepage/HomePageEndpointsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/TenantThemeSnapshot.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantSettingsModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantResolver.cs`
  - `src/ZeroCoolVenue.Web/Features/Theming/TenantContextThemeService.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs` *(register `IHomePageService` and `app.MapHomePageEndpoints()`, preserve explicit `Program.Main`)*

---

## 2. Data Contracts / Interfaces / SQL Schema

### Required Namespaces & Packages
- `System.Text.Json`, `System.Text.RegularExpressions`
- `Microsoft.EntityFrameworkCore`, `Microsoft.Extensions.Options`
- `ZeroCoolVenue.Shared.UI.Features.Auth`, `ZeroCoolVenue.Shared.UI.Features.Gallery`, `ZeroCoolVenue.Shared.UI.Features.Theming`, `ZeroCoolVenue.Shared.UI.Features.Homepage`

### Extended Theming Contracts (Backward-Compatible Trailing Defaults)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Theming;

public static class ButtonShapes
{
    public const string Pill = "pill";
    public const string Rounded = "rounded";
    public const string Square = "square";
}

public sealed record TenantThemeSnapshot(
    string VenueName,
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont,
    string HeaderByline = "Luxury Wedding and Event Venue",
    string SurfaceWarmColor = "#f4ede3",
    string ErrorColor = "#600a0a",
    string ButtonShape = ButtonShapes.Pill,
    bool EnableAnimations = true,
    double HeroOverlayOpacity = 0.45,
    double TourBannerOverlayOpacity = 0.42,
    string? FilmSectionBg = null,
    string? AboutSectionBg = null,
    string? ExperiencesSectionBg = null,
    string? GallerySectionBg = null,
    string? FooterBg = null,
    string? LogoUrl = null,
    string? FaviconUrl = null);
```
*(Mirror the same trailing optional fields on `TenantThemeConfig` in `TenantSettingsModels.cs` and map them in `TenantResolver.MapToResolvedTenant`.)*

### Homepage CMS DTOs & Interface
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Homepage;

public sealed record HomeHeroConfigDto(
    string Kicker,
    string Headline,
    string? FormerlyLine,
    string Subheadline,
    string EventTypesLine,
    string AddressDisplay,
    string PrimaryCtaLabel,
    string PrimaryCtaUrl,
    string BackgroundImageUrl,
    string BackgroundImageAlt);

public sealed record HomeVenueFilmConfigDto(
    bool Enabled,
    string PosterImageUrl,
    string? VideoUrlEn,
    string? VideoUrlEs,
    string Eyebrow,
    string Headline,
    string Body,
    string CtaLabel,
    string CtaUrl);

public sealed record HomeAboutConfigDto(
    string Eyebrow,
    string HeadlinePrefix,
    string? FormerlyCallout,
    string HeadlineSuffix,
    string Body,
    string CtaLabel,
    string CtaUrl,
    string ImageUrl,
    string ImageAlt);

public sealed record HomeExperienceCardDto(
    string Label,
    string ImageUrl,
    string AltText,
    string ObjectPosition = "center center",
    string? LinkUrl = null);

public sealed record HomeExperiencesConfigDto(
    string Eyebrow,
    string Headline,
    string FooterText,
    IReadOnlyList<HomeExperienceCardDto> Cards);

public sealed record HomeGallerySlotDto(
    string CategoryLabel,
    string CaptionHeadline,
    string ImageUrl,
    string AltText,
    string LayoutVariant); // "hero" | "ceremony" | "suite" | "space" | "details" | "standard"

public sealed record HomeGalleryPreviewConfigDto(
    string Eyebrow,
    string Headline,
    string Intro,
    string CtaLabel,
    string CtaUrl,
    IReadOnlyList<HomeGallerySlotDto> Slots);

public sealed record HomeTourBannerConfigDto(
    string Eyebrow,
    string Headline,
    string Body,
    string CtaLabel,
    string CtaUrl,
    string BackgroundImageUrl,
    string BackgroundImageAlt);

public sealed record HomeFooterConfigDto(
    string Tagline,
    string Description,
    string? LegacyName,
    string? AttributionText);

public sealed record HomePageContentDto(
    HomeHeroConfigDto Hero,
    HomeVenueFilmConfigDto VenueFilm,
    HomeAboutConfigDto About,
    HomeExperiencesConfigDto Experiences,
    HomeGalleryPreviewConfigDto GalleryPreview,
    HomeTourBannerConfigDto TourBanner,
    HomeFooterConfigDto Footer);

public sealed record HomePageStyleDto(
    string VenueTitle,
    string HeaderByline,
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string SurfaceWarmColor,
    string ErrorColor,
    string HeadingFont,
    string BodyFont,
    string ButtonShape,
    bool EnableAnimations,
    double HeroOverlayOpacity,
    double TourBannerOverlayOpacity,
    string? FilmSectionBg = null,
    string? AboutSectionBg = null,
    string? ExperiencesSectionBg = null,
    string? GallerySectionBg = null,
    string? FooterBg = null,
    string? LogoUrl = null,
    string? FaviconUrl = null);

public sealed record HomePageResponse(
    Guid TenantId,
    string TenantSlug,
    string ContactPhone,
    string ContactEmail,
    string AddressLine,
    string CityStateZip,
    HomePageStyleDto Style,
    HomePageContentDto Content);

public sealed record UpdateHomePageRequest(
    HomePageStyleDto Style,
    HomePageContentDto Content);

public sealed record HomePageResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value)
{
    public static HomePageResult<T> Ok(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static HomePageResult<T> Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public interface IHomePageService
{
    Task<HomePageResult<HomePageResponse>> GetPublicHomePageAsync(CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageResponse>> GetAdminHomePageAsync(CancellationToken cancellationToken = default);
    Task<HomePageResult<HomePageResponse>> UpdateHomePageAsync(UpdateHomePageRequest request, CancellationToken cancellationToken = default);
}
```

### SQL Schema / Persistence Notes
```sql
-- Added to tenants table via AppDbContext.OnModelCreating:
ALTER TABLE tenants ADD COLUMN home_page_config_json jsonb NOT NULL DEFAULT '{}';
-- (In SQLite in-memory tests, mapped as TEXT NOT NULL DEFAULT '{}' when !Database.IsNpgsql().)
```

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Configurable Luxury Homepage Data Model, Seeding & API

  Scenario: Happy path - Oasis Grand Hall seeds authentic style, homepage content, and 11 tenant-scoped images idempotently
    Given a clean database where OasisGrandHallSeeder.SeedAsync runs twice
    When an anonymous client requests GET /api/storefront/homepage for host "oasisgrandhall.com"
    Then the response status is 200 OK
    And the style contains VenueTitle "Oasis Grand Hall", HeaderByline "Luxury Wedding and Event Venue", PrimaryColor "#093d2f", AccentColor "#a98754", and ButtonShape "pill"
    And the content includes Hero, enabled VenueFilm, About, 7 Experiences cards, 6 GalleryPreview slots, TourBanner, and Footer
    And exactly 11 GalleryMedia records exist for Oasis Grand Hall with StorageKey prefixed "tenants/oasis-grand-hall/homepage/"

  Scenario: Happy path - VenueAdmin updates title, byline, styles, section background overrides, and images with cache eviction
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When they PUT /api/admin/homepage with updated VenueTitle, HeaderByline, ButtonShape "rounded", ExperiencesSectionBg "#123456", and custom hero image URL "/uploads/tenants/oasis-grand-hall/homepage/custom.png"
    Then the response status is 200 OK
    And a subsequent GET /api/storefront/homepage returns the updated title, byline, button shape, section background override, and hero image
    And ITenantResolver resolves the updated theme snapshot immediately without stale cached values

  Scenario: Validation error - Reject invalid hex colors, unsupported button shapes, out-of-range opacity, or unsafe image URLs
    Given an authenticated VenueAdmin for Oasis Grand Hall
    When they PUT /api/admin/homepage with invalid hex color "not-a-color", ButtonShape "hexagon", or image URL "javascript:alert(1)"
    Then the response status is 400 Bad Request
    And no database changes are persisted

  Scenario: Authorization & tenant isolation - Anonymous or cross-tenant callers cannot update another venue's homepage
    Given an anonymous request or a VenueAdmin authenticated for a different tenant
    When they call PUT /api/admin/homepage against host "oasisgrandhall.com"
    Then anonymous callers receive 401 Unauthorized and cross-tenant VenueAdmins receive 403 Forbidden
    And Oasis Grand Hall's homepage configuration remains unchanged

  Scenario: Asset bootstrapper copies tenant seed images idempotently into LocalRootPath
    Given a source assets folder containing Oasis Grand Hall image files and an empty LocalRootPath
    When OasisSeedAssetBootstrapper.EnsureSeedAssetsAsync runs twice for slug "oasis-grand-hall"
    Then the files exist under "<LocalRootPath>/tenants/oasis-grand-hall/homepage/" without error or duplicate overwrite failure
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions integration/unit tests in `tests/ZeroCoolVenue.Tests/Features/Homepage/HomePageEndpointsTests.cs` covering all 5 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Implement extended theming records, `Tenant.HomePageConfigJson`, `HomePageModels.cs`, `HomePageDefaults.cs`, `HomePageService.cs`, `HomePageEndpoints.cs`, `OasisGrandHallSeeder.cs`, `OasisSeedAssetBootstrapper.cs`, `DatabaseInitializer.cs`, and `Program.cs` wiring (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` via `.\.ai\verify-slice.ps1` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Run local `qwen3.5:9b` review on `git diff --staged` via `.\.ai\run-stage.ps1 -Stage Review`
- [x] **Pass-2 Audit**: Submit `git diff --staged` for Gemini architectural & security sign-off (`Risk: High`)
