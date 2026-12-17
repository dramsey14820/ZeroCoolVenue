# Slice 22: Fix Homepage Venue Film Autoplay, Click-to-Play, and MP4 Faststart

- **Status**: `Done`
- **Risk**: `Low` *(Storefront UI/JS/static media bug fix; no auth, SQL, or `I*Service` contract changes)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Fix the Band 2 Venue Film (`section.home-film`) on `/` so the video reliably auto-starts muted when visible (both on initial page load and after Blazor Enhanced Navigation to the Home tab).
- Fix click-to-play / pause on both `<video class="film-video">` and `<button class="film-play">`, ensuring `film-play` is **only** hidden when frames are genuinely playing (`readyState >= 2 && !paused && !ended`) — never left `hidden` with `aria-pressed="true"` while stuck on the poster image.
- Recover cleanly when Blazor DOM morphing inserts `<video>` without initializing `<source>` (`!currentSrc || readyState === 0 || networkState === NETWORK_NO_SOURCE`) by setting direct `src` on `<video>`, setting `video.muted = true` / `video.defaultMuted = true`, and invoking `video.load()` before `video.play()`.
- Observe `.home-film__media` (instead of the ~1,200px tall `<section class="home-film">`) in `IntersectionObserver` with a lower visible threshold (`>= 0.25`) plus an immediate visibility check on init.
- Convert `assets/oasis-grand-hall/oasis-grand-hall-en.mp4` to web **faststart** (`moov` atom placed before `mdat` with updated `stco` chunk offsets) so browsers parse metadata and start frame 1 immediately without an EOF seek, and refresh the local runtime copy under `src/ZeroCoolVenue.Web/wwwroot/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4` if present.
- Add automated tests covering `<video>` attributes (`src`, `autoplay`, `muted`, `loop`, `playsinline`, `preload`), `home-effects.js` playback/recovery behavior markers, MP4 faststart atom ordering (`moov` before `mdat`), and HTTP `200 OK` / `206 Partial Content` Range serving for `/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4`.

### Out of Scope
- Changing Band 2 visual layout, colors, or stacked video-above-copy styling.
- Modifying `IHomePageService`, EF Core entities, database migrations, or `/admin/homepage` upload endpoints.
- Adding third-party video player libraries (e.g., Video.js / Plyr).

### Target Files
- **Modify**:
  - `src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj` *(exclude runtime `wwwroot\uploads\**` from `MapStaticAssets` so `UseStaticFiles()` handles RFC-compliant `206 Partial Content` MP4 byte-range streaming)*
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/home-effects.js`
  - `assets/oasis-grand-hall/oasis-grand-hall-en.mp4` *(remux `moov` ahead of `mdat` in-place — lossless container faststart)*
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Homepage/HomePageEndpointsTests.cs`

---

## 2. Data Contracts / Interfaces / Technical Spec

### Required Namespaces & Packages
- No new NuGet packages or C# interfaces required.
- Existing test namespaces: `Bunit`, `FluentAssertions`, `System.Net`, `System.Net.Http.Headers`, `Xunit`.

### Razor Markup Contract (`Home.razor` Band 2 `<video>`)
Keep existing CSS classes, ARIA attributes, `<source>`, `film-play`, `film-sound`, and language pills intact, and add direct `src`, `autoplay`, and `preload="auto"` on `<video>`:

```html
<video class="film-video"
       src="@activeVideoUrl"
       poster="@film.PosterImageUrl"
       width="1920"
       height="1080"
       autoplay
       muted
       loop
       playsinline
       preload="auto"
       aria-label="@($"{_homePage.Style.VenueTitle} venue film")"
       data-autoplay-video>
    <source src="@activeVideoUrl" type="video/mp4" />
    Your browser cannot play this @_homePage.Style.VenueTitle video.
</video>
```

### Client Playback State Machine (`home-effects.js` — `initVenueFilm()`)
1. **DOM Binding & Cleanup**:
   - Store the active `IntersectionObserver` reference on the module and disconnect any prior observer when `initVenueFilm()` re-runs on Blazor `enhancedload`.
   - Ensure `video.defaultMuted = true` and `video.muted = true` during initialization (handles Blazor DOM morphing where `muted=""` may not sync the IDL property).
   - Provide `ensureMediaReady()`: if `!video.currentSrc` or `video.readyState === 0` or `video.networkState === HTMLMediaElement.NETWORK_NO_SOURCE`, copy the `<source>` `src` onto `video.src` (if missing/mismatched) and call `video.load()`.
2. **Accurate Playing State (`isActivelyPlaying`)**:
   - Define `isActivelyPlaying()` as `!video.paused && !video.ended && video.readyState >= 2`.
   - `syncButtons()` MUST hide `playBtn` (`playBtn.hidden = true`, `aria-pressed="true"`) **only** when `isActivelyPlaying()` is true; otherwise show `playBtn` (`playBtn.hidden = false`, `aria-pressed="false"`).
   - Subscribe to `playing`, `play`, `pause`, `waiting`, `stalled`, `canplay`, `loadeddata`, `ended`, `error`, and `<source>` `error` to keep `syncButtons()` accurate and recover if playback stalls before a frame renders.
3. **Autoplay & Viewport Observer**:
   - Observe `.home-film__media` (fallback `video`) with `{ threshold: [0, 0.15, 0.25, 0.5] }`.
   - Call `attemptAutoplay()` when `entry.intersectionRatio >= 0.25` (and also immediately during `initVenueFilm()` if the media element's bounding rect is already at least 25% inside the viewport).
   - Pause only when `isActivelyPlaying()` and `entry.intersectionRatio < 0.15`.
   - Inside `attemptAutoplay()`: call `ensureMediaReady()`, set `video.muted = true`, invoke `video.play()`, and on rejection call `video.pause()` + `syncButtons()` so the Play button remains visible and clickable.
4. **Reliable Click-to-Play / Pause**:
   - Helper `startPlayback({ allowMutedFallback })`: sets `userPaused = false`, calls `ensureMediaReady()`, calls `video.play()`. If rejected and `allowMutedFallback` is true and `!video.muted`, sets `video.muted = true` and retries `video.play()`. On final failure, calls `video.pause()` and `syncButtons()`.
   - Clicking `<video>`: if `isActivelyPlaying()` -> set `userPaused = true` and `video.pause()`; otherwise call `startPlayback({ allowMutedFallback: true })`.
   - Clicking `playBtn`: call `startPlayback({ allowMutedFallback: true })`.
   - Clicking `langButtons`: update both `video.src` and `<source src>`, call `video.load()`, and resume playback if it was playing (or if `!userPaused`).

### MP4 Faststart Contract (`assets/oasis-grand-hall/oasis-grand-hall-en.mp4`)
- Top-level atom order MUST place `moov` **before** `mdat` (e.g., `ftyp` -> `moov` -> `free` -> `mdat`), with every 32-bit `stco` chunk offset inside `moov` incremented by the exact byte size of the moved `moov` atom.
- Total file size and H.264/AAC bitstream remain lossless and identical.

### SQL Schema / Query Notes
- None (no database schema or query changes).

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Homepage Venue Film Reliable Autoplay and Click-to-Play

  Scenario: Home renders venue film video ready for direct and enhanced navigation autoplay
    Given the Oasis Grand Hall tenant has VenueFilm enabled with VideoUrlEn configured
    When the storefront Home component renders "/"
    Then the video element renders direct "src", "autoplay", "muted", "loop", "playsinline", and "preload=auto" attributes
    And the nested source element still carries the same VideoUrlEn URL and type "video/mp4"

  Scenario: Venue film script prevents falsely hidden play overlay and recovers unloaded video on click
    Given home-effects.js initializes section.home-film after initial load or Blazor enhancedload
    When video playback has not reached HAVE_CURRENT_DATA (readyState < 2) or video.play() rejects
    Then the play overlay button remains visible (not hidden) with aria-pressed="false"
    And clicking the video or play button ensures video.src is loaded via video.load() and starts playback instead of pausing a stuck poster

  Scenario: Venue film observer watches the media container rather than the full section
    Given the venue film media container scrolls into at least 25% of the viewport
    When the IntersectionObserver fires or initVenueFilm checks initial viewport bounds
    Then muted autoplay is attempted on the media element and pauses only when less than 15% remains visible

  Scenario: Oasis reference venue film MP4 uses web faststart atom layout
    Given assets/oasis-grand-hall/oasis-grand-hall-en.mp4 is stored in the repository
    When its top-level MP4 box headers are parsed
    Then the "moov" atom appears before the "mdat" atom so metadata loads immediately without an EOF seek

  Scenario: Server serves venue film MP4 with video/mp4 MIME type and HTTP byte-range support
    Given oasis-grand-hall-en.mp4 is present under the tenant homepage uploads directory
    When a client requests GET "/uploads/tenants/oasis-grand-hall/homepage/oasis-grand-hall-en.mp4" with header "Range: bytes=0-1023"
    Then the server responds with 206 Partial Content, Content-Type "video/mp4", Accept-Ranges "bytes", and 1024 bytes of payload
```

---

## 4. Implementation Subtasks

- [x] **Red**: Add failing xUnit/bUnit/integration tests in `HomeTests.cs` and `HomePageEndpointsTests.cs` covering all 5 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Update `Home.razor`, `home-effects.js`, and faststart `assets/oasis-grand-hall/oasis-grand-hall-en.mp4` (+ refresh local `wwwroot/uploads` copy) (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` via `.\.ai\verify-slice.ps1` (local fixes via `qwen3.5:9b`, max 2 retries)
- [x] **Pass-1 Review**: Run local `qwen3.5:9b` review on `git diff --staged` via `.\.ai\run-stage.ps1 -Stage Review -SlicePath .ai\slices\slice-22.md -IncludeUiRules`
- [x] **Commit & Refresh**: Ready to commit and run `.\.ai\update-repo-map.ps1` *(Pass-2 Gemini audit completed cleanly after Stage 5 fix)*
