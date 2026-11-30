# Slice 14: Android Companion Web-Wrapper App (`ZeroCoolVenue.Android`)

- **Status**: `Done`
- **Risk**: `High` *(Adds new `.NET 10 MAUI` Android host project `ZeroCoolVenue.Android`, `AndroidManifest.xml`, WebView navigation & scheme security policy `VenueWebViewPolicy`, and solution wiring in `ZeroCoolVenue.slnx` -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3-5 (Implementation & Verification) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Add `VenueWebViewPolicy` (`src/ZeroCoolVenue.Shared.UI/Features/Mobile/VenueWebViewPolicy.cs`) providing deterministic, cross-platform URL/navigation classification for the Android WebView wrapper:
  - Normalizes and validates the configured base venue URL (`https://...`, or `http://10.0.2.2:...` / `http://localhost:...` for local emulator/dev).
  - `EvaluateNavigation(Uri targetUri, Uri baseVenueUri)`:
    - Returns `AllowInWebView` for same-origin venue URLs (matching host/scheme/port) and trusted platform subdomains (`*.zerocoolvenue.com`).
    - Returns `OpenExternally` for safe external links (`https://` third-party such as Stripe Checkout, `mailto:`, `tel:`).
    - Returns `Block` for dangerous or unsupported schemes (`javascript:`, `file:`, `data:`, `content:`, `intent:`, or cleartext `http://` to non-local hosts).
- Create `.NET 10 MAUI` Android-only companion app `src/ZeroCoolVenue.Android/`:
  - `ZeroCoolVenue.Android.csproj` targeting **`net10.0-android` only** (`<UseMaui>true</UseMaui>`, `<SupportedOSPlatformVersion>24.0</SupportedOSPlatformVersion>`, no Windows/iOS/MacCatalyst targets).
  - `MauiProgram.cs`, `App.xaml` / `App.xaml.cs`, `AppShell.xaml` / `AppShell.xaml.cs`.
  - Minimal `MainPage.xaml` / `MainPage.xaml.cs` hosting a full-screen `WebView` with:
    - Navigation security enforcement via `VenueWebViewPolicy.EvaluateNavigation(...)` (keeping venue routes inside WebView, launching `mailto:`/`tel:`/external HTTPS via `Launcher.Default.OpenAsync`, and cancelling blocked schemes).
    - Android hardware Back-button support (`OnBackButtonPressed` -> `WebView.GoBack()` when `CanGoBack`).
    - Lightweight offline/load-error banner with Retry button.
  - `Platforms/Android/MainApplication.cs`, `Platforms/Android/MainActivity.cs`, `Platforms/Android/AndroidManifest.xml` (with `INTERNET` & `ACCESS_NETWORK_STATE` permissions and `usesCleartextTraffic="false"` by default).
- Register `src/ZeroCoolVenue.Android/ZeroCoolVenue.Android.csproj` in `ZeroCoolVenue.slnx`.
- Add unit & architectural guardrail tests in `tests/ZeroCoolVenue.Tests/Features/Mobile/AndroidWrapperTests.cs`.

### Out of Scope
- Native Android XAML feature screens (strictly prohibited by `.agents/rules/blazor-maui-ui.md`; all feature screens live in `ZeroCoolVenue.Shared.UI` served by `ZeroCoolVenue.Web`).
- Windows desktop / WiX MSI packaging, iOS/MacCatalyst targets, and Google Play Store signing/publishing automation.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Mobile/VenueWebViewPolicy.cs`
  - `src/ZeroCoolVenue.Android/ZeroCoolVenue.Android.csproj`
  - `src/ZeroCoolVenue.Android/MauiProgram.cs`
  - `src/ZeroCoolVenue.Android/App.xaml` & `App.xaml.cs`
  - `src/ZeroCoolVenue.Android/AppShell.xaml` & `AppShell.xaml.cs`
  - `src/ZeroCoolVenue.Android/MainPage.xaml` & `MainPage.xaml.cs`
  - `src/ZeroCoolVenue.Android/Platforms/Android/MainApplication.cs`
  - `src/ZeroCoolVenue.Android/Platforms/Android/MainActivity.cs`
  - `src/ZeroCoolVenue.Android/Platforms/Android/AndroidManifest.xml`
  - `tests/ZeroCoolVenue.Tests/Features/Mobile/AndroidWrapperTests.cs`
- **Modify**:
  - `ZeroCoolVenue.slnx` *(add `src/ZeroCoolVenue.Android/ZeroCoolVenue.Android.csproj` under `/src/`)*

---

## 2. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Android Companion Web-Wrapper App (ZeroCoolVenue.Android)

  Scenario: VenueWebViewPolicy allows same-origin venue routes inside WebView and opens external HTTPS, tel, and mailto links externally
    Given base venue URL "https://oasisgrandhall.com"
    When EvaluateNavigation is called for "https://oasisgrandhall.com/book-a-tour"
    Then the decision is AllowInWebView
    When EvaluateNavigation is called for "https://checkout.stripe.com/c/pay/cs_123", "tel:+14055550100", or "mailto:events@oasisgrandhall.com"
    Then the decision is OpenExternally

  Scenario: VenueWebViewPolicy blocks dangerous schemes and untrusted cleartext HTTP URLs
    Given base venue URL "https://oasisgrandhall.com"
    When EvaluateNavigation is called for "javascript:alert(1)", "file:///etc/passwd", "data:text/html,hi", or "http://evil.example.com"
    Then each decision is Block

  Scenario: Local Android emulator URL (10.0.2.2) is accepted as a valid dev base URL
    Given base venue URL "http://10.0.2.2:5000"
    When EvaluateNavigation is called for "http://10.0.2.2:5000/portal"
    Then the decision is AllowInWebView

  Scenario: ZeroCoolVenue.Android project targets net10.0-android only with minimal WebView shell and secure AndroidManifest
    Given ZeroCoolVenue.Android.csproj, MainPage.xaml, and AndroidManifest.xml
    When architectural guardrail tests inspect the Android project files
    Then TargetFrameworks contains only "net10.0-android" (no Windows or WiX targets)
    And AndroidManifest.xml declares INTERNET permission and disables cleartext traffic by default
    And MainPage.xaml hosts a WebView without duplicating feature screens in XAML
```

---

## 4. Implementation Subtasks

- [x] **Shared Policy**: Implement `VenueWebViewPolicy` in `ZeroCoolVenue.Shared.UI`
- [x] **Android Host**: Create `ZeroCoolVenue.Android` (`net10.0-android`) MAUI web-wrapper shell and add to `ZeroCoolVenue.slnx`
- [x] **Tests**: Add `AndroidWrapperTests` covering all 4 Gherkin scenarios
- [x] **Verify & Audit**: Pass `dotnet build -warnaserror` (all 4 projects including `net10.0-android`, 0 warnings/0 errors), `dotnet test` (103/103 passing), Stage 6 audit (**PASS**), mark Slice 14 `Done`, and refresh `.ai/repo-map.md`
