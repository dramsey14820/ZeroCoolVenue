---
name: escalation-brief
description: Build and use the minimal escalation packet when the local loop stalls (UI or build/test). Use before spending any frontier-model tokens on a stuck problem.
---

# Escalation brief

Escalate only after the local loop stalls (`ui-loop.ps1` exit code 3, or Stage 5 red after local retries + the 1 free Expert Fix `qwen3-coder:30b` Q2_K attempt: Logic cap 2 + Expert, UI with visual gate cap 3 + Expert). Never send whole files or chat history.

## UI track

```powershell
.\.ai\ui\build-escalation.ps1 -SlicePath .ai\slices\slice-XX.md          # also written automatically by ui-loop
# optional: compress a long attempt log locally with qwen3.5:4b, and/or describe crops locally with gemma3:4b
.\.ai\ui\build-escalation.ps1 -SlicePath .ai\slices\slice-XX.md -Compress -CropCheck
```

1. Start a **fresh chat** with a **T2** model (Claude Sonnet 5.5 High for UI; see the degraded-mode ladder in `pipeline-guide` if quota is hit). Give it only `.ai/escalation.md` and the crop images it lists (`.ai/ui/out/crops/*.png`, each = reference | app | diff).
2. The packet instructs: answer with **one unified diff** touching only the listed files, plus one `LESSON:` line.
3. Apply it: `git apply <diff>` (or paste). Run `.\.ai\ui\verify-ui.ps1`.
4. Append the `LESSON:` text to `.ai/lessons.md` (see `lessons-learned`).
5. Still failing: second escalation to **T1** once, with the new report. After that, stop and ask the user.

## Build/test track

Send: slice id, `.ai/last-error.txt`, the failing file(s), and `git diff` of the two local attempts. Ask for a unified diff only.

## Budget

1 T2 call per UI slice, 1 T1 call per milestone. Record each escalation (slice, tier, outcome) as a line in `.ai/ledger.csv` notes or the slice file.

