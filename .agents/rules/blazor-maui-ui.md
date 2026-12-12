# Blazor Server & .NET MAUI Blazor Hybrid UI Standards

Load this rule file whenever a vertical slice creates or modifies UI components, CSS, platform hosts, or desktop packaging.

## 1. Shared UI & Host Architecture

- **Single Shared UI (`*.Shared.UI` Razor Class Library)**:
  - All pages, reusable components (`.razor`), code-behind files (`.razor.cs`), and isolated stylesheets (`.razor.css`) live in the shared RCL.
  - Both hosts render the exact same components:
    - **`*.Web`**: ASP.NET Core Blazor Server (`InteractiveServer`).
    - **`*.Maui`**: `.NET MAUI Blazor Hybrid` (`BlazorWebView`) targeting **Windows Desktop** and **Android**.
- **No MAUI XAML Feature Screens**:
  - Keep MAUI XAML strictly limited to the minimal `MainPage.xaml` / `BlazorWebView` host shell. Never build feature screens in XAML.
- **Strict Service Abstraction**:
  - Razor components MUST inject `I*Service` interfaces (registered per host in DI).
  - Never inject `DbContext`, `IDbConnection`, Dapper, raw `HttpClient`, or Windows/Android platform APIs directly into `.razor` components.
  - Keep components thin: delegate business logic and state orchestration to services or slice handlers.

## 2. CSS Grid & Flexbox Styling Standards

- **Layout Primitives**:
  - Use **CSS Grid** (`display: grid`) for 2D page shells, dashboards, forms, and card grids (`grid-template-columns`, `gap`, `auto-fit` / `minmax()`).
  - Use **CSS Flexbox** (`display: flex`) for 1D alignment: navbars, toolbars, button groups, and vertical/horizontal stacks.
- **CSS Isolation & Design Tokens**:
  - Co-locate component styles in `ComponentName.razor.css` (Blazor CSS isolation).
  - Define shared colors, spacing, typography, and radii as CSS custom properties (`--color-*`, `--space-*`) in the shared stylesheet (`wwwroot/css/app.css`).
  - Avoid Bootstrap, Tailwind, or inline `style="..."` attributes unless explicitly required by a slice.
- **Mobile-First Responsive Design (Android + Desktop)**:
  - Design layouts mobile-first so every screen works cleanly on narrow Android portrait viewports and scales up cleanly to wide Windows desktop monitors using `@media` queries and responsive Grid tracks.
  - Respect safe touch targets (`min-height: 44px`) for interactive controls on Android.

## 3. Windows Desktop (WiX MSI) & Android Guardrails

- **WiX-Compatible Unpackaged Windows Build**:
  - Configure the MAUI project for unpackaged Windows deployment (`<WindowsPackageType>None</WindowsPackageType>` and `<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>`, conditioned on the Windows TFM) so output can be harvested cleanly into a **WiX Toolset v7** MSI installer.
  - **Never** call MSIX-only APIs (e.g., `Windows.ApplicationModel.Package.Current`, `ApplicationData.Current`).
  - **Never** write logs, databases, WebView2 profiles, or user settings into the installation directory (`Program Files`). Always use `Environment.SpecialFolder.LocalApplicationData` or `CommonApplicationData`.
  - In `Platforms/Windows/App.xaml.cs` (before `InitializeComponent()`), redirect `WEBVIEW2_USER_DATA_FOLDER` to `%LOCALAPPDATA%\<AppId>\WebView2` (and keep `BlazorWebViewInitializing` in `MainPage.xaml.cs` as defense-in-depth) so per-machine installs never render a blank window.
  - For full WiX v7 `.wixproj`, `Package.wxs`, guardrail tests (`WindowsPackagingTests.cs`), and per-machine runtime setup instructions, follow `.agents/rules/wix-maui-packaging.md`.
- **Android Compatibility**:
  - Avoid Windows-only file path assumptions (use `Path.Combine`), and wrap any platform-specific capability (file picker, camera, notifications) behind a shared interface in `*.Shared.UI` with per-host implementations.

## 4. Razor Component Testing (`bUnit`)

- Use **`bUnit`** alongside `xUnit`, `FluentAssertions`, and `NSubstitute` to test Razor components in `*.Shared.UI`.
- Register mocked `I*Service` dependencies via `Services.AddSingleton(mockService)` and assert rendered markup, user interactions, and service calls without requiring a running browser or emulator.


## 5. Visual Fidelity to a Production Reference *(Only When Enabled)*

> **Conditional**: Apply this section **only** when `.ai/ui/ui.config.json` has `"enabled": true` with an accessible `"referenceUrl"` (or an existing `.ai/ui/reference/manifest.json`). When building greenfield UI with **no** reference website, skip Playwright capture/comparison tasks and rely on Sections 1–4 above (`CSS Grid`/`Flexbox` + `bUnit`).

When a reference site is enabled, it is captured by `.ai/ui/capture-reference.ps1` and checked by `.ai/ui/verify-ui.ps1`; follow the `ui-fidelity` skill. Rules for generated UI code:

- **Values come from the reference.** Use the `expected` values in `.ai/last-ui-diff.txt` and the tokens in `wwwroot/css/app.css` (generated from `tokens.css`). Never "improve" spacing, colors, or type.
- **Tokens first.** If a custom property (`var(--space-6)`) equals the needed value exactly, use it; otherwise use the literal value.
- **CSS isolation**: styles in `Component.razor.css` reach only that component's own markup. Use `::deep` for child-component markup. Put global resets, `@font-face` (generated `fonts.css`) and tokens in `wwwroot/css/app.css`.
- **No template leftovers**: no Bootstrap, no default `app.css`/`MainLayout.razor.css` rules that alter spacing, fonts, or `h1:focus`.
- **Testability hooks**: add `data-testid="<kebab-name>"` to landmark elements and interactive controls (hero title, primary button, nav, cards, footer).
- **Fonts self-hosted** in `wwwroot/fonts` (never a CDN) so WebView2/Android render the same as the reference.
- **Viewport**: `100dvh` instead of `100vh`; honor `env(safe-area-inset-*)` on MAUI/Android.
- **No inline `style=""`**; no `!important` unless the reference itself requires it.
- **Scope discipline**: edit only the files listed in the slice's *Target Files*; the loop refuses writes elsewhere.
