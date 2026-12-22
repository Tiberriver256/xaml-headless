<div align="center">

# xaml-headless

**Headless, cross-platform rendering engines for WPF and .NET MAUI (Windows · Android · iOS) running natively on Linux.**

*No Windows host. No display server. No Android emulators. No macOS runners. Deterministic pixels, layout trees, Win32 P/Invoke interception, and automated fault attribution in milliseconds.*

[![Build & Headless Verification](https://github.com/Tiberriver256/xaml-headless/actions/workflows/ci.yml/badge.svg)](https://github.com/Tiberriver256/xaml-headless/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![Platform: Linux x64](https://img.shields.io/badge/platform-Linux%20x64-FCC624?logo=linux&logoColor=black)
![Libraries Tested: 9](https://img.shields.io/badge/design%20systems-9%20unmodified-0EA5E9)
![Conformance: 30/30](https://img.shields.io/badge/conformance-30%2F30%20(100%25)-22C55E)
![Engine Coverage: 100%](https://img.shields.io/badge/engine%20coverage-100%25-10B981)
![License: MIT](https://img.shields.io/badge/license-MIT-blue)

[Quickstart](#quickstart) · [Visual Gallery](#visual-gallery-rendered-headlessly-on-linux) · [Architecture](#architecture) · [Documentation Hub](#documentation-hub) · [Benchmarks](#benchmarks)

</div>

---

## Hero Proof: Real Unmodified Libraries Rendered on Headless Linux

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/wpfui_fluentwindow_mica_popup_light.png" alt="WPF-UI FluentWindow with live Mica DWM backdrop and open Popup compositing" />
      <br />
      <sub><b>WPF-UI 4.3.0</b> · Live <code>FluentWindow</code> + intercepted DWM Mica + open <code>Popup</code></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/uraniumui_material3_showcase_windows_dark.png" alt="UraniumUI Material 3 Showcase on Windows Dark Profile" />
      <br />
      <sub><b>UraniumUI.Material 3.0.0</b> · Real <code>Microsoft.Maui.Controls</code> on plain <code>net10.0</code></sub>
    </td>
  </tr>
</table>

---

## Why `xaml-headless`?

Testing a XAML design system—or a Figma-to-XAML design-system compiler—traditionally requires a fragile farm of Windows VMs, Android emulators, and macOS runners. Worse, when a screenshot looks off, nobody knows whether the bug is in the **design system** or in the **test harness**.

| Dimension | Traditional UI CI (VMs + Emulators) | `xaml-headless` (Linux x64) |
| :--- | :--- | :--- |
| **Infrastructure** | Windows + macOS + Android Emulator runners | **Single Linux container** (`.NET 10` + `gcc`) |
| **WPF Win32 P/Invokes** | Requires Windows (`user32`, `dwmapi`, `uxtheme`, `ntdll`) | **Intercepted natively** via `libwin32headless.so` (150+ APIs) |
| **.NET MAUI Workloads** | Heavy Android / iOS / WinUI SDKs | **Plain `net10.0`** — zero mobile workloads required |
| **Speed** | Seconds to minutes per boot/snapshot | **`41.8 ms`** MAUI / **`73.3 ms`** WPF (**`38.7 RPS`** on 4 cores) |
| **Determinism** | Flaky animations, OS clock & GPU driver variance | **Bit-exact SHA-256** (verified 5× consecutively) |
| **Failure Triage** | Manual eyeball screenshot diffs | **Automated fault attribution** (`DS*` vs `ASY*` vs `RND*`) |

---

## Architecture

```mermaid
flowchart LR
    subgraph Input["Any Unmodified WPF or .NET MAUI XAML Library"]
        W["WPF Styles · ControlTemplates<br/>Triggers · FluentWindow · Popups"]
        M["MAUI XAML · AppThemeBinding<br/>VSM · IDrawable · SKCanvasView"]
    end

    subgraph Engines["Headless Linux Rendering Engines (net10.0)"]
        WPFE["XamlHeadless.Wpf<br/>WPF-NT + libwin32headless.so<br/>Mica/Acrylic + Popup Compositor + Skia PNG"]
        MAUIE["XamlHeadless.Maui<br/>Microsoft.Maui.Controls + HeadlessViewHandler<br/>Windows / Android / iOS Profiles + SkiaMauiPainter"]
    end

    subgraph Output["Unified Verification Contract"]
        OUT["PNG · Bit-Exact SHA-256<br/>LayoutNode JSON · RenderPhaseTimings"]
        VER["VisualDiagnosticsAnalyzer<br/>RND* · ASY* · DS* Fault Attribution"]
    end

    W --> WPFE --> OUT
    M --> MAUIE --> OUT
    OUT --> VER
```

> Deep dives: [**Architecture & Rendering Internals**](docs/architecture.md) · [**Native Win32 P/Invoke Shim**](docs/win32-shim.md) · [**MAUI Platform Profiles**](docs/maui-platform-profiles.md)

---

## Visual Gallery (Rendered Headlessly on Linux)

### Same .NET MAUI XAML Tree → 3 Calibrated OS Profiles

Render the exact same XAML tree across **Windows (WinUI 3)**, **Android (Material 3)**, and **iOS (UIKit)** simultaneously—capturing platform-specific button radii, switch sizes, checkbox chrome, entry styles, typography, `OnPlatform`, and iOS `CALayer.MasksToBounds` shadow clipping:

| Windows (`WinUI 3`) | Android (`Material 3`) | iOS (`UIKit`) |
| :---: | :---: | :---: |
| ![MAUI Windows Profile](docs/images/maui_gallery_expanded_components_windows_light.png) | ![MAUI Android Profile](docs/images/maui_gallery_expanded_components_android_light.png) | ![MAUI iOS Profile](docs/images/maui_gallery_expanded_components_ios_light.png) |

### 5 Unmodified WPF Design Systems

| WPF-UI `4.3.0` (Fluent Light) | MaterialDesignInXAML `5.4.0` (DataGrid & Tabs) |
| :---: | :---: |
| ![WPF-UI Fluent Showcase](docs/images/wpfui_fluent_showcase_light.png) | ![MaterialDesignInXAML Showcase](docs/images/materialdesigninxaml_expanded_data_tabs_light.png) |

<details>
<summary><b>View 3 more WPF design systems (MahApps.Metro Dark · HandyControl · ModernWpfUI)</b></summary>
<br />

| MahApps.Metro `3.0.0` (Dark) | HandyControl `3.5.1` (Light) | ModernWpfUI `0.9.6` (WinUI 2) |
| :---: | :---: | :---: |
| ![MahApps.Metro Dark](docs/images/mahapps_metro_metro_showcase_dark.png) | ![HandyControl](docs/images/handycontrol_hc_showcase_light.png) | ![ModernWpfUI](docs/images/modernwpf_winui2_showcase_light.png) |

</details>

### 4 Unmodified .NET MAUI Design Systems

| UraniumUI.Material `3.0.0` (Android Light) | Syncfusion.Maui.Toolkit `1.0.13` (Android Light) |
| :---: | :---: |
| ![UraniumUI Android Light](docs/images/uraniumui_material3_showcase_android_light.png) | ![Syncfusion Toolkit Android](docs/images/syncfusion_toolkit_sf_showcase_android_light.png) |

<details>
<summary><b>View 2 more .NET MAUI libraries (AlohaKit IDrawable · CommunityToolkit + SKCanvasView + MaterialSymbols)</b></summary>
<br />

| AlohaKit `1.0.100` (`IDrawable`, iOS Light) | CommunityToolkit.Maui `14.2.2` + `SKCanvasView` + `FontImageSource` |
| :---: | :---: |
| ![AlohaKit iOS Light](docs/images/alohakit_graphics_showcase_ios_light.png) | ![CommunityToolkit + SkiaSharp](docs/images/community_skia_toolkit_skcanvas_icons_ios_light.png) |

</details>

---

## Quickstart

### 1. Prerequisites (Linux)

```bash
sudo apt-get update && sudo apt-get install -y gcc fonts-liberation fonts-dejavu-core
```

> `dotnet build` automatically compiles `src/XamlHeadless.Wpf/Native/win32_headless_shim.c` → `libwin32headless.so` via `gcc` with zero warnings.

### 2. Build & Run Full Verification Suite (30 Conformance Tests + 9-Library Diagnostics + Benchmarks)

```bash
dotnet build XamlHeadless.slnx -c Release
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build
```

### 3. Render All 9 Design-System Showcases

```bash
# 5 WPF design systems -> samples/WpfShowcase/output/
dotnet run --project samples/WpfShowcase/WpfShowcase.csproj -c Release --no-build

# 4 .NET MAUI toolkits × 3 OS profiles -> samples/MauiShowcase/output/
dotnet run --project samples/MauiShowcase/MauiShowcase.csproj -c Release --no-build
```

### 4. Render Your Own Components in C#

<details open>
<summary><b>WPF Example (<code>HeadlessWpfEngine</code> + Win32 Shim)</b></summary>

```csharp
using System.Windows;
using XamlHeadless.Core;
using XamlHeadless.Wpf;

using var engine = new HeadlessWpfEngine();
engine.LoadResourceDictionaries([myDesignSystemDict]);

var element = (FrameworkElement)engine.ParseXaml("""
    <Button xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            Content="Publish Tokens" Width="180" Height="40" />
    """);

var (artifact, layoutTree) = engine.RenderElementWithTree(
    designSystem: "MyDesignSystem",
    sceneName: "PrimaryButton",
    content: element,
    options: new HeadlessRenderOptions(Width: 800, Height: 480, DpiScale: 1.5, Theme: TargetTheme.Light),
    outputDirectory: "output/wpf");
```

</details>

<details>
<summary><b>.NET MAUI Example (<code>HeadlessMauiEngine</code> across Windows / Android / iOS)</b></summary>

```csharp
using Microsoft.Maui.Controls;
using XamlHeadless.Core;
using XamlHeadless.Maui;

using var engine = new HeadlessMauiEngine();
var options = new HeadlessRenderOptions(
    Width: 800, Height: 480, DpiScale: 2.0,
    Theme: TargetTheme.Dark, Profile: PlatformProfileKind.MauiIos);

engine.ConfigureEnvironment(options, [myMauiResourceDictionary]);
var button = new Button { Text = "Publish Tokens" };
HeadlessMauiEngine.GoToVisualState(button, "PointerOver");

var (artifact, layoutTree) = engine.RenderViewWithTree(
    designSystem: "MyDesignSystem",
    sceneName: "PrimaryButtonHover",
    content: button,
    options: options,
    outputDirectory: "output/maui");
```

</details>

---

## Verification & Fault Attribution

`XamlHeadless.Verification` pairs synthetic conformance tests with **`VisualDiagnosticsAnalyzer`**, which cross-references every `LayoutNode` rect against actual rendered PNG pixels to attribute failures automatically:

- **`DS001` / `DS003` (`DesignSystemOrXamlBug`):** Collapsed `0×0` text controls or sibling text / floating-label overlaps (`> 30%`).
- **`ASY001` (`AsyncOrPlatformQuirk`):** Visible controls stuck at `Opacity <= 0.01` (with dormant WPF `ControlTemplate` hover/ripple/focus state layers cleanly filtered).
- **`RND000` / `RND001` / `RND002` (`RendererBug`):** Failed PNG decode, empty paint (`< 0.2%` contrasting pixels) inside a supported leaf, or `GenericFallback` control.

**Verified Suite Results:**
- **Conformance:** `30 / 30 PASS (100.0%)` (18 MAUI + 12 WPF, including 5× bit-exact SHA-256 determinism)
- **Real Design Systems:** `17 / 17 PASS` (`1,743` nodes · `717` leaves · **`100.0%` engine coverage** · `0` errors · `0` warnings)
- **Fault-Injection Proofs:** `3 / 3 PASS` (`DS003`, `ASY001`, `RND002`)
- **Win32 P/Invoke Shim:** `150+` exported Win32/DWM/UxTheme/GDI/WinRT functions · `25` live intercepted calls across `15` unique APIs

---

## Benchmarks

Measured in `Release` mode on **Linux x64** (`.NET 10.0.15`, 4 vCPUs, no GPU):

| Engine & Mode | Resolution | Output | Mean | P50 | Throughput | Alloc / Render |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| **MAUI Warm Pooled** | `1470×1020` | PNG + JSON | `72.3 ms` | `71.5 ms` | `13.8 RPS` | `3.49 MB` |
| **MAUI CI Hash Mode** | `1470×1020` | SHA-256 (in-memory) | `41.8 ms` | `35.4 ms` | `23.9 RPS` | `3.40 MB` |
| **MAUI 4-Core Parallel** | `1470×1020` | SHA-256 (48 renders) | `1.24 s` | — | **`38.7 RPS`** | — |
| **WPF Warm + Shim + Skia PNG** | `1560×930` | PNG + JSON | `116.3 ms` | `109.7 ms` | `8.6 RPS` | `8.06 MB` |
| **WPF CI Hash Mode** | `1560×930` | SHA-256 (in-memory) | `73.3 ms` | `73.6 ms` | `13.6 RPS` | `7.72 MB` |

---

## Documentation Hub

| Guide | What You'll Learn |
| :--- | :--- |
| [**Architecture & Rendering Internals**](docs/architecture.md) | End-to-end WPF & MAUI pipelines, sequence diagrams, `Popup` & Mica compositing, `SKSurface` pooling, and the `LayoutNode` contract. |
| [**Native Win32 P/Invoke Shim**](docs/win32-shim.md) | How `libwin32headless.so` + `DllImportResolver` intercepts 15 Win32 DLLs / 150+ APIs (`DwmSetWindowAttribute`, `RtlGetVersion`, `UxTheme#135`), live call telemetry, and adding new exports. |
| [**.NET MAUI Platform Profiles**](docs/maui-platform-profiles.md) | Full metric calibration matrix for Windows (WinUI 3), Android (Material 3), and iOS (UIKit), `OnPlatform`, `AppThemeBinding`, and iOS shadow clipping. |
| [**Fault Attribution & Verification**](docs/fault-attribution.md) | Diagnostic code catalog (`RND*`, `ASY*`, `DS*`), pixel-vs-layout decision flow, 30-test conformance suite, and fault-injection proofs. |
| [**Onboarding Your Design System**](docs/onboarding-design-system.md) | Step-by-step playbook for wiring your own WPF/MAUI component kit or Figma-to-XAML compiler into fast SHA-256 CI gates. |
| [**Benchmarks & Profiling**](docs/benchmarks.md) | Optimization breakdowns (`-39%` WPF latency / `-63%` alloc), `RenderPhaseTimings` telemetry, and CI runner capacity planning. |
| [**Public API Reference**](docs/api-reference.md) | Complete signatures for `XamlHeadless.Core`, `XamlHeadless.Wpf`, `XamlHeadless.Maui`, and `XamlHeadless.Verification`. |
| [**Engineering Rules (Poteto Mode)**](AGENTS.md) | Non-negotiable 24-principle engineering rules (`pstack`) plus workspace skills (`poteto-mode`, `deslop`, `unslop`, `benchmark-checklist`, `verify-xaml-headless`). |

---

## Tested Open-Source Libraries

| Framework | Library | Version | License |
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

## Scope & Honest Boundaries

`xaml-headless` transfers directly to any pure XAML, `ControlTemplate`, `IDrawable`, or `SKCanvasView` design system. Platform boundaries outside headless Linux rendering:

- **External OS Child Surfaces:** `WebView2`, `HwndHost`, `MediaElement`, and MAUI custom handlers written directly against native `UIView` / `Android.Views.View` / `Microsoft.UI.Xaml.FrameworkElement` without an `IDrawable` or XAML fallback cannot render their external native surface on Linux.
- **DirectX HLSL Shaders:** WPF `ShaderEffect` pixel shaders (`ps_2_0` / `ps_3_0`) are not executed by the software rasterizer.
- **Font Parity:** Exact glyph metrics depend on Linux system fonts (`Liberation`, `DejaVu`) unless your design system bundles its `.ttf`/`.otf` fonts as embedded resources or via `FontDirectory`.

---

## License

MIT — see [LICENSE](LICENSE).
