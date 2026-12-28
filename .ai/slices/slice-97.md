# Slice 97: Venue Admin Draft/Preview/Publish Toolbar, Authenticated Preview Banner & 10-Version History UI

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(consumes Slice 96's audited `ISitePublishingService` and `ISitePreviewContext`; pure Razor + token CSS; verified by bUnit + deterministic CSS checks ZC1001–ZC1005)*
- **Owner / Stage**: Stage 2 (UI Mini-Spec) -> Stage 3 (Local Ollama Tests) -> Stage 4 (UI Implementation) -> Stage 5 (Build/CSS/Test Gate) -> Stage 6 (Pass-1 Local Review)

---

## 1. Scope & Target Files

### In Scope
- Create reusable `<SitePublishingToolbar />` (`SitePublishingToolbar.razor` + `SitePublishingToolbar.razor.css`) showing live/draft status badge, version count (`N / 10`), **Preview Draft Site** (`/?preview=true`), **Publish Draft** (with optional version note), **Discard Draft**, and **Version History** (`/admin/versions`) link.
- Embed `<SitePublishingToolbar />` inside `VenueAdminNav.razor` (conditionally rendered when `ISitePublishingService` is registered, so existing bUnit tests remain unaffected) and add a **Draft & Versions** (`<NavLink href="@AdminHref("/admin/versions")">`) tab.
- Add opt-in **Save as Draft (preview before publishing)** checkbox toggle on `/admin` (`VenueAdminDashboard.razor`), `/admin/homepage` (`VenueAdminHomepage.razor`), and `/admin/design` (`VenueAdminDesignStudio.razor`) that routes saves to `ISitePublishingService.SaveDraftAsync(...)` when checked while keeping existing direct-save behavior as default.
- Upgrade `MainLayout.razor` to detect `ISitePreviewContext` (`IsPreviewActive && HasDraft`) and display a site-wide authenticated preview banner (`data-testid="site-preview-banner"`) with quick links to `/admin/versions`, `/admin/design`, and `/?preview=false`, while preserving existing `data-testid="nav-preview-banner"` behavior when only navigation preview is active.
- Create `/admin/versions` (`VenueAdminVersions.razor` + `VenueAdminVersions.razor.css`, `@attribute [Authorize(Policy = AppPolicies.RequireVenueReadOnly)]`, `@rendermode InteractiveServer`) displaying site status, draft publish/discard/preview actions, the rolling 10-version history list (`GetVersionsAsync`), expandable version details (`GetVersionDetailAsync`), and non-destructive version restore (`RestoreVersionAsync`) with inline confirmation.
- Enforce pure CSS Grid/Flexbox using `wwwroot/css/app.css` design tokens only (zero inline styles, zero raw hex/px-spacing literals, zero Bootstrap/Tailwind classes).

### Out of Scope
- Modifying `ISitePublishingService` backend logic or schema (completed in Slice 96).
- Self-registered venue onboarding flow (covered in Slice 99).

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/SitePublishing/SitePublishingToolbar.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/SitePublishing/SitePublishingToolbar.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/SitePublishing/VenueAdminVersions.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/SitePublishing/VenueAdminVersions.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/SitePublishing/Slice97SitePublishingUiTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminNav.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/VenueAdmin/VenueAdminDashboard.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Homepage/VenueAdminHomepage.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/VenueAdminDesignStudio.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor` *(add `@using ZeroCoolVenue.Shared.UI.Features.SitePublishing`)*

---

## 2. Component & Contract Notes

### Services Used
- `ISitePublishingService` (`GetStatusAsync`, `SaveDraftAsync`, `DiscardDraftAsync`, `PublishDraftAsync`, `GetVersionsAsync`, `GetVersionDetailAsync`, `RestoreVersionAsync`)
- `ISitePreviewContext` (`IsPreviewActive`, `HasDraft`)

### Design Tokens (`wwwroot/css/app.css`)
- Colors: `var(--brand-primary)`, `var(--brand-secondary)`, `var(--brand-accent)`, `var(--brand-text)`, `var(--brand-text-soft)`, `var(--surface-warm)`, `var(--brand-error)`
- Typography: `var(--font-heading)`, `var(--font-body)`
- Spacing & Radii: `var(--space-xs)`, `var(--space-sm)`, `var(--space-md)`, `var(--space-lg)`, `var(--space-xl)`, `var(--card-radius)`, `var(--btn-radius)`

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Venue Admin Draft, Preview, Publish & 10-Version History UI

  Scenario: SitePublishingToolbar shows draft status, preview link, and publishes or discards draft
    Given an authenticated VenueAdmin viewing an admin page with HasUnpublishedDraft = true and 3 saved versions
    When SitePublishingToolbar renders
    Then it displays the "Draft Changes Pending" status badge, "3 / 10 versions", a Preview Draft link to "/?preview=true", and a Version History link to "/admin/versions"
    When the admin enters a version note "Autumn Palette" and clicks Publish Draft
    Then ISitePublishingService.PublishDraftAsync is called with label "Autumn Palette" and the status updates to "Live & Published"
    When HasUnpublishedDraft is true and the admin clicks Discard Draft
    Then ISitePublishingService.DiscardDraftAsync is called and the draft badge clears

  Scenario: VenueAdminVersions lists up to 10 versions, expands details, and restores a previous version non-destructively
    Given ISitePublishingService.GetVersionsAsync returns versions v2 ("Spring Refresh") and v1 ("Initial published version")
    When VenueAdminVersions renders at "/admin/versions"
    Then both versions are displayed with version number, label, author, primary color, fonts, and media item count
    When the admin clicks Inspect Details on v1
    Then ISitePublishingService.GetVersionDetailAsync is called and displays the venue name, timezone, and media count from v1
    When the admin clicks Restore on v1 and confirms
    Then ISitePublishingService.RestoreVersionAsync is called with v1's ID and displays a success banner confirming non-destructive restore

  Scenario: Save as Draft toggle on Design Studio and Homepage routes saves to ISitePublishingService.SaveDraftAsync
    Given VenueAdminDesignStudio renders with ISitePublishingService registered
    When the admin enables the "Save as Draft (preview before publishing)" toggle and saves style changes
    Then ISitePublishingService.SaveDraftAsync is invoked with the updated HomePageStyle and IHomePageService.UpdateAdminStyleAsync is not called

  Scenario: MainLayout renders authenticated site-draft preview banner when ISitePreviewContext is active with a draft
    Given ISitePreviewContext reports IsPreviewActive = true and HasDraft = true
    When MainLayout renders a venue storefront route
    Then it displays the site-wide preview banner (data-testid="site-preview-banner") with links to "/admin/versions" and "/?preview=false"
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate bUnit tests in `Slice97SitePublishingUiTests.cs` (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Implement `SitePublishingToolbar`, `VenueAdminVersions`, `VenueAdminNav`, `VenueAdminDashboard`, `VenueAdminHomepage`, `VenueAdminDesignStudio`, `MainLayout`, and `_Imports.razor`
- [x] **Verify**: Pass Release build (`-warnaserror`), `verify-slice.ps1 -CssChecksOnly` (ZC1001–ZC1005), and full test suite
- [x] **Pass-1 Review**: Run local `qwen3:8b` / `gemma4:e4b` review (`num_ctx: 16384`) on `git diff --staged`
