---
name: benchmark-checklist
description: >-
  Vet any xaml-headless performance measurement (render latency, RPS, or managed allocations) before reporting or acting on it. Checks limiter, Release tuning, physical limits, error counts, repeatability, end-to-end impact, and proof the render work ran.
---

# Benchmark Checklist (`xaml-headless`)

Run this checklist before reporting or acting on any timing, throughput (RPS), or managed allocation number in `xaml-headless`. Answer every question with evidence from real runs, not guesses from reading code.

For a quick ballpark the user asked for, one run is enough. Still check questions 4 and 7 and state that it is a single run. Comparing two implementations is never a ballpark.

## Before Running

- Write down the exact claim you intend to report (for example, "WPF warm PNG encode p50 dropped from 190 ms to 110 ms at 1560x930").
- Read the benchmark code in `WpfConformanceAndBenchmarks.cs` or `MauiConformanceAndBenchmarks.cs` to confirm what is timed, warmed, and skipped.
- Check host state with `uptime` and `nproc`. If the host is noisy, interleave runs (A, B, A, B) and note the load.

## The Seven Questions

1. **Why not double?** Name the limiter from `RenderPhaseTimings` (`SetupMs`, `LayoutMs`, `AnimationSettleMs`, `PaintMs`, `PngEncodeMs`, `LayoutJsonMs`, `AllocatedBytes`) or a profiler (`dotnet-trace`, `perf`). A guess from reading code is not a limiter.
2. **Was it tuned?** Run both sides in `Release` mode (`dotnet run -c Release --no-build`), with warm caches (`_warmWindow`, `_pooledSurface`, `HeadlessFontRegistry`), identical resolution, identical `DpiScale`, and identical `WritePng` / `WriteLayoutJson` flags. Never compare a Debug run or cold-start run against a warm Release run.
3. **Did it break limits?** Check the arithmetic against `RenderPhaseTimings`. Removing a phase that took 20 ms out of 100 ms can speed up total latency by at most 20 ms (25%). Larger gains mean the run skipped work or hit a cache bug.
4. **Did it error?** Confirm `DiagnosticsReport.Passed == true`, 0 errors, 0 warnings, non-empty `PixelSha256`, and expected `NodeCount`. Crashes, empty canvases, and swallowed exceptions are always fast.
5. **Does it reproduce?** Run at least 5 alternating trials per side after warmup. Report median (p50) and min-to-max range. If the gap is smaller than the run-to-run spread, report no measurable difference.
6. **Does it matter?** Measure end-to-end render latency (`RenderElementWithTree` or `RenderViewWithTree`) alongside any micro-benchmark. A helper taking 1% of a render cannot move end-to-end RPS by more than 1%.
7. **Did it even happen?** Verify the full pipeline executed inside the timed window: real layout ran (`NodeCount > 0`), pixels were rasterized (non-uniform `PixelSha256` matching the baseline), and PNG bytes were actually encoded or hashed.

## Report Format

- Lead with the verdict: faster, slower, no measurable difference, or inconclusive.
- State the number with units, trial count, p50, range, managed allocation delta, and the measured limiter.
- Call the verdict inconclusive if you cannot name the limiter, ran untuned, or skipped questions 4 or 7.
