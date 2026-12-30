---
name: feature-slice
description: Step-by-step workflow to implement a single vertical slice from .ai/slices/slice-XX.md using the ZeroCool hybrid Ollama + Gemini TDD pipeline.
---

# Feature Slice Execution Workflow

Follow this exact 5-step workflow to implement **one** vertical slice at a time. Never implement multiple slices in a single pass.

> **Slice `Type: UI` with an active Reference Website?** When `.ai/ui/ui.config.json` has `"enabled": true` (accessible `referenceUrl`), do not use Steps 2-4 below—use `.agents/skills/ui-fidelity/SKILL.md` (`.\.ai\ui\ui-loop.ps1 -SlicePath ...`). When there is **no** reference website (`enabled: false`), keep using Steps 1-5 below with `-IncludeUiRules` and `bUnit`. Local calls: `run-stage.ps1 -Apply` writes files directly (only to allowed paths); prefer it to pasting model output through the chat.

## Prerequisites

- An approved vertical slice mini-spec exists at `.ai/slices/slice-XX.md`.
- Local Ollama server is running at `http://localhost:11434` with `qwen2.5-coder:7b`, `qwen3:8b`, and `qwen3.5:9b` (routing & fallback chains in `.ai/models.json`).
- **Context Guardrail**: Keep local Ollama prompts within `8192` tokens (`16384` automatically for UI Implement/Review via `.ai/models.json`; `Tests` stays `8192`). Pass only `.ai/constitution.md`, the active `slice-XX.md`, target file(s), and failing output.

---

## Step 1: Load Minimal Context & Verify Scope

1. Read `.ai/constitution.md` and `.agents/rules/csharp-standards.md` (plus `.agents/rules/blazor-maui-ui.md` for UI/host slices and `.agents/rules/wix-maui-packaging.md` for WiX installer / Windows desktop packaging slices).
2. Read the active slice file: `.ai/slices/slice-XX.md`.
3. Confirm the target files, interfaces/contracts, SQL schema, and Gherkin scenarios are unambiguous.
   - If contracts or acceptance criteria are missing or contradictory, **stop and escalate to Gemini (Stage 2)** to refine the slice spec before writing code.

---

## Step 2: Generate Failing Tests from Gherkin (Red Phase)

- **Model**: Local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`).
- Generate unit and/or integration tests covering **every** `Scenario` (`Given / When / Then`) in `.ai/slices/slice-XX.md`.
- Follow `.agents/rules/csharp-standards.md`:
  - Use `xUnit` (`[Fact]` / `[Theory]`), `FluentAssertions`, and `NSubstitute`.
  - Follow Arrange / Act / Assert with descriptive test names mapped to the Gherkin scenarios.
- Run `dotnet test` to confirm the new tests compile (or fail strictly due to unimplemented slice code) and fail for the expected reason.

---

## Step 3: Implement the Vertical Slice (Green Phase)

- **Model**: Logic slices ? Local Ollama `qwen2.5-coder:7b` (`num_ctx: 8192`). UI slices ? **Claude Sonnet 5.5 (High)** in chat (or local `-Stage Implement` at `num_ctx: 16384` for zero frontier tokens).
- Implement the target files listed in `.ai/slices/slice-XX.md` against the defined DTOs, interfaces, design tokens (`app.css`), and SQL schema.
- Enforce all constraints:
  - Modern C# (.NET 10+ LTS), nullable reference types enabled, file-scoped namespaces.
  - Explicit `Program` class with `static void Main` (no top-level statements).
  - Parameterized SQL / safe EF Core queries, `CancellationToken` propagation, no unrequested refactoring outside the slice's target files.

---

## Step 4: Deterministic Build/Test/CSS/Visual Gate & Local Repair Loop

1. Run the deterministic verification helper (build `-warnaserror`, tests, deterministic CSS checks, and Playwright visual gate on UI slices with a captured reference):
   ```powershell
   .\.ai\verify-slice.ps1
   ```
2. If any gate fails:
   - **Build / test / CSS failure**: Local Ollama `Fix` (`qwen3:8b`, `think: true`, with fallback chain in `.ai/models.json`) against `.ai/last-error.txt`.
   - **Visual gate failure (UI slices)**: Follow `.agents/skills/ui-fix/SKILL.md` — `run-stage.ps1 -Stage UiFix -VisualDiff .ai\last-visual-diff.txt` (`qwen3.5:9b`, lean prompt: diff + `.razor.css` + tokens only).
   - Apply the targeted fix and re-run `.\.ai\verify-slice.ps1`.
3. **Retry Cap & Escalation**:
   - Logic slices: max **2** local attempts (`-Attempt 1`, `-Attempt 2`).
   - UI slices (when the visual gate exists): max **3** local attempts (`-Attempt 1..3`); without the visual gate, use the logic cap of 2.
   - If still red after the local cap, **STOP** local retries immediately and escalate to a frontier model (Logic: **Gemini High/Medium**; UI: **Claude Sonnet 5.5 High**) with the active slice ID, `.ai/last-error.txt` (or `.ai/escalation.md`), and current `git diff`.

---

## Step 5: Two-Tier Diff Review & Handoff

1. Update the Implementation Subtasks checklist in `.ai/slices/slice-XX.md` to mark completed items.
2. Stage all slice changes:
   ```powershell
   git status
   git add <slice-target-files>
   git diff --staged
   ```
3. **Pass-1 Local Diff Review (`qwen3:8b`, optional `Review2` `gemma4:e4b` and `Review3` `llama3.1:8b`)**:
   - Run `.\.ai\run-stage.ps1 -Stage Review -SlicePath .ai\slices\slice-XX.md` (`num_ctx: 16384` automatically for UI slices; runs after the deterministic CSS checks pass).
   - Check for:
     - Missed Gherkin acceptance criteria or edge cases
     - C# / Blazor standard violations (top-level statements, missing `CancellationToken`, nullability suppressions, swallowed exceptions)
     - Obvious logic bugs or unparameterized SQL
   - If Pass-1 finds issues, fix them, re-run `.\.ai\verify-slice.ps1`, and re-stage.
4. **Pass-2 Architectural & Security Audit**:
   - Present the clean `git diff --staged`, the deterministic gate pass summary, and any Pass-1 review notes to **Gemini (High/Medium)** *(Logic, risk-gated)* or **Claude Opus 5.5 (High)** *(UI)* for final architectural and security sign-off before committing.
5. **Auto-Finish & Pause Handoff**:
   - Once all gates and required reviews pass, mark `slice-XX.md` as `Status: Done`, run `.\.ai\update-repo-map.ps1`, stage the slice files plus `.ai/repo-map.md` and `.ai/ledger.csv`, and automatically run `git commit` and `git push` before pausing.

