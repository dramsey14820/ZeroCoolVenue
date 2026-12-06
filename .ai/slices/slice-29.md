# Slice 29: Site Header (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `Low`
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`.

## 1. Scope & Target Files

### In Scope
- Match `<header>` on `/` across mobile (375px, y=0 h=84), tablet (768px, y=0 h=118), desktop (1280px, y=0 h=118).
- Extract `SiteHeader.razor` + `SiteHeader.razor.css` from `MainLayout` so local `ui-loop.ps1` target files stay comfortably within the 8,192-token budget.
- Keep the app-only Account utility dropdown (`.site-utility`) intact for users/tests and exclude it from visual comparison via `hideSelectors` in `.ai/ui/ui.config.json`.
- Defer `pixelGate` enforcement in `.ai/ui/ui.config.json` until the Hero slice (transparent header overlays the `/` hero).

### Out of Scope
- All sections below `<header>` and other routes.

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteHeader.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/SiteHeader.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
- `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor.css`
- `tests/ZeroCoolVenue.Tests/Layout/MainLayoutTests.cs`
- `.ai/ui/ui.config.json`

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks**: `1`
- **Tokens**: `--color-white`, `--color-black`, `--color-emerald-green`, `--color-champagne-gold`, `--font-heading`, `--font-body`, `--radius-pill`, `--shadow-soft`, `--shell`, `--shell-gutter`

## 3. Subtasks

- [x] **U2**: slice scoped
- [x] **U3/U4**: `.\.ai\ui\verify-ui.ps1 -Routes / -Scope 1` passes (exit 0) and `dotnet test` passes
- [x] **Pass-1 review**: `run-stage.ps1 -Stage Review` (`PASS`)
