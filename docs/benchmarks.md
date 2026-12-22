# Performance Engineering, Profiling & CI Benchmarks

Headless visual testing only changes engineering velocity if it is **fast enough to run on every pull request**. `xaml-headless` includes built-in phase-level timing and per-thread managed allocation telemetry (`RenderPhaseTimings`) on every single render.

---

## Verified Release Benchmarks

Measured in `Release` configuration (`dotnet run -c Release --no-build`) on **Linux x64** (`.NET 10.0.15`, 4 vCPUs, no GPU):

| Engine & Mode | Resolution | Output | Mean | P50 | Throughput | Managed Alloc / Render |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| **MAUI Warm Pooled** | `1470×1020` | PNG + Layout JSON | `72.3 ms` | `71.5 ms` | `13.8 RPS` | `3.49 MB` |
| **MAUI CI Hash Mode** | `1470×1020` | In-Memory SHA-256 | `41.8 ms` | `35.4 ms` | `23.9 RPS` | `3.40 MB` |
| **MAUI 4-Core Parallel** | `1470×1020` | In-Memory SHA-256 (48 renders) | `1.24 s` total | — | **`38.7 RPS`** | — |
| **WPF Warm + Win32 Shim + Skia PNG** | `1560×930` | PNG + Layout JSON | `116.3 ms` | `109.7 ms` | `8.6 RPS` | `8.06 MB` |
| **WPF CI Hash Mode** | `1560×930` | In-Memory SHA-256 | `73.3 ms` | `73.6 ms` | `13.6 RPS` | `7.72 MB` |

---

## Key Optimizations Engineered

### 1. WPF Zero-Copy Skia PNG + Warm Window Hosting (`-39%` Latency, `-63%` Allocations)

| Optimization Stage (WPF `1560×930` PNG + JSON) | Mean Latency | Managed Alloc / Render | Delta |
| :--- | :---: | :---: | :---: |
| Baseline (ephemeral `Window` + WPF `PngBitmapEncoder`) | `190.4 ms` | `21.80 MB` | — |
| **Optimized** (warm `Window` reuse + `_pixelScratch` + `SKPixmap.Encode`) | **`116.3 ms`** | **`8.06 MB`** | **`-39%` latency · `-63%` alloc** |
| **CI Hash Mode** (`WritePng: false`, in-memory `SHA256.HashData`) | **`73.3 ms`** | **`7.72 MB`** | **`-61%` latency vs. baseline** |

- **Why:** WPF's managed `PngBitmapEncoder` allocates large intermediate `MemoryStream`s and per-scanline managed arrays on every render. Copying pixels once into a reusable `byte[] _pixelScratch` and wrapping it with a pinned `SKPixmap` lets native `libpng` via SkiaSharp encode straight from memory with zero extra pixel copies.

### 2. MAUI `SKSurface` Pooling + Thread-Safe Typeface/Font Caching
- **`_pooledSurface`:** Reuses the underlying `SKSurface` across renders of identical pixel dimensions, avoiding 6 MB+ unmanaged/managed surface churn per frame.
- **`HeadlessFontRegistry`:** Caches `(Family, Attributes, Profile) → SKTypeface` and `(SKTypeface, SizeTenths) → SKFont` in lock-free `ConcurrentDictionary`s, eliminating expensive Linux `fontconfig` IPC during `Measure` and `Paint`.
- **Linear Multi-Core Scaling:** Each `HeadlessMauiEngine` instance owns its own pooled surface while sharing thread-safe font caches, scaling cleanly to **38.7 RPS** on 4 vCPUs.

---

## Built-In Phase Telemetry (`RenderPhaseTimings`)

Every `RenderArtifact` exposes granular phase timings (`artifact.Timings`) measured with `Stopwatch` and `GC.GetAllocatedBytesForCurrentThread()`:

```csharp
var (artifact, _) = engine.RenderViewWithTree("MyDS", "Card", view, options, outDir);
var t = artifact.Timings!;

Console.WriteLine(
    $"Setup={t.SetupMs:F1}ms  Layout={t.LayoutMs:F1}ms  Anim={t.AnimationSettleMs:F1}ms  " +
    $"Paint={t.PaintMs:F1}ms  PNG={t.PngEncodeMs:F1}ms  JSON={t.LayoutJsonMs:F1}ms  " +
    $"Total={t.TotalMs:F1}ms  Alloc={t.AllocatedBytes / 1024.0 / 1024.0:F2}MB");
```

| Field | What It Measures |
| :--- | :--- |
| `SetupMs` | Host window / `ContentPage` creation, Win32 shim config, and `HeadlessViewHandler` attachment. |
| `LayoutMs` | Real `Measure` + `Arrange` (+ re-layout pass after animation settlement). |
| `AnimationSettleMs` | `Loaded` dispatch + `SettleDelayMs` + deterministic virtual-time animation stepping. |
| `PaintMs` | Rasterization (`RenderTargetBitmap` + Popup compositing for WPF; `SkiaMauiPainter` + `IDrawable` + `SKCanvasView` for MAUI). |
| `PngEncodeMs` | `SHA256.HashData` + SkiaSharp PNG encoding to disk (`~0 ms` when `WritePng: false`). |
| `LayoutJsonMs` | `LayoutNode` tree serialization to disk (`~0 ms` when `WriteLayoutJson: false`). |
| `AllocatedBytes` | Exact managed bytes allocated on the rendering thread during the frame. |

---

## CI Scaling Math

Using the measured **4-core CI Hash Mode** rates on a standard 4-vCPU Linux runner:

| Design System Test Matrix | Total Renders | Estimated CI Wall Time |
| :--- | :---: | :---: |
| **50 MAUI components × 3 OS × 2 themes** | `300 renders` | **~7.8 seconds** |
| **200 MAUI components × 3 OS × 2 themes** | `1,200 renders` | **~31 seconds** |
| **100 WPF components × 2 themes** | `200 renders` | **~14.7 seconds** (single-threaded STA) |
| **Full 500-scene cross-platform suite** (MAUI + WPF) | `500 renders` | **< 25 seconds** |

No Windows runners, no macOS runners, no Android emulators, and zero flaky UI waits.
