# Slice 18: VenueAdmin Homepage Content, Inline Tenant-Scoped Image Uploader/Picker & Style Studio (`/admin/homepage`)

- **Status**: `Done`
- **Risk**: `High` *(Authenticated `VenueAdmin` CMS write surface with inline file upload (`InputFile` -> `IGalleryMediaService`), tenant-scoped media library picker, style/color/URL validation, and immediate tenant cache invalidation -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Create reusable, tenant-agnostic **`HomePageEditorPanel.razor`** (+ `.razor.css`), **`HomePageImageField.razor`**, and **`HomePageEditorModels.cs`** in `ZeroCoolVenue.Shared.UI/Features/Homepage/` (designed for reuse in Slice 19's SuperAdmin tenant page):
  - **Style & Brand Studio**:
    - Venue Title, Header Byline, Tagline, Logo/Favicon image slots.
    - Color pickers (`<input type="color">`) synced with `#RRGGBB` hex inputs for Primary, Secondary (Cream), Accent (Gold), Surface Warm, Text, and Error/Wine.
    - Curated Google Font pairing selector (`Cormorant Garamond + Inter`, `Playfair Display + Plus Jakarta Sans`, `Lora + DM Sans`) plus editable heading/body font inputs.
    - Button Shape selector (`pill`, `rounded`, `square`), `EnableAnimations` toggle, Hero & Tour Banner overlay darkness (`0.00`–`0.95`), per-section background color overrides (`FilmSectionBg`, `AboutSectionBg`, `ExperiencesSectionBg`, `GallerySectionBg`, `FooterBg` with Clear button), and **"Reset to Oasis Preset"** action.
  - **Section-by-Section Content Editor**:
    - Hero, Venue Film (with Enabled toggle, EN/ES video URLs, poster), About Us, Experiences Cards (add, remove, move up/down, focal point, optional link), Curated Gallery Slots (add, remove, move up/down, layout variant selector), Tour Banner, and Footer.
  - **Inline Tenant-Scoped Image Uploader & Picker (`HomePageImageField.razor`)**:
    - Live thumbnail preview + URL + Alt Text editing.
    - Media Library picker populated from the venue organization's `GalleryMediaItemResponse` list (strictly scoped to the active tenant).
    - Direct `<InputFile>` upload validating allowlisted MIME types (`image/jpeg`, `image/png`, `image/webp`) and max size (`10 MB`) before invoking `OnUploadMediaAsync` (`Category = "Homepage"`), updating the slot immediately on success.
- Create **`VenueAdminHomepage.razor`** (`@page "/admin/homepage"`, `@attribute [Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, `@rendermode Microsoft.AspNetCore.Components.Web.RenderMode.InteractiveServer`):
  - Injects `IHomePageService` and `IGalleryMediaService`.
  - Loads current tenant homepage config + media library and renders `<HomePageEditorPanel />`.
  - Displays clear success (`role="status"`) and validation/API error (`role="alert"`) banners.
- Link `/admin/homepage` ("Homepage & Style") from `VenueAdminDashboard.razor`'s quick nav.

### Out of Scope
- Platform `Administrator` cross-tenant homepage/media endpoints and `/superadmin/tenants/{TenantId}` UI (Slice 19).
- Arbitrary freeform HTML/CSS injection or drag-and-drop page builder.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageImageField.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/HomePageEditorPanel.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/VenueAdminHomepage.razor`
  - `tests/ZeroCoolVenue.Tests/Features/Homepage/VenueAdminHomepageTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor` *(add `/admin/homepage` link to `.admin-quick-nav`)*

---

## 2. Data Contracts / Interfaces / Validation Rules

### Required Namespaces & Packages
- `Microsoft.AspNetCore.Authorization`, `Microsoft.AspNetCore.Components`, `Microsoft.AspNetCore.Components.Forms`, `Microsoft.AspNetCore.Components.Web`
- `ZeroCoolVenue.Shared.UI.Features.Auth`, `ZeroCoolVenue.Shared.UI.Features.Gallery`, `ZeroCoolVenue.Shared.UI.Features.Homepage`, `ZeroCoolVenue.Shared.UI.Features.Theming`
- Tests: `Bunit`, `FluentAssertions`, `Microsoft.Extensions.DependencyInjection`, `NSubstitute`, `Xunit`

### Editor Model & Validation Contract (`HomePageEditorModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Homepage;

public sealed record FontPairingPreset(string Label, string HeadingFont, string BodyFont);

public static class HomePageEditorPresets
{
    public const long MaxImageUploadBytes = 10 * 1024 * 1024; // 10 MB

    public static readonly IReadOnlySet<string> AllowedImageContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "image/jpeg",
            "image/png",
            "image/webp"
        };

    public static readonly IReadOnlyList<FontPairingPreset> FontPairings = [ /* 3 curated pairings */ ];

    public static string? ValidateImageUpload(string? fileName, string? contentType, long sizeBytes);
    public static void ApplyOasisStylePreset(HomePageStyleEditorModel style);
}

public sealed class HomePageEditorModel
{
    public static HomePageEditorModel FromResponse(HomePageResponse response);
    public UpdateHomePageRequest ToUpdateRequest();
}
```

### Component Contracts
- `VenueAdminHomepage.razor`: `@page "/admin/homepage"`, `@attribute [Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, injects `IHomePageService` + `IGalleryMediaService`.
- `HomePageEditorPanel.razor`:
  - `[Parameter, EditorRequired] public HomePageResponse InitialHomePage { get; set; } = default!;`
  - `[Parameter] public IReadOnlyList<GalleryMediaItemResponse> MediaLibrary { get; set; } = [];`
  - `[Parameter, EditorRequired] public Func<UpdateHomePageRequest, CancellationToken, Task<HomePageResult<HomePageResponse>>> OnSaveAsync { get; set; } = default!;`
  - `[Parameter, EditorRequired] public Func<UploadGalleryMediaRequest, Stream, CancellationToken, Task<GalleryResult<GalleryMediaItemResponse>>> OnUploadMediaAsync { get; set; } = default!;`

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: VenueAdmin Homepage Content, Image Uploader & Style Studio

  Scenario: Happy path - VenueAdmin loads /admin/homepage, edits title/style/hero, and saves changes
    Given an authenticated VenueAdmin with IHomePageService returning Oasis Grand Hall config and IGalleryMediaService returning tenant media
    When VenueAdminHomepage renders and the admin updates VenueTitle, ButtonShape "rounded", and Hero Headline and submits Save
    Then IHomePageService.UpdateHomePageAsync is called with the updated UpdateHomePageRequest
    And a success status banner is displayed

  Scenario: Happy path - Admin adds, reorders, and removes Experiences cards and applies Oasis style preset
    Given VenueAdminHomepage is rendered with 2 Experiences cards and custom colors
    When the admin adds a new Experience card, moves it up, and clicks "Reset to Oasis Preset"
    Then the Experiences list contains 3 cards in the updated order
    And the style fields reset to PrimaryColor "#093d2f", AccentColor "#a98754", and ButtonShape "pill"

  Scenario: Happy path - Admin picks an existing tenant image from the media library for the Hero slot
    Given IGalleryMediaService returns a tenant media item "/uploads/tenants/oasis-grand-hall/homepage/new-hero.png"
    When the admin selects that media item from the Hero image library picker
    Then the Hero background image URL updates to "/uploads/tenants/oasis-grand-hall/homepage/new-hero.png" and renders a thumbnail preview

  Scenario: Validation error - Reject disallowed MIME type or oversized file on inline image upload
    Given HomePageEditorPresets.ValidateImageUpload is called with "script.svg" ("image/svg+xml") or a 12 MB JPEG
    Then validation fails with a clear error message and IGalleryMediaService.UploadMediaAsync is not invoked

  Scenario: Server validation failure - Error banner displays when UpdateHomePageAsync returns 400
    Given IHomePageService.UpdateHomePageAsync returns a 400 failure with "Invalid hex color."
    When the admin submits the homepage editor form
    Then an alert banner displays "Invalid hex color." without crashing
```

---

## 4. Implementation Subtasks

- [x] **Red**: Create `tests/ZeroCoolVenue.Tests/Features/Homepage/VenueAdminHomepageTests.cs` covering all 5 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Implement `HomePageEditorModels.cs`, `HomePageImageField.razor`, `HomePageEditorPanel.razor`, `HomePageEditorPanel.razor.css`, `VenueAdminHomepage.razor`, and `/admin/homepage` nav link in `VenueAdminDashboard.razor` (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test`
- [x] **Pass-2 Audit**: Review diff for tenant scoping, `[Authorize(Policy = AppPolicies.RequireVenueAdmin)]`, MIME/size upload checks, and zero `DbContext` leakage (`Risk: High`), mark Slice 18 `Done`, and refresh `.ai/repo-map.md`
