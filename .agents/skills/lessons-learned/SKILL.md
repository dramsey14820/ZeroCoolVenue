---
name: lessons-learned
description: Maintain .ai/lessons.md, the short memory that every local prompt includes. Use after any escalation or when the same mistake repeats.
---

# Lessons learned

`.ai/lessons.md` is injected into local-model prompts (directly while under ~1,500 characters; once larger, `.ai/run-stage.ps1` automatically retrieves only the top-K semantically relevant rules via `.ai/embed-index.ps1` + `nomic-embed-text`). It is the cheapest way to stop repeat mistakes.

## When to add a line

- After every frontier escalation: what the local model got wrong, stated as a generic rule.
- When the same defect appears in two different slices.

## Format

One line, newest last: `- [area] rule` (areas: `css`, `razor`, `csharp`, `tests`, `maui`, `wix`).

Good: `- [css] Grid gap diffs resize items; fix the gap rule, not the per-item width.`
Bad: `- Fixed the hero on slice 3.` (not generic)

## Maintenance

- Before appending a new rule, check for near-duplicates locally (0 frontier tokens):
  ```powershell
  .\.ai\embed-index.ps1 -Mode CheckLesson -Lesson "- [css] <your proposed rule>"
  ```
- Refresh the semantic index (`.\.ai\embed-index.ps1 -Mode Index`, also run automatically by `.\.ai\update-repo-map.ps1`) after pruning or editing lessons; it also flags any duplicate pairs with similarity ≥ 0.85.
- Prune rules that the build/tests/CSS gate now enforce automatically. Move long explanations into `.agents/rules/*.md`; keep only the concise rule here.
- Never record secrets, URLs of private systems, or raw logs.

