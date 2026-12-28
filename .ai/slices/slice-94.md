# Slice 94: Venue Admin Form Controls — Color Swatch Pickers, Timezone & Font Dropdowns, Media Library Thumbnail Picker

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(form-control polish on existing admin pages; no new `I*Service`, no auth/data/schema changes; server-side validation stays authoritative and unchanged)*
- **Owner / Stage**: Stage 2 (Claude Sonnet 5.5 High — user override for Opus 5.5) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High in chat) -> Stage 5 (`verify-slice.ps1 -CssChecksOnly` + full `dotnet test`, `qwen3.5:9b`/`qwen3:8b` fixes) -> Stage 6 (`gemma4:e4b` Pass-1; `Risk: Low` so no frontier audit)

---

## 1. Scope & Target Files

### In Scope
1. **Color fields show the entered color + native color picker** *(Settings & Team tab, Homepage & Style tab, Design & Style tab)*:
   - New stateless component `ColorSwatchInput` renders a native `<input type="color">` (it *is* the swatch: it displays the current color and opens the OS picker) paired to an existing hex text input via `data-color-pair="<text input id>"`. Invalid/blank hex falls back to a supplied `FallbackHex` so the swatch never breaks.
   - `VenueAdminDashboard`: add a swatch picker next to Primary/Secondary/Accent/Text color text inputs (`color-primary`, `color-secondary`, `color-accent`, `color-text`). The page is **static SSR** (no render mode, form post), so the pairing must work without a circuit: a small delegated JS listener in `site-chrome.js` copies picker -> text (and valid hex text -> picker) and dispatches bubbling `input`/`change` events on the text input so Blazor interactive pages also see the change. Keep the existing `InputText` ids; add `[RegularExpression("^#[0-9A-Fa-f]{6}$")]` (message `Use a 6-digit hex color such as #1B365D.`) to the four color properties.
   - `HomePageEditorPanel` (Homepage & Style) and `SiteStyleStudioPanel` (Design & Style): the six main colors already have pickers; add the same swatch picker (with `FallbackHex` and a small **Clear** button where blank is allowed) to the five optional per-section background overrides (Film, About, Experiences, Gallery, Footer). Existing text-input ids / `data-testid` values must not change.
2. **IANA Timezone is a dropdown** *(Settings & Team tab)*:
   - New static `TimeZoneCatalog` (curated, deterministic IANA ids grouped by region: US & Canada, Latin America, Europe, Africa & Middle East, Asia, Australia & Pacific; label like `Central Time (America/Chicago)`). Do **not** use `TimeZoneInfo.GetSystemTimeZones()` (returns Windows ids on Windows).
   - `VenueAdminDashboard` replaces the `venue-tz` `InputText` with `InputSelect<string>` + `<optgroup>`s. If the stored value is not in the catalog, append a `Current: <id>` option so a save never silently changes it. Server validation is unchanged.
   - **Same dropdown reused on the other three timezone fields** (keep their ids, bindings and request DTOs): SuperAdmin Provision New Venue Tenant (`tenant-tz`, SuperAdminDashboard), SuperAdmin Add Venue for existing owner (`mv-venue-tz`, SuperAdminAddVenuePanel), SuperAdmin tenant detail edit form (`edit-tz`, SuperAdminTenantDetail), and Self-Serve Add Location (`loc-tz`, VenueAdminAddLocation). To avoid copying the `<optgroup>` markup five times, add a small `TimeZoneSelect` component (renders the grouped `<InputSelect>` for a given `Id` + `@bind-Value`) used by all five forms.
3. **Font selections are dropdowns** *(Settings & Team, Homepage & Style, Design & Style)*:
   - New static `FontCatalog` (Shared.UI/Features/Theming) of fonts already loaded by `App.razor` (Cormorant Garamond, Playfair Display, Lora, Georgia; Inter, Plus Jakarta Sans, DM Sans, Segoe UI/system) as `FontOption(Label, CssValue, Category)`. `CssValue` strings must satisfy the server `FontFamilyRegex` (`^[A-Za-z0-9 ,'"\-]+$`) and match the `HomePageEditorPresets.FontPairings` / Oasis preset values exactly (pairings/preset reference the catalog constants so selecting a pairing selects both dropdowns).
   - `FontCatalog.ResolveSelectedValue(current)` matches by **primary family name** (case-insensitive, quotes stripped) so legacy values such as `'Cormorant Garamond', serif` display as the catalog option; non-matching values are kept via an appended `Current: <value>` option (never dropped, never silently replaced).
   - Replace the heading/body font text inputs with dropdowns in `VenueAdminDashboard` (`font-heading`, `font-body`, `InputSelect`), `HomePageEditorPanel` (`style-heading-font`, `style-body-font`) and `SiteStyleStudioPanel` (`design-heading-font`, `design-body-font`, keep `data-testid`). Keep the curated **Font Pairing** select.
4. **Media Library picker shows thumbnails + hover zoom** *(Homepage & Style: Optional Header Logo, Optional Favicon, every `HomePageImageField`)*:
   - A native `<option>` cannot hold images, so the "Pick from Venue Media Library" `<select>` becomes a new `MediaLibraryDropdown` (button + `role="listbox"` popup). Each non-video item shows a thumbnail (`ThumbnailUrl` fallback `PublicUrl`, `loading="lazy"`, descriptive `alt`) beside `Title (Category)`.
   - Hovering **or keyboard-focusing** an item shows one larger preview (`PublicUrl`) in a panel beside the list (`data-testid="media-zoom-preview"`, `aria-hidden`), driven by component state (`@onmouseenter` / `@onfocus`, cleared on leave/blur/close) so it is never clipped by the list's scroll container. Selecting an item invokes the existing `ImageUrlChanged` flow (alt text prefill behavior unchanged), closes the popup, and Escape closes it.
   - Keep `id="{FieldId}-picker"` on the toggle button; items use `data-testid="media-library-option"` and `data-media-url`.

### Out of Scope
- Adding new Google Font families to `App.razor` (catalog is limited to fonts already loaded).
- The `MediaPickerModal` (already thumbnail-based), server-side validation changes, any schema change.

### Target Files
> The loop may write ONLY these files.
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/FontCatalog.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/FontSelectOptions.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/TimeZoneCatalog.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/TimeZoneSelect.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/ColorSwatchInput.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/ColorSwatchInput.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/MediaLibraryDropdown.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/MediaLibraryDropdown.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/VenueAdmin/Slice94VenueAdminFormControlsTests.cs`
- **Modify** *(new `.razor` files may need `@using ZeroCoolVenue.Shared.UI.Features.VenueAdmin` where TimeZoneSelect is consumed outside that folder)*:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminAddLocation.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminAddLocation.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminDashboard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminAddVenuePanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/PlatformAdmin/SuperAdminTenantDetail.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorPanel.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageImageField.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/SiteStyleStudioPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/SiteStyleStudioPanel.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/js/site-chrome.js`
  - `tests/ZeroCoolVenue.Tests/Features/Homepage/VenueAdminHomepageTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Theming/VenueAdminDesignStudioTests.cs`

---

## 2. Reference, Contracts & Design Tokens

### Contracts
```csharp
public sealed record FontOption(string Label, string CssValue, string Category);   // Category: "Serif" | "Sans-serif"

public static class FontCatalog
{
    public static IReadOnlyList<FontOption> All { get; }
    public static string ResolveSelectedValue(string? current);               // catalog CssValue on primary-family match, else current (trimmed)
    public static bool IsInCatalog(string? current);                          // true when a primary-family match exists
}

public sealed record TimeZoneOption(string Id, string Label);
public sealed record TimeZoneGroup(string Region, IReadOnlyList<TimeZoneOption> Options);

public static class TimeZoneCatalog
{
    public static IReadOnlyList<TimeZoneGroup> Groups { get; }
    public static bool IsInCatalog(string? id);
}
```
`ColorSwatchInput` params: `PairedInputId` (required), `Value`, `FallbackHex`, `AriaLabel`, `ValueChanged` (`EventCallback<string>`). `MediaLibraryDropdown` params: `FieldId`, `SelectedUrl`, `MediaLibrary`, `SelectedUrlChanged`.

### Visual & CSS Gate Compliance
- **Route(s)**: `/admin`, `/admin/homepage`, `/admin/design`, `/admin/locations/add`, `/superadmin`, `/superadmin/tenants/{TenantId}` *(admin pages; no captured reference — verified by deterministic CSS checks ZC1001–ZC1005 + bUnit; Oasis storefront routes untouched)*
- **Scope blocks**: Venue Profile/Branding form grid, Homepage style studio section, Design studio color/typography cards, image-field media picker
- **Viewports**: mobile 375, tablet 768, desktop 1280 (popup and zoom panel must not overflow the viewport; zoom panel stacks under the list on mobile)
- **Tokens to use** (`wwwroot/css/app.css`): `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--brand-text-soft`, `--brand-error`, `--surface-warm`, `--section-about-bg`, `--font-heading`, `--font-body`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--btn-radius`, `--card-radius`, `--transition-smooth`. No inline styles, no hex/px-spacing literals in CSS.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Venue Admin form controls

  Scenario: Color fields show the entered color beside a native picker
    Given the venue admin opens /admin with Primary Color "#1B365D" and Accent Color "not-a-color"
    Then each of the 4 branding color text inputs has a paired color input with data-color-pair set to its id
    And the Primary picker value is "#1b365d" and the Accent picker falls back to its FallbackHex
    And the Film/About/Experiences/Gallery/Footer background overrides on the homepage and design studio also render paired pickers

  Scenario: IANA timezone is a grouped dropdown that never silently changes a stored value
    Given the venue timezone is "America/Chicago"
    Then venue-tz is a select with "America/Chicago" selected and "America/New_York" available under US & Canada
    And a stored value "Pacific/Fiji" not in the catalog is preserved as a selected "Current: Pacific/Fiji" option
    When the admin picks "America/Denver" and saves
    Then UpdateSettingsAsync receives TimeZoneId "America/Denver"
    And tenant-tz, mv-venue-tz, edit-tz and loc-tz are the same grouped select (TimeZoneSelect), default "America/Chicago", and submit the picked id

  Scenario: Font fields are dropdowns backed by one catalog
    Given heading font "'Cormorant Garamond', serif" and body font "\"Inter\", \"Segoe UI\", sans-serif"
    Then every heading/body font control on /admin, /admin/homepage and /admin/design is a select
    And the legacy heading value displays the Cormorant Garamond catalog option as selected
    And every FontCatalog CssValue passes the server font-family pattern and every curated pairing value exists in the catalog
    When the admin applies a curated font pairing
    Then both the heading and body dropdowns select the pairing's catalog options

  Scenario: Media library dropdown lists thumbnails and previews on hover
    Given the media library has 2 images and 1 video
    When the admin opens "Pick from Venue Media Library"
    Then only the 2 images are listed, each with a thumbnail img (ThumbnailUrl, falling back to PublicUrl)
    When the admin hovers (or focuses) the second image
    Then media-zoom-preview shows that item's PublicUrl; leaving the item hides it
    When the admin selects it
    Then ImageUrlChanged is invoked with that PublicUrl and the popup closes
```

---

## 4. Implementation Subtasks

- [x] **Stage 2**: Slice 94 scoped (timezone dropdown extended to SuperAdmin provision/add-venue/tenant-detail and Self-Serve Add Location per user) (`slice-94.md`, `Type: UI`, `Risk: Low`, contracts, Gherkin, target files)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests (`qwen2.5-coder:7b`, `num_ctx: 8192`); migrate the `#hero-bg-image-picker` test (select Change -> open dropdown + click `media-library-option`) and verify `design-heading-font` select
- [x] **Stage 4 (Green)**: Implement catalogs, `ColorSwatchInput`, `MediaLibraryDropdown`, `TimeZoneSelect`, `FontSelectOptions`, JS pairing listener, and page wiring
- [x] **Stage 5 (Verify)**: `dotnet build -warnaserror` (Release, 0 warnings), `verify-slice.ps1 -CssChecksOnly` (18/18 green), full `dotnet test` (536/536 passing)
- [x] **Stage 6 (Review & Commit)**: Pass-1 `gemma4:e4b` PASS (`Risk: Low` gate), commit `slice-94`, refresh `.ai/repo-map.md`
- [ ] **Manual smoke (browser, once)**: on `/admin` (static SSR) change a color via the picker and save — confirm the hex posts; verify popup/zoom on mobile width

## 5. Budget

- Local iterations <= 3 per failing gate; stalled -> escalate once (`escalation-brief`). Visual reference gate does not apply (admin pages).
