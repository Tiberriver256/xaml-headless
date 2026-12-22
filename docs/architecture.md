# Architecture

`xaml-headless` runs unmodified WPF and .NET MAUI control libraries on Linux without a display server, Windows host, or mobile emulator. Both engines emit the same output contract: a PNG image, a `LayoutNode` JSON tree, `RenderPhaseTimings`, a pixel SHA-256 digest, and a `DiagnosticsReport`.

## System overview

```mermaid
flowchart TB
    subgraph Input["Unmodified XAML Libraries"]
        WPF_DS["WPF ResourceDictionaries, Styles,<br/>ControlTemplates, FluentWindow, Popups"]
        MAUI_DS[".NET MAUI Views, Styles, AppThemeBinding,<br/>VSM, IDrawable, SKCanvasView"]
    end

    subgraph WPF_Pipe["XamlHeadless.Wpf (net10.0 on Linux)"]
        SHIM["Win32HeadlessShim<br/>DllImportResolver -> libwin32headless.so"]
        WPFNT["IceTeaGroup.WPF-NT HeadlessPlatform<br/>STA Dispatcher, Measure/Arrange, RenderTargetBitmap"]
        COMP["Headless Compositor<br/>DWM Mica/Acrylic Backdrop + Open Popup Alpha-Over"]
        SK_ENC["SkiaSharp PNG Encoder<br/>Reusable Scratch Buffer -> SKPixmap.Encode + SHA-256"]
    end

    subgraph MAUI_Pipe["XamlHeadless.Maui (plain net10.0)"]
        CTX["HeadlessMauiContext<br/>HeadlessViewHandler, Dispatcher, AnimationManager"]
        PROF["MauiPlatformProfile<br/>Windows (WinUI 3), Android (Material 3), iOS (UIKit)"]
        FONTS["HeadlessFontRegistry + SkiaTextMeasurerProxy<br/>Embedded .ttf/.otf Discovery, Cached SKTypeface/SKFont"]
        PAINT["SkiaMauiPainter + Pooled SKSurface<br/>Layout, ZIndex, ScrollView, IDrawable, SKCanvasView"]
    end

    subgraph Contract["XamlHeadless.Core + XamlHeadless.Verification"]
        ART["RenderArtifact<br/>PNG, PixelSha256, RenderPhaseTimings"]
        TREE["LayoutNode JSON Tree<br/>Bounds, Transforms, Opacity, Brushes, PainterCategory"]
        DIAG["VisualDiagnosticsAnalyzer<br/>Pixels vs LayoutNode -> RND*, ASY*, DS*"]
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

## Project layout

| Project | Target | Role |
| :--- | :---: | :--- |
| `src/XamlHeadless.Core` | `net10.0` | Shared records, validation, `SnapshotLockfile`, and JSON serialization. |
| `src/XamlHeadless.Diagnostics` | `net10.0` | `VisualDiagnosticsAnalyzer`, `CausalProfiler`, compiled-IL opcode auditor, and reflection-based model-based tester (`ComponentStateMachineBuilder`, `LibraryModelTestRunner`). |
| `src/XamlHeadless.Wpf` | `net10.0` | `HeadlessWpfEngine`, `Win32HeadlessShim`, and C source `Native/win32_headless_shim.c` compiled into `libwin32headless.so`. |
| `src/XamlHeadless.Maui` | `net10.0` | `HeadlessMauiEngine`, `HeadlessMauiContext`, `HeadlessViewHandler`, `HeadlessAnimationManager`, `MauiPlatformProfile`, `HeadlessFontRegistry`, `SkiaMauiPainter`. |
| `src/XamlHeadless.Verification` | `net10.0` | 30 conformance tests, 17-scene verification runner, 3 fault-injection proofs, benchmarks, IL audit, and 9-library Time to test runner. |
| `tests/XamlHeadless.Tests` | `net10.0` | xUnit property-based, differential, model-based, and Coverlet code-coverage test suite. |
| `samples/WpfShowcase` | `net10.0` | Renders 5 unmodified WPF libraries (11 scenes). |
| `samples/MauiShowcase` | `net10.0` | Renders 4 unmodified .NET MAUI libraries across 3 OS profiles (9 scenes). |

## WPF render pipeline

```mermaid
sequenceDiagram
    autonumber
    participant Caller
    participant Engine as HeadlessWpfEngine
    participant Shim as Win32HeadlessShim (C .so)
    participant WPF as WPF-NT Dispatcher and Window
    participant Skia as SkiaSharp Encoder

    Caller->>Engine: RenderElementWithTree / RenderWindowWithTree
    Engine->>Shim: Configure(width, height, dpi, isDark, accent)
    Engine->>WPF: Reuse warm Window or Show Window subclass
    WPF-->>Shim: Intercepted P/Invokes (DwmSetWindowAttribute, RtlGetVersion, UxTheme#135)
    Engine->>WPF: PumpDispatcher -> Measure -> Arrange -> UpdateLayout
    Engine->>Shim: GetState() (read DwmBackdropType)
    opt Backdrop requested on transparent window background
        Engine->>WPF: Apply Mica or Acrylic backdrop brush + UpdateLayout()
    end
    Engine->>WPF: RenderTargetBitmap.Render(root) -> CopyPixels(_pixelScratch)
    opt Open Popup overlays exist
        Engine->>WPF: Render Popup.Child to RTB and alpha-composite at PlacementTarget
    end
    Engine->>Skia: SHA256.HashData(_pixelScratch) + SKPixmap.Encode(PNG)
    Engine->>Caller: (RenderArtifact, LayoutNode)
```

1. **WPF runtime on Linux.** `IceTeaGroup.WPF-NT` (`1.0.0-preview.10`) executes standard `Application`, `ResourceDictionary`, `Style`, `ControlTemplate`, `Trigger`, `DataTemplate`, `VisualStateManager`, layout, and drawing passes on an STA thread.
2. **Win32 P/Invoke shim.** `HeadlessWpfEngine` calls `Win32HeadlessShim.Install()`, redirecting 15 Win32 and WinRT DLL names to `libwin32headless.so`. See [Native Win32 shim](win32-shim.md).
3. **Warm host window.** `RenderElementWithTree` keeps one hidden `Window` (`WindowStyle.None`, `ShowInTaskbar = false`) and swaps its `Content` between renders. `RenderWindowWithTree` boots custom `Window` subclasses (such as `FluentWindow` or `MetroWindow`) so `SourceInitialized` and `Loaded` execute through the Win32 shim.
4. **DWM backdrop compositing.** When a window calls `DwmSetWindowAttribute` for Mica, Acrylic, or MicaAlt and leaves its background transparent, the engine reads `Win32HeadlessShim.GetState()` and paints a matching backdrop brush behind the visual tree.
5. **Open Popup compositing.** `RenderTargetBitmap.Render(window)` omits `Popup` controls because WPF hosts them in separate `PopupRoot` windows. `HeadlessWpfEngine` finds open `Popup` instances, computes their offset from `PlacementTarget`, renders each `Popup.Child` offscreen, and alpha-composites it over `_pixelScratch`.
6. **SkiaSharp PNG encoding.** Copying pixels into a reusable `_pixelScratch` buffer and encoding via `SKPixmap.Encode` replaced WPF's `PngBitmapEncoder`. Per-render allocations dropped 63% (from 21.8 MB to 8.06 MB) and mean latency dropped 39% (from 190.4 ms to 116.3 ms).

## .NET MAUI render pipeline

```mermaid
sequenceDiagram
    autonumber
    participant Caller
    participant Engine as HeadlessMauiEngine
    participant Ctx as HeadlessMauiContext
    participant Anim as HeadlessAnimationManager
    participant Painter as SkiaMauiPainter

    Caller->>Engine: ConfigureEnvironment(options, resourceDictionaries)
    Engine->>Engine: Set HeadlessDeviceInfo, HeadlessDeviceDisplay, AppTheme
    Caller->>Engine: RenderViewWithTree(designSystem, sceneName, view, options, outDir)
    Engine->>Engine: InjectToolkitTextMeasurers(profile) via DispatchProxy
    Engine->>Ctx: Create ContentPage, Window, and HeadlessViewHandler tree
    Engine->>Ctx: Measure(width, height) -> Arrange(0, 0, width, height)
    Engine->>Anim: NotifyLoadedRecursive + SettleDelayMs + AdvanceVirtualFrames(120)
    opt Animations or async settle ran
        Engine->>Ctx: EnsureHandlerTree -> Re-Measure -> Re-Arrange
    end
    Engine->>Painter: Acquire pooled SKSurface -> PaintView(canvas, page)
    Engine->>Caller: SHA-256 + PNG + LayoutNode JSON
```

1. **Plain `net10.0`.** `XamlHeadless.Maui` references `Microsoft.Maui.Controls` (`10.0.130`) directly on Linux without Android, iOS, or WinUI workloads.
2. **Headless runtime.** `HeadlessDispatcher` runs dispatched callbacks immediately. `HeadlessAnimationManager` steps all `Microsoft.Maui.Animations.Animation` instances in virtual time (120 frames at 16.67 ms equals 2.0 seconds of animation completed in under 1 ms). `HeadlessViewHandler` measures controls using `MauiPlatformProfile` metrics and records arranged rects.
3. **Toolkit text measurement.** `SkiaTextMeasurerProxy` uses `DispatchProxy` to implement third-party text measurement interfaces (such as Syncfusion Toolkit's internal `ITextMeasurer`) against `HeadlessFontRegistry` so custom controls measure text identically to `SkiaMauiPainter`.
4. **Embedded font discovery.** `HeadlessFontRegistry` scans loaded NuGet assemblies for embedded `.ttf` and `.otf` resources (such as `UraniumUI.Icons.MaterialSymbols`) and caches `SKTypeface` and `SKFont` instances in `ConcurrentDictionary` maps to avoid repeated `fontconfig` IPC.
5. **Custom drawing.** `GraphicsView` executes real `IDrawable.Draw(ICanvas, RectF)` code via `Microsoft.Maui.Graphics.Skia.SkiaCanvas`. `SKCanvasView` runs its real `PaintSurface` handler on a clipped sub-canvas.
6. **Pooled `SKSurface`.** Each `HeadlessMauiEngine` reuses its `SKSurface` when dimensions match, keeping warm allocations at 3.40 MB per render.

## Unified output contract

Every render from either engine returns a `RenderArtifact` and a recursive `LayoutNode` tree:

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

Set `WritePng: false` and `WriteLayoutJson: false` in `HeadlessRenderOptions` to run CI hash mode. The engine computes the `LayoutNode` tree and `PixelSha256` in memory with zero disk writes.
