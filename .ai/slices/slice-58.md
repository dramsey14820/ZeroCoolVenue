# Slice 58: ZeroCoolVenue Platform Root Landing Page & Platform Shell (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(adds one optional, defaulted property to the existing `TenantThemeSnapshot` record; no new `I*Service`, no auth/data/endpoint/host changes)*
- **Track**: Standard UI pipeline — the platform root has **no reference site**, so run `verify-slice.ps1 -SlicePath .ai\slices\slice-58.md -SkipVisual` (build `-warnaserror`, tests, CSS checks ZC1001–ZC1005), then the Playwright regression check on the **locked Oasis reference routes** (`.ai\ui\verify-ui.ps1`) to prove `localhost` / tenant hosts are unchanged. Logic retry cap (2) applies.
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`, bUnit) -> Stage 4 Green (Claude Sonnet 5.5 High) -> Stage 5 (`verify-slice.ps1 -SkipVisual` + locked-route regression, `qwen3.5:9b`/`qwen3:8b` max 2 + Expert Fix) -> Stage 6 (`qwen3:8b` `16384` Pass-1; Pass-2 deferred per `Risk: Low`)

---

## 1. Scope & Target Files

### In Scope
- **Platform-root signal to Shared.UI (`TenantThemeSnapshot`, `TenantContextThemeService`)**:
  - Append `bool IsPlatformRoot = false` as the **last** positional parameter of `TenantThemeSnapshot` (after `FaviconUrl`) — existing call sites stay source-compatible.
  - `TenantContextThemeService.PlatformTheme` sets `IsPlatformRoot: true`; `FallbackTheme` and tenant themes keep the default `false`.
- **Platform shell (`MainLayout`)**:
  - When `_theme?.IsPlatformRoot == true`: render `<div class="platform-shell" style="@ThemeCssBuilder.BuildShellStyle(_theme)">` containing `<PlatformHeader />`, `<main class="platform-main">@Body</main>`, `<PlatformFooter />`.
  - In platform mode do **not** call `IHomePageService.GetPublicHomePageAsync` and do **not** render `SiteHeader`, the mobile drawer/backdrop, or `SiteFooter` (no venue nav, no `/book-a-tour`, no tenant address).
  - Tenant / `localhost` rendering (`venue-shell`, route classes, drawer, footer) stays **byte-for-byte identical**.
- **Platform header (`Layout/PlatformHeader`)**: `<header class="platform-header" data-testid="platform-header">` with brand link `/` (`ZeroCoolVenue` wordmark, `--font-heading`), in-page anchor nav (`#features`, `#how-it-works`, `#contact`) inside `<nav aria-label="Platform navigation">`, a `Sign In` link to `/login`, and a primary `.btn-luxury` `Request a Demo` link to `#contact`. Wraps to two rows ≤ 720px (no JS drawer).
- **Platform footer (`Layout/PlatformFooter`)**: `<footer class="platform-footer" data-testid="platform-footer">` with wordmark, one-line description, links (`/login`, `mailto:hello@zerocoolvenue.com`), and `© {DateTime.UtcNow.Year} ZeroCoolVenue. All rights reserved.`
- **Landing page (`Features/Platform/PlatformLanding`)** — four bands, pure CSS Grid/Flexbox, tokens only:
  1. **Hero** `section[data-testid=platform-hero]`, `aria-labelledby="platform-hero-heading"`: `.eyebrow` `White-Label Venue Platform`, `h1#platform-hero-heading` `Your venue's website, bookings, and payments — beautifully branded.`, lead paragraph, actions: `.btn-luxury` `Request a Demo` -> `mailto:hello@zerocoolvenue.com?subject=ZeroCoolVenue%20Demo`, `.btn-luxury.btn-luxury--outline` `Sign In` -> `/login`.
  2. **Features** `section#features` with `h2`, grid of **6** `article[data-testid=platform-feature]` cards (each `h3` + `p`): Branded Storefront, Tour Booking, Inquiry & Reservation Pipeline, Online Payments, Calendar Sync, Custom Domains. Grid: 3 cols ≥ 1024px, 2 cols ≥ 640px, 1 col below.
  3. **How it works** `section#how-it-works` with `h2` and `ol.platform-steps` of **3** `li` steps (Launch your branded site · Connect booking, calendar & payments · Go live on your own domain).
  4. **Contact CTA** `section#contact[data-testid=platform-cta]` on `--brand-primary` background with `h2`, short copy, `.btn-luxury.btn-luxury--gold` `Email hello@zerocoolvenue.com` (mailto).
  - `<PageTitle>ZeroCoolVenue | White-Label Websites &amp; Booking for Event Venues</PageTitle>` + `<HeadContent><meta name="description" ...></HeadContent>`; **no** `StorefrontSeoHead` / EventVenue JSON-LD.
- **Home routing (`Features/Storefront/Home/Home.razor`)**: resolve `_theme` first; if `_theme.IsPlatformRoot`, render `<PlatformLanding />` and **skip** `IHomePageService` and `IStorefrontCatalogService` calls. Otherwise unchanged.
- **Imports**: add `@using ZeroCoolVenue.Shared.UI.Features.Platform` to `_Imports.razor`.

### Out of Scope
- Live DNS `CNAME`/`TXT` verification and SuperAdmin domain-verification UI (**Slices 59–60**).
- Lead-capture form / demo-request endpoint (mailto only), pricing page, marketing CMS.
- Any change to `TenantResolutionMiddleware` path filtering, `/superadmin` UI, auth, DTOs other than the one snapshot flag, endpoints, or DB.
- Restyling `Login` / `AccessDenied` (they inherit the platform shell automatically via `MainLayout`).
- `app.css` token additions (use existing tokens only; local custom properties in the `.razor.css` are allowed).

### Target Files
> Edit or create ONLY these files:
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Layout/PlatformHeader.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/PlatformHeader.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Layout/PlatformFooter.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/PlatformFooter.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Platform/PlatformLanding.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Platform/PlatformLanding.razor.css`
  - `tests/ZeroCoolVenue.Tests/Features/Platform/PlatformLandingTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/TenantThemeSnapshot.cs`
  - `src/ZeroCoolVenue.Web/Features/Theming/TenantContextThemeService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css` *(only if `.platform-shell` / `.platform-main` need layout rules)*
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor`

> All Slice 58 tests (MainLayout platform/tenant shell, Home routing, PlatformLanding, theme-service flag) live in the single new `PlatformLandingTests.cs` so Stage 3 fits the local `8192` window. Existing `MainLayoutTests.cs` / `HomeTests.cs` / `PlatformRootAndSubdomainTests.cs` are regression-only and must stay green unchanged.

---

## 2. Contract Change

```csharp
// TenantThemeSnapshot.cs — append as the final positional parameter
public sealed record TenantThemeSnapshot(
    /* ...existing parameters unchanged... */
    string? LogoUrl = null,
    string? FaviconUrl = null,
    bool IsPlatformRoot = false);
```

No new interfaces, DTOs, endpoints, or SQL.

---

## 3. Reference, Tokens & CSS Gate

- **Route(s)**: `/` on a Platform Root host (`www.zerocoolvenue.com`, `zerocoolvenue.localtest.me`) — **no reference capture** → `-SkipVisual`.
- **Regression lock**: `/` and all locked Oasis routes on `localhost:5099` must remain green in `.ai\ui\verify-ui.ps1`.
- **Viewports** (manual check): 375 / 768 / 1280.
- **Allowed design tokens (ZC1004)**:
  - Colors: `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-light`, `--brand-accent-dark`, `--brand-text`, `--brand-text-soft`, `--surface-warm`
  - Typography: `--font-heading`, `--font-body`
  - Layout & radii: `--container-max`, `--header-height`, `--card-radius`, `--btn-radius`, `--space-xs`, `--space-sm`, `--space-md`, `--space-lg`, `--space-xl`, `--transition-smooth`
  - Shared utilities: `.eyebrow`, `.btn-luxury`, `.btn-luxury--gold`, `.btn-luxury--outline`
- **Gate rules**: ZC1001 (no inline styles except the existing `MainLayout` theme-var `style` pattern reused for `.platform-shell`), ZC1002 (no hex; use `color-mix(in srgb, var(--x) N%, transparent)`), ZC1003 (no px spacing/radius; use `var(--space-*)` / `rem`), ZC1004, ZC1005. Interactive targets `min-height: 44px`; visible `:focus-visible`; honour `prefers-reduced-motion` (hover lifts only).

---

## 4. Behavior (Gherkin for bUnit / xUnit)

```gherkin
Feature: ZeroCoolVenue platform root landing

  Scenario: MainLayout renders the platform shell on the platform root
    Given ITenantThemeService returns a theme with IsPlatformRoot = true and VenueName "ZeroCoolVenue"
    When MainLayout renders
    Then ".platform-shell", "[data-testid='platform-header']" and "[data-testid='platform-footer']" are present
    And the header contains a link to "/login" and no link to "/book-a-tour"
    And ".venue-shell", "#site-mobile-drawer" and the venue SiteFooter are absent
    And IHomePageService.GetPublicHomePageAsync is never called

  Scenario: MainLayout keeps the venue shell for tenant hosts
    Given ITenantThemeService returns the Oasis theme (IsPlatformRoot = false)
    When MainLayout renders on "/"
    Then ".venue-shell.is-home", "#site-mobile-drawer" are present and ".platform-shell" is absent

  Scenario: Home renders the platform landing without tenant service calls
    Given ITenantThemeService returns a theme with IsPlatformRoot = true
    When Home renders
    Then "[data-testid='platform-hero']" is present and ".luxury-home" is absent
    And IHomePageService.GetPublicHomePageAsync and IStorefrontCatalogService.GetStorefrontSnapshotAsync are never called

  Scenario: PlatformLanding renders hero, six features, three steps and contact CTA
    When PlatformLanding renders
    Then "h1#platform-hero-heading" and a hero ".eyebrow" are present
    And the hero has a ".btn-luxury" mailto link and a ".btn-luxury.btn-luxury--outline" link to "/login"
    And there are exactly 6 "[data-testid='platform-feature']" each containing an "h3"
    And "ol.platform-steps" contains exactly 3 "li"
    And "section#contact[data-testid='platform-cta']" contains a mailto link to "hello@zerocoolvenue.com"

  Scenario: Theme service flags only the platform theme
    Given a TenantContext after SetPlatformRoot()
    Then TenantContextThemeService returns IsPlatformRoot = true
    And for a resolved tenant (or the fallback theme) IsPlatformRoot = false
```

---

## 5. Subtasks

- [x] **Stage 2 (Spec)**: Slice 58 scoped (platform flag, shell, header/footer, landing, Home routing, tests)
- [x] **Stage 3 (Red)**: `.\.ai\run-stage.ps1 -Stage Tests -SlicePath .ai\slices\slice-58.md -AllowedPaths tests/ZeroCoolVenue.Tests/Features/Platform/PlatformLandingTests.cs -Apply`; confirm failing for the expected reason *(2 local `qwen2.5-coder:7b` passes, merged + bUnit-API fixes in chat; Red = CS0234 `Features.Platform` missing)*
- [x] **Stage 4 (Green)**: Implemented target files (tokens only, Grid/Flexbox; run on Gemini High per user selection)
- [x] **Stage 5 (Verify & Repair)**: `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-58.md -SkipVisual` green on attempt 1 + `.\.ai\ui\verify-ui.ps1 -SkipBuild` (`stylelint` 52 files green, `regressions=0` on all 16 Oasis routes)
- [x] **Stage 6 Pass-1**: `run-stage.ps1 -Stage Review` (`qwen3:8b`, 0 High) + `Review2` (fallback `qwen3.5:4b`, 0 High) with `-IncludeUiRules`
- [x] **Stage 6 Pass-2**: deferred (Risk: Low, zero Stage 5 escalations)
- [x] **Commit & map**: `git commit -m "feat(slice-58): platform root landing page and shell"`; `.\.ai\update-repo-map.ps1`

## 6. Budget

- Local iterations ≤ 5; stalled -> one T2 escalation (`escalation-brief` skill), then `lessons.md` entry.
