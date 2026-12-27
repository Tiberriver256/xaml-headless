# Benchmarks and profiling

Every render records wall-clock phase timings and thread-local managed allocations in `RenderArtifact.Timings` (`RenderPhaseTimings`). `CausalProfiler` (`src/XamlHeadless.Diagnostics/CausalProfiler.cs`) adds Coz-style virtual speedup profiling and compiled IL opcode auditing.

## Release benchmarks

Measured in `Release` mode (`dotnet run -c Release --no-build`) on Linux x64 (`.NET 10.0.15`, 4 vCPUs, no GPU):

| Mode | Resolution | Output | Mean | P50 | Throughput | Alloc per render |
| :--- | :---: | :--- | :---: | :---: | :---: | :---: |
| MAUI warm pooled | `1470x1020` | PNG and JSON | `76.0 ms` | `68.9 ms` | `13.2 RPS` | `3.43 MB` |
| MAUI CI hash mode | `1470x1020` | In-memory SHA-256 | `38.6 ms` | `35.0 ms` | `25.9 RPS` | `3.32 MB` |
| MAUI 4-core parallel | `1470x1020` | In-memory SHA-256 (48 runs) | `1.15 s` total | n/a | `41.6 RPS` | n/a |
| WPF warm with pooled RTB and Skia PNG | `1560x930` | PNG and JSON | `76.6 ms` | `76.1 ms` | `13.1 RPS` | `2.13 MB` |
| WPF CI hash mode | `1560x930` | In-memory SHA-256 | `42.8 ms` | `41.8 ms` | `23.4 RPS` | `1.87 MB` |

## Optimization deltas

### WPF pooled `RenderTargetBitmap`, warm root `Border`, and SkiaSharp PNG

| Stage (WPF `1560x930`, PNG and JSON) | Mean latency | Paint phase | Managed alloc | Change vs baseline |
| :--- | :---: | :---: | :---: | :---: |
| Baseline (new `Window` and WPF `PngBitmapEncoder`) | `190.4 ms` | `40.6 ms` | `21.80 MB` | n/a |
| Warm `Window` and SkiaSharp `SKPixmap.Encode` | `116.3 ms` | `40.6 ms` | `8.06 MB` | -39% latency, -63% alloc |
| Pooled `RenderTargetBitmap.Clear()` and persistent root `Border` | `76.6 ms` | `10.5 ms` | `2.13 MB` | -60% latency, -90% alloc |
| CI hash mode (`WritePng: false`, `stackalloc` `SHA256.TryHashData`) | `42.8 ms` | `10.7 ms` | `1.87 MB` | -78% latency, -91% alloc |

Pooling `RenderTargetBitmap` across matching `(pixelWidth, pixelHeight, dpi)` eliminated ~5.8 MB of per-frame bitmap allocations and cut WPF rasterization time from 40.6 ms to 10.5 ms. Detaching the headless window's `PlatformWindowTarget` from `MediaContext` (`UnregisterICompositionTarget`) removes duplicate software raster passes during `PumpDispatcher()`, skipping full `LayoutNode` allocation in CI hash mode (`WriteLayoutJson: false`) via `CountVisualTreeNodes`, and binding `TimeManager` delegates cuts single-process WPF model-based testing CPU time from `45.05 s` to `20.93 s` (`-53.5%`).

### MAUI IL hygiene, pooled `SKPaint`, and conditional settle pass

- Replacing `Enum.HasFlag` with bitwise masks removed all 16 `box` IL opcodes across `DrawTextInRect`, `DrawFormattedSpans`, and `HeadlessFontRegistry.ResolveUncached` (enforced by CI via `CausalProfiler.AuditAssemblyIl`).
- Pooling `_fillPaint`, `_strokePaint`, `_textPaint`, and `_layerPaint` in `SkiaMauiPainter` and explicitly disposing `SKImageFilter` and `SKShader` handles eliminated per-node native paint churn.
- Tracking `HeadlessAnimationManager.TotalTicksExecuted` skips the second full-tree `Measure`/`Arrange` pass on static scenes, and guarding `InjectToolkitTextMeasurers` with an `AssemblyLoad` generation counter avoids `AppDomain.GetAssemblies()` allocations on warm renders.
- Fixing `HeadlessViewHandler.AttachChildrenHandlers` to recurse only on unattached children removed $O(N^2)$ handler walks during layout.
- Replacing per-pixel `SKBitmap.GetPixel` P/Invokes in `VisualDiagnosticsAnalyzer` with direct `ReadOnlySpan<byte>` indexing (`GetPixelSpan()`) removed thousands of native transitions per scene.

## Compiled IL hot-path audit

`XamlHeadless.Verification` verifies compiled Release IL directly via `System.Reflection.Metadata` across 11 hot methods (including `HeadlessWpfEngine.RenderElementCore`) and fails if any hot method reintroduces boxing:

| Method | IL bytes | `box` | `newobj` | `callvirt` |
| :--- | :---: | :---: | :---: | :---: |
| `SkiaMauiPainter.PaintView` | `1,731` | `0` | `0` | `58` |
| `SkiaMauiPainter.DrawTextInRect` | `1,124` | `0` | `0` | `28` |
| `HeadlessViewHandler.GetDesiredSize` | `1,084` | `0` | `0` | `36` |
| `VisualDiagnosticsAnalyzer.ComputeNonUniformPixelRatio` | `469` | `0` | `0` | `8` |
| `HeadlessFontRegistry.ResolveUncached` | `296` | `0` | `3` | `11` |

## Reading `RenderPhaseTimings`

```csharp
var (artifact, _) = engine.RenderViewWithTree("MyDS", "Card", view, options, outDir);
var t = artifact.Timings!;

Console.WriteLine(
    $"Setup={t.SetupMs:F1}ms Layout={t.LayoutMs:F1}ms Anim={t.AnimationSettleMs:F1}ms " +
    $"Paint={t.PaintMs:F1}ms PNG={t.PngEncodeMs:F1}ms JSON={t.LayoutJsonMs:F1}ms " +
    $"Total={t.TotalMs:F1}ms Alloc={t.AllocatedBytes / 1024.0 / 1024.0:F2}MB");
```

## CI runner capacity

Projected wall time on a 4-vCPU Linux runner in CI hash mode:

| Test matrix | Renders | Projected wall time |
| :--- | :---: | :---: |
| 50 MAUI components x 3 OS x 2 themes | 300 | ~7.2 s |
| 200 MAUI components x 3 OS x 2 themes | 1,200 | ~29 s |
| 100 WPF components x 2 themes | 200 | ~8.6 s (single-threaded STA) |
| 500-scene mixed MAUI and WPF suite | 500 | < 18 s |
