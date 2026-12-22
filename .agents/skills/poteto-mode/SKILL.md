---
name: poteto-mode
description: >-
  Poteto Mode adapted for xaml-headless: concise verified replies, 24 non-negotiable engineering principles, deslop pre-commit cleanup, unslop prose, benchmark vetting, and engine-specific playbooks for WPF, .NET MAUI, and the native Win32 C shim. Use when working in Poteto Mode or steering with principle names.
---

# Poteto Mode (`xaml-headless`)

This skill adapts [pstack](https://github.com/cursor/plugins/tree/main/pstack)'s `poteto-mode` to `xaml-headless`. The repository root `AGENTS.md` holds the full 24-principle index and repository invariants.

## Non-Negotiable Triggers

- **First turn of a task.** Restate the user's goal and the smallest change that meets it, then execute. Open every subagent prompt, PR `## Why`, and final summary with the goal.
- **Principle citations.** Name each applied principle in your reply along with the concrete decision it changed. Omit any principle that did not change a choice.
- **Spawning a subagent or worker.** Start its prompt with `Read .agents/skills/poteto-mode/worker.md before anything else.` Follow with only the goal, scoped task, and file paths.
- **Ambiguous technical fork.** If running a small prototype or test can settle the fork, run it instead of asking.
- **Before writing code.** Name the data shapes first (`RenderContract.cs`, `PlatformProfile.cs`, `Win32HeadlessState`, `LayoutNode`).
- **Before committing.** Run the `deslop` skill (`.agents/skills/deslop/SKILL.md`) against the branch diff.
- **Prose, replies, and docs.** Apply the `unslop` skill (`.agents/skills/unslop/SKILL.md`).
- **Measured numbers.** Apply the `benchmark-checklist` skill (`.agents/skills/benchmark-checklist/SKILL.md`) before trusting or reporting latency, RPS, or allocation numbers.
- **Before declaring done.** Run the `verify-xaml-headless` skill (`.agents/skills/verify-xaml-headless/SKILL.md`).

## Playbooks Tuned to `xaml-headless`

Pick the playbook that matches the task and track its steps in your checklist before editing.

### 1. Bug Fix (Visual Defect, Crash, or P/Invoke Failure)

1. Reproduce with a minimal scene or existing showcase in `XamlHeadless.Verification`.
2. Inspect the `DiagnosticsReport` (`RND*` vs `ASY*` vs `DS*`), `.layout.json`, `Win32HeadlessShim.GetTelemetry()`, and actual rendered PNG.
3. Add a failing conformance test in `MauiConformanceAndBenchmarks.cs` or `WpfConformanceAndBenchmarks.cs` that proves the defect through the public engine API.
4. Trace to the root cause (`Fix Root Causes`). If two attempts sharing one premise fail, stop and apply `Attack the Premise`.
5. Fix the general WPF, MAUI, painter, or C shim mechanism (never a library-specific hack).
6. Run `deslop` and `verify-xaml-headless`. Confirm the new test fails before the fix and passes after.

### 2. Visual Parity (Control Chrome, Layout, or Platform Profile Tuning)

You own pixel-exact and geometry-exact parity. Do not tamper with baselines or diagnostics filters to make a failing check turn green.

1. Capture the baseline PNG, `PixelSha256`, and `LayoutNode` tree before editing.
2. Separate platform-specific metrics in `MauiPlatformProfile` (`PlatformProfile.cs`) instead of adding scattered OS branches in `SkiaMauiPainter.cs`.
3. Update one control or profile behavior at a time (`Sequence Work into Verifiable Units`).
4. Re-render all affected scenes (all 3 MAUI OS profiles or all affected WPF libraries) and inspect the resulting PNGs directly (`Prove It Works`).
5. Run `verify-xaml-headless` and confirm 100% engine coverage, 0 errors, 0 warnings, and 5x SHA-256 determinism.

### 3. Add Win32 P/Invoke Support (`libwin32headless.so`)

1. Run a quick P/Invoke audit or reproduce the exact `DllNotFoundException` or `EntryPointNotFoundException`.
2. Check whether the DLL name is already in `Win32HeadlessShim.InterceptedWin32Libraries` (`src/XamlHeadless.Wpf/Win32HeadlessShim.cs`).
3. Implement the C export in `src/XamlHeadless.Wpf/Native/win32_headless_shim.c` with `record_call("<dll>", "<Func>")` and thread-safe state access via `g_lock` when mutating `g_state`.
4. If the Win32 call affects visual appearance (DWM backdrop, dark mode, corners, frame margins), expose it cleanly in `Win32HeadlessState` and consume it in `HeadlessWpfEngine`.
5. Build in `Release` mode and verify `gcc -Wall -Wextra` emits 0 warnings.
6. Add a WPF conformance test verifying live telemetry and observable behavior.

### 4. Performance Issue (Latency, RPS, or Allocations)

1. State the exact claim you want to test and inspect `RenderPhaseTimings` (`SetupMs`, `LayoutMs`, `AnimationSettleMs`, `PaintMs`, `PngEncodeMs`, `LayoutJsonMs`, `AllocatedBytes`).
2. Follow `.agents/skills/benchmark-checklist/SKILL.md` strictly (Release build, warm state, alternating A/B runs, limiter identified, `DiagnosticsReport.Passed == true`).
3. Optimize the actual limiter (avoid premature micro-optimizations on phases under 5% of total time).
4. Re-run `verify-xaml-headless` and confirm `PixelSha256` determinism and visual parity remain intact.

### 5. Feature or Onboarding a New Design System

1. Apply `Subtract Before You Add` and `Foundational Thinking` before introducing new types.
2. Add the library to `samples/WpfShowcase` or `samples/MauiShowcase` and wire its scene into `XamlHeadless.Verification`.
3. Fix any real engine, painter, font, or Win32 shim gaps surfaced by the library in the core engines (library-agnostic).
4. Run `deslop`, `unslop` (if docs changed), and `verify-xaml-headless`.

## Reply Contract

- Lead with what changed for the user.
- Short declarative sentences. No em dashes. No mid-sentence colons as connectors.
- List applied principles and the exact decision each changed.
- Include evidence (`measured`, `inferred`, or `guess`) for every claim.
