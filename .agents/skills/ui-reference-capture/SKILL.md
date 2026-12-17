---
name: ui-reference-capture
description: How to capture, refresh and use the production-site reference (screenshots, computed styles, tokens, fonts) for the UI-fidelity track. Use when setting up UI work or when the live site changed.
---

# UI reference capture (Stage U0)

The reference is a **snapshot of the running production site**. The source project (e.g. Astro) is never available and never needed. Only observed values count; never infer "how the framework would do it".

## Run

```powershell
.\.ai\ui\setup-ui.ps1                       # once per machine/repo
# edit .ai\ui\ui.config.json: referenceUrl, appUrl, app.start, viewports, hideSelectors, interactions
.\.ai\ui\capture-reference.ps1 -FontsOut src\<App>.Shared.UI\wwwroot\fonts -CssOut src\<App>.Shared.UI\wwwroot\css
```

Output in `.ai/ui/reference/`:

| Path | Use |
|---|---|
| `<route>/<viewport>.png` + `.json` | screenshots + computed styles/boxes (scripts only) |
| `outline.md` | numbered visual blocks per route/viewport: use the numbers with `-Scope` |
| `tokens.json`, `generated/tokens.css` | `:root` custom properties, breakpoints, fonts |
| `generated/fonts.css` + `fonts/*` | `@font-face` rules and downloaded font files (self-host them) |
| `site.css` | pretty-printed published CSS, Astro scoping stripped. **Reference only; never port verbatim, never paste into chat.** |

Routes come from `sitemap*.xml` plus a link crawl (`maxPages`, `excludeRoutes`). Override with `-Routes /,/about`.

## Configure for a clean capture

- `hideSelectors`: cookie banners, chat widgets, rotating banners.
- `blockHosts`: analytics/ads (defaults provided).
- `interactions`: `{ "route": "/", "viewport": "desktop", "name": "cta-hover", "action": "hover", "selector": ".btn", "appSelector": "[data-testid=cta]" }` records the element's computed style after the action; the gate compares it.
- `elementMap`: `{ "name": "hero-title", "ref": "main h1", "app": "[data-testid=hero-title]" }` for elements that text-pairing cannot match.

## Refresh policy

Re-capture only on purpose (the live site changed). Date-stamped in `manifest.json`. After a re-capture, re-run `verify-ui.ps1` once to see the new gap, and review `.ai/ui/locked/locked.json` if regressions look odd.

