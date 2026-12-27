# Slice 69: Localization Data Model, Migration & Fallback Resolution

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `High`
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

## 1. Scope & Target Files

### In Scope
- `SupportedLanguage` (platform catalog; seeded `en-US`, `es-US`, `bn`, `ne`) and `UiStringTranslation` (platform UI string overrides).
- Per-venue enabled languages via `Tenant.LocalizationConfigJson` (empty `"{}"` defaults to `["en-US"]`).
- Tenant-scoped `ContentTranslation : ITenantEntity` (protected by EF global `TenantId` filter) storing sparse JSONB overlays (`DraftPayloadJson`, `PublishedPayloadJson`), `IsStale`, `SourceUpdatedAtUtc` for 5 entity types: `CmsPage`, `HomePage`, `SiteNavigation`, `VenueSpace`, `EventPackage`.
- Idempotent Npgsql DDL in `DatabaseInitializer.NpgsqlLocalizationSchemaStatements` (escape `{}` as `{{}}` for `ExecuteSqlRawAsync`) + `LocalizationSeeder.SeedDefaultLanguagesAsync`.
- `LocalizationFallbackResolver` (regional chain e.g. `es-HN -> es-US -> en-US`, cycle-safe) & `LocalizationContentMerger` (field-level sparse merge; null/whitespace falls back to parent/English).
- `ILocalizationService` / `LocalizationService` + DI registration in `Program.cs`.

### Out of Scope
- URL prefix routing/dropdown/SEO (Slice 70), editor tabs (Slice 71), UI chrome strings (Slice 72), SuperAdmin UI (Slice 73), fonts/CSS (Slice 74), machine translation.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/LocalizationModels.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/SupportedLanguage.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/ContentTranslation.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/UiStringTranslation.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/LocalizationSeeder.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/LocalizationFallbackResolver.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/LocalizationContentMerger.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/LocalizationService.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Localization/LocalizationFallbackAndMergerTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Localization/LocalizationServiceTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/Tenant.cs` *(add `public string LocalizationConfigJson { get; set; } = "{}";`)*
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
  - `src/ZeroCoolVenue.Web/Program.cs`

## 2. Data Contracts, Entities & Rules

### Shared Contracts (`ZeroCoolVenue.Shared.UI.Features.Localization`)
```csharp
public static class LocalizationDefaults { public const string DefaultCultureCode = "en-US"; }
public static class LocalizableEntityTypes {
    public const string CmsPage = "CmsPage", HomePage = "HomePage", SiteNavigation = "SiteNavigation", VenueSpace = "VenueSpace", EventPackage = "EventPackage";
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal) { CmsPage, HomePage, SiteNavigation, VenueSpace, EventPackage };
}
public static class TranslationCompletenessStatuses { public const string NotStarted = "NotStarted", Partial = "Partial", Complete = "Complete"; }

public sealed record SupportedLanguageDto(Guid Id, string CultureCode, string? ParentCultureCode, string EnglishName, string NativeName, string UrlPrefix, bool IsDefault, bool IsActive, int SortOrder);
public sealed record TenantLocalizationConfigDto(IReadOnlyList<string> EnabledCultureCodes);
public sealed record UpdateTenantLanguagesRequest(IReadOnlyList<string> EnabledCultureCodes);
public sealed record ContentTranslationResponse(Guid Id, string EntityType, Guid EntityId, string CultureCode, string DraftPayloadJson, string? PublishedPayloadJson, bool IsStale, DateTimeOffset? SourceUpdatedAtUtc, DateTimeOffset UpdatedAtUtc, DateTimeOffset? PublishedAtUtc);
public sealed record ContentTranslationStatusDto(string CultureCode, string EnglishName, string NativeName, string Completeness, bool HasDraft, bool HasPublished, bool IsStale, DateTimeOffset? UpdatedAtUtc, DateTimeOffset? PublishedAtUtc);
public sealed record SaveContentTranslationRequest(string EntityType, Guid EntityId, string CultureCode, string DraftPayloadJson, bool PublishImmediately = false);

// Sparse overlays (null/whitespace falls back to parent -> en-US)
public sealed record CmsBlockItemTranslationDto(int Index, string? Heading = null, string? Body = null, string? MediaAlt = null, string? LinkLabel = null, string? Badge = null);
public sealed record CmsBlockTranslationDto(string BlockId, string? Eyebrow = null, string? Heading = null, string? Subheading = null, string? Body = null, string? MediaAlt = null, string? CtaLabel = null, string? SecondaryCtaLabel = null, IReadOnlyList<CmsBlockItemTranslationDto>? Items = null);
public sealed record CmsPageTranslationPayload(string? Title = null, string? MetaDescription = null, IReadOnlyList<CmsBlockTranslationDto>? Blocks = null);

public sealed record HomeHeroTranslationDto(string? Kicker = null, string? Headline = null, string? FormerlyLine = null, string? Subheadline = null, string? EventTypesLine = null, string? AddressDisplay = null, string? PrimaryCtaLabel = null, string? BackgroundImageAlt = null);
public sealed record HomeVenueFilmTranslationDto(string? VideoUrl = null, string? Eyebrow = null, string? Headline = null, string? Body = null, string? CtaLabel = null);
public sealed record HomeAboutTranslationDto(string? Eyebrow = null, string? HeadlinePrefix = null, string? FormerlyCallout = null, string? HeadlineSuffix = null, string? Body = null, string? CtaLabel = null, string? ImageAlt = null);
public sealed record HomeExperienceCardTranslationDto(int Index, string? Label = null, string? AltText = null);
public sealed record HomeExperiencesTranslationDto(string? Eyebrow = null, string? Headline = null, string? FooterText = null, IReadOnlyList<HomeExperienceCardTranslationDto>? Cards = null);
public sealed record HomeGallerySlotTranslationDto(int Index, string? CategoryLabel = null, string? CaptionHeadline = null, string? AltText = null);
public sealed record HomeGalleryPreviewTranslationDto(string? Eyebrow = null, string? Headline = null, string? Intro = null, string? CtaLabel = null, IReadOnlyList<HomeGallerySlotTranslationDto>? Slots = null);
public sealed record HomeTourBannerTranslationDto(string? Eyebrow = null, string? Headline = null, string? Body = null, string? CtaLabel = null, string? BackgroundImageAlt = null);
public sealed record HomeFooterTranslationDto(string? Tagline = null, string? Description = null, string? LegacyName = null, string? AttributionText = null);
public sealed record HomePageTranslationPayload(HomeHeroTranslationDto? Hero = null, HomeVenueFilmTranslationDto? VenueFilm = null, HomeAboutTranslationDto? About = null, HomeExperiencesTranslationDto? Experiences = null, HomeGalleryPreviewTranslationDto? GalleryPreview = null, HomeTourBannerTranslationDto? TourBanner = null, HomeFooterTranslationDto? Footer = null);

public sealed record SiteNavLinkTranslationDto(int Index, string? Label = null);
public sealed record SiteFooterColumnTranslationDto(int Index, string? Heading = null, IReadOnlyList<SiteNavLinkTranslationDto>? Links = null);
public sealed record SiteNavigationTranslationPayload(IReadOnlyList<SiteNavLinkTranslationDto>? HeaderLinks = null, string? PrimaryCtaLabel = null, IReadOnlyList<SiteNavLinkTranslationDto>? UtilityLinks = null, IReadOnlyList<SiteFooterColumnTranslationDto>? FooterColumns = null);
public sealed record VenueSpaceTranslationPayload(string? Name = null, string? Description = null, IReadOnlyList<string?>? Amenities = null, string? AvailabilityLabel = null, string? BadgeLabel = null, string? BestFor = null);
public sealed record EventPackageTranslationPayload(string? Name = null, string? GuestTierLabel = null, IReadOnlyList<string?>? IncludedSpaces = null, IReadOnlyList<string?>? Features = null, string? PriceDisplay = null, string? Summary = null);

public sealed record LocalizationResult(bool Succeeded, int StatusCode, string? ErrorMessage) {
    public static LocalizationResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static LocalizationResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static LocalizationResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static LocalizationResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}
public sealed record LocalizationResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface ILocalizationService {
    Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> GetSupportedLanguagesAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<LocalizationResult<IReadOnlyList<string>>> GetFallbackChainAsync(string cultureCode, CancellationToken cancellationToken = default);
    Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> GetTenantEnabledLanguagesAsync(Guid? tenantId = null, CancellationToken cancellationToken = default);
    Task<LocalizationResult<IReadOnlyList<SupportedLanguageDto>>> UpdateTenantEnabledLanguagesAsync(UpdateTenantLanguagesRequest request, Guid? tenantId = null, CancellationToken cancellationToken = default);
    Task<LocalizationResult<ContentTranslationResponse?>> GetContentTranslationAsync(string entityType, Guid entityId, string cultureCode, CancellationToken cancellationToken = default);
    Task<LocalizationResult<IReadOnlyList<ContentTranslationStatusDto>>> GetContentTranslationStatusesAsync(string entityType, Guid entityId, CancellationToken cancellationToken = default);
    Task<LocalizationResult<ContentTranslationResponse>> SaveDraftTranslationAsync(SaveContentTranslationRequest request, CancellationToken cancellationToken = default);
    Task<LocalizationResult<ContentTranslationResponse>> PublishTranslationAsync(string entityType, Guid entityId, string cultureCode, CancellationToken cancellationToken = default);
    Task<LocalizationResult> MarkSourceUpdatedAsync(string entityType, Guid entityId, CancellationToken cancellationToken = default);
    Task<PublicCmsPageResponse> ResolveCmsPageAsync(PublicCmsPageResponse englishPage, string cultureCode, bool includeDraft = false, CancellationToken cancellationToken = default);
    Task<HomePageContentDto> ResolveHomePageAsync(HomePageContentDto englishContent, string cultureCode, bool includeDraft = false, CancellationToken cancellationToken = default);
    Task<SiteNavigationConfigDto> ResolveSiteNavigationAsync(SiteNavigationConfigDto englishNavigation, string cultureCode, bool includeDraft = false, CancellationToken cancellationToken = default);
    Task<VenueSpaceResponse> ResolveVenueSpaceAsync(VenueSpaceResponse englishSpace, string cultureCode, bool includeDraft = false, CancellationToken cancellationToken = default);
    Task<EventPackageResponse> ResolveEventPackageAsync(EventPackageResponse englishPackage, string cultureCode, bool includeDraft = false, CancellationToken cancellationToken = default);
}
```

### Entities & Rules
- `SupportedLanguage` (`supported_languages`): `Id`, `CultureCode` (unique), `ParentCultureCode?`, `EnglishName`, `NativeName`, `UrlPrefix` (unique), `IsDefault`, `IsActive`, `SortOrder`, `CreatedAtUtc`. Seed: `en-US` (prefix `""`, default), `es-US` (`"es"`), `bn` (`"bn"`), `ne` (`"ne"`).
- `ContentTranslation : ITenantEntity` (`content_translations`): `Id`, `TenantId`, `EntityType`, `EntityId`, `CultureCode`, `DraftPayloadJson`, `PublishedPayloadJson?`, `IsStale`, `SourceUpdatedAtUtc?`, `UpdatedAtUtc`, `PublishedAtUtc?`. Unique `(tenant_id, entity_type, entity_id, culture_code)`; index `(culture_code)`.
- `UiStringTranslation` (`ui_string_translations`): `Id`, `CultureCode`, `StringKey`, `Value`, `UpdatedAtUtc`. Unique `(culture_code, string_key)`.
- `LocalizationFallbackResolver` (`public static class` in `ZeroCoolVenue.Web.Features.Localization`):
  - `public static IReadOnlyList<string> BuildChain(string? requestedCultureCode, IReadOnlyList<SupportedLanguageDto> languages)` — walks active `ParentCultureCode` links (cycle-safe, max depth 5), falls back to matching primary subtag if parent is null (e.g. `es-HN -> es-US`), always terminates with `"en-US"` without duplicates.
- `LocalizationContentMerger` (`public static class` in `ZeroCoolVenue.Web.Features.Localization`):
  - `public static PublicCmsPageResponse MergeCmsPage(PublicCmsPageResponse englishPage, IReadOnlyList<CmsPageTranslationPayload> overlaysLeastToMostSpecific)`
  - `public static HomePageContentDto MergeHomePage(HomePageContentDto englishContent, IReadOnlyList<HomePageTranslationPayload> overlaysLeastToMostSpecific)`
  - `public static SiteNavigationConfigDto MergeSiteNavigation(SiteNavigationConfigDto englishNavigation, IReadOnlyList<SiteNavigationTranslationPayload> overlaysLeastToMostSpecific)`
  - `public static VenueSpaceResponse MergeVenueSpace(VenueSpaceResponse englishSpace, IReadOnlyList<VenueSpaceTranslationPayload> overlaysLeastToMostSpecific)`
  - `public static EventPackageResponse MergeEventPackage(EventPackageResponse englishPackage, IReadOnlyList<EventPackageTranslationPayload> overlaysLeastToMostSpecific)`
  - Rule: null/whitespace overlay strings preserve fallback; `CmsPage` blocks match by `BlockId` without altering media URLs/order/variant; `VenueSpace`/`EventPackage` preserve `PriceCents`/capacities/images.

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Localization Data Model, Migration, and Fallback Resolution

  Scenario: Default languages seed idempotently and existing tenants default to English only
    Given an existing tenant with LocalizationConfigJson "{}"
    When LocalizationSeeder.SeedDefaultLanguagesAsync runs twice and GetTenantEnabledLanguagesAsync is called
    Then 4 default languages exist ("en-US", "es-US", "bn", "ne") and tenant enabled languages contain only "en-US"

  Scenario: Regional fallback chain merges field-level overlays without blank fields
    Given "es-HN" with parent "es-US", published English CmsPage ("About Us", blocks "b1" and "b2"), "es-US" overlay, and partial "es-HN" overlay (null title, empty b2)
    When ResolveCmsPageAsync is called for "es-HN"
    Then title comes from "es-US", block "b1" heading from "es-HN", block "b2" heading from "es-US", and untranslated fields/media from English

  Scenario: Sparse overlay resolution works for HomePage, SiteNavigation, VenueSpace, and EventPackage
    Given English DTOs and partial "es-US" published overlays for HomePage, SiteNavigation, VenueSpace, and EventPackage
    When Resolve*Async methods are called for "es-US"
    Then non-blank translated fields render in Spanish and missing/whitespace fields fall back to English without altering media URLs or PriceCents

  Scenario: Staleness flag activates on English update and clears when translation is saved
    Given a saved "es-US" draft translation for a CmsPage
    When MarkSourceUpdatedAsync is called, then SaveDraftTranslationAsync is called again for "es-US"
    Then MarkSourceUpdatedAsync sets IsStale = true and SourceUpdatedAtUtc, and re-saving clears IsStale = false

  Scenario: Validation and tenant isolation protect localization writes
    Given Tenant A has an "es-US" translation and Tenant B is active
    When Tenant B queries/resolves Tenant A's entity ID, or saves for "en-US"/unknown culture, or updates enabled languages omitting "en-US"
    Then Tenant A's translation is hidden, invalid saves return 400, and "en-US" stays enabled

  Scenario: PostgreSQL schema DDL statements format cleanly for ExecuteSqlRawAsync
    Given DatabaseInitializer.NpgsqlLocalizationSchemaStatements
    When each statement is built via EF Core IRawSqlCommandBuilder
    Then all statements build without FormatException and create localization_config_json, supported_languages, content_translations, and ui_string_translations
```

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions tests covering all Gherkin scenarios (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Implement contracts, entities, `AppDbContext`, `DatabaseInitializer`, `LocalizationSeeder`, fallback resolver, merger, `LocalizationService`, and DI (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SkipVisual` (build `-warnaserror`, tests, CSS checks; local fixes via `qwen3:8b`, max 2 retries)
- [x] **Pass-1 Review**: Run local `qwen3:8b` + `gemma4:e4b` review on `git diff --staged`
- [x] **Pass-2 Audit**: Submit `git diff --staged` for Gemini High architectural & security sign-off (`Risk: High`)
