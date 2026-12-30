---
name: pipeline-guide
description: Interactive stage-by-stage coach that detects the current ZeroCool AI Coding Pipeline stage and guides the user from requirements through vertical slice specs, local Ollama TDD, the deterministic gates, and two-tier diff review. Routes models by slice type (UI vs Logic) and handles frontier quota failures.
---

# ZeroCool Pipeline Interactive Guide (v4)

Use this skill whenever the user asks to **start the pipeline**, **guide me through the next stage**, **where am I in the pipeline**, or **run a new app through the pipeline**.

Your job is to act as a clear, step-by-step coach: detect the current state, tell the user exactly which stage, **slice type** and model apply, perform the current stage's work (or hand off to local Ollama), and pause at explicit checkpoints before advancing.

Priorities, in order: **token usage first, quality second, speed last.** Slower is fine if it saves tokens or improves quality.

---

## Step 0: Auto-Detect Current Pipeline Stage

Before responding, inspect the repository state:
1. Check if `.ai/requirements.md` exists.
2. Check `.ai/ui/ui.config.json` (`enabled` and `referenceUrl`) to see whether an accessible reference website is configured for UI reverse-engineering.
3. List `.ai/slices/slice-*.md` (excluding `slice-template.md` and `slice-ui-template.md`) and read the `Type` (`UI` | `Logic`) and `Status` lines of the latest numbered slice.
4. Check `git status --short` (note any modified or staged files).
5. **Tripwire**: glance at the last ~15 rows of `.ai/ledger.csv`. If the last **two** slices both ended in a frontier escalation (notes such as `escalation`, `frontier`, or a manual degraded-mode row), say so in one line and ask the user whether to keep going or pause frontier use.

Determine the active stage:
- **Slice `Type: UI` AND `.ai/ui/ui.config.json` has `enabled: true` with an accessible `referenceUrl` (or existing `.ai/ui/reference/manifest.json`)** (latest numbered slice is not `Done`) -> **UI route** from the routing table below. The fully automatic, zero-frontier-token alternative is the UI-fidelity track (`.agents/skills/ui-fidelity/SKILL.md`, Stages U0-U4, `ui-loop.ps1`); use it when the user wants no frontier tokens on the slice. *(If `enabled` is `false` and no reference exists, do NOT run UI comparison tasks — treat UI slices through the standard stages with `-IncludeUiRules` and `bUnit`; the visual gate and the UI retry cap of 3 do not exist then.)*
- **No `.ai/requirements.md`** -> **Stage 1 (Business Requirements Brief)**
- **`.ai/requirements.md` exists, but no numbered slice (or latest slice is `Done`)** -> **Stage 2 (Vertical Slice Technical Mini-Spec)**
- **Active slice is `Draft`** -> **Stage 2 (Finalize & Approve Slice Spec)**
- **Active slice is `Ready`** -> **Stage 3 (Red Phase: Generate Failing Tests)**
- **Active slice is `In Progress`** -> Check test/build state to guide **Stage 4 (Implement)** or **Stage 5 (Build/Test & Local Repair)**
- **Active slice is `In Review` (or build/tests are green with staged changes)** -> **Stage 6 (Two-Tier Quality Gate & Commit)**

Always open your response with a compact status banner:
> **Pipeline Status**: Stage X — \<Stage Name\> | **Slice**: `slice-XX.md` (`Type: UI|Logic`, `Risk: High|Low`) | **Assigned Model**: \<model + effort from the routing table\>

---

## Model routing by slice type

A slice is a **UI slice** if it touches `.razor`, `.razor.css`, `app.css`, or any Astro-derived layout; everything else is a **logic slice**. **Stage 2 tags it** (`Type: UI` or `Type: Logic` in the slice file) so later stages — and `run-stage.ps1` — read it from the slice.

| Slice type | Stage | Model | Thinking effort |
| :--- | :--- | :--- | :--- |
| UI | 1 — Requirements | Gemini (High) | High |
| UI | 2 — Slice spec | Claude Opus 5.5 | High |
| UI | 3 — Red (tests) | `qwen2.5-coder:7b` (local) | n/a |
| UI | 4 — Green (implement) | Claude Sonnet 5.5 | High |
| UI | 5 — Fix | local fixer, **up to 3 retries** (only because the visual gate exists) | n/a |
| UI | 6 Pass-1 — Diff review | local reviewer, after the deterministic CSS checks | n/a |
| UI | 6 Pass-2 — Audit | Claude Opus 5.5 | High |
| Logic | 1 — Requirements | Gemini (High/Medium) | High for design, Medium for routine |
| Logic | 2 — Slice spec | Gemini (High/Medium) | High for design, Medium for routine |
| Logic | 3 — Red (tests) | `qwen2.5-coder:7b` (local) | n/a |
| Logic | 4 — Green (implement) | `qwen2.5-coder:7b` (local) | n/a |
| Logic | 5 — Fix | local fixer, **up to 2 retries** | n/a |
| Logic | 6 Pass-1 — Diff review | local reviewer | n/a |
| Logic | 6 Pass-2 — Audit | Gemini (High/Medium), risk-gated | High |

Notes:
- **Local models are chosen by `.ai/models.json`, not here.** Today: Fix = `qwen3:8b` (think on, temp 0.6) → expert `retries-exhausted` `deepseek-r1:8b` → RAM-guarded `deepseek-coder-v2:16b` → `qwen3.5:9b` → `qwen2.5-coder:7b`; UI Fix = `qwen3.5:9b` → expert `deepseek-coder-v2:16b` → `deepseek-r1:8b`; Review = `qwen3:8b` (think off); Review2 = `gemma4:e4b`; optional Review3 = `llama3.1:8b` → `mistral:7b` (strictly non-Qwen); Summarize/CommitMsg = `phi4-mini:latest`. Tests/Implement stay on `qwen2.5-coder:7b` (floor `qwen2.5-coder:3b`).
- **UI slices use `num_ctx: 16384`** for Implement, UiImplement and Review/Review2/Review3 (the `ui` override in `models.json`, applied automatically when the slice says `Type: UI`; fits the 8 GB card). **Tests stay at 8192.** Slice spec + UI rules + target files + Astro excerpts crowd an 8K window.
- **Do not route everything to Opus.** Sonnet is the workhorse (UI Green); Opus is the architect/auditor (UI slice spec, UI Pass-2). Claude and Gemini are separate quota pools in Antigravity — Claude work does not touch the Gemini quota.
- Frontier stages run in **chat** (you cannot switch your own model). If the current chat model differs from the table, tell the user once which model/effort to switch to, then proceed if they say to.
- Frontier-token policy for UI (unchanged): one T2 call for style extraction (U1), at most one T2 escalation per UI slice, one T1 per milestone; frontier models never read screenshots or raw CSS dumps.

---

## Frontier degraded mode (quota / rate limit)

Stages 1, 2, 6 Pass-2 and UI escalations run in chat, so no script catches a quota error. **If the frontier model returns a quota / rate-limit error, or you hit your token allowance mid-slice:**

1. **Say so in one line**, naming what failed and what you are switching to. Never silently downgrade.
2. **Ladder** (use the highest step that is available):
   `Gemini High` → `Gemini Medium` → `Claude Sonnet 5.5` → **local `qwen3:8b` (think ON — reasoning substitute)** → **local `qwen3.5:9b` (think OFF — code/UI substitute)**.
   *Do not wire `qwen3-coder:30b` (Q4_K_M or Q2_K) on this 16 GB box — revisit after a RAM upgrade to 32 GB.*
3. **High-risk work** (auth, SQL/data, new `I*Service` contracts, Stage 5 escalations) must **not** drop below Claude Sonnet without the user explicitly agreeing — offer to **wait** instead.
4. **Low-risk work** (slice specs, copy changes) may drop straight to local.
5. **Log the switch** in `.ai/ledger.csv` as a manual row so the next slice knows the frontier budget was the constraint, e.g.
   `<yyyy-MM-ddTHH:mm:ss>,slice-XX,Stage2,DEGRADED:gemini-high>claude-sonnet-5.5,0,0,0,frontier-quota` (same 8 columns as every ledger row).

---

## Interactive Stage Playbook

### Stage 1: Business Requirements Brief *(UI: Gemini High · Logic: Gemini High/Medium)*
1. Read `.ai/constitution.md` and check `.ai/ui/ui.config.json` (`enabled` and `referenceUrl`).
2. Ask the user **5–6 concise questions** (in one turn) to capture:
   - Core problem & target users
   - Top 3–5 primary workflows
   - Platform specifics (Blazor Server Web vs Windows WiX Desktop vs Android)
   - **Reference / Example Website** *(ask unless already enabled in `ui.config.json`)*: *"Is there a live example/reference website URL we should reverse-engineer for UI layout & styling?"*
   - Key data entities & storage needs
   - Explicit out-of-scope items for v1
3. **Configure UI Reference Mode based on their answer**:
   - **If they provide a URL**: verify it is reachable (`Invoke-WebRequest -Uri <url> -UseBasicParsing -TimeoutSec 10`). If reachable (`HTTP < 400`), set `"enabled": true` and `"referenceUrl": "<url>"` in `.ai/ui/ui.config.json` and note that UI comparison (`setup-ui.ps1` + `capture-reference.ps1`) is active. If unreachable, warn the user and keep `"enabled": false` until accessible.
   - **If None**: ensure `"enabled": false` and `"referenceUrl": ""` in `.ai/ui/ui.config.json`. **Skip all Playwright reference-capture and visual-comparison tasks** for this repo; build UI slices with standard Stages 2–6 (`-IncludeUiRules` + `bUnit`).
4. Draft `.ai/requirements.md` from their answers (recording `Reference Website: <URL | None>`).
5. **Checkpoint**: Ask the user to approve `.ai/requirements.md` before moving to Stage 2.

### Stage 2: Vertical Slice Technical Mini-Spec *(UI: Claude Opus 5.5 High · Logic: Gemini High/Medium)*
1. Read `.ai/repo-map.md` (if present) instead of scanning the full repository to check existing interfaces, Razor routes, and SQL tables. On larger repos (10+ slices), run `.\.ai\embed-index.ps1 -Mode SliceContext -Query "<next feature>"` locally (`nomic-embed-text`, 0 frontier tokens) and read `.ai/slice-context.md` instead of the full repo map.
2. Propose a numbered vertical-slice roadmap (short bullet list), **marking each slice `UI` or `Logic`**.
   - For a **brand-new application**, always make **`slice-01.md`** the **Walking Skeleton** (`.NET 10+` LTS solution with `*.Shared.UI`, `*.Web`, `*.Maui` with `WindowsPackageType=None`, `*.Tests`, explicit `Program.Main`, base CSS Grid/Flexbox shell, and one passing smoke/bUnit test).
   - For slices configuring the Windows desktop **WiX v7** MSI installer or per-machine `Program Files` runtime paths (`Installer.wixproj`, `installer/Directory.Build.props`, `Package.wxs`, `Platforms/Windows/App.xaml.cs`, `MainPage.xaml.cs`, `MauiProgram.cs`, `WindowsPackagingTests.cs`), follow `.agents/rules/wix-maui-packaging.md` and mark `Risk: High`.
   - **First UI slice of an app with Astro source or a captured reference**: run the `style-extraction` skill once (design tokens in `wwwroot/css/app.css` + `.ai/ui/component-inventory.md`) before spec'ing it. Every later UI slice references the token file instead of re-translating Astro.
3. Once the roadmap is approved, create `.ai/slices/slice-XX.md` using `.ai/slices/slice-template.md` (Logic) or `.ai/slices/slice-ui-template.md` (UI) with exact target files, interfaces/DTOs, SQL schema, 3–6 Gherkin scenarios, subtasks, **`Type: UI | Logic`** and `Risk: High | Low`. For UI slices also fill `Route(s)`, `Scope blocks` and the tokens to use (the visual gate reads them). Set `Status: Ready`.
4. **Checkpoint**: Ask the user to review `slice-XX.md` and confirm they are ready to run Stage 3 locally.

### Stage 3: Unit & Integration Test Generation *(Local Ollama `qwen2.5-coder:7b`, `num_ctx: 8192` for every slice type)*
1. Update `slice-XX.md` status to `In Progress`.
2. Guide the user (or run the helper) to generate failing tests from the slice's Gherkin scenarios:
   ```powershell
   .\.ai\run-stage.ps1 -Stage Tests -SlicePath .ai\slices\slice-XX.md [-IncludeUiRules] [-IncludeWixRules]
   ```
3. Apply the generated test files and run `dotnet test` to confirm the tests fail for the expected reason (Red phase).
4. **Checkpoint**: Confirm tests are in place and failing as expected, then advance to Stage 4.

### Stage 4: Vertical Slice Implementation *(Logic: Local `qwen2.5-coder:7b` · UI: Claude Sonnet 5.5 High in chat)*
- **Logic slice** — guide the user (or run the helper) with **only** the slice spec and target files (`num_ctx: 8192`):
  ```powershell
  .\.ai\run-stage.ps1 -Stage Implement -SlicePath .ai\slices\slice-XX.md -TargetFiles <test-and-target-files> [-IncludeUiRules] [-IncludeWixRules]
  ```
- **UI slice** — implement in chat as Claude Sonnet 5.5 (High) from the slice spec, `app.css` tokens and `component-inventory.md`; write `.razor` + `.razor.css` only (pure CSS Grid/Flexbox, tokens not literals, no inline styles, no Bootstrap/Tailwind). The local equivalent (`-Stage Implement`, `num_ctx 16384`) is the zero-frontier-token alternative.
- Apply strictly within the slice's target files, adhering to `.agents/rules/csharp-standards.md` (plus `blazor-maui-ui.md` for UI slices and `wix-maui-packaging.md` for Windows installer / desktop host slices). Advance immediately to Stage 5.

### Stage 5: Deterministic Gate & Local Repair *(local fixer; Logic: max 2 retries · UI with visual gate: max 3 retries)*
1. Run the verification helper. Order: `dotnet build -warnaserror` → `dotnet test` → **deterministic CSS checks** (ZC1001 inline styles, ZC1002 hard-coded hex, ZC1003 hard-coded px spacing, ZC1004 `var(--x)` not in `app.css`, ZC1005 Bootstrap/Tailwind classes) → **Playwright visual gate** (UI slices with a reference; skill `visual-verify`):
   ```powershell
   .\.ai\verify-slice.ps1
   ```
   It writes `.ai/last-error.txt` (build/test/CSS) or `.ai/last-visual-diff.txt` (visual), counts the attempt, and prints the exact next command.
2. If green, update `slice-XX.md` status to `In Review` and advance to Stage 6.
3. If red, run the printed repair command — **no frontier tokens**:
   - build/test/CSS failure: `.\.ai\run-stage.ps1 -Stage Fix -SlicePath … -TargetFiles <failing-files> -ErrorLog .ai\last-error.txt -Attempt N -Apply`
   - visual failure (skill `ui-fix`): `.\.ai\run-stage.ps1 -Stage UiFix -SlicePath … -TargetFiles <slice .razor.css> -VisualDiff .ai\last-visual-diff.txt -Attempt N -Apply` — the prompt carries only the diff summary, the `.razor.css` and the token lines.
   - Track attempts explicitly (**Attempt 1/2**, **2/2**; UI **1/3 … 3/3**). The 3-retry cap for UI slices applies **only** when the visual gate exists; otherwise the logic cap (2) applies.
   - **Expert Retry & Hard Escalation Cap**: When the normal local cap is reached, `verify-slice.ps1` offers **one Expert local attempt** (`-Attempt 3` Logic / `-Attempt 4` UI) routed to `retries-exhausted` (`deepseek-r1:8b` / RAM-guarded `deepseek-coder-v2:16b`). If still red after that expert attempt, stop local retries and escalate to a frontier model (**Gemini High/Medium** for logic, **Claude Sonnet 5.5 High** for UI; see the degraded-mode ladder) with `.ai/last-error.txt` (or `.ai/escalation.md` for UI) and the current `git diff`.
   - Ollama problems (unreachable, model not pulled, timeout, empty output) are **not** attempts: `run-stage.ps1` walks the model fallback chain itself and logs each step to `.ai/ledger.csv`.

### Stage 6: Two-Tier Quality Gate & Commit *(local reviewer → Logic: Gemini · UI: Claude Opus 5.5)*
1. Check off completed subtasks in `.ai/slices/slice-XX.md` and stage all slice files:
   ```powershell
   git add <slice-files>
   ```
2. **Pass-1 Local Diff Review** (runs only after the deterministic gates are green):
   ```powershell
   .\.ai\run-stage.ps1 -Stage Review  -SlicePath .ai\slices\slice-XX.md [-IncludeUiRules] [-IncludeWixRules]
   .\.ai\run-stage.ps1 -Stage Review2 -SlicePath .ai\slices\slice-XX.md [-IncludeUiRules]    # second family (gemma4:e4b)
   .\.ai\run-stage.ps1 -Stage Review3 -SlicePath .ai\slices\slice-XX.md [-IncludeUiRules]    # optional third family (llama3.1:8b), mainly Risk: High
   ```
   Fix any valid findings, re-run `.\.ai\verify-slice.ps1`, and re-stage. (UI slices review at `num_ctx 16384` automatically.)
3. **Pass-2 Architectural & Security Audit *(Risk-Gated)***:
   - **`Risk: High`** *(or any Stage 5 escalation)*: **Required.** Logic → **Gemini High/Medium**; UI → **Claude Opus 5.5 High**. Review the filtered `git diff --staged` against `.ai/constitution.md`, `.agents/rules/csharp-standards.md`, `.agents/rules/blazor-maui-ui.md`, `.agents/rules/wix-maui-packaging.md` (when applicable), and `.ai/slices/slice-XX.md`. Report clear PASS / CHANGES REQUESTED findings.
   - **`Risk: Low`** *(copy, established CRUD, or UI work that passed the visual gate, zero Stage 5 escalations)*: Pass-1 local review + green deterministic gates are sufficient (defer the frontier audit to milestone/PR level).
4. **Completion Checkpoint (Auto-Commit, Push & Repo Map)**:
   - Mark `slice-XX.md` as `Status: Done`.
   - Run `.\.ai\update-repo-map.ps1` to refresh `.ai/repo-map.md` and `.ai/index.json`.
   - Stage all slice files along with `.ai/repo-map.md` and `.ai/ledger.csv`, then automatically commit (`git commit -m "feat(slice-XX): <summary>"`, optionally drafted locally via `-Stage CommitMsg`) and push (`git push`) before pausing or handing off.
   - Recommend starting a **fresh frontier chat** (or `/compact`) before moving to the next slice to keep frontier token usage minimal.
