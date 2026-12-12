---
name: ui-fidelity
description: Automated UI-fidelity track (Stages U0-U4) for matching the production reference site in Blazor/MAUI. Use when a slice has Type UI, when the user reports layout/style differences, or says "match the site", "fix the styling", "run the UI loop".
---

# UI Fidelity Track (zero-token loop)

> **Prerequisite Gate — Reference Website Required**: Run this track **ONLY** when an accessible reference/example website is configured (`.ai/ui/ui.config.json` has `"enabled": true` and a reachable `"referenceUrl"`, or `.ai/ui/reference/manifest.json` already exists). If there is **no** reference website (or it cannot be reached), **stop and skip all comparison tasks** (`setup-ui`, `capture-reference`, `verify-ui`, `ui-loop`) and build UI slices via the standard `feature-slice` workflow (`-IncludeUiRules` + `bUnit`).

The production site is the executable specification. **Run scripts; do not eyeball screenshots.** The scripts compare computed styles, element boxes and pixels, then write a short text report that local models can act on.

## Rules for you (the frontier-model agent)

1. **Never** read full-page screenshots, full CSS dumps (`.ai/ui/reference/site.css`) or `elements.json` into the chat. They are for scripts.
2. **Never** hand-edit CSS to chase a visual diff before running the loop. Run `ui-loop.ps1` first; it costs you no tokens.
3. Read only `.ai/last-ui-diff.txt` (about 70 lines) and, on escalation, `.ai/escalation.md`.
4. Keep command output small: the scripts already print one-line summaries. Do not paste raw logs.

## Stage map

| Stage | Command | Model |
|---|---|---|
| U0 capture (once, refresh on purpose) | `.\.ai\ui\capture-reference.ps1 -FontsOut <wwwroot\fonts> -CssOut <wwwroot\css>` | none |
| U1 design system (once) | Generate `wwwroot/css/app.css` from `.ai/ui/reference/generated/tokens.css` + `fonts.css` and `.ai/ui/reference/outline.md`; write `.ai/ui/component-inventory.md` | one T2 call |
| U2 slice spec | Copy `.ai/slices/slice-ui-template.md`; fill route, `Scope blocks` (from `outline.md`) and target files | T2/T3 |
| U3 implement + U4 repair | `.\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-XX.md` | local (`models.json`) |
| Gate only | `.\.ai\ui\verify-ui.ps1 [-Routes /] [-Scope 2,3]` | none |
| Escalate (loop stalled) | read `.ai/escalation.md` in a **fresh chat**; apply the returned diff; re-run the gate | T2, then T1 once |

## Procedure

1. First time in a repo: `.\.ai\ui\setup-ui.ps1`, set `referenceUrl`, `appUrl`, `app.start` in `.ai/ui/ui.config.json`, run U0 and U1.
2. Per slice: create the UI slice (`Type: UI`), then run the loop with the slice path. The loop creates `ui/<slice-id>`, applies model patches, keeps only improvements, checkpoints, and locks passing elements.
3. Exit code `0` = done (go to Pass-1 review: `run-stage.ps1 -Stage Review`, then optionally `-Stage Review2`). Exit `3` = stalled: use the escalation packet.
4. After an escalation fix: add one line to `.ai/lessons.md` (see the `lessons-learned` skill), then re-run the loop/gate.

## Escalation budget

- At most **1 T2** call per UI slice, **1 T1** call per milestone. If exhausted: stop and ask the user. The reference capture or the spec is probably wrong, not the CSS.
- Ask the frontier model for **a unified diff only** (the packet already says so).

## What the report means

- `expected` = reference site, `actual` = app. Fix the app.
- Lines are ordered root-cause first; `y`/`height` lines that remain are real, not cascade (cascade is suppressed).
- `[REGRESSION]` = an element that previously passed (locked) is broken again. Fix before anything else.
- `ADVISORY` lines (a11y, runtime) never block, but fix serious contrast issues when cheap.

