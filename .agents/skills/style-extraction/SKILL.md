---
name: style-extraction
description: One-time pass that turns an app's Astro source (or, when only a live site exists, the captured reference) into a canonical design-token file (wwwroot/css/app.css) and a component inventory (.ai/ui/component-inventory.md). Use before the first UI slice of an app, or when the user says "extract the styles", "build the design tokens", "map the Astro components". Run once per app; later slices reference the token file instead of re-translating Astro.
---

# Style extraction (once per app)

Goal: every later UI slice says "use `var(--space-4)`" instead of re-reading Astro and re-deriving `16px`. You spend **one** T2 frontier call here (Gemini High or Claude Sonnet 5.5 High) so that every following slice is cheap, and so the deterministic CSS checks in `verify-slice.ps1` (ZC1002/ZC1003/ZC1004) have a token file to check against.

> **Run once.** If `src/<App>.Shared.UI/wwwroot/css/app.css` already has a `:root` token block and `.ai/ui/component-inventory.md` exists, do **not** run this again unless the user asks for a refresh. Both outputs are committed to the repo.

## Inputs (read in this order, stop when you have enough)

1. `.ai/ui/reference/generated/tokens.css`, `fonts.css`, `.ai/ui/reference/outline.md` — compact digests produced by `capture-reference.ps1` (only exist when a reference site is configured).
2. The Astro source, **file by file**: `src/styles/global.css` (or `tailwind.config.*` / theme files), `src/layouts/*.astro`, `src/components/**/*.astro`, `src/pages/**/*.astro`. Read only the `<style>` blocks, class lists and layout wrappers you need.
3. Do **not** paste compiled/minified CSS (`dist/_astro/*.css`, `.ai/ui/reference/site.css`), `elements.json`, or screenshots into the chat (frontier-token policy). If something is unclear, ask the user or run `capture-reference.ps1` instead.

No Astro source and no reference site? Stop: there is nothing to extract. Use the `blazor-maui-ui.md` rules and let Stage 2 define tokens from the requirements.

## Output 1 — `src/<App>.Shared.UI/wwwroot/css/app.css`

A single `:root` block plus the reset/`@font-face` that belong to the whole app. Naming is fixed so the gate can verify it:

| Family | Pattern | Example |
| :--- | :--- | :--- |
| Colors | `--color-<role>[-<shade>]` | `--color-brand`, `--color-text-muted`, `--color-surface-2` |
| Spacing scale | `--space-<n>` (4 px base: 1=4, 2=8, 3=12, 4=16, 6=24, 8=32 …) | `--space-4: 1rem;` |
| Radii | `--radius-<sm\|md\|lg\|full>` | `--radius-md: 0.375rem;` |
| Type scale | `--font-<family>`, `--text-<step>`, `--leading-<step>`, `--weight-<name>` | `--text-xl: 1.25rem;` |
| Shadows / z-index / transitions | `--shadow-*`, `--z-*`, `--duration-*` | `--shadow-card: …;` |

Rules:
- One token per distinct value actually used (≥ 2 places or clearly a theme value). Merge near-duplicates (e.g. `15px` and `16px` → `--space-4`) and note the merge in a comment — do not invent new values.
- Prefer `rem` for sizes and spacing; keep Astro's exact values (converted, not "improved").
- Breakpoints cannot be custom properties inside `@media`; write them as a comment block (`/* breakpoints: sm 640, md 768, lg 1024, xl 1280 */`) and record them in the inventory.
- Keep it small (target ≤ 80 token lines). `run-stage.ps1` feeds these lines to local models, so every extra line costs local context on every UI call.
- Include `@font-face` rules for self-hosted fonts (`wwwroot/fonts/`); no external font CDNs.

## Output 2 — `.ai/ui/component-inventory.md`

One line per Astro component/page → its Blazor equivalent:

```markdown
| Astro source | Blazor component (Shared.UI) | Layout | Breakpoints | Tokens | Slice |
| :--- | :--- | :--- | :--- | :--- | :--- |
| src/components/Hero.astro | Components/Hero.razor (+ .razor.css) | grid 2-col (1fr 1fr) → 1-col < 768; gap `--space-8` | md 768 | `--color-brand`, `--space-8`, `--text-4xl` | slice-03 |
| src/pages/index.astro | Pages/Home.razor | flex column; sections stacked | — | — | slice-02 |
```

Describe layout as **pure CSS Grid / Flexbox** (the project rule). Never propose Bootstrap/Tailwind classes — translate Tailwind utilities into tokens + `.razor.css`. List shared layout pieces (header, footer, container width) as their own rows.

## Procedure

1. Confirm the one-time condition (no tokens/inventory yet). Say which model/tier you are using.
2. Read the inputs above (compact digests first, Astro files individually).
3. Write `app.css` and the inventory. Keep the inventory to one line per component.
4. Validate without tokens: `.\.ai\verify-slice.ps1 -CssChecksOnly` (confirms every `var(--…)` in existing `.razor.css` resolves) and, when UI tooling is installed, `.\.ai\ui\verify-ui.ps1 -SkipBuild` for the layout shell.
5. Commit both files (`chore(ui): extract design tokens + component inventory`). Then start a fresh chat for the first UI slice.

## How later slices use it

- Stage 2 UI slice specs list `Tokens to use: --color-brand, --space-4 …` copied from `app.css` and name the inventory row they implement.
- Local models receive the token lines automatically (`run-stage.ps1` reads `app.css`) — they never need the Astro source.
- Missing token? Add it to `app.css` deliberately (small, reviewed) rather than hard-coding a literal; ZC1002/ZC1003 will otherwise fail the gate.

