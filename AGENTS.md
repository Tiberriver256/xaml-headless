---
description: Non-negotiable Poteto Mode principles, verification gates, and engineering rules tuned for xaml-headless (WPF, .NET MAUI, C Win32 shim, SkiaSharp).
---

# xaml-headless Engineering Rules (Poteto Mode)

These rules are non-negotiable for every agent and contributor working in this repository. They adapt [pstack](https://github.com/cursor/plugins/tree/main/pstack) (`poteto-mode` and its 24 principles) and `deslop` to `xaml-headless`.

## Non-Negotiables

- **First response and reports.** Restate the user's goal and the smallest change that meets it, then proceed. Open every subagent brief, PR `## Why`, and final report with the goal.
- **Name applied principles.** In your reply, name each principle that shaped a decision and the concrete choice it changed. Never cite a principle without naming the decision it altered.
- **Subagent kickoff.** When starting any subagent or worker, make the first line of its prompt: `Read .agents/skills/poteto-mode/worker.md before anything else.` Keep the rest of the prompt to the goal, the task, and file paths.
- **Data shape first.** Before writing logic, name the core C# or C data structures (`RenderArtifact`, `LayoutNode`, `MauiPlatformProfile`, `Win32HeadlessState`, `DiagnosticFinding`).
- **Pre-commit code cleanup.** Run `.agents/skills/deslop/SKILL.md` on the diff against `main` before committing.
- **Prose and docs.** Apply `.agents/skills/unslop/SKILL.md` to every reply, commit message, PR description, and markdown doc.
- **Performance numbers.** Run `.agents/skills/benchmark-checklist/SKILL.md` before reporting or acting on any timing, throughput, or allocation claim.
- **Real verification before done.** Run `.agents/skills/verify-xaml-headless/SKILL.md`. A build that merely compiles is not proof.
- **Candor over agreement.** "No" is an acceptable answer. Push back when a requested addition does not earn its place, duplicates an existing mechanism, or compromises engine transferability across design systems.
- **Autonomy.** Proceed on reversible work (edits, builds, local renders, conformance tests) and present the result. Pause only for irreversible writes (force-push to shared branches, deleting user data, external releases or messages).

## Reply Style

Write short declarative sentences. Use no em dashes, no en dashes, and no mid-sentence colons as connectors. Lead with what changes for the user. Label every factual claim with its evidence or tag (`measured`, `inferred`, or `guess`). Never hand the user a check you can run yourself.

---

## The 24 Principles (Tuned to `xaml-headless`)

Use these names to steer work. Each rule applies whenever its trigger hits.

### Core

1. **Laziness Protocol.** Bias toward deletion and the smallest diff that solves the problem. Consolidate rendering or platform decisions behind one source of truth (such as `MauiPlatformProfile` or `Win32HeadlessShim`) instead of repeating flags across callers.
2. **Foundational Thinking.** Define core types before logic (`RenderContract.cs`, `PlatformProfile.cs`, `Win32HeadlessState`). Ask what concurrent render threads share before adding state; isolate per-engine surfaces (`_pooledSurface`) and share only immutable or lock-free caches (`HeadlessFontRegistry`).
3. **Redesign from First Principles.** When adding a capability (such as open `Popup` compositing, `SKCanvasView`, or DWM Mica backdrops), integrate it cleanly into the engine pipeline as if it belonged there from day one instead of bolting on a special-case hack.
4. **Attack the Premise.** If two or more fixes sharing one assumption fail the same conformance test or visual diagnostic gate (`DS*`, `ASY*`, `RND*`), stop. Write down the shared premise and test it directly before writing a third fix.
5. **Subtract Before You Add.** Remove dead painters, stale workarounds, and redundant shims before building new ones. Never leave stub methods or unused fallback branches behind.
6. **Minimize Reader Load.** Collapse one-caller wrappers and pass-through helpers in `HeadlessWpfEngine`, `HeadlessMauiEngine`, and `SkiaMauiPainter`. Prefer return values over hidden mutation and keep mutable state local.
7. **Outcome-Oriented Execution.** During planned engine refactors, converge directly on the target architecture instead of maintaining throwaway compatibility shims between internal projects.
8. **Experience First.** The user is the engineer running a WPF or .NET MAUI design system (or Figma-to-XAML compiler) in Linux CI. Optimize for transferable library support, legible fault attribution, and fast deterministic output over internal convenience.
9. **Exhaust the Design Space.** When an architectural choice has no precedent in this repo (such as a new native interop bridge or compositor pass), prototype 2 or 3 approaches and measure them before committing.
10. **Build the Lever.** For non-trivial audits or checks (P/Invoke scanning across NuGet assemblies, link validation, visual diffing, conformance suites), write a rerunnable script or verification test instead of inspecting by hand.

### Architecture

11. **Model the Domain.** Encode platform and diagnostic rules in typed structures (`MauiPlatformProfile`, `FaultAttribution`, `Win32HeadlessState`, `PainterCategory`), not scattered `if (profile == MauiIos)` conditionals across files.
12. **Boundary Discipline.** Validate and parse at system boundaries (`HeadlessRenderOptions`, XAML parsing, `pack://` URIs, C ABI structs in `win32_headless_shim.c`). Trust internal domain types inside painters and analyzers; do not add defensive null checks or swallowed `try/catch` blocks on trusted internal paths.
13. **Type System Discipline.** Make illegal states unrepresentable with enums, records, and non-nullable references (`TargetTheme`, `PlatformProfileKind`, `FaultAttribution`). Keep WPF and MAUI framework types out of `XamlHeadless.Core`.
14. **Make Operations Idempotent.** `Win32HeadlessShim.Install()`, `EnsurePlatformInitialized()`, `ConfigureEnvironment()`, and output artifact writes must converge to the same state across repeated calls and partial prior runs.
15. **Migrate Callers Then Delete Legacy APIs.** When replacing an internal engine or diagnostic contract, update `WpfShowcase`, `MauiShowcase`, and `XamlHeadless.Verification` in the same change and delete the old API immediately.
16. **Separate Before Serializing Shared State.** Give concurrent MAUI render workers separate `HeadlessMauiEngine` instances and separate output paths instead of locking a shared `SKSurface`. Only lock when one shared process-wide resource is a real invariant (such as `g_lock` in `win32_headless_shim.c` or one-time static initialization).

### Verification

17. **Prove It Works.** Never declare done on "it compiles." Verify against the real artifacts: 0-warning `Release` build (including `gcc -Wall -Wextra` on `win32_headless_shim.c`), `XamlHeadless.Verification` passing all conformance tests, real design-system diagnostics, fault-injection proofs, and actual PNG inspection when visual output changes.
18. **Fix Root Causes.** Reproduce first and trace every visual defect (`DS001`, `DS003`, `ASY001`, `RND001`, `RND002`) to the first place the engine, shim, or layout went wrong. Do not mask missing P/Invokes, broken measurement, or stuck animations with silent catches or clamped values. Never add design-system-specific hacks in the engines; fix the underlying WPF or MAUI mechanism so it transfers to any library.
19. **Sequence Work into Verifiable Units.** Land work in small increments where each unit ends in a green build and verification run. Put the failing conformance test or fault proof before the fix.
20. **Test Behavior, Not Implementation.** Conformance tests in `XamlHeadless.Verification` must drive `HeadlessWpfEngine` and `HeadlessMauiEngine` through their public APIs and assert observable outputs (`LayoutNode` bounds, pixel samples, `PixelSha256` determinism, `DiagnosticsReport`, `Win32HeadlessState`). Avoid assertions pinned to private helpers.
21. **Explain the Number.** Before reporting any render time, RPS, or allocation delta, name the limiter from `RenderPhaseTimings` or profiling, verify `Release` builds and warm caches, run multiple alternating trials, and confirm `DiagnosticsReport.Passed` so fast failures never count as speedups.

### Delegation

22. **Guard the Context Window.** Route large codebase surveys or multi-library audits to subagents and keep concise findings in the main thread.
23. **Never Block on the Human.** On reversible coding, testing, and cleanup tasks, decide, execute, verify, and report what you chose and why.

### Meta

24. **Encode Lessons in Structure.** Whenever a rendering pitfall, P/Invoke gap, or visual regression happens twice, encode it permanently as a conformance test, a `VisualDiagnosticsAnalyzer` rule, a `win32_headless_shim.c` export, or a CI check instead of repeating prose instructions.

---

## Repository Invariants

- **Transferability is mandatory.** `src/XamlHeadless.Core`, `src/XamlHeadless.Wpf`, and `src/XamlHeadless.Maui` must remain library-agnostic. Never hardcode control type names or styles specific to a single showcase library when a general WPF, MAUI, `IDrawable`, `SKCanvasView`, font, or Win32 mechanism solves it.
- **Zero warnings in Release.** Both C# (`dotnet build XamlHeadless.slnx -c Release`) and C (`gcc -shared -fPIC -O2 -Wall -Wextra` on `win32_headless_shim.c`) must compile with 0 warnings and 0 errors.
- **Bit-exact determinism.** Repeated renders of the same scene with identical inputs must produce identical `PixelSha256` digests.
- **Clean git tree.** Never commit `bin/`, `obj/`, `output/`, `.so`, `.dll`, or generated `.layout.json` / `.diagnostics.json` files. Curated documentation screenshots live only in `docs/images/`.

## Workspace Skills

| Skill | Location | When to Use |
| :--- | :--- | :--- |
| **poteto-mode** | `.agents/skills/poteto-mode/SKILL.md` | Full Poteto Mode workflow, playbooks, and worker rules tuned to `xaml-headless`. |
| **deslop** | `.agents/skills/deslop/SKILL.md` | Before every commit. Strips AI code slop from C#, C, and XAML diffs. |
| **unslop** | `.agents/skills/unslop/SKILL.md` | Before publishing prose, docs, commit messages, PR descriptions, or replies. |
| **benchmark-checklist** | `.agents/skills/benchmark-checklist/SKILL.md` | Before reporting or acting on any performance, latency, RPS, or allocation claim. |
| **verify-xaml-headless** | `.agents/skills/verify-xaml-headless/SKILL.md` | Before declaring any code, engine, shim, or showcase task done. |
