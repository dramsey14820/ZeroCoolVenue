# Slice 21: Reference Venue Film Video Asset, Seed Backfill & Vertical Stacked Band 2 Layout (`Home.razor`)

- **Status**: `Done`
- **Risk**: `Low` *(Tenant-scoped reference video asset, idempotent seed backfill, Band 2 CSS/Razor/JS video layout parity with `oasisgrandhall.com`, and admin MP4 upload control reusing existing `IGalleryMediaService` -> Stage 6 Pass-1 local review sufficient)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Pass-1 Review)

---

## 1. Scope & Target Files

### In Scope
- Store the extracted Oasis Grand Hall commercial video (`https://oasisgrandhall.com/videos/oasis-grand-hall-en.mp4`) at `assets/oasis-grand-hall/oasis-grand-hall-en.mp4` so `OasisSeedAssetBootstrapper` copies it into `wwwroot/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4` scoped to the `oasis-grand-hall` tenant.
- Update `HomePageDefaults.CreateOasisContent()` to configure `VenueFilm.VideoUrlEn = "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4"` (replacing `null`).
- Update `OasisGrandHallSeeder.SeedAsync()` to idempotently backfill `VenueFilm.VideoUrlEn` on an already-seeded `oasis-grand-hall` tenant when `VenueFilm.Enabled == true` and `VideoUrlEn` is null/blank, without overwriting custom admin video URLs or disabling toggles.
- Update Band 2 (`.home-film`) in `Home.razor`, `Home.razor.css`, and `home-effects.js` to match `https://oasisgrandhall.com/`:
  - **Vertical stacked layout**: Full-width 16:9 showcase video container (`.home-film__media`) on TOP, with the centered editorial copy block (`.home-film__copy` — `CELEBRATE AT OASIS`, `Your Moment. Your Oasis.`, body copy, and `Explore the Venue →`) positioned directly BELOW it (never side-by-side).
  - **Video player & controls**: Muted `playsinline` `<video class="film-video" width="1920" height="1080" poster="...">` (`object-fit: contain` on black letterbox canvas), centered circular frosted-glass play overlay button (`[data-video-play-toggle]`) that hides during playback and shows when paused, bottom-right frosted-glass sound toggle pill (`[data-video-mute-toggle]`), click-on-video play/pause respecting manual pauses, viewport `IntersectionObserver` muted autoplay (`>= 0.42` visible, pause `< 0.16`), and optional EN/ES switcher pills when both URLs are set.
- Add an inline tenant-scoped MP4/WebM video uploader in `HomePageEditorPanel.razor` (Section 3 Venue Film) backed by `HomePageEditorPresets.ValidateVideoUpload` and existing `OnUploadMediaAsync` (`Category: "Homepage"`), so admins can replace the venue film by upload or URL.

### Out of Scope
- Video transcoding or adaptive HLS/DASH streaming.
- Changing any non-Band-2 homepage sections (Hero, About, Experiences, Gallery, Tour Banner).

### Target Files
- **Add Asset**:
  - `assets/oasis-grand-hall/oasis-grand-hall-en.mp4`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Features/Homepage/HomePageDefaults.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Persistence/OasisGrandHallSeeder.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/home-effects.js`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorPanel.razor`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Homepage/HomePageEndpointsTests.cs`

---

## 2. Data Contracts / CSS & JS Hooks

### Required Namespaces & Packages
- `System.Text.Json`, `Microsoft.EntityFrameworkCore`, `ZeroCoolVenue.Shared.UI.Features.Homepage`, `ZeroCoolVenue.Shared.UI.Features.Gallery`
- Tests: `Bunit`, `FluentAssertions`, `NSubstitute`, `Xunit`, `System.Net.Http.Json`

### `HomePageDefaults` Addition
```csharp
public const string OasisDefaultFilmFileName = "oasis-grand-hall-en.mp4";
public const string OasisDefaultFilmUrl = $"{OasisMediaBaseUrl}/{OasisDefaultFilmFileName}";
```

### `HomePageEditorPresets` Addition
```csharp
public const long MaxVideoUploadBytes = 50 * 1024 * 1024;
public static readonly IReadOnlySet<string> AllowedVideoContentTypes =
    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "video/mp4", "video/webm" };
public static string? ValidateVideoUpload(string? fileName, string? contentType, long sizeBytes);
```

### Band 2 CSS Layout Contract (`Home.razor.css`)
- `.home-film__inner`: single-column vertical flex/grid stack (`flex-direction: column; align-items: center; width: min(calc(100% - 64px), 1360px); margin: 0 auto;`) — **never** `grid-template-columns: 1.35fr 1fr`.
- `.home-film__media`: `width: 100%; aspect-ratio: 16 / 9; background: #000000; border-radius: var(--card-radius);`
- `.home-film__copy`: `max-width: 680px; margin: clamp(36px, 4vw, 48px) auto 0; text-align: center;` rendered directly below `.home-film__media`.
- `.film-play`: centered circular overlay (`inset: 50% auto auto 50%; transform: translate(-50%, -50%);`) with `[hidden]` support.
- `.film-sound`: bottom-right frosted pill (`right: clamp(14px, 2vw, 24px); bottom: clamp(14px, 2vw, 24px);`).

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Oasis Grand Hall Reference Venue Film & Vertical Stacked Band 2 Layout

  Scenario: Happy path - Oasis seed configures the tenant-scoped commercial MP4 video URL
    Given a freshly seeded Oasis Grand Hall tenant
    When GET /api/storefront/homepage is requested for host "oasisgrandhall.com"
    Then VenueFilm.Enabled is true
    And VenueFilm.VideoUrlEn equals "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4"

  Scenario: Existing DB backfill - Re-running OasisGrandHallSeeder populates missing VideoUrlEn without clobbering custom URLs
    Given an already-seeded Oasis Grand Hall tenant whose HomePageConfigJson has VenueFilm.Enabled true and VideoUrlEn null
    When OasisGrandHallSeeder.SeedAsync runs again
    Then VenueFilm.VideoUrlEn is backfilled to "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4"
    And when an admin subsequently saves a custom VideoUrlEn, re-running OasisGrandHallSeeder.SeedAsync preserves the custom URL

  Scenario: Band 2 layout & controls - Home renders video showcase stacked above centered Celebrate at Oasis copy
    Given IHomePageService.GetPublicHomePageAsync returns VenueFilm.Enabled true with VideoUrlEn "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4"
    When Home is rendered
    Then ".home-film__inner" renders ".home-film__media" containing "<video class='film-video'>" directly before ".home-film__copy" containing "Celebrate at Oasis"
    And ".home-film__media" renders centered play button "[data-video-play-toggle]" and sound toggle button "[data-video-mute-toggle]"

  Scenario: Admin video upload validation - HomePageEditorPresets validates MP4/WebM uploads up to 50 MB
    Given an admin selects a video file in the Homepage Studio
    When HomePageEditorPresets.ValidateVideoUpload is called with a valid MP4 under 50 MB
    Then validation returns null
    And invalid MIME types or files over 50 MB return a clear error message
```

---

## 4. Implementation Subtasks

- [x] **Red**: Update `HomeTests.cs` and `HomePageEndpointsTests.cs` to cover all 4 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Update `HomePageDefaults.cs`, `OasisGrandHallSeeder.cs`, `Home.razor`, `Home.razor.css`, `home-effects.js`, `HomePageEditorModels.cs`, and `HomePageEditorPanel.razor` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 / Gemini Review**: PASS — audited staged diff against `.ai/constitution.md`, `.agents/rules/blazor-maui-ui.md`, and all 4 Gherkin scenarios; marked Slice 21 `Done` and refreshed `.ai/repo-map.md`
