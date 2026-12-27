<div align="center">

# xaml-headless

Headless rendering engines for WPF and .NET MAUI (Windows, Android, and iOS profiles) on Linux.

No Windows host, no display server, no Android emulators, and no macOS runners. Run real XAML libraries in Linux CI and get deterministic PNGs, pixel SHA-256 digests, layout trees, and automated fault attribution.

[![Build & Headless Verification](https://github.com/Tiberriver256/xaml-headless/actions/workflows/ci.yml/badge.svg)](https://github.com/Tiberriver256/xaml-headless/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![Linux x64](https://img.shields.io/badge/platform-Linux%20x64-FCC624?logo=linux&logoColor=black)
![Libraries Tested: 9](https://img.shields.io/badge/design%20systems-9%20unmodified-0EA5E9)
![Conformance: 30/30](https://img.shields.io/badge/conformance-30%2F30%20(100%25)-22C55E)
![Engine Coverage: 100%](https://img.shields.io/badge/engine%20coverage-100%25-10B981)
![License: MIT](https://img.shields.io/badge/license-MIT-blue)

[Quickstart](#quickstart) | [Gallery](#rendered-on-headless-linux) | [Architecture](#architecture) | [Docs](#documentation) | [Benchmarks](#benchmarks) | [Time to test](#time-to-test)

</div>

---

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/wpfui_fluentwindow_mica_popup_light.png" alt="WPF-UI FluentWindow with intercepted Mica DWM backdrop and open Popup overlay" />
      <br />
      <sub>WPF-UI 4.3.0 <code>FluentWindow</code> with intercepted DWM Mica and an open <code>Popup</code></sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/uraniumui_material3_showcase_windows_dark.png" alt="UraniumUI Material 3 rendered on the Windows Dark profile" />
      <br />
      <sub>UraniumUI.Material 3.0.0 running real <code>Microsoft.Maui.Controls</code> on plain <code>net10.0</code></sub>
    </td>
  </tr>
</table>

## Why `xaml-headless`

Testing a WPF or .NET MAUI design system in CI usually requires Windows VMs, Android emulators, and macOS runners. When a screenshot breaks, teams still have to guess whether the bug is in the design system or in the renderer.

| Dimension | VMs and emulators | `xaml-headless` on Linux x64 |
| :--- | :--- | :--- |
| CI runners | Windows, macOS, and Android emulator hosts | One Linux container with `.NET 10` and `gcc` |
| WPF Win32 P/Invokes | Requires Windows (`user32`, `dwmapi`, `uxtheme`, `ntdll`) | Intercepted by `libwin32headless.so` (150+ C exports) |
| .NET MAUI SDKs | Mobile and WinUI workloads | Plain `net10.0` with no mobile workloads |
| Render speed | Seconds to minutes per boot | 41.8 ms MAUI and 73.3 ms WPF (38.7 RPS on 4 cores) |
| Determinism | Flaky animations and GPU driver drift | Bit-exact SHA-256 across 5 consecutive runs |
| Failure triage | Manual screenshot inspection | Automated attribution (`DS*`, `ASY*`, `RND*`) |

## Architecture

```mermaid
flowchart LR
    subgraph Input["Unmodified WPF or .NET MAUI XAML"]
        W["WPF Styles, ControlTemplates,<br/>Triggers, FluentWindow, Popups"]
        M["MAUI XAML, AppThemeBinding,<br/>VSM, IDrawable, SKCanvasView"]
    end

    subgraph Engines["Headless Linux Engines (net10.0)"]
        WPFE["XamlHeadless.Wpf<br/>WPF-NT + libwin32headless.so<br/>Mica/Acrylic + Popup Compositor + Skia PNG"]
        MAUIE["XamlHeadless.Maui<br/>Microsoft.Maui.Controls + HeadlessViewHandler<br/>Windows / Android / iOS Profiles + SkiaMauiPainter"]
    end

    subgraph Output["Unified Contract"]
        OUT["PNG, Pixel SHA-256,<br/>LayoutNode JSON, RenderPhaseTimings"]
        VER["VisualDiagnosticsAnalyzer<br/>RND*, ASY*, DS* Attribution"]
    end

    W --> WPFE --> OUT
    M --> MAUIE --> OUT
    OUT --> VER
```

See [Architecture](docs/architecture.md), [Native Win32 shim](docs/win32-shim.md), and [.NET MAUI platform profiles](docs/maui-platform-profiles.md) for implementation details.

## Rendered on headless Linux

### Same .NET MAUI XAML across 3 OS profiles

`MauiPlatformProfile` applies calibrated metrics for Windows (WinUI 3), Android (Material 3), and iOS (UIKit) to the same XAML tree. Each profile sets button radii, switch sizes, checkbox shapes, entry chrome, `OnPlatform`, and iOS shadow clipping.

| Windows (WinUI 3) | Android (Material 3) | iOS (UIKit) |
| :---: | :---: | :---: |
| ![MAUI Windows profile](docs/images/maui_gallery_expanded_components_windows_light.png) | ![MAUI Android profile](docs/images/maui_gallery_expanded_components_android_light.png) | ![MAUI iOS profile](docs/images/maui_gallery_expanded_components_ios_light.png) |

### 5 unmodified WPF libraries

| WPF-UI `4.3.0` (Light) | MaterialDesignInXAML `5.4.0` (DataGrid and Tabs) |
| :---: | :---: |
| ![WPF-UI Fluent](docs/images/wpfui_fluent_showcase_light.png) | ![MaterialDesignInXAML](docs/images/materialdesigninxaml_expanded_data_tabs_light.png) |

<details>
<summary>More WPF renders: MahApps.Metro Dark, HandyControl, and ModernWpfUI</summary>
<br />

| MahApps.Metro `3.0.0` (Dark) | HandyControl `3.5.1` (Light) | ModernWpfUI `0.9.6` (WinUI 2) |
| :---: | :---: | :---: |
| ![MahApps.Metro Dark](docs/images/mahapps_metro_metro_showcase_dark.png) | ![HandyControl](docs/images/handycontrol_hc_showcase_light.png) | ![ModernWpfUI](docs/images/modernwpf_winui2_showcase_light.png) |

</details>

### 4 unmodified .NET MAUI libraries

| UraniumUI.Material `3.0.0` (Android Light) | Syncfusion.Maui.Toolkit `1.0.13` (Android Light) |
| :---: | :---: |
| ![UraniumUI Android Light](docs/images/uraniumui_material3_showcase_android_light.png) | ![Syncfusion Toolkit Android](docs/images/syncfusion_toolkit_sf_showcase_android_light.png) |

<details>
<summary>More .NET MAUI renders: AlohaKit IDrawable and CommunityToolkit with SKCanvasView and FontImageSource</summary>
<br />

| AlohaKit `1.0.100` (`IDrawable`, iOS Light) | CommunityToolkit.Maui `14.2.2`, `SKCanvasView`, and `FontImageSource` |
| :---: | :---: |
| ![AlohaKit iOS Light](docs/images/alohakit_graphics_showcase_ios_light.png) | ![CommunityToolkit and SkiaSharp](docs/images/community_skia_toolkit_skcanvas_icons_ios_light.png) |

</details>

## Quickstart

Install `gcc` and standard Linux fonts when building from source, or pack the `xaml-headless` CLI and NuGet packages (which bundle prebuilt `runtimes/linux-x64/native/libwin32headless.so`).

```bash
sudo apt-get update && sudo apt-get install -y gcc fonts-liberation fonts-dejavu-core
dotnet build XamlHeadless.slnx -c Release
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build
```

Use the `xaml-headless` CLI (`dotnet pack XamlHeadless.slnx -c Release -o nupkg` then `dotnet tool install --add-source ./nupkg XamlHeadless.Cli`):

```bash
xaml-headless render card.xaml --framework wpf --width 800 --height 480 --out out/
xaml-headless diff expected.png actual.png --out diff.png --report triage.html --min-ssim 0.99
xaml-headless test MyDesignSystem.dll --framework wpf --interactions --tokens tokens.json --lockfile snapshots.lock.json --report triage.html
xaml-headless calibrate compare artifacts/windows artifacts/linux --out artifacts/report
```

Render all 9 design systems:

```bash
dotnet run --project samples/WpfShowcase/WpfShowcase.csproj -c Release --no-build
dotnet run --project samples/MauiShowcase/MauiShowcase.csproj -c Release --no-build
```

<details open>
<summary>Render a WPF element in C#</summary>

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
<summary>Render a .NET MAUI view in C#</summary>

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

## Verification and fault attribution

`XamlHeadless.Diagnostics` combines layout-vs-pixel fault attribution (`VisualDiagnosticsAnalyzer`), CIEDE2000 color-aware SSIM diffing and interactive single-file HTML triage reports (`VisualDiffEngine` and `VisualTriageReportGenerator`), W3C/Figma design-token and WCAG 2.1 contrast oracles (`DesignTokenSpecOracle`), cross-OS layout IoU and chromaticity calibration (`CalibrationEvaluator` plus `.github/workflows/calibration.yml`), and compiled IL hot-path auditing (`CausalProfiler`). Visual failures are classified into three buckets:

- `DS001` and `DS003` (`DesignSystemOrXamlBug`). Zero-size text collapse or sibling text overlap over 30%.
- `ASY001` (`AsyncOrPlatformQuirk`). Visible leaf stuck at opacity `<= 0.01`, excluding dormant WPF template overlays.
- `RND000`, `RND001`, and `RND002` (`RendererBug`). Unreadable PNG, empty paint under 0.2% contrasting pixels, or `GenericFallback` control.

Measured results on Linux x64:

- 78 of 78 xUnit tests pass (0 Release warnings across 9 projects), covering property-based tests, differential checks, color-aware SSIM and CIEDE2000 diffs, HTML triage generation, W3C design-token WCAG checks, synthetic pointer/keyboard inputs, cross-OS layout IoU and color calibration, CLI commands, warm host parity, commutativity soundness, transition budget coverage, and constructor/container synthesis.
- Coverlet line coverage: `XamlHeadless.Core` 99.1% (462/466), `XamlHeadless.Diagnostics` 89.7% (2,069/2,307), `XamlHeadless.Wpf` 89.6% (802/895), `XamlHeadless.Maui` 86.6% (2,044/2,361), `XamlHeadless.Cli` 66.5% (300/451).
- 30 of 30 conformance tests pass (18 MAUI and 12 WPF), including 5 consecutive bit-exact SHA-256 runs.
- 17 of 17 real scenes across 9 unmodified libraries pass with 100.0% engine coverage, 1,743 visual nodes, 717 leaves, 0 errors, and 0 warnings.
- 3 of 3 controlled fault-injection proofs catch `DS003`, `ASY001`, and `RND002`.
- 11 hot rendering methods (including `HeadlessWpfEngine.RenderElementCore`) pass compiled IL auditing with 0 `box` opcodes.
- Single-process model-based testing traverses 426 components (263 exhaustive and 165 bounded), 3,012 states, 6,759 live-instance transitions, and 10,407 oracle checks (99.2% pass rate, 81 violations) across all 9 unmodified libraries in 24.44 seconds wall time (24.23 seconds CPU sum, cutting WPF processor time by 53.5% vs the prior sequential baseline).
- 150+ exported Win32 C functions intercept 25 live calls across 15 unique Win32 APIs during verification.
- `dotnet pack -c Release` produces all 5 NuGet packages (`XamlHeadless.Core`, `XamlHeadless.Diagnostics`, `XamlHeadless.Maui`, `XamlHeadless.Wpf` with `runtimes/linux-x64/native/libwin32headless.so`, and `XamlHeadless.Cli`) with 0 warnings.

## Benchmarks

Measured in `Release` mode on Linux x64 (`.NET 10.0.15`, 4 vCPUs, no GPU):

| Mode | Resolution | Output | Mean | P50 | Throughput | Alloc per render |
| :--- | :---: | :--- | :---: | :---: | :---: | :---: |
| MAUI warm pooled | `1470x1020` | PNG and JSON | `76.0 ms` | `68.9 ms` | `13.2 RPS` | `3.43 MB` |
| MAUI CI hash mode | `1470x1020` | In-memory SHA-256 | `38.6 ms` | `35.0 ms` | `25.9 RPS` | `3.32 MB` |
| MAUI 4-core parallel | `1470x1020` | In-memory SHA-256 (48 runs) | `1.15 s` total | n/a | `41.6 RPS` | n/a |
| WPF warm with pooled RTB and Skia PNG | `1560x930` | PNG and JSON | `76.6 ms` | `76.1 ms` | `13.1 RPS` | `2.13 MB` |
| WPF CI hash mode | `1560x930` | In-memory SHA-256 | `42.8 ms` | `41.8 ms` | `23.4 RPS` | `1.87 MB` |

## Documentation

| Document | Contents |
| :--- | :--- |
| [Architecture](docs/architecture.md) | WPF and MAUI render pipelines, sequence diagrams, Popup and Mica compositing, and `LayoutNode` output. |
| [Native Win32 shim](docs/win32-shim.md) | `libwin32headless.so`, `DllImportResolver`, 15 intercepted DLLs, live telemetry, and adding exports. |
| [.NET MAUI platform profiles](docs/maui-platform-profiles.md) | Windows, Android, and iOS metric table, `OnPlatform`, `AppThemeBinding`, and 6-cell matrix testing. |
| [Fault attribution](docs/fault-attribution.md) | Diagnostic codes (`RND*`, `ASY*`, `DS*`), decision flow, conformance tests, and fault-injection proofs. |
| [Model-based testing](docs/model-based-testing.md) | Single-process FSM walks, constructor/host synthesis, synthetic inputs, W3C token WCAG oracles, and Time to test. |
| [Onboarding a design system](docs/onboarding-design-system.md) | CLI usage, NuGet packaging, C# integration, CIEDE2000 color-aware diffing and HTML triage reports, cross-OS calibration, and troubleshooting. |
| [Benchmarks and profiling](docs/benchmarks.md) | Optimization deltas, `RenderPhaseTimings` fields, and CI runner capacity math. |
| [API reference](docs/api-reference.md) | Public types and method signatures across all five packages. |
| [Engineering rules](AGENTS.md) | 24 non-negotiable `pstack` principles and `.agents/skills/` (`poteto-mode`, `deslop`, `unslop`, `benchmark-checklist`, `verify-xaml-headless`). |

## Time to test

`LibraryModelTestRunner` and `ComponentStateMachineBuilder` reflect over every public component in an unmodified WPF or .NET MAUI assembly (synthesizing dependencies for parameterized constructors and wrapping faulted child-only WPF controls via `WpfContainerHostHelper`), mount and snapshot State 0 after styles apply, walk Eulerian-ordered transitions plus optional synthetic pointer/keyboard interactions on the live mounted control instance with deterministic virtual-time animation clocks, and verify five step-by-step oracles (`PropertyConformance`, `RoundTripVisualInvariance`, `Commutativity`, `RuntimeFault`, and pluggable `SpecOracle` / `DesignTokenSpecOracle`). All 9 libraries run in a single process by default so both wall-clock time and processor time stay minimal (with `--parallel-wpf` available as an opt-in multi-process mode). See [Model-based testing](docs/model-based-testing.md) or reproduce with `dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build -- --time-to-test` (add `--exhaustive`, `--parallel-wpf`, `--workers=N`, or `--violations`).

Measured in `Release` mode on Linux x64 (`.NET 10.0.15`, 4 vCPUs, `360x180` CI hash mode, 12-state and 24-transition cap per component, single-process execution):

| Framework | Library | Version | Components (rendered / discovered) | Exhaustive / constructible | States | Live transitions | Oracle checks (passed / total) | Violations | Time to test |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| WPF | [WPF-UI (`Wpf.Ui`)](https://github.com/lepoco/wpfui) | `4.3.0` | `65 / 66` | `40 / 65` | `429` | `971` | `1,401 / 1,407` | `6` | `4.08 s` |
| WPF | [MaterialDesignInXAML](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit) | `5.4.0` | `42 / 43` | `27 / 42` | `294` | `677` | `965 / 966` | `1` | `3.06 s` |
| WPF | [MahApps.Metro](https://github.com/MahApps/MahApps.Metro) and ControlzEx | `3.0.0` | `69 / 78` | `40 / 69` | `512` | `1,025` | `1,823 / 1,823` | `0` | `4.08 s` |
| WPF | [HandyControl](https://github.com/HandyOrg/HandyControl) | `3.5.1` | `118 / 123` | `92 / 118` | `671` | `1,601` | `2,262 / 2,267` | `5` | `6.93 s` |
| WPF | [ModernWpfUI](https://github.com/Kinnara/ModernWpf) | `0.9.6` | `41 / 44` | `24 / 41` | `297` | `682` | `956 / 986` | `30` | `2.78 s` |
| .NET MAUI | [UraniumUI.Material](https://github.com/enisn/UraniumUI) and MaterialSymbols | `3.0.0` | `22 / 24` | `11 / 22` | `187` | `433` | `632 / 656` | `24` | `841 ms` |
| .NET MAUI | [AlohaKit](https://github.com/jsuarezruiz/AlohaKit) | `1.0.100` | `18 / 20` | `13 / 19` | `118` | `276` | `406 / 409` | `3` | `363 ms` |
| .NET MAUI | [Syncfusion.Maui.Toolkit](https://github.com/syncfusion/maui-toolkit) | `1.0.13` | `43 / 55` | `10 / 44` | `454` | `970` | `1,716 / 1,725` | `9` | `1.96 s` |
| .NET MAUI | [CommunityToolkit.Maui](https://github.com/CommunityToolkit/Maui) and SkiaSharp | `14.2.2` | `8 / 9` | `6 / 8` | `50` | `124` | `165 / 168` | `3` | `135 ms` |
| **Total** | **9 unmodified MIT libraries** | | **`426 / 462`** | **`263 / 428`** | **`3,012`** | **`6,759`** | **`10,326 / 10,407`** | **`81`** | **`24.44 s` wall (`24.23 s` CPU)** |

## Known limits

- External OS child windows (`WebView2`, `HwndHost`, `MediaElement`) and MAUI custom handlers that call `UIView`, `Android.Views.View`, or `Microsoft.UI.Xaml.FrameworkElement` directly without a XAML or `IDrawable` fallback do not render on Linux.
- WPF `ShaderEffect` HLSL pixel shaders (`ps_2_0` and `ps_3_0`) do not run on the software rasterizer.
- Exact glyph widths depend on Linux fonts (`Liberation`, `DejaVu`) unless your library embeds its `.ttf` or `.otf` files or passes `FontDirectory`.

## License

MIT. See [LICENSE](LICENSE).
