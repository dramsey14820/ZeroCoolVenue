# Slice XX: <Section name> (UI)

- **Type**: `UI`
- **Status**: `Draft` | `Ready` | `In Progress` | `In Review` | `Done`
- **Risk**: `Low` while the visual gate passes; `High` if it adds/changes an `I*Service`, auth, data access, or the MAUI/WiX host.
- **Track**: UI fidelity (Stages U0-U4). Gate = `.\.ai\ui\verify-ui.ps1`, not xUnit/bUnit.

---

## 1. Scope & Target Files

### In Scope
- <Section/component(s) to match to the reference>

### Out of Scope
- <Excluded sections/pages>

### Target Files
> The loop may write ONLY these files. List full relative paths in backticks.
- `src/<App>.Shared.UI/Components/<Name>.razor`
- `src/<App>.Shared.UI/Components/<Name>.razor.css`

---

## 2. Reference & Scope

- **Route(s)**: `/`
- **Scope blocks** (numbers from `.ai/ui/reference/outline.md`): `2`
- **Viewports**: mobile 375, tablet 768, desktop 1280 (from `ui.config.json`)
- **Tolerance**: lengths ±1px, boxes ±2px, colors exact, pixel bands ≤ 0.5%
- **Tokens to use** (from `.ai/ui/reference/generated/tokens.css`): `--color-brand`, `--space-4`, ...

### Element map *(only when text-pairing cannot match an element; mirror into `ui.config.json` `elementMap`)*
| name | reference selector | app selector |
|---|---|---|
| hero-title | `main h1` | `[data-testid=hero-title]` |

### Interactions *(mirror into `ui.config.json` `interactions` if needed)*
- hover on `.btn` (reference) -> `[data-testid=cta]` (app)

---

## 3. Behavior *(only if interactive; 1-3 compact Gherkin scenarios, tested with bUnit)*

```gherkin
Feature: <Component>
  Scenario: <behavior>
    Given ...
    When ...
    Then ...
```

---

## 4. Subtasks

- [ ] **U2**: slice scoped (route, blocks, files)
- [ ] **U3/U4**: `.\.ai\ui\ui-loop.ps1 -SlicePath .ai\slices\slice-XX.md` converged (exit 0)
- [ ] **Behavior tests** (interactive components only): bUnit green
- [ ] **Pass-1 review**: `run-stage.ps1 -Stage Review` (and `-Stage Review2` for a second opinion)
- [ ] **Lessons**: `.ai/lessons.md` updated if the loop escalated

## 5. Budget

- Local iterations <= 5; stalled -> escalate once to T2 (`escalation-brief` skill).

