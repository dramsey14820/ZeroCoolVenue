# ZeroCool AI Coding Pipeline — Agent Routing & Execution Guide

This repository uses the **ZeroCool AI Coding Pipeline (v4)**, a 6-stage hybrid workflow that pairs **frontier models** (**Gemini** and **Claude Sonnet 5.5 / Opus 5.5**, routed by slice type) with **local Ollama models** (zero-cost TDD code generation, local error patching with an expert retry tier, deterministic gates, local semantic retrieval, fallback chains, and multi-family Pass-1 diff review).

Priorities: **token usage first, quality second, speed last.**

## Local Runtime & Hardware Profile

- **Ollama Endpoint**: `http://localhost:11434`
- **Hardware Ceiling**: AMD Ryzen 7 7700, 16 GB system RAM, NVIDIA GeForce RTX 4060 (8 GB VRAM)
- **Local Models** *(per-stage routing, `num_ctx`, output cap, `think` flag, `temperature`, `embedding` config, and ordered fallback chains live in `.ai/models.json`; RAM/VRAM preflight in `.ai/check-memory.ps1`)*:
  - `qwen2.5-coder:7b` — Primary test generation (`Tests`, `num_ctx: 8192`) and logic implementation (`Implement`)
  - `qwen3:8b` — Primary local `Fix` (`think: true`, `temp: 0.6`) and Pass-1 `Review` (`think: false`, `num_ctx: 16384` on UI slices)
  - `qwen3.5:9b` — Primary `UiFix` (`think: false`) and fallback for `Fix`/`Review`/`CropCheck`
  - `deepseek-r1:8b` — Expert `retries-exhausted` `Fix` (`think: true`, `temp: 0.6`) before frontier escalation
  - `deepseek-coder-v2:16b` — RAM-guarded MoE `retries-exhausted` Expert `UiFix`/`Fix` fallback + `ui-bakeoff.ps1`
  - `gemma4:e4b` — Second-family reviewer (`Review2`, `think: false`) & primary vision `CropCheck`
  - `llama3.1:8b` → `mistral:7b` — Optional third-family reviewer (`Review3`, strictly non-Qwen)
  - `phi4-mini:latest` — Primary cheap helper for `Summarize` & `CommitMsg` (fallback `qwen3.5:4b`)
  - `qwen2.5-coder:3b` — Ultra-low-VRAM floor fallback on `Tests`/`Implement`/`UiImplement` (+ IDE FIM autocomplete)
  - `gemma3:4b` / `qwen3.5:4b` — Vision `CropCheck` / helper fallbacks
  - `nomic-embed-text:latest` — Local semantic index & retrieval (`.ai/embed-index.ps1` → `.ai/index.json` & `.ai/slice-context.md`)

---

## 6-Stage Hybrid Routing Rules (by Slice Type)

A slice is a **UI slice** (`Type: UI`) if it touches `.razor`, `.razor.css`, `app.css`, or any Astro-derived layout; everything else is a **Logic slice** (`Type: Logic`). Stage 2 tags the slice type in `.ai/slices/slice-XX.md` so later stages and `run-stage.ps1` read it automatically.

| Stage | Name | Logic Slice Model | UI Slice Model | Primary Artifact / Output |
| :--- | :--- | :--- | :--- | :--- |
| **1** | Business Requirements Brief | **Gemini (High/Medium)** | **Gemini (High)** | `.ai/requirements.md` |
| **2** | Vertical Slice Technical Mini-Spec | **Gemini (High/Medium)** | **Claude Opus 5.5 (High)** | `.ai/slices/slice-XX.md` (`Type: UI\|Logic`, contracts, Gherkin) |
| **3** | Unit & Integration Test Generation | **Ollama `qwen2.5-coder:7b`** (`8192`) | **Ollama `qwen2.5-coder:7b`** (`8192`) | Failing xUnit/bUnit tests mapped to Gherkin |
| **4** | Vertical Slice Implementation | **Ollama `qwen2.5-coder:7b`** (`8192`) | **Claude Sonnet 5.5 (High)** *(or local `16384`)* | Production code / `.razor` + `.razor.css` using tokens |
| **5** | Deterministic Gate & Local Repair | **CLI + `qwen3:8b`** (max 2) | **CLI + CSS/Visual Gate + `qwen3.5:9b`** (max 3*) | Green build, tests, CSS checks, visual diff |
| **6** | Two-Tier Quality Gate & Code Review | **`qwen3:8b` (+`Review2`/`3`) → Gemini** *(risk-gated)* | **CSS checks + `qwen3:8b` (`16384`) → Claude Opus 5.5 (High)** | Pass-1 local review → Pass-2 architectural/security audit |

*\*UI retry cap of 3 applies only once the Playwright visual gate exists (accessible reference site + `setup-ui.ps1` + capture); otherwise the logic cap (2) applies. Do not route everything to Opus — Sonnet is the UI workhorse, Opus is the architect/auditor.*

### Stage Details

1. **Stage 1 — Business Requirements Brief (Gemini High / High-Medium)**
   - Clarify business outcomes, edge cases, non-functional requirements, reference website status, and explicit out-of-scope items before writing code.
2. **Stage 2 — Vertical Slice Technical Mini-Spec (Logic: Gemini · UI: Claude Opus 5.5 High)**
   - For the first UI slice of an app with Astro source or a captured reference, run `.agents/skills/style-extraction/SKILL.md` once to produce `wwwroot/css/app.css` tokens and `.ai/ui/component-inventory.md`.
   - Break features into small, independent vertical slices using `.ai/slices/slice-template.md` (`Type: Logic`) or `.ai/slices/slice-ui-template.md` (`Type: UI`).
   - Save each slice as `.ai/slices/slice-XX.md` with exact target file paths, interfaces/DTOs, SQL schema changes, 3–6 compact Gherkin scenarios, and an implementation checklist.
3. **Stage 3 — Unit & Integration Test Generation (Ollama `qwen2.5-coder:7b`, `num_ctx: 8192`)**
   - Translate the slice's Gherkin scenarios directly into failing xUnit/bUnit tests (using FluentAssertions and NSubstitute).
4. **Stage 4 — Slice Implementation (Logic: `qwen2.5-coder:7b` · UI: Claude Sonnet 5.5 High)**
   - Implement the production code for the listed target files strictly adhering to `.ai/constitution.md`, `.agents/rules/csharp-standards.md`, and `.agents/rules/blazor-maui-ui.md` (using `app.css` design tokens).
5. **Stage 5 — Deterministic Gate & Local Repair (Logic: max 2 · UI w/ visual gate: max 3 → Frontier)**
   - Run `.\.ai\verify-slice.ps1`: executes `dotnet build -warnaserror`, `dotnet test`, **deterministic CSS checks** (no inline styles, no hard-coded hex/px spacing, all `var(--...)` defined in `app.css`, no Bootstrap/Tailwind classes), and (for UI slices with a captured reference) the **Playwright visual gate** writing `.ai/last-visual-diff.txt`.
   - On build/test/CSS failure: run `.ai/run-stage.ps1 -Stage Fix` against `.ai/last-error.txt`. On visual failure: run `.ai/run-stage.ps1 -Stage UiFix -VisualDiff .ai\last-visual-diff.txt` (lean prompt: diff + `.razor.css` + tokens only).
   - **Expert Retry & Escalation Cap**: After the normal local cap (2 logic / 3 UI with visual gate), `verify-slice.ps1` offers **one Expert local attempt** (`retries-exhausted`: `deepseek-r1:8b` / RAM-guarded `deepseek-coder-v2:16b`). If still red after that attempt, stop local retries and escalate to a frontier model (fresh chat).
6. **Stage 6 — Two-Tier Quality Gate & Code Review**
   - **Deterministic Gate**: `verify-slice.ps1` (build, test, CSS checks, and visual gate for UI) must pass before model review.
   - **Pass-1 Local Diff Review (`qwen3:8b`, plus optional `Review2` `gemma4:e4b` and `Review3` `llama3.1:8b`)**: Review filtered `git diff --staged` via `.ai/run-stage.ps1 -Stage Review` (`num_ctx: 16384` automatically for UI slices).
   - **Pass-2 Architectural & Security Audit (Logic: Gemini High/Medium risk-gated · UI: Claude Opus 5.5 High)**: Required for `Risk: High` slices (auth, SQL/data, new `I*Service` contracts, MAUI/WiX host changes, external HTTP, or Stage 5 escalations) and UI audits.
   - **Auto-Finish & Pause Handoff**: Whenever finishing a slice (after Stage 5 gates and Stage 6 review pass) or pausing at a clean checkpoint, automatically run `.\.ai\update-repo-map.ps1` to refresh `.ai/repo-map.md` and `.ai/index.json`, stage the slice files plus `.ai/repo-map.md` and `.ai/ledger.csv`, `git commit`, and `git push` before replying. Then recommend starting a fresh frontier chat for the next slice.
   - **Frontier Quota Degraded Mode**: Follow the degraded-mode ladder in `.agents/skills/pipeline-guide/SKILL.md` (never silently downgrade; log switches to `.ai/ledger.csv`).

---

## UI-Fidelity Track (Stages U0–U4) — Conditional on an Accessible Reference Website

> **When active**: Only run this track when `.ai/ui/ui.config.json` has `"enabled": true` and a reachable `"referenceUrl"` (configured during `deploy-pipeline.ps1` or Stage 1). If there is **no** reference website (or it is inaccessible), skip all UI comparison tasks (`setup-ui`, `capture-reference`, `verify-ui`, `ui-loop`) and build UI slices via standard Stages 2–6 (`-IncludeUiRules` + `bUnit`).

When active, UI slices (`Type: UI`) match the **production reference site** (no framework source needed) and are verified by a deterministic visual gate instead of xUnit/bUnit. Follow `.agents/skills/ui-fidelity/SKILL.md`.

| Stage | Name | Who / What |
| :--- | :--- | :--- |
| **U0** | Reference capture | `.ai/ui/capture-reference.ps1` (script, zero tokens, once; refresh on purpose) |
| **U1** | Design-system synthesis | One **T2** frontier call: `app.css` from generated `tokens.css`/`fonts.css`, component inventory |
| **U2** | UI slice spec | `.ai/slices/slice-ui-template.md` (route, scope blocks, target files) |
| **U3/U4** | Implement + repair loop | `.ai/ui/ui-loop.ps1` — local models, auto-apply on a `ui/<slice>` safety branch, auto-revert on regressions, stall detection |
| **Gate** | Visual gate | `.ai/ui/verify-ui.ps1` — build, stylelint, computed-style/box/pixel diff, regression lock, a11y advisory |
| **Escalate** | Stalled loop | `.ai/escalation.md` -> fresh T2 chat, diff-only answer, then `lessons.md` entry |

**Frontier-model rules for UI work**: never read screenshots/`site.css`/`elements.json` into chat; read only `.ai/last-ui-diff.txt` or `.ai/escalation.md`. Escalation budget: 1 T2 per UI slice, 1 T1 per milestone.

---

## Strict Local Context Budget (`num_ctx: 8192` default / `16384` UI Implement & Review)

To prevent VRAM spillover and context degradation on the RTX 4060 (8 GB VRAM), **local Ollama sessions use `8192` tokens by default** (`Tests` always stays `8192`), raising to **`16384` only for UI `Implement` / `UiImplement` / `Review*` stages** via `.ai/models.json`:

- **Include ONLY**:
  1. `.ai/constitution.md` (~500 tokens) and `.ai/lessons.md` (capped)
  2. The active slice mini-spec (`.ai/slices/slice-XX.md`)
  3. The specific target source/test file(s) currently being created or edited
  4. Concise failing compiler diagnostics or failing test output (when in Stage 5)
- **NEVER Include**:
  - Full-repository dumps or directory-wide concatenations
  - Unrelated slices, historical diffs, or unrelated features
  - Lockfiles, `bin/` / `obj/` outputs, or verbose MSBuild diagnostic logs

---

## Supporting Pipeline Files

- **Project Rulebook**: `.ai/constitution.md`
- **Deterministic Build Analyzers**: `Directory.Build.props` & `.editorconfig`
- **Compact Repo Signature Index**: `.ai/repo-map.md` *(regenerated via `.ai/update-repo-map.ps1`, which also updates `.ai/index.json` via `nomic-embed-text`)*
- **Local Semantic Retrieval Helper**: `.ai/embed-index.ps1` *(builds `.ai/slice-context.md` for Stage 2 on growing repos, retrieves top-K `lessons.md` rules, and deduplicates lessons)*
- **Golden Slice Reference**: `.ai/golden-slice-example.md` *(pass `-IncludeGoldenExample` on early slices)*
- **Stage 5 Verification Helper**: `.ai/verify-slice.ps1` *(runs build, tests, deterministic CSS checks, and Playwright visual gate; writes `.ai/last-error.txt` / `.ai/last-visual-diff.txt`)*
- **RAM / VRAM Preflight Helper**: `.ai/check-memory.ps1` *(called automatically by `run-stage.ps1` before large/offloaded models)*
- **C# / .NET Standards**: `.agents/rules/csharp-standards.md`
- **Blazor & MAUI UI Standards**: `.agents/rules/blazor-maui-ui.md`
- **WiX v7 + MAUI Packaging Standards**: `.agents/rules/wix-maui-packaging.md`
- **Interactive Stage Guide**: `.agents/skills/pipeline-guide/SKILL.md` *(ask "Guide me through the next stage" — includes v4 slice-type routing & frontier degraded-mode ladder)*
- **Slice Execution Workflow**: `.agents/skills/feature-slice/SKILL.md`
- **Local Ollama Stage Runner**: `.ai/run-stage.ps1` *(Stages Tests/Implement/Fix/Review/Review2/Review3/UiImplement/UiFix/Summarize/CommitMsg; fallback chains, expert tier, per-model temperature, & UI `num_ctx: 16384` in `.ai/models.json`; `-NonInteractive`, `-Attempt`, `-VisualDiff`, `-Apply`; logs to `.ai/ledger.csv`)*
- **Model Routing & Fallback Chains**: `.ai/models.json`
- **Lessons Memory**: `.ai/lessons.md` *(included in local prompts; see `lessons-learned` skill)*
- **Token Ledger**: `.ai/ledger.csv` *(per-call prompt/output tokens, fallback/degraded notes)*
- **UI Tooling** `.ai/ui/`: `setup-ui.ps1`, `capture-reference.ps1`, `verify-ui.ps1`, `ui-loop.ps1`, `build-escalation.ps1`, `ui-bakeoff.ps1`, `ui.config.json`, reference in `.ai/ui/reference/`, regression lock in `.ai/ui/locked/`
- **UI Skills**: `style-extraction`, `visual-verify`, `ui-fix`, `ui-fidelity`, `css-debug-playbook`, `ui-reference-capture`, `escalation-brief`, `lessons-learned` (under `.agents/skills/`)
- **UI Slice Template**: `.ai/slices/slice-ui-template.md`
- **Optional pre-commit gate**: `.ai/install-hooks.ps1 [-Ui]`
- **Slice Spec Template**: `.ai/slices/slice-template.md`

