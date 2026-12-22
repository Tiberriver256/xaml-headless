---
name: verify-xaml-headless
description: >-
  Run the full real verification pipeline for xaml-headless: 0-warning Release build (C# + gcc libwin32headless.so), 30-test conformance suite, 17-scene 9-library visual diagnostics, 3 fault-injection proofs, and visual PNG checks. Use before declaring any code change done.
---

# Verify `xaml-headless`

Run the real build and verification pipeline before declaring any code, engine, C shim, or showcase task done. Compiling alone is never proof.

## Steps

### 1. Clean Release Build (0 Warnings, 0 Errors)

```bash
dotnet build XamlHeadless.slnx -c Release
```

Verify both C# projects and the native C shim (`gcc -shared -fPIC -O2 -Wall -Wextra` compiling `src/XamlHeadless.Wpf/Native/win32_headless_shim.c` into `libwin32headless.so`) finish with `0 Warning(s)` and `0 Error(s)`.

### 2. Full Conformance, Fault-Attribution, and Benchmark Suite

```bash
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build
```

Verify all gates pass with exit code `0`:
- Conformance tests: `30 / 30` pass (18 MAUI + 12 WPF), including 5x bit-exact `PixelSha256` determinism.
- Real design-system scenes: `17 / 17` pass across all 9 libraries with `100.0%` engine coverage, `0` errors, and `0` warnings.
- Fault-injection proofs: `3 / 3` pass (`DS003`, `ASY001`, `RND002`).
- Win32 P/Invoke shim: live calls intercepted with 0 unhandled `DllNotFoundException` or `EntryPointNotFoundException`.

### 3. Visual Inspection (When Rendering or Layout Changed)

If your edit touched `HeadlessWpfEngine`, `HeadlessMauiEngine`, `HeadlessMauiRuntime`, `SkiaMauiPainter`, `PlatformProfile`, `win32_headless_shim.c`, or showcase scenes:
1. Run the affected showcase (`samples/WpfShowcase` or `samples/MauiShowcase`) in Release mode.
2. Open the rendered PNGs directly with `view_file` to inspect visual output rather than relying on exit codes alone.
3. Confirm no generated `output/`, `.layout.json`, `.diagnostics.json`, or `.so` files are staged in `git status`.

### 4. Documentation Link Integrity (When Docs Changed)

If your edit touched `README.md` or `docs/*.md`, verify every relative link, image path, and heading anchor resolves to an existing file and heading.
