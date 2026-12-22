# Benchmarks and profiling

Every render records wall-clock phase timings and thread-local managed allocations in `RenderArtifact.Timings` (`RenderPhaseTimings`).

## Release benchmarks

Measured in `Release` mode (`dotnet run -c Release --no-build`) on Linux x64 (`.NET 10.0.15`, 4 vCPUs, no GPU):

| Mode | Resolution | Output | Mean | P50 | Throughput | Alloc per render |
| :--- | :---: | :--- | :---: | :---: | :---: | :---: |
| MAUI warm pooled | `1470x1020` | PNG and JSON | `72.3 ms` | `71.5 ms` | `13.8 RPS` | `3.49 MB` |
| MAUI CI hash mode | `1470x1020` | In-memory SHA-256 | `41.8 ms` | `35.4 ms` | `23.9 RPS` | `3.40 MB` |
| MAUI 4-core parallel | `1470x1020` | In-memory SHA-256 (48 runs) | `1.24 s` total | n/a | `38.7 RPS` | n/a |
| WPF warm with shim and Skia PNG | `1560x930` | PNG and JSON | `116.3 ms` | `109.7 ms` | `8.6 RPS` | `8.06 MB` |
| WPF CI hash mode | `1560x930` | In-memory SHA-256 | `73.3 ms` | `73.6 ms` | `13.6 RPS` | `7.72 MB` |

## Optimization deltas

### WPF warm window and SkiaSharp PNG encoding

| Stage (WPF `1560x930`, PNG and JSON) | Mean latency | Managed alloc | Change vs baseline |
| :--- | :---: | :---: | :---: |
| Baseline (new `Window` per render and WPF `PngBitmapEncoder`) | `190.4 ms` | `21.80 MB` | n/a |
| Warm `Window`, reusable `_pixelScratch`, and `SKPixmap.Encode` | `116.3 ms` | `8.06 MB` | -39% latency, -63% alloc |
| CI hash mode (`WritePng: false`, in-memory `SHA256.HashData`) | `73.3 ms` | `7.72 MB` | -61% latency, -65% alloc |

WPF's managed `PngBitmapEncoder` allocated intermediate streams and scanline buffers on every frame. Copying `RenderTargetBitmap` pixels into a reusable `byte[] _pixelScratch` and encoding through a pinned `SKPixmap` removed those allocations.

### MAUI surface pooling and typeface caching

- `HeadlessMauiEngine` reuses one `SKSurface` across renders of matching dimensions, avoiding 6 MB+ surface reallocations per frame.
- `HeadlessFontRegistry` caches `SKTypeface` and `SKFont` entries in `ConcurrentDictionary` maps, avoiding Linux `fontconfig` IPC during `Measure` and `Paint`.
- Each parallel worker creates its own `HeadlessMauiEngine` instance and shares only lock-free font caches, scaling to `38.7 RPS` on 4 vCPUs.

## Reading `RenderPhaseTimings`

```csharp
var (artifact, _) = engine.RenderViewWithTree("MyDS", "Card", view, options, outDir);
var t = artifact.Timings!;

Console.WriteLine(
    $"Setup={t.SetupMs:F1}ms Layout={t.LayoutMs:F1}ms Anim={t.AnimationSettleMs:F1}ms " +
    $"Paint={t.PaintMs:F1}ms PNG={t.PngEncodeMs:F1}ms JSON={t.LayoutJsonMs:F1}ms " +
    $"Total={t.TotalMs:F1}ms Alloc={t.AllocatedBytes / 1024.0 / 1024.0:F2}MB");
```

| Field | Measured work |
| :--- | :--- |
| `SetupMs` | Host window or `ContentPage` setup, Win32 shim config, and handler tree creation. |
| `LayoutMs` | `Measure`, `Arrange`, and post-settle re-layout. |
| `AnimationSettleMs` | `Loaded` dispatch, `SettleDelayMs`, and virtual-time animation stepping. |
| `PaintMs` | Rasterization (`RenderTargetBitmap` and Popup compositing for WPF; `SkiaMauiPainter`, `IDrawable`, and `SKCanvasView` for MAUI). |
| `PngEncodeMs` | `SHA256.HashData` and SkiaSharp PNG encode (`~0 ms` when `WritePng: false`). |
| `LayoutJsonMs` | `LayoutNode` JSON serialization (`~0 ms` when `WriteLayoutJson: false`). |
| `AllocatedBytes` | Managed bytes allocated on the render thread during the call. |

## CI runner capacity

Projected wall time on a 4-vCPU Linux runner in CI hash mode:

| Test matrix | Renders | Projected wall time |
| :--- | :---: | :---: |
| 50 MAUI components x 3 OS x 2 themes | 300 | ~7.8 s |
| 200 MAUI components x 3 OS x 2 themes | 1,200 | ~31 s |
| 100 WPF components x 2 themes | 200 | ~14.7 s (single-threaded STA) |
| 500-scene mixed MAUI and WPF suite | 500 | < 25 s |
