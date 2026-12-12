---
name: visual-verify
description: Deterministic Playwright visual gate for UI slices (zero tokens). Renders the slice's routes at mobile/tablet/desktop against the Blazor Server host, diffs them against the captured reference, and writes numbers to .ai/last-visual-diff.txt. Wired into verify-slice.ps1. Use when a UI slice's Stage 5 gate is red on layout, or the user says "does it look right", "run the visual check", "compare against the Astro site".
---

# Visual verify (the pipeline's eyes)

`dotnet build` and `dotnet test` cannot tell that a heading is 40 px instead of 48 px, or that a grid collapses at 768 px. This gate can — and it costs **no LLM tokens**. It is part of Stage 5 for every `Type: UI` slice.

> **Prerequisite**: an accessible reference site (`.ai/ui/ui.config.json` `enabled: true` + captured `.ai/ui/reference/manifest.json`) and `.\.ai\ui\setup-ui.ps1` run once. Without them the gate prints `Visual gate: skipped (<reason>)` and the slice falls back to the logic retry cap (2) and bUnit — never block on it.

## How it runs

```powershell
.\.ai\verify-slice.ps1            # build -> test -> CSS checks -> visual gate (UI slices)
```

`verify-slice.ps1` resolves the active slice (newest numbered slice that is not `Done`, or `-SlicePath`), reads `Type`, `Route(s)` and `Scope blocks` from it, then calls `.ai\ui\verify-ui.ps1 -SkipBuild -Routes <slice routes> -Scope <slice blocks>`, which:

1. Starts the Blazor Server host (`ui.config.json` → `app.start`, `appUrl`) and renders each route in headless Chromium.
2. Screenshots every configured viewport — `mobile` (375 px; set 390 in `ui.config.json` *and re-run `capture-reference.ps1`* if you want 390), `tablet` (768), `desktop` (1280).
3. Compares computed styles, element boxes and pixel bands against the reference capture (tolerances in `ui.config.json`).
4. On mismatch `verify-slice.ps1` copies the root-cause-first text report to **`.ai/last-visual-diff.txt`** (selectors/regions that differ, measured sizes: `expected` = reference, `actual` = app), counts the Stage 5 attempt and prints the repair command.

Exit codes: `0` green · `1` red (diff or CSS/build/test failure) · `2` tool/setup error (not counted as an attempt).

## Rules for you (the frontier-model agent)

1. **Never** open screenshots, `elements.json` or raw CSS dumps. Read only `.ai/last-visual-diff.txt` (≈ 70 lines) — and normally don't even do that: hand it to the local fixer (`ui-fix` skill).
2. Do **not** hand-edit CSS to chase a diff before the local fixer has had its attempts. Retry cap: **3** for UI slices once this gate exists (attempt 4 = the one free Expert Fix), then escalate once (`escalation-brief`).
3. `[REGRESSION]` lines mean an element that previously passed (locked baseline) broke again — fix those before anything else.
4. `ADVISORY` lines (a11y, runtime) never block.
5. Frontier-token policy is unchanged: one T2 call for style extraction, at most one T2 escalation per UI slice, one T1 per milestone.

## Related

- Deterministic CSS checks (inline styles, hard-coded colors/px, undefined `var(--…)`, Bootstrap/Tailwind classes) run in the same script **before** this gate, so the visual diff never has to describe obvious rule violations.
- `ui-fix` — consumes `.ai/last-visual-diff.txt`.
- `ui-fidelity` — the fully automated `ui-loop.ps1` track (same engine, auto-revert, regression lock, escalation packet); it inherits the model fallback chain.
- When a slice passes, lock it: `.\.ai\ui\verify-ui.ps1 -Lock -Routes <route> -Scope <blocks>` (the loop does this automatically).

