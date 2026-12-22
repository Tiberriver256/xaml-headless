---
name: deslop
description: >-
  Remove AI-generated code slop from the branch diff before committing in xaml-headless (C#, C Win32 shim, and XAML). Use before every commit or when cleaning up generated code.
---

# Deslop (`xaml-headless`)

Inspect the current diff against `main` (`git diff main` plus untracked code files) and remove AI-generated slop introduced on the branch.

## Focus Areas (C#, C, and XAML)

- **Noise comments.** Delete comments that narrate obvious C# or C statements, restate a method signature, or summarize what the next line already says. Keep comments only when they document a non-obvious external constraint (such as a Win32 ordinal number, a WPF-NT quirk, or a third-party toolkit reflection contract).
- **Abnormal defensive guards.** Remove redundant `null` checks, speculative fallbacks, or silent `try { ... } catch { }` blocks on trusted internal paths (`SkiaMauiPainter`, `HeadlessViewHandler`, `VisualDiagnosticsAnalyzer`). Boundary guards belong only at system boundaries (`HeadlessRenderOptions`, XAML load, `pack://` URIs, reflection lookups on external assemblies, C ABI pointers in `win32_headless_shim.c`).
- **Type-system bypasses.** Replace unnecessary `object` casts, `dynamic`, or reflection hacks with real typed APIs when the type is in scope.
- **One-caller wrappers and dead code.** Inline single-caller helper methods that add indirection without clarity. Delete unused locals, unused `using` directives, dead branches, and speculative parameters.
- **Deep nesting.** Flatten deeply nested `if`/`foreach` blocks with early returns or `continue` guards.
- **C shim cleanliness (`win32_headless_shim.c`).** Check for unused variables, missing `pthread_mutex_unlock` on early returns, duplicate struct definitions, or `gcc -Wall -Wextra` warnings.
- **Style consistency.** Match the surrounding file's C# 14 idioms (file-scoped namespaces, target-typed `new()`, collection expressions `[]`, primary constructors where already used).

## Guardrails

- Keep observable behavior unchanged unless you uncover a clear bug.
- Make minimal, focused edits scoped to the branch diff. Do not rewrite untouched files.
- Re-run `dotnet build XamlHeadless.slnx -c Release` (0 warnings) and `dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build` after cleanup to prove nothing regressed.
- Keep the final summary to 1 to 3 sentences stating what slop was removed and the verification result.
