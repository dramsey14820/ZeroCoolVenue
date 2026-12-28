# Slice 95: CMS Preset Pages Picker & Oasis Grand Hall Seeded Example Vendors

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(adds static CMS preset page definitions + multi-select picker UI on `/admin/pages` using existing `ICmsService.CreatePageAsync`, plus an idempotent example vendor seeder for Oasis Grand Hall invoked during reference tenant bootstrap; zero schema migrations, zero auth changes, zero public storefront layout changes)*
- **Owner / Stage**: Stage 2 (Gemini Medium override for Claude Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini Medium override for Claude Sonnet 5.5) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full `dotnet test`) -> Stage 6 (`gemma4:e4b` Pass-1 review; `Risk: Low` gate)

---

## 1. Scope & Target Files

### In Scope
1. **CMS Preset Pages Catalog & Picker (`CmsPresetPageCatalog.cs`, `VenueAdminPages.razor`, `VenueAdminPages.razor.css`)**:
   - Add `CmsPresetPageCatalog` with 8 curated venue starter pages (each with structured CMS blocks: `PageHero`, `SplitTextMedia`, `FeatureCards`, `FaqAccordion`, `CtaBanner`):
     - `rehearsal-dinners` (Rehearsal Dinners)
     - `corporate-events` (Corporate Events & Galas)
     - `preferred-vendors` (Preferred Vendors)
     - `catering-and-bar` (Catering & Bar Guide)
     - `floor-plans` (Floor Plans & Capacity)
     - `photo-video-policy` (Photo & Video Policy)
     - `accommodations-directions` (Accommodations & Directions)
     - `testimonials` (Testimonials & Reviews)
   - Add an **Add Preset Pages** button (`data-testid="open-preset-pages-btn"`) on `/admin/pages` (`VenueAdminPages.razor`) that opens a multi-select preset library panel (`data-testid="preset-pages-panel"`).
   - Mark any preset whose slug already exists on the venue as **Already Added** (disabled checkbox) so duplicates are never created.
   - Support selecting one, multiple, or all available presets and creating them as Draft pages in one click via `ICmsService.CreatePageAsync`, updating the pages list and showing a confirmation banner.
2. **Oasis Grand Hall Seeded Example Vendors (`OasisGrandHallSeeder.cs`, `DatabaseInitializer.cs`)**:
   - Add idempotent `OasisGrandHallSeeder.SeedExampleVendorsAsync(AppDbContext dbContext, TimeProvider timeProvider, CancellationToken cancellationToken = default)` seeding 6 approved, venue-managed, storefront-visible example vendors & offerings for Oasis Grand Hall:
     - **Prairie Rose Catering Co.** (`Catering` — plated dinner, buffet, hors d'oeuvres)
     - **Sol y Maíz Elotes Bar** (`Catering` — artisan elotes & esquites cart, late-night street corn station)
     - **Crown & Pour Mobile Bar** (`Bartending` — licensed bartenders per hour, signature cocktail bar)
     - **Red River Event Security** (`Security` — licensed event security officer per hour, full-evening security team)
     - **Pearl & Petal Boba Bar** (`Catering` — craft boba tea cart per guest, 100-cup signature package)
     - **Bramble & Bloom Florals & Décor** (`Decorating` — ceremony arch & aisle florals, reception centerpieces)
   - Wire `OasisGrandHallSeeder.SeedExampleVendorsAsync` into `DatabaseInitializer.InitializeAsync` inside `if (options.SeedOasisReferenceTenant)` so live Oasis deployments receive the seeded vendors while keeping existing isolated vendor unit/integration tests unaffected.

### Out of Scope
- Vendor self-registration, marketplace discovery, or vendor availability calendar (Slices 100–103).
- Changes to built-in Oasis storefront pages.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/CmsPresetPageCatalog.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Cms/Slice95PresetPagesAndOasisVendorsTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminPages.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Cms/VenueAdminPages.razor.css`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`

---

## 2. Reference, Contracts & Design Tokens

### Contracts (`CmsPresetPageCatalog.cs`)
```csharp
public sealed record CmsPresetPageDefinition(
    string Key,
    string Slug,
    string Title,
    string Category,
    string Summary,
    string MetaDescription,
    IReadOnlyList<CmsBlockDto> Blocks);

public static class CmsPresetPageCatalog
{
    public static IReadOnlyList<CmsPresetPageDefinition> All { get; }
}
```

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin/pages` *(admin page; verified via deterministic CSS checks ZC1001–ZC1005 + bUnit + integration tests; Oasis storefront pages untouched)*
- **Scope blocks**: Preset Pages Picker panel and preset cards grid
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--surface-warm`, `--section-about-bg`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`, `--transition-smooth`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: CMS Preset Pages Picker and Oasis Grand Hall Example Vendors

  Scenario: Venue admin opens Preset Pages picker, sees existing slugs disabled, and creates selected preset pages as Drafts
    Given a venue admin on /admin/pages where "rehearsal-dinners" already exists
    When they click "Add Preset Pages"
    Then the preset library panel opens showing all curated presets
    And "rehearsal-dinners" is marked "Already Added" with a disabled checkbox
    When they select "corporate-events" and "preferred-vendors" and click "Create Selected Pages"
    Then ICmsService.CreatePageAsync is invoked once for each selected preset with its structured blocks
    And both new Draft pages appear in the venue pages list with a status confirmation banner

  Scenario: Oasis Grand Hall example vendor seeder populates realistic vendors and offerings idempotently
    Given a fresh database with Oasis Grand Hall seeded via OasisGrandHallSeeder.SeedAsync
    When OasisGrandHallSeeder.SeedExampleVendorsAsync is executed twice
    Then Oasis Grand Hall has exactly 6 approved storefront-visible example vendors including caterers, an elotes bar, bartenders, security, a boba bar, and florals/decor
    And each vendor has realistic active storefront-visible offerings with zero duplicates across repeated runs
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 95 scoped (`slice-95.md`, `Type: UI`, `Risk: Low`, contracts, Gherkin, target files)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Implement `CmsPresetPageCatalog`, `VenueAdminPages` preset picker UI, `OasisGrandHallSeeder.SeedExampleVendorsAsync`, and `DatabaseInitializer` wiring
- [x] **Stage 5 (Verify)**: Pass `dotnet build -warnaserror`, deterministic CSS checks ZC1001–ZC1005 (`verify-slice.ps1 -CssChecksOnly`), and full `dotnet test` (539/539 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local review (`qwen3.5:4b` fallback; applied `AsNoTracking()` + `:focus-within` polish; `Risk: Low` gate), commit `slice-95`, refresh `.ai/repo-map.md`
