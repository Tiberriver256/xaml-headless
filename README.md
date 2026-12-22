# xaml-headless

Cross-platform, headless rendering engines for **WPF** and **.NET MAUI (Windows, Android, and iOS profiles)** running natively on **Linux** without a display server, emulator, or Windows host.

Built for testing XAML design systems, design-system compilers, and UI component libraries headlessly in CI—with deterministic pixel output, layout telemetry, native Win32 P/Invoke interception, and automated **renderer-vs-library fault attribution**.

---

## Highlights

- **Unmodified Open-Source Design Systems:** Tested end-to-end across **9 unmodified third-party XAML libraries** (5 WPF + 4 .NET MAUI) with **17 real multi-component scenes**, **1,743 visual-tree nodes**, and **100% engine coverage** (0 errors, 0 warnings).
- **Real WPF Engine + Native Win32 P/Invoke Shim:** Runs WPF's real `DependencyObject` / `Style` / `ControlTemplate` / `VisualStateManager` / layout / vector-drawing pipeline on Linux via [`IceTeaGroup.WPF-NT`](https://www.nuget.org/packages/IceTeaGroup.WPF-NT) plus a native C shared library (`libwin32headless.so`) that intercepts Win32 P/Invokes (`user32`, `dwmapi`, `uxtheme`, `ntdll`, `gdi32`, `kernel32`, `shell32`) via `NativeLibrary.SetDllImportResolver`—so libraries calling `DwmSetWindowAttribute`, `RtlGetVersion`, `GetSystemMetrics`, or `UxTheme#135` run without crashing and feed backdrop state (Mica / Acrylic / dark mode) directly into the headless compositor.
- **Real .NET MAUI Engine on Plain `net10.0`:** Loads real `Microsoft.Maui.Controls` (`10.0.130`), XAML resources, styles, `AppThemeBinding`, `VisualStateManager`, `SKCanvasView`, generic `IDrawable` (`GraphicsView`), embedded icon fonts (`FontImageSource`), and renders via SkiaSharp with switchable **Windows (WinUI 3)**, **Android (Material 3)**, and **iOS (Cupertino / UIKit)** platform profiles.
- **Fault Attribution (Library Bug vs. Renderer Bug):** `XamlHeadless.Verification` pairs a 30-test synthetic conformance suite (including 5× bit-exact SHA-256 determinism) with `VisualDiagnosticsAnalyzer` (`DS*` design-system issues, `RND*` renderer issues, `ASY*` assembly/P/Invoke/resource issues) so visual failures can be diagnosed automatically rather than guessed by eye.
- **CI-Ready Speed:** ~**41.8 ms** per MAUI scene (23.9 RPS single-threaded, **38.7 RPS** across 4 cores) and ~**73.3 ms** per WPF scene in Release hash mode on 4 Linux vCPUs.

---

## Visual Gallery (Rendered Headlessly on Linux)

### WPF Design Systems (5 Unmodified Libraries)

| WPF-UI `4.3.0` (Fluent Light) | WPF-UI `4.3.0` (`FluentWindow` + Live Mica DWM + Open `Popup`) |
| :---: | :---: |
| ![WPF-UI Fluent Showcase](docs/images/wpfui_fluent_showcase_light.png) | ![WPF-UI FluentWindow Mica & Popup](docs/images/wpfui_fluentwindow_mica_popup_light.png) |

| MaterialDesignInXAML `5.4.0` (Expanded Data & Tabs) | MahApps.Metro `3.0.0` (Metro Dark) |
| :---: | :---: |
| ![MaterialDesignInXAML Showcase](docs/images/materialdesigninxaml_expanded_data_tabs_light.png) | ![MahApps.Metro Dark Showcase](docs/images/mahapps_metro_metro_showcase_dark.png) |

| HandyControl `3.5.1` (Light) | ModernWpfUI `0.9.6` (WinUI 2 Light) |
| :---: | :---: |
| ![HandyControl Showcase](docs/images/handycontrol_hc_showcase_light.png) | ![ModernWpfUI Showcase](docs/images/modernwpf_winui2_showcase_light.png) |

### .NET MAUI Design Systems (4 Unmodified Libraries)

| UraniumUI.Material `3.0.0` (Android Light) | UraniumUI.Material `3.0.0` (Windows Dark) |
| :---: | :---: |
| ![UraniumUI Android Light](docs/images/uraniumui_material3_showcase_android_light.png) | ![UraniumUI Windows Dark](docs/images/uraniumui_material3_showcase_windows_dark.png) |

| AlohaKit `1.0.100` (`IDrawable` Graphics, iOS Light) | Syncfusion.Maui.Toolkit `1.0.13` (Android Light) |
| :---: | :---: |
| ![AlohaKit iOS Light](docs/images/alohakit_graphics_showcase_ios_light.png) | ![Syncfusion Toolkit Android Light](docs/images/syncfusion_toolkit_sf_showcase_android_light.png) |

| CommunityToolkit.Maui `14.2.2` + `SkiaSharp.Views` + `FontImageSource` (iOS Light) |
| :---: |
| ![CommunityToolkit + SkiaSharp + MaterialSymbols](docs/images/community_skia_toolkit_skcanvas_icons_ios_light.png) |

### .NET MAUI Cross-Platform Profile Comparison (Same XAML Tree → 3 OS Profiles)

| Windows (WinUI 3) | Android (Material 3) | iOS (Cupertino / UIKit) |
| :---: | :---: | :---: |
| ![MAUI Windows Profile](docs/images/maui_gallery_expanded_components_windows_light.png) | ![MAUI Android Profile](docs/images/maui_gallery_expanded_components_android_light.png) | ![MAUI iOS Profile](docs/images/maui_gallery_expanded_components_ios_light.png) |

---

## Architecture

```text
xaml-headless/
├── src/
│   ├── XamlHeadless.Core/           # Shared RenderContract, LayoutNode, diagnostics & SHA-256 models
│   ├── XamlHeadless.Wpf/            # Headless WPF engine (WPF-NT + Skia PNG + Popup + DWM backdrop)
│   │   ├── HeadlessWpfEngine.cs     # Warm window host, visual-tree layout dump, Popup & Mica compositing
│   │   ├── Win32HeadlessShim.cs     # NativeLibrary.SetDllImportResolver hook & live call telemetry
│   │   └── Native/
│   │       └── win32_headless_shim.c # Virtual HWND/HDC/HMONITOR/DWM/UxTheme/RtlGetVersion C shim
│   ├── XamlHeadless.Maui/           # Headless .NET MAUI engine on plain net10.0
│   │   ├── HeadlessMauiEngine.cs    # Pooled host, deterministic PNG/hash & layout JSON export
│   │   ├── HeadlessMauiRuntime.cs   # HeadlessViewHandler, HeadlessAnimationManager, FontImageSource discovery
│   │   ├── PlatformProfile.cs       # Windows, Android, and iOS metric/typography/control profiles
│   │   └── SkiaMauiPainter.cs       # SkiaSharp renderer (layout, ZIndex, ScrollView, IDrawable, SKCanvasView)
│   └── XamlHeadless.Verification/   # 30 conformance tests, VisualDiagnosticsAnalyzer, fault injection & benchmarks
└── samples/
    ├── WpfShowcase/                 # 5 WPF design systems (11 renders)
    └── MauiShowcase/                # 4 MAUI toolkits × 3 OS profiles (9 renders)
```

### How the WPF Engine Works

1. **Real WPF Runtime on Linux:** Uses `IceTeaGroup.WPF-NT` (`1.0.0-preview.10`) to execute standard WPF `Application`, `ResourceDictionary`, `Style`, `ControlTemplate`, `Trigger`, `DataTemplate`, `VisualStateManager`, and `Measure`/`Arrange` passes on a real STA `Dispatcher` thread.
2. **Win32 P/Invoke Interception (`libwin32headless.so`):** At compile time, MSBuild builds `src/XamlHeadless.Wpf/Native/win32_headless_shim.c` with `gcc -shared -fPIC -O2`. At runtime, `Win32HeadlessShim.Install(...)` registers a `NativeLibrary.SetDllImportResolver` for the target design-system assemblies (plus any transitively loaded WPF UI libraries) that redirects Win32 DLL names (`user32`, `dwmapi`, `uxtheme`, `ntdll`, `gdi32`, `kernel32`, `shell32`, `shcore`) to `libwin32headless.so`.
   - Implements virtual window handles (`HWND`), monitor/work-area geometry (`HMONITOR`), device context DPI (`GetDeviceCaps` → 96 DPI), Windows 11 version reporting (`RtlGetVersion` → `10.0.22631`), dark-mode `UxTheme` ordinal `#135`, and DWM attribute tracking (`DWMWA_SYSTEMBACKDROP_TYPE`, `DWMWA_USE_IMMERSIVE_DARK_MODE`, `DWMWA_WINDOW_CORNER_PREFERENCE`, `DwmExtendFrameIntoClientArea`).
   - Audited across **264 P/Invoke declarations** in the 5 WPF libraries; intercepts **25 live calls across 15 unique Win32 APIs** during showcase & verification runs.
3. **Compositing & Fast Encoding:** Composites live open `Popup` / `PopupRoot` overlays at their computed `PlacementTarget` coordinates, applies DWM Mica/Acrylic backdrop tinting when requested by libraries like `WPF-UI`'s `FluentWindow`, and encodes pixel buffers directly via SkiaSharp (`SKPixmap.Encode`) instead of WPF's managed `PngBitmapEncoder`—cutting WPF memory allocations by **63%** and latency by **39%**.

### How the .NET MAUI Engine Works

1. **Plain `net10.0` (No Android/iOS/Windows Workloads Needed):** References `Microsoft.Maui.Controls` (`10.0.130`) directly on Linux without mobile SDKs or emulators.
2. **Headless Handler & Dispatcher Runtime:** Installs a complete `IMauiContext` with `HeadlessViewHandler`, synchronous `HeadlessAnimationManager`, deterministic `IDispatcher`, and generic `DispatchProxy`-backed `ITextMeasurer` / `ICanvas` bridges so custom-drawn controls (like AlohaKit and Syncfusion Toolkit `IDrawable` implementations) execute their real drawing code against SkiaSharp.
3. **Platform Profiles:** `MauiPlatformProfile.Windows`, `MauiPlatformProfile.Android`, and `MauiPlatformProfile.iOS` configure OS-appropriate typography, metrics, control chrome, focus rings, switches, sliders, checkboxes, and spacing so the same XAML tree can be regression-tested across all three target platforms simultaneously.
4. **SkiaSharp Views & Embedded Icon Fonts:** Executes real `SKCanvasView.PaintSurface` callbacks directly on the target `SKCanvas` and automatically discovers embedded `.ttf`/`.otf` font resources from loaded assemblies (e.g., `UraniumUI.Icons.MaterialSymbols`) for `FontImageSource`.

---

## Fault Attribution & Verification

To distinguish **design-system bugs** from **renderer bugs** or **host/assembly failures**, `XamlHeadless.Verification` runs three layers of automated checks:

1. **30/30 Synthetic Conformance Suite (100%):**
   - **18 MAUI tests:** Geometry/clipping, `ZIndex`, `ScrollView` offset, `TextTransform`, `LineBreakMode`, `AppThemeBinding`, `VisualStateManager`, `IDrawable`, `SKCanvasView`, `FontImageSource`, 3-OS profile differentiation, and 5× bit-exact SHA-256 determinism.
   - **12 WPF tests:** Vector geometry, gradients/brushes, `ControlTemplate` & triggers, `DataGrid` / `TabControl` layout, `FluentWindow` DWM Mica backdrop interception, open `Popup` overlay compositing, Win32 P/Invoke shim verification, and 5× bit-exact SHA-256 determinism.
2. **`VisualDiagnosticsAnalyzer` across 17 Real Scenes (9 Libraries):**
   - Classifies every anomaly into structured diagnostic buckets:
     - `DS*` — Design-system issues (collapsed controls, zero-size non-empty layouts, sibling overlaps, low contrast, missing styles/text).
     - `RND*` — Renderer issues (blank/uniform surface, unsupported control fallback, uncomposited popup, broken font measurement).
     - `ASY*` — Assembly / runtime / P/Invoke issues (unresolved `DllNotFoundException`, `EntryPointNotFoundException`, missing `pack://` or embedded resources).
   - **Verified Result:** `17 / 17 PASS`, `100.0%` engine coverage, `1,743` visual-tree nodes, `717` leaf controls, `0` errors, `0` warnings.
3. **3/3 Controlled Fault-Injection Proofs:**
   - Intentionally injects a design-system collapse (`DS003`), a broken P/Invoke / assembly failure (`ASY001`), and a blank-surface renderer fault (`RND002`) to prove the diagnostic classifier catches and attributes each failure category accurately.

---

## Benchmarks

Measured in `Release` mode on **Linux x64** (.NET `10.0.15`, 4 vCPUs):

| Mode | Resolution | Output | Mean | P50 | Throughput | Alloc / Render |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| **MAUI Warm Pooled** | `1470×1020` | PNG + JSON | `72.3 ms` | `71.5 ms` | `13.8 RPS` | `3.49 MB` |
| **MAUI CI Hash Mode** | `1470×1020` | SHA-256 (in-memory) | `41.8 ms` | `35.4 ms` | `23.9 RPS` | `3.40 MB` |
| **MAUI 4-Core Parallel** | `1470×1020` | SHA-256 (48 renders) | `1.24 s` total | — | **`38.7 RPS`** | — |
| **WPF Warm + Win32 Shim + Skia PNG** | `1560×930` | PNG + JSON | `116.3 ms` | `109.7 ms` | `8.6 RPS` | `8.06 MB` |
| **WPF CI Hash Mode** | `1560×930` | SHA-256 (in-memory) | `73.3 ms` | `73.6 ms` | `13.6 RPS` | `7.72 MB` |

---

## Quickstart

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- `gcc` (for compiling `libwin32headless.so` automatically during `dotnet build`)
- Standard Linux fonts (`fonts-liberation`, `fonts-dejavu-core`)

```bash
sudo apt-get update && sudo apt-get install -y gcc fonts-liberation fonts-dejavu-core
```

### Build & Run Verification Suite

```bash
dotnet build XamlHeadless.slnx -c Release
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build
```

### Render All Design-System Showcases

```bash
# Render all 5 WPF design systems (11 scenes -> samples/WpfShowcase/output/)
dotnet run --project samples/WpfShowcase/WpfShowcase.csproj -c Release --no-build

# Render all 4 .NET MAUI libraries across Windows, Android, and iOS (9 scenes -> samples/MauiShowcase/output/)
dotnet run --project samples/MauiShowcase/MauiShowcase.csproj -c Release --no-build
```

---

## Tested Libraries

| Platform | Library | Version | License |
| :--- | :--- | :---: | :---: |
| **WPF** | [WPF-UI (`Wpf.Ui`)](https://github.com/lepoco/wpfui) | `4.3.0` | MIT |
| **WPF** | [MaterialDesignInXAML (`MaterialDesignThemes`)](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit) | `5.4.0` | MIT |
| **WPF** | [MahApps.Metro](https://github.com/MahApps/MahApps.Metro) (+ ControlzEx) | `3.0.0` | MIT |
| **WPF** | [HandyControl](https://github.com/HandyOrg/HandyControl) | `3.5.1` | MIT |
| **WPF** | [ModernWpfUI](https://github.com/Kinnara/ModernWpf) | `0.9.6` | MIT |
| **.NET MAUI** | [UraniumUI.Material](https://github.com/enisn/UraniumUI) (+ MaterialSymbols) | `3.0.0` | MIT |
| **.NET MAUI** | [AlohaKit](https://github.com/jsuarezruiz/AlohaKit) | `1.0.100` | MIT |
| **.NET MAUI** | [Syncfusion.Maui.Toolkit](https://github.com/syncfusion/maui-toolkit) | `1.0.13` | MIT |
| **.NET MAUI** | [CommunityToolkit.Maui](https://github.com/CommunityToolkit/Maui) (+ `SkiaSharp.Views.Maui.Controls`) | `14.2.2` / `4.159.0` | MIT |

---

## Scope & Known Limitations

`xaml-headless` is designed to transfer cleanly to any pure XAML / `ControlTemplate` / `IDrawable` / `SKCanvasView` design system, including generated design-system libraries. Known platform boundaries that remain outside headless Linux rendering:

- **Native OS Views & Win32 Child Windows:** Controls that host an external OS surface (`WebView2`, `HwndHost`, `MediaElement`, or MAUI custom handlers written directly against native `UIView` / `Android.Views.View` / `Microsoft.UI.Xaml.FrameworkElement` without an `IDrawable` or XAML fallback) cannot render their external native surface on Linux.
- **Custom DirectX / HLSL Shaders:** WPF `ShaderEffect` pixel shaders (`ps_2_0` / `ps_3_0`) are not executed by the software rasterizer.
- **Font Parity:** Exact subpixel glyph metrics match the Linux font stack (`Liberation`, `DejaVu`, plus any embedded `.ttf`/`.otf` fonts shipped in your design system). For pixel-exact typography across OSes, bundle your design system's `.ttf`/`.otf` font files as embedded resources.

---

## License

MIT — see [LICENSE](LICENSE).
