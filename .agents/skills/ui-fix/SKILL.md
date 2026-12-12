---
name: ui-fix
description: Diff-driven CSS repair for UI slices. Takes .ai/last-visual-diff.txt + the target .razor.css + the design-token lines and produces a minimal patch via the local model (concise log in, narrow diff out). Use when verify-slice.ps1 fails the visual gate, or the user says "fix the layout", "match the reference", "repair the CSS".
---

# UI fix (Stage 5 repair for UI slices)

Same discipline as the Stage 5 build/test fix loop: **concise error log in, narrow diff out**. The model never sees an image — it gets measured numbers.

## What the fixer gets (and nothing else)

| Input | Source |
| :--- | :--- |
| Diff summary | `.ai/last-visual-diff.txt` (written by the visual gate; `expected` = reference, `actual` = app) |
| Target file(s) | the slice's `.razor.css` (add the `.razor` only if the markup must change) |
| Token vocabulary | the `--*:` lines of `wwwroot/css/app.css` (auto-read, ≤ 80 lines) |
| Previous attempt | only when an earlier attempt was reverted (`-PreviousAttempt`) |

No constitution, no slice text, no rules dump: `run-stage.ps1 -Stage UiFix -VisualDiff …` builds this *lean* prompt on purpose.

## Command

```powershell
.\.ai\run-stage.ps1 -Stage UiFix -SlicePath .ai\slices\slice-XX.md `
  -TargetFiles src\<App>.Shared.UI\Components\<Name>.razor.css `
  -VisualDiff .ai\last-visual-diff.txt -Attempt <n> -Apply
.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-XX.md      # re-run the gate; it prints the exact next command
```

`verify-slice.ps1` prints this command with the right file list and `-Attempt` number. The automated equivalent (auto-revert on a worse score, regression lock, escalation packet) is `.ai\ui\ui-loop.ps1` — same model chain, no frontier tokens.

## Retry ladder (UI slices, visual gate present)

| Attempt | Model (from `.ai/models.json`) | Notes |
| :--- | :--- | :--- |
| 1–3 | `qwen3.5:9b` (UiFix), falling back through the chain on Ollama errors | cap is **3** only because the visual gate exists |
| 4 | **Expert Fix** `qwen3-coder:30b` Q2_K (≈ 5–10 tok/s, memory-checked) | one free attempt before frontier spend; runs in the background |
| after 4 | stop → `escalation-brief` (one T2 call per UI slice) | send `.ai/escalation.md` only, never screenshots/CSS dumps |

Never use the Q4_K_M 30B build (needs ~13 GB free RAM; cannot load on the 16 GB box).

## Fix discipline

1. Work **top-down**: the report is ordered root cause first; later `y`/`height` deltas are usually cascade. Fix the first 1–2 divergences per attempt.
2. Apply `expected` values literally, expressed as tokens (`var(--space-4)`) when a token has that value. A needed value with no token → add one to `app.css` deliberately; do not paste a literal (ZC1002/ZC1003 would fail the gate).
3. Change as few lines as possible; keep everything else byte-identical. No refactors, no new inline `style="…"`, no Bootstrap/Tailwind classes, only pure CSS Grid/Flexbox in the component's `.razor.css`.
4. Blazor CSS isolation pitfalls (child-component roots need `::deep`, scoped-attribute specificity) are in `css-debug-playbook`; the loop includes it, the lean visual-fix prompt does not — consult it yourself if three attempts stall.
5. If an attempt makes the diff worse, restore the file from `.ai/out/backup/<stamp>/` (or `git restore <file>`), write one line about why into a `-PreviousAttempt` file, and continue with the next attempt.
6. When a fix needed escalation, add the `LESSON:` line to `.ai/lessons.md` (`lessons-learned` skill) so local models stop repeating it.

