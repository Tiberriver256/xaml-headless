# Architecture & Rendering Internals

`xaml-headless` executes **real** WPF and .NET MAUI control libraries on headless Linux (no display server, no Windows VM, no Android/iOS emulators) and produces a **unified, deterministic verification contract** (`PNG` + `LayoutNode` JSON + `RenderPhaseTimings` + pixel `SHA-256` + `DiagnosticsReport`).

---

## System Overview

```mermaid
flowchart TB
    subgraph Input["Unmodified Design System / Generated XAML"]
        WPF_DS["WPF Libraries & ResourceDictionaries<br/>(Styles, ControlTemplates, Triggers, FluentWindow, Popups)"]
        MAUI_DS[".NET MAUI Libraries & XAML Views<br/>(Styles, AppThemeBinding, VSM, IDrawable, SKCanvasView)"]
    end

    subgraph WPF_Pipe["XamlHeadless.Wpf (net10.0 on Linux)"]
        SHIM["Win32HeadlessShim<br/>DllImportResolver → libwin32headless.so<br/>(150+ Win32/DWM/UxTheme/GDI/WinRT APIs)"]
        WPFNT["IceTeaGroup.WPF-NT HeadlessPlatform<br/>Real STA Dispatcher · Measure/Arrange · RenderTargetBitmap"]
        COMP["Headless Compositor<br/>DWM Mica/Acrylic Backdrop + Open Popup Alpha-Over"]
        SK_ENC["Zero-Copy SkiaSharp Encoder<br/>Reusable Scratch Buffer → SKPixmap.Encode + SHA-256"]
    end

    subgraph MAUI_Pipe["XamlHeadless.Maui (plain net10.0 — zero workloads)"]
        CTX["HeadlessMauiContext<br/>HeadlessViewHandler · HeadlessDispatcher · HeadlessAnimationManager"]
        PROF["MauiPlatformProfile<br/>Windows (WinUI 3) · Android (Material 3) · iOS (UIKit)"]
        FONTS["HeadlessFontRegistry + SkiaTextMeasurerProxy<br/>Embedded .ttf/.otf Discovery · Cached SKTypeface/SKFont"]
        PAINT["SkiaMauiPainter + Pooled SKSurface<br/>Layout · ZIndex · ScrollView · IDrawable · SKCanvasView"]
    end

    subgraph Contract["XamlHeadless.Core + XamlHeadless.Verification"]
        ART["RenderArtifact<br/>PNG · PixelSha256 · RenderPhaseTimings"]
        TREE["LayoutNode JSON Tree<br/>Bounds · Transforms · Opacity · Brushes · PainterCategory"]
        DIAG["VisualDiagnosticsAnalyzer<br/>Cross-References Pixels vs. LayoutNode Tree → RND* / ASY* / DS*"]
    end

    WPF_DS --> SHIM --> WPFNT --> COMP --> SK_ENC
    SK_ENC --> ART
    WPFNT --> TREE

    MAUI_DS --> CTX
    PROF --> CTX
    FONTS --> CTX
    CTX --> PAINT
    PAINT --> ART
    CTX --> TREE

    ART --> DIAG
    TREE --> DIAG
```

---

## Project Layout

| Project | Target | Responsibility |
| :--- | :---: | :--- |
| `src/XamlHeadless.Core` | `net10.0` | Shared contracts: `HeadlessRenderOptions`, `RenderArtifact`, `LayoutNode`, `RenderPhaseTimings`, `DiagnosticFinding`, `DiagnosticsReport`, `FaultAttribution`, `ArtifactSerializer`. |
| `src/XamlHeadless.Wpf` | `net10.0` | `HeadlessWpfEngine`, `Win32HeadlessShim`, and native C source `Native/win32_headless_shim.c` (auto-compiled to `libwin32headless.so` by MSBuild). |
| `src/XamlHeadless.Maui` | `net10.0` | `HeadlessMauiEngine`, `HeadlessMauiContext`, `HeadlessViewHandler`, `HeadlessAnimationManager`, `MauiPlatformProfile`, `HeadlessFontRegistry`, `SkiaMauiPainter`. |
| `src/XamlHeadless.Verification` | `net10.0` | `VisualDiagnosticsAnalyzer`, 30 synthetic conformance tests, 17-scene / 9-library verification runner, 3 fault-injection proofs, and Release benchmarks. |
| `samples/WpfShowcase` | `net10.0` | Renders 5 unmodified WPF design systems (11 scenes). |
| `samples/MauiShowcase` | `net10.0` | Renders 4 unmodified .NET MAUI design systems across 3 OS profiles (9 scenes). |

---

## WPF Engine Pipeline (`HeadlessWpfEngine`)

```mermaid
sequenceDiagram
    autonumber
    participant Caller
    participant Engine as HeadlessWpfEngine
    participant Shim as Win32HeadlessShim (C .so)
    participant WPF as WPF-NT Dispatcher & Window
    participant Skia as SkiaSharp Encoder

    Caller->>Engine: RenderElementWithTree / RenderWindowWithTree
    Engine->>Shim: Configure(width, height, dpi, isDark, accent)
    Engine->>WPF: Reuse warm Window (or Show custom Window subclass)
    WPF-->>Shim: Intercepted P/Invokes (DwmSetWindowAttribute, RtlGetVersion, UxTheme#135...)
    Engine->>WPF: PumpDispatcher() → Measure() → Arrange() → UpdateLayout()
    Engine->>Shim: GetState() (read DwmBackdropType: Mica / Acrylic / MicaAlt)
    opt Backdrop requested & transparent window background
        Engine->>WPF: Apply synthesized Mica / Acrylic backdrop brush + UpdateLayout()
    end
    Engine->>WPF: RenderTargetBitmap.Render(root) → CopyPixels(_pixelScratch)
    opt Open Popup / PopupRoot overlays found
        Engine->>WPF: Render each Popup.Child into RTB & alpha-composite at PlacementTarget
    end
    Engine->>Skia: SHA256.HashData(_pixelScratch) + SKPixmap.Encode(PNG)
    Engine->>Caller: (RenderArtifact, LayoutNode)
```

### Key WPF Engineering Details

1. **Real WPF Pipeline on Linux:** Built on `IceTeaGroup.WPF-NT` (`1.0.0-preview.10`), executing genuine `Application`, `ResourceDictionary`, `Style`, `ControlTemplate`, `Trigger`, `DataTemplate`, `VisualStateManager`, `Measure`/`Arrange`, and vector `DrawingContext` rasterization on a real STA thread.
2. **Global Win32 P/Invoke Shim:** Installed automatically in `HeadlessWpfEngine()` via `Win32HeadlessShim.Install()`. Any loaded design-system assembly calling `user32`, `dwmapi`, `uxtheme`, `ntdll`, `gdi32`, `shcore`, `kernel32`, `shell32`, or WinRT activation DLLs is transparently redirected into `libwin32headless.so`. See [Win32 P/Invoke Shim](win32-shim.md) for full internals.
3. **Warm Reusable Host Window (`reuseHostWindow = true`):** Creating and tearing down a top-level WPF `Window` on every render is expensive. `RenderElementWithTree` keeps a single hidden warm `Window` (`WindowStyle.None`, `ShowInTaskbar = false`) and swaps its `Content` between renders. For custom `Window` subclasses (such as WPF-UI's `FluentWindow` or MahApps' `MetroWindow`), `RenderWindowWithTree` boots the subclass directly so `SourceInitialized` and `Loaded` fire through the Win32 shim.
4. **Live DWM Backdrop Compositing:** When a window subclass invokes `DwmSetWindowAttribute(DWMWA_SYSTEMBACKDROP_TYPE, Mica | Acrylic | MicaAlt)` and leaves its background transparent, the engine reads `Win32HeadlessShim.GetState()` and synthesizes an OS-matched Mica/Acrylic gradient backdrop behind the visual tree before rasterization.
5. **Open `Popup` Overlay Compositing:** Standard `RenderTargetBitmap.Render(window)` omits WPF `Popup` controls because `Popup` hosts its visual tree in a separate `PopupRoot` HWND. `HeadlessWpfEngine` walks the logical/visual tree for open `Popup` instances (`IsOpen == true && Child is not null`), computes each popup's screen-relative offset from its `PlacementTarget` / `Placement` / `HorizontalOffset` / `VerticalOffset`, renders the popup subtree to an offscreen `RenderTargetBitmap`, and alpha-composites it over the main pixel buffer.
6. **Zero-Copy Skia PNG Encoding:** Replacing WPF's managed `PngBitmapEncoder` with a reusable `_pixelScratch` buffer + `SKPixmap.Encode(SKEncodedImageFormat.Png, 100)` reduced per-render managed allocations by **63%** (`21.8 MB` → `8.06 MB`) and total render latency by **39%** (`190.4 ms` → `116.3 ms`).

---

## .NET MAUI Engine Pipeline (`HeadlessMauiEngine`)

```mermaid
sequenceDiagram
    autonumber
    participant Caller
    participant Engine as HeadlessMauiEngine
    participant Ctx as HeadlessMauiContext
    participant Anim as HeadlessAnimationManager
    participant Painter as SkiaMauiPainter

    Caller->>Engine: ConfigureEnvironment(options, resourceDictionaries)
    Engine->>Engine: Inject HeadlessDeviceInfo, HeadlessDeviceDisplay, AppTheme
    Caller->>Engine: RenderViewWithTree(designSystem, sceneName, view, options, outDir)
    Engine->>Engine: InjectToolkitTextMeasurers(profile) via DispatchProxy
    Engine->>Ctx: Create ContentPage + Window + HeadlessViewHandler.EnsureHandlerTree()
    Engine->>Ctx: Measure(width, height) → Arrange(0, 0, width, height)
    Engine->>Anim: NotifyLoadedRecursive() + SettleDelayMs + AdvanceVirtualFrames(120)
    opt Animations or async settle ran
        Engine->>Ctx: EnsureHandlerTree() → Re-Measure() → Re-Arrange()
    end
    Engine->>Painter: Acquire pooled SKSurface → PaintView(canvas, page)
    Note over Painter: ZIndex sorting · ScrollView clip/offset · IDrawable · SKCanvasView · FontImageSource
    Engine->>Caller: SHA-256 + PNG + LayoutNode JSON → (RenderArtifact, LayoutNode)
```

### Key .NET MAUI Engineering Details

1. **Plain `net10.0` (No Platform Workloads Required):** References `Microsoft.Maui.Controls` (`10.0.130`) directly on Linux without installing `maui-android`, `maui-ios`, or `maui-windows` workloads.
2. **Complete Headless Runtime (`HeadlessMauiRuntime.cs`):**
   - `HeadlessDispatcher` / `HeadlessDispatcherProvider` — synchronous immediate dispatch (`IsDispatchRequired => false`) with instant timer ticking.
   - `HeadlessAnimationManager` — intercepts all `Microsoft.Maui.Animations.Animation` instances (`FadeTo`, `TranslateTo`, `ScaleTo`, floating-label transitions) and steps them deterministically in virtual time (`StepVirtualTime(120 * 16.6667 ms)` = 2.0 seconds of 60fps animation completed in sub-millisecond wall time).
   - `HeadlessViewHandler` — implements `IViewHandler` for every MAUI view, computing profile-calibrated intrinsic sizes (`GetDesiredSize`) and capturing arranged frames (`PlatformArrange`) without any native OS widget.
3. **Generic `DispatchProxy` Text Measurement Bridge:** Third-party MAUI toolkits (such as Syncfusion Toolkit's internal `ITextMeasurer` or `Microsoft.Maui.Graphics.ITextService`) expect a platform text measurer registered via reflection or DI. `SkiaTextMeasurerProxy` dynamically implements toolkit text-measurement interfaces using `HeadlessFontRegistry` + SkiaSharp so custom-drawn controls measure glyphs identically to how `SkiaMauiPainter` draws them.
4. **Automatic Embedded Font Discovery (`HeadlessFontRegistry`):** Lazily scans loaded NuGet assemblies for embedded `.ttf` and `.otf` manifest resources (such as `UraniumUI.Icons.MaterialSymbols`'s `MaterialSymbolsOutlined.ttf`), registers common short aliases, and caches `SKTypeface` and `SKFont` instances in `ConcurrentDictionary`s to eliminate expensive `fontconfig` IPC on hot render paths.
5. **Custom Graphics First-Class Support:**
   - **`GraphicsView` (`IDrawable`):** Executes the control's real `IDrawable.Draw(ICanvas, RectF)` via `Microsoft.Maui.Graphics.Skia.SkiaCanvas` directly on the scene's `SKCanvas` (powering AlohaKit and Syncfusion Toolkit controls).
   - **`SKCanvasView` (`SkiaSharp.Views.Maui.Controls`):** Invokes the real `OnPaintSurface(SKPaintSurfaceEventArgs)` callback on a clipped sub-surface so custom Skia charts, badges, and illustrations render natively.
6. **Pooled `SKSurface` Rendering:** Reuses an allocated `SKSurface` across renders of matching dimensions (`_pooledSurface`), keeping warm render allocations down to **3.40 MB** and enabling **38.7 RPS** across 4 cores.

---

## Unified Output Contract (`XamlHeadless.Core`)

Every render from either engine produces the exact same strongly-typed contract:

- **`RenderArtifact`** — metadata (`DesignSystem`, `SceneName`, `Framework`, `Profile`, `Theme`, `PixelWidth`, `PixelHeight`, `DpiScale`), output paths (`PngPath`, `LayoutJsonPath`), `NodeCount`, `RenderTimeMs`, phase-level `RenderPhaseTimings`, and bit-exact `PixelSha256`.
- **`LayoutNode`** — recursive visual tree dump capturing `Type`, `Name`, arranged geometry (`X`, `Y`, `Width`, `Height`), transforms (`TranslationX`, `TranslationY`, `Scale`), `Opacity`, `IsVisible`, `IsLeaf`, `PainterCategory`, `Text`, brushes (`Background`, `Foreground`, `BorderBrush`), `CornerRadius`, `FontFamily`, and `FontSize`.

Example `LayoutNode` excerpt emitted alongside every PNG:

```json
{
  "Type": "Button",
  "Name": "PrimaryCta",
  "X": 24,
  "Y": 112,
  "Width": 168,
  "Height": 44,
  "Scale": 1,
  "Opacity": 1,
  "IsVisible": true,
  "IsLeaf": true,
  "PainterCategory": "Button",
  "Text": "Publish Tokens",
  "Background": "#FF6750A4",
  "Foreground": "#FFFFFFFF",
  "CornerRadius": "20",
  "FontSize": 14
}
```

> [!TIP]
> In CI snapshot pipelines, set `WritePng: false` and `WriteLayoutJson: false` in `HeadlessRenderOptions` to run **CI Hash Mode**: the engine still computes the full `LayoutNode` tree in memory and returns the bit-exact `PixelSha256` digest without touching disk—nearly doubling throughput.

---

## Next Reading

- **[Win32 P/Invoke Shim (`libwin32headless.so`)](win32-shim.md)** — How WPF native calls are intercepted on Linux.
- **[.NET MAUI Platform Profiles](maui-platform-profiles.md)** — Windows, Android, and iOS metric calibration tables.
- **[Fault Attribution & Verification](fault-attribution.md)** — Diagnosing library bugs vs. renderer bugs automatically.
