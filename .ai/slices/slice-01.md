# Slice 01: Walking Skeleton (.NET 10 Solution, Blazor Shell & Health Endpoint)

- **Status**: `Done`
- **Risk**: `High` *(Establishes solution layout, explicit `Program.Main`, `ITenantThemeService` contract, Blazor SSR/Interactive host, and test harness -> requires Stage 6 Pass-2 Gemini audit)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Pin `.NET 10` LTS via `global.json` and create `ZeroCoolVenue.slnx` containing `ZeroCoolVenue.Shared.UI`, `ZeroCoolVenue.Web`, and `ZeroCoolVenue.Tests`.
- Implement `ZeroCoolVenue.Web` with explicit `public class Program` + `public static void Main(string[] args)` (no top-level statements), Blazor Web App (SSR + InteractiveServer), and `GET /api/health` using injected `TimeProvider`.
- Implement `ZeroCoolVenue.Shared.UI` with `ITenantThemeService`, `TenantThemeSnapshot`, pure CSS Grid/Flexbox mobile-first `MainLayout.razor`, `Home.razor` (`/`), and base CSS custom property tokens (`wwwroot/css/app.css`).
- Verify end-to-end build (`dotnet build -warnaserror`) and tests (`xUnit` + `FluentAssertions` + `NSubstitute` + `bUnit` + `WebApplicationFactory<Program>`).

### Out of Scope
- PostgreSQL / EF Core persistence and `TenantResolutionMiddleware` (Slice 02).
- ASP.NET Core Identity, login, and role authorization (Slice 03).
- Android companion wrapper project `ZeroCoolVenue.Android` (Slice 14).
- MailDev SMTP / ACS Email & SMS providers (Slice 08).

### Target Files
- **Create**:
  - `global.json`
  - `ZeroCoolVenue.slnx`
  - `src/ZeroCoolVenue.Shared.UI/ZeroCoolVenue.Shared.UI.csproj`
  - `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/ITenantThemeService.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Theming/TenantThemeSnapshot.cs`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Home/Home.razor.css`
  - `src/ZeroCoolVenue.Shared.UI/wwwroot/css/app.css`
  - `src/ZeroCoolVenue.Web/ZeroCoolVenue.Web.csproj`
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Web/appsettings.json`
  - `src/ZeroCoolVenue.Web/Features/Health/GetHealth/HealthEndpoint.cs`
  - `src/ZeroCoolVenue.Web/Features/Theming/DefaultTenantThemeService.cs`
  - `src/ZeroCoolVenue.Web/Components/App.razor`
  - `src/ZeroCoolVenue.Web/Components/Routes.razor`
  - `src/ZeroCoolVenue.Web/Components/_Imports.razor`
  - `tests/ZeroCoolVenue.Tests/ZeroCoolVenue.Tests.csproj`
  - `tests/ZeroCoolVenue.Tests/Features/Health/GetHealth/HealthEndpointTests.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Storefront/Home/HomeTests.cs`
  - `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`

---

## 2. Data Contracts / Interfaces / Project Configuration

### Required SDK & Package Versions
- `global.json`: `sdk.version = "10.0.404"`, `rollForward = "latestFeature"`.
- All `.csproj` files target `<TargetFramework>net10.0</TargetFramework>` (inheriting `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors`, and `AnalysisLevel` from root `Directory.Build.props`).
- `ZeroCoolVenue.Shared.UI.csproj` (`Sdk="Microsoft.NET.Sdk.Razor"`):
  - `Microsoft.AspNetCore.Components.Web` (`10.0.*`)
- `ZeroCoolVenue.Web.csproj` (`Sdk="Microsoft.NET.Sdk.Web"`):
  - ProjectReference to `..\ZeroCoolVenue.Shared.UI\ZeroCoolVenue.Shared.UI.csproj`
- `ZeroCoolVenue.Tests.csproj` (`Sdk="Microsoft.NET.Sdk"`):
  - `Microsoft.NET.Test.Sdk` (`17.13.0`)
  - `xunit` (`2.9.3`)
  - `xunit.runner.visualstudio` (`2.8.2`)
  - `FluentAssertions` (`7.2.0`)
  - `NSubstitute` (`5.3.0`)
  - `bunit` (`1.40.0`) + `AngleSharp` (`1.5.0` to resolve `NU1902`)
  - `Microsoft.AspNetCore.Mvc.Testing` (`10.0.*`)
  - ProjectReferences to `ZeroCoolVenue.Shared.UI` and `ZeroCoolVenue.Web`

### Required Namespaces
- `using Bunit;`
- `using FluentAssertions;`
- `using Microsoft.AspNetCore.Components;`
- `using Microsoft.AspNetCore.Mvc.Testing;`
- `using Microsoft.Extensions.DependencyInjection;`
- `using NSubstitute;`
- `using System.Net;`
- `using System.Net.Http.Json;`
- `using Xunit;`

### DTOs & Contracts
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Theming;

public sealed record TenantThemeSnapshot(
    string VenueName,
    string Tagline,
    string PrimaryColor,
    string SecondaryColor,
    string AccentColor,
    string TextColor,
    string HeadingFont,
    string BodyFont);

public interface ITenantThemeService
{
    Task<TenantThemeSnapshot> GetCurrentThemeAsync(CancellationToken cancellationToken = default);
}
```

```csharp
namespace ZeroCoolVenue.Web.Features.Health.GetHealth;

public sealed record HealthResponse(
    string Status,
    string Service,
    DateTimeOffset TimestampUtc);

public static class HealthEndpoint
{
    public static IEndpointRouteBuilder MapHealthEndpoint(this IEndpointRouteBuilder endpoints)
    {
        // GET /api/health -> 200 OK with HealthResponse("Healthy", "ZeroCoolVenue.Web", timeProvider.GetUtcNow())
    }
}
```

### Default Reference Theme (`DefaultTenantThemeService`)
- `VenueName`: `"Oasis Grand Hall"`
- `Tagline`: `"Timeless Elegance for Unforgettable Celebrations"`
- `PrimaryColor`: `"#1B365D"`
- `SecondaryColor`: `"#F8F5F0"`
- `AccentColor`: `"#C5A059"`
- `TextColor`: `"#222222"`
- `HeadingFont`: `"'Cormorant Garamond', serif"`
- `BodyFont`: `"'Plus Jakarta Sans', sans-serif"`

### Layout & Styling Notes
- `MainLayout.razor` injects `ITenantThemeService`, loads `TenantThemeSnapshot` in `OnInitializedAsync`, renders a CSS Grid shell (`.venue-shell` with `header`, `main`, `footer`), and applies `--brand-primary`, `--brand-secondary`, `--brand-accent`, `--brand-text`, `--font-heading`, and `--font-body` custom properties on the root `.venue-shell` container so child components inherit tenant colors dynamically.
- `Home.razor` (`@page "/"`) injects `ITenantThemeService` only and renders a responsive CSS Grid/Flexbox hero section with `<h1>` venue name, tagline, and primary CTA link (`/book-a-tour`, min touch height `44px`).
- `App.razor` references `_content/ZeroCoolVenue.Shared.UI/css/app.css` and `ZeroCoolVenue.Web.styles.css`.
- `Routes.razor` passes `AdditionalAssemblies="new[] { typeof(ZeroCoolVenue.Shared.UI.Layout.MainLayout).Assembly }"` to `<Router>`.

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Walking Skeleton Shell and Health Check

  Scenario: Health endpoint returns healthy status with UTC timestamp
    Given the ZeroCoolVenue web application is running with a configured TimeProvider
    When a client sends GET "/api/health"
    Then the response status code is 200 OK
    And the JSON body has Status "Healthy", Service "ZeroCoolVenue.Web", and the UTC timestamp from TimeProvider

  Scenario: Home page renders venue hero from ITenantThemeService
    Given ITenantThemeService returns venue "Oasis Grand Hall" with tagline "Timeless Elegance for Unforgettable Celebrations"
    When the Home component is rendered via bUnit
    Then the rendered markup contains "Oasis Grand Hall" in the primary heading
    And displays the tagline and a "Book a Tour" call-to-action link

  Scenario: MainLayout applies tenant brand CSS custom properties
    Given ITenantThemeService returns primary color "#1B365D" and accent color "#C5A059"
    When MainLayout is rendered via bUnit
    Then the root shell container applies "--brand-primary: #1B365D" and "--brand-accent: #C5A059"
    And renders the venue navigation header and footer

  Scenario: Public root route renders SSR storefront HTML
    Given the ZeroCoolVenue web host is started via WebApplicationFactory<Program>
    When a public visitor requests GET "/"
    Then the response status code is 200 OK
    And the HTML response contains "Oasis Grand Hall"
```

---

## 4. Implementation Subtasks

- [x] **Red**: Create solution/project scaffolding and generate failing xUnit + FluentAssertions + NSubstitute + bUnit tests covering all 4 Gherkin scenarios (`qwen2.5-coder:7b`)
- [x] **Green**: Implement `Program.cs`, `HealthEndpoint.cs`, `ITenantThemeService`, `DefaultTenantThemeService`, `MainLayout`, `Home`, `App.razor`, `Routes.razor`, and CSS Grid/Flexbox stylesheets (`qwen2.5-coder:7b`)
- [x] **Verify**: Pass `dotnet build -warnaserror` and `dotnet test` via `.\.ai\verify-slice.ps1` (local fixes via `qwen3.5:9b`, max 2 retries -> Gemini escalation)
- [x] **Pass-1 Review**: Run local `qwen3.5:9b` review on `git diff --staged`
- [x] **Pass-2 Audit**: Submit `git diff --staged` for Gemini architectural & security sign-off
