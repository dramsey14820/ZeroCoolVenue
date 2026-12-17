---
name: lessons-learned
description: Maintain .ai/lessons.md, the short memory that every local prompt includes. Use after any escalation or when the same mistake repeats.
---

# Lessons learned

`.ai/lessons.md` is injected into local-model prompts (first ~1500 characters). It is the cheapest way to stop repeat mistakes.

## When to add a line

- After every frontier escalation: what the local model got wrong, stated as a generic rule.
- When the same defect appears in two different slices.

## Format

One line, newest last: `- [area] rule` (areas: `css`, `razor`, `csharp`, `tests`, `maui`, `wix`).

Good: `- [css] Grid gap diffs resize items; fix the gap rule, not the per-item width.`
Bad: `- Fixed the hero on slice 3.` (not generic)

## Maintenance

- Keep the file under ~20 lines. Merge duplicates, delete rules the build/tests/gate now enforce automatically.
- Move long explanations into the relevant `.agents/rules/*.md`; keep only the rule here.
- Never record secrets, URLs of private systems, or raw logs.

