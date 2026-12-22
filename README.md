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

Install `gcc` and standard Linux fonts. `dotnet build` compiles `src/XamlHeadless.Wpf/Native/win32_headless_shim.c` into `libwin32headless.so` with zero warnings.

```bash
sudo apt-get update && sudo apt-get install -y gcc fonts-liberation fonts-dejavu-core
dotnet build XamlHeadless.slnx -c Release
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build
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

`XamlHeadless.Diagnostics` (`VisualDiagnosticsAnalyzer` and `CausalProfiler`) compares every `LayoutNode` bounding box against rendered PNG pixels, audits compiled IL for hot-path boxing, and classifies visual failures into three buckets:

- `DS001` and `DS003` (`DesignSystemOrXamlBug`). Zero-size text collapse or sibling text overlap over 30%.
- `ASY001` (`AsyncOrPlatformQuirk`). Visible leaf stuck at opacity `<= 0.01`, excluding dormant WPF template overlays.
- `RND000`, `RND001`, and `RND002` (`RendererBug`). Unreadable PNG, empty paint under 0.2% contrasting pixels, or `GenericFallback` control.

Measured results on Linux x64:

- 51 of 51 xUnit property-based, differential (WPF vs MAUI, warm vs ephemeral, pooled vs fresh, 4-core parallel vs sequential), stateful model-based FSM, virtual-clock animation, fault-recovery, and behavioral coverage tests pass in 5 seconds.
- Coverlet line coverage: `XamlHeadless.Core` 100.0% (418/418), `XamlHeadless.Wpf` 93.7% (1,280/1,366), `XamlHeadless.Diagnostics` 92.3% (2,136/2,314), `XamlHeadless.Maui` 87.3% (3,998/4,580).
- 30 of 30 conformance tests pass (18 MAUI and 12 WPF), including 5 consecutive bit-exact SHA-256 runs.
- 17 of 17 real scenes across 9 unmodified libraries pass with 100.0% engine coverage, 1,743 visual nodes, 717 leaves, 0 errors, and 0 warnings.
- 3 of 3 controlled fault-injection proofs catch `DS003`, `ASY001`, and `RND002`.
- 10 hot rendering methods pass compiled IL auditing with 0 `box` opcodes.
- Stateful model-based testing traverses 423 components (262 exhaustive and 164 bounded), 2,990 states, 7,203 live-instance transitions, and 9,191 oracle checks (99.2% pass rate, 78 upstream violations, 0 round-trip visual drifts) across all 9 unmodified libraries in 29.77 seconds.
- 150+ exported Win32 C functions intercept 25 live calls across 15 unique Win32 APIs during verification.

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
| [Model-based testing](docs/model-based-testing.md) | Stateful live-instance FSM walks, Eulerian edge ordering, step-by-step oracles (`PropertyConformance`, `RoundTripVisualInvariance`, `Commutativity`, `RuntimeFault`, `SpecOracle`), and Time to test. |
| [Onboarding a design system](docs/onboarding-design-system.md) | C# integration examples, SHA-256 lockfile CI gates, custom font bundling, and troubleshooting. |
| [Benchmarks and profiling](docs/benchmarks.md) | Optimization deltas, `RenderPhaseTimings` fields, and CI runner capacity math. |
| [API reference](docs/api-reference.md) | Public types and method signatures across all four projects. |
| [Engineering rules](AGENTS.md) | 24 non-negotiable `pstack` principles and `.agents/skills/` (`poteto-mode`, `deslop`, `unslop`, `benchmark-checklist`, `verify-xaml-headless`). |

## Time to test

`LibraryModelTestRunner` and `ComponentStateMachineBuilder` reflect over every public component in an unmodified WPF or .NET MAUI assembly, mount and snapshot State 0 after styles apply, walk Eulerian-ordered transitions on the same live mounted control instance with deterministic virtual-time animation clocks on both WPF and MAUI, and verify four built-in step-by-step oracles (`PropertyConformance`, `RoundTripVisualInvariance`, `Commutativity`, and `RuntimeFault` for setter, render, and `async void` exceptions, plus an optional pluggable `SpecOracle` for design-system definitions). See [Model-based testing](docs/model-based-testing.md) or reproduce with `dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build -- --time-to-test` (add `--exhaustive` to remove the 12-state and 24-transition caps).

Measured in `Release` mode on Linux x64 (`.NET 10.0.15`, 4 vCPUs, `360x180` CI hash mode, 12-state and 24-transition cap per component with exhaustive coverage reported explicitly):

| Framework | Library | Version | Components (rendered / discovered) | Exhaustive / constructible | States | Live transitions | Oracle checks (passed / total) | Violations | Time to test |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| WPF | [WPF-UI (`Wpf.Ui`)](https://github.com/lepoco/wpfui) | `4.3.0` | `64 / 66` | `40 / 64` | `420` | `1,032` | `1,235 / 1,240` | `5` | `4.85 s` |
| WPF | [MaterialDesignInXAML](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit) | `5.4.0` | `42 / 44` | `27 / 42` | `294` | `714` | `833 / 838` | `5` | `5.80 s` |
| WPF | [MahApps.Metro](https://github.com/MahApps/MahApps.Metro) and ControlzEx | `3.0.0` | `69 / 78` | `40 / 69` | `512` | `1,076` | `1,583 / 1,584` | `1` | `5.37 s` |
| WPF | [HandyControl](https://github.com/HandyOrg/HandyControl) | `3.5.1` | `118 / 124` | `92 / 118` | `671` | `1,763` | `2,033 / 2,038` | `5` | `7.65 s` |
| WPF | [ModernWpfUI](https://github.com/Kinnara/ModernWpf) | `0.9.6` | `40 / 44` | `24 / 41` | `286` | `718` | `840 / 868` | `28` | `3.01 s` |
| .NET MAUI | [UraniumUI.Material](https://github.com/enisn/UraniumUI) and MaterialSymbols | `3.0.0` | `21 / 24` | `10 / 21` | `185` | `466` | `585 / 605` | `20` | `885 ms` |
| .NET MAUI | [AlohaKit](https://github.com/jsuarezruiz/AlohaKit) | `1.0.100` | `18 / 20` | `13 / 19` | `118` | `302` | `362 / 365` | `3` | `349 ms` |
| .NET MAUI | [Syncfusion.Maui.Toolkit](https://github.com/syncfusion/maui-toolkit) | `1.0.13` | `43 / 55` | `10 / 44` | `454` | `996` | `1,493 / 1,501` | `8` | `1.72 s` |
| .NET MAUI | [CommunityToolkit.Maui](https://github.com/CommunityToolkit/Maui) and SkiaSharp | `14.2.2` | `8 / 9` | `6 / 8` | `50` | `136` | `149 / 152` | `3` | `140 ms` |
| **Total** | **9 unmodified MIT libraries** | | **`423 / 464`** | **`262 / 426`** | **`2,990`** | **`7,203`** | **`9,113 / 9,191`** | **`78`** | **`29.77 s`** |

## Known limits

- External OS child windows (`WebView2`, `HwndHost`, `MediaElement`) and MAUI custom handlers that call `UIView`, `Android.Views.View`, or `Microsoft.UI.Xaml.FrameworkElement` directly without a XAML or `IDrawable` fallback do not render on Linux.
- WPF `ShaderEffect` HLSL pixel shaders (`ps_2_0` and `ps_3_0`) do not run on the software rasterizer.
- Exact glyph widths depend on Linux fonts (`Liberation`, `DejaVu`) unless your library embeds its `.ttf` or `.otf` files or passes `FontDirectory`.

## License

MIT. See [LICENSE](LICENSE).
