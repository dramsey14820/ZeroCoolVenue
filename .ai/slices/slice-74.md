# Slice 74: Bengali & Devanagari Web Fonts and Spanish Layout Polish (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low` *(adds Google Fonts stylesheet for Bengali/Devanagari scripts, script fallback tokens & non-English long-string layout polish in `app.css` and `LanguageSwitcher.razor.css`, and `dir="ltr"` in `App.razor`; zero changes to `en-US` Oasis visual parity, auth, or DB schema)*
- **Owner / Stage**: Stage 2 (Claude Opus 5.5 High — substituted with Gemini Neon High per user preference) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Claude Sonnet 5.5 High — or Gemini substitute) -> Stage 5 (`verify-slice.ps1 -SkipVisual`) -> Stage 6 (`qwen3:8b` `16384` + `gemma4:e4b`)

---

## 1. Scope & Target Files

### In Scope
- **Bengali & Devanagari Web Fonts (`App.razor` + `app.css` + `LanguageSwitcher.razor.css`)**:
  - Load `Noto Sans Bengali` (`400;500;600;700`), `Noto Serif Bengali` (`500;600;700`), `Noto Sans Devanagari` (`400;500;600;700`), and `Noto Serif Devanagari` (`500;600;700`) via Google Fonts with `display=swap` (automatic `unicode-range` subsetting so English/Spanish visitors download zero extra font bytes while Bengali/Nepali content and native language names `বাংলা` / `नेपाली` render crisply with no tofu boxes).
  - Add `dir="ltr"` on `<html lang="@LanguageContext.CurrentCultureCode" dir="ltr">` in `App.razor`.
  - Define `--font-script-heading` and `--font-script-body` fallback stacks in `wwwroot/css/app.css` (Noto Bengali/Devanagari web fonts + OS fallbacks `Nirmala UI`, `Kohinoor Bangla`, `Kohinoor Devanagari`, serif/sans-serif) and append them to `html, body`, headings, `.btn-luxury`, and `LanguageSwitcher` so even per-tenant `--font-heading`/`--font-body` overrides cleanly fall back to Bengali/Devanagari glyphs.
  - Add script-safe typography rules for `html[lang^="bn"]` and `html[lang^="ne"]` resetting `letter-spacing: normal; text-transform: none;` and providing comfortable `line-height: 1.65` so Bengali matras and Devanagari shirorekha top-bars never split or clip.
- **Spanish & Multilingual Long-String Layout Polish (`app.css` + `LanguageSwitcher.razor.css`)**:
  - Allow `.btn-luxury` to wrap cleanly on narrow viewports (`white-space: normal; text-align: center; line-height: 1.3; max-width: 100%; overflow-wrap: break-word;`) while keeping single-line English desktop parity unchanged.
  - Scope responsive header/CTA spacing adjustments to `html:not([lang="en-US"])` in `app.css` so longer Spanish navigation labels and buttons (`Reservar una visita`, `Verificar disponibilidad`, `Bodas y Eventos`) fit cleanly across mobile (375px), tablet (768px), and desktop (1280px) without overflowing or breaking menus, while keeping English Oasis Grand Hall layout 100% identical to today.
  - Constrain `.site-lang-switcher__trigger` (`max-width: 11.5rem`) with graceful ellipsis truncation on `.site-lang-switcher__current` so long regional native names like `Español (Honduras)` never crowd the header while keeping the dropdown menu full-width (`min-width: 12.5rem; max-width: 18rem;`).
- **Automated Verification (`LocalizationFontsAndLayoutTests.cs`)**:
  - `WebApplicationFactory<Program>` SSR integration tests verifying `<html lang="..." dir="ltr">`, Bengali & Devanagari Google Font links, and UTF-8 rendering of Bengali (`বাংলা`) and Nepali (`नेपाली`) sample content with zero replacement characters (`\uFFFD`).
  - CSS contract tests verifying script fallback tokens, Bengali/Devanagari `letter-spacing: normal` rules, and non-English long-string layout polish rules.
  - bUnit test verifying `LanguageSwitcher` renders native script labels (`English`, `Español`, `বাংলা`, `नेपाली`, `Español (Honduras)`) with valid `hreflang` attributes.

### Out of Scope
- RTL (`dir="rtl"`) layout mirroring (all four initial languages are left-to-right).
- Self-hosting multi-megabyte WOFF2 subsets inside the repository (Google Fonts `unicode-range` + system fallbacks keep repo and page weight minimal).
- Modifying legacy storefront component `.razor.css` files (non-English polish lives in `app.css` and isolated `LanguageSwitcher.razor.css`).

### Target Files
- **Create**:
  - `tests/ZeroCoolVenue.Tests/Features/Localization/LocalizationFontsAndLayoutTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Components/App.razor`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/css/app.css`
  - `src/ZeroCoolVenue.Shared.UI/Layout/LanguageSwitcher.razor.css`

---

## 2. Reference, Contracts & Design Tokens

### Visual & CSS Gate Compliance
- **Route(s)**: `/`, `/es`, `/bn`, `/ne` *(English `/` preserves 100% Oasis reference visual parity; non-English routes apply script fallbacks and long-string polish)*
- **Scope blocks**: Global typography tokens (`app.css`), `App.razor` `<head>` font links, and `LanguageSwitcher.razor.css`
- **Viewports**: mobile 375, tablet 768, desktop 1280
- **Tokens to use** (defined in `wwwroot/css/app.css` for ZC1001–ZC1005):
  - `--font-heading`, `--font-body`, `--font-script-heading`, `--font-script-body`
  - `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-accent-dark`, `--surface-warm`
  - `--space-xs`, `--space-sm`, `--space-md`, `--btn-radius`, `--card-radius`, `--transition-smooth`

---

## 3. Behavior (Gherkin Scenarios)

```gherkin
Feature: Bengali and Devanagari Web Fonts and Spanish Long-String Layout Polish

  Scenario: HTML document loads Bengali and Devanagari web fonts with explicit LTR direction
    Given a venue with en-US, es-US, bn, and ne enabled
    When a visitor requests /, /es, /bn, or /ne
    Then the HTML root element sets dir="ltr" and the active lang attribute
    And the document head includes Noto Sans/Serif Bengali and Noto Sans/Serif Devanagari font stylesheets with display=swap

  Scenario: Bengali and Nepali sample content renders cleanly in native script without glyph corruption
    Given a venue with Bengali and Nepali content translations published
    When a visitor requests /bn/about and /ne/about
    Then the rendered HTML contains the Bengali and Devanagari Unicode strings intact with no replacement characters
    And global CSS appends --font-script-heading and --font-script-body fallbacks and resets letter-spacing to normal for bn and ne

  Scenario: Longer Spanish labels and regional language names fit cleanly without overflowing menus or buttons
    Given a venue with es-US and es-HN ("Español (Honduras)") enabled
    When the language switcher and storefront buttons render
    Then LanguageSwitcher truncates overly long trigger labels gracefully with ellipsis while keeping menu options readable
    And .btn-luxury and non-English header navigation allow safe wrapping and compact spacing without altering en-US Oasis layout
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice 74 scoped (`slice-74.md`, `Type: UI`, `Risk: Low`, font stacks, script typography, Spanish layout polish, Gherkin scenarios)
- [x] **Stage 3 (Red)**: Generate failing tests (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Stage 4 (Green)**: Update `App.razor`, `app.css`, and `LanguageSwitcher.razor.css`
- [x] **Stage 5 (Verify)**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-74.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Stage 6 (Review & Commit)**: Pass-1 local reviews (`Review` `qwen3:8b` + `Review2` `gemma4:e4b` at `16384`), commit `slice-74`, and refresh `.ai/repo-map.md`
