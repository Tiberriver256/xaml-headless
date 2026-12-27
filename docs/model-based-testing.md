# Model-based testing and Time to test

`XamlHeadless.Diagnostics` includes a reflection-based stateful model-based test runner (`ComponentStateMachineBuilder` and `LibraryModelTestRunner`) that reverse-engineers a finite state machine for every component in any WPF or .NET MAUI assembly, walks transitions on a single live control instance, verifies four step-by-step oracles, and measures total wall-clock **Time to test** for the entire library.

## How it works

```mermaid
flowchart LR
    ASM["Any Unmodified WPF or<br/>.NET MAUI Assembly (.dll)"] --> DISC["LibraryModelTestRunner.DiscoverComponentTypes<br/>Public Concrete FrameworkElement / View Subclasses"]
    DISC --> FSM["ComponentStateMachineBuilder.Build<br/>Reflect Boolean Props, Enum Props,<br/>and TemplateVisualState Attributes"]
    FSM --> GRAPH["FSM Graph Generator<br/>Exhaustive Product + All Single-Input Edges<br/>or Bounded 100% Axis-Value + Pairwise Covering"]
    GRAPH --> WALK["Live-Instance Stateful Walk<br/>Mutate Same Mounted Control + Scoped<br/>CapturingSynchronizationContext"]
    WALK --> ORACLES["4 Step-by-Step Oracles<br/>PropertyConformance, RoundTripVisualInvariance,<br/>Commutativity, Pluggable SpecOracle"]
    ORACLES --> REP["LibraryTimeToTestReport<br/>Exhaustive vs Bounded Counts, Live Transitions,<br/>Oracle Pass/Fail, Violations, Wall-Clock Time"]
```

### 1. Component discovery, constructor synthesis, and host wrapping

`LibraryModelTestRunner.DiscoverComponentTypes(assembly, baseControlType)` scans every public concrete subclass of `System.Windows.FrameworkElement` (WPF) or `Microsoft.Maui.Controls.View` (.NET MAUI) in the target assembly. Abstract classes and open generic definitions are skipped cleanly. For concrete components that require constructor parameters (such as `Snackbar(SnackbarPresenter)` or `TreeViewNodeView(TreeView)`), `LibraryModelTestRunner` synthesizes primitives, enums, strings, and depth-limited concrete object dependencies recursively. On WPF, `WpfContainerHostHelper` wraps faulted child-only controls (for example `TreeListViewItem`, `TabItem`, `ListBoxItem`, `MenuItem`, or library-specific `*Item` / `*Tab` pairs) inside their matching `ItemsControl` parent without hardcoding third-party library names.

### 2. Reverse-engineered state machine and exhaustive vs bounded coverage

For each constructible component, `ComponentStateMachineBuilder.Build(type, maxStatesPerComponent, defaultInstance, tryEveryInputInEveryState)` anchors State 0 to the component's real initial property values and discovers three kinds of `StateAxis`:

- **Boolean axes (`StateAxisKind.Boolean`).** Public read/write `bool` and `bool?` state properties declared by the library (skipping read-only WPF `DependencyProperty` wrappers) plus core control flags (`IsEnabled`, `IsChecked`, `IsToggled`, `IsIndeterminate`, `IsSelected`, `IsExpanded`, `IsReadOnly`, `IsRunning`, `IsPassword`, `IsThreeState`, `IsDefault`, `IsCancel`, `IsPressed`). When a nullable property defaults to `null`, `null` is preserved at index `0` of `Values`.
- **Enum axes (`StateAxisKind.Enum`).** Public read/write enum and nullable enum properties (`2` to `12` variants) such as severity, appearance, shape, size, orientation, or placement.
- **Visual state axes (`StateAxisKind.VisualState`).** States declared via `[TemplateVisualState(GroupName=..., Name=...)]` metadata, anchored at index `0` to the live `VisualStateGroup.CurrentState` (or canonical default state names such as `Normal`, `Default`, `Inactive`, `Closed`) rather than arbitrary attribute order.

When `RawStateSpaceSize <= maxStatesPerComponent`, `ComponentStateMachine.IsExhaustive` is `true` and `tryEveryInputInEveryState: true` emits every single-axis input edge from every state (`States.Count * sum(axis.Values.Count - 1)` directed transitions) ordered via Hierholzer's Eulerian circuit algorithm so consecutive transitions chain with zero redundant state seeks. When a component exceeds the state cap, `IsExhaustive` is `false` and the generator guarantees **100% coverage of every individual value on every axis** while avoiding conflicting `Minimum*` / `Maximum*` range mutations in the same bucket. Pass `ModelTestOptions.Exhaustive()` (or `--exhaustive` on the CLI) to remove both the state and transition caps.

### 3. Live stateful transition walks, synthetic interactions, and five oracles

Instead of creating a fresh control per state, `LibraryModelTestRunner` skips self-hosted elements whose `Parent` is already set by their constructor, mounts and renders `s0` once so implicit WPF/MAUI `Style` setters are captured in the baseline state, keeps the live control mounted across transitions (settling both WPF `TimeManager` and MAUI `IAnimationManager` animations via deterministic virtual clocks), optionally drives live `SyntheticInteractionKind` sequences (`PointerOver`, `Pressed`, `Focused`, `KeyActivate`, `Normal`) via `WpfSyntheticInput.Apply` or `MauiSyntheticInput.Apply` when `IncludeSyntheticInteractions = true`, and checks five oracles:

- **`PropertyConformance`.** After every transition, reads back each mutated property from the live instance and flags silently ignored setters or unexpected clobbering while respecting framework-declared WPF `CoerceValueCallback` and MAUI `BindableProperty.CoerceValue` callbacks.
- **`RoundTripVisualInvariance`.** Runs `s0 -> sK -> s0` on the clean baseline instance before the multi-transition walk, guarding against intentional domain-data side effects (`Value`, `Text`, `DisplayTime`, `Selected*`) and verifying visual determinism via a self-consistency re-render so only genuine dirty-invalidation or visual-state leaks are flagged. Covered `(0, k)` and `(k, 0)` edges and oracle checks are recorded so Step 3 skips duplicate edges without shrinking the planned transition window.
- **`Commutativity`.** Runs a 3-stage check on non-conflicting axis pairs: an unmounted pre-mount property check (0 renders), a warm live-instance visual and post-render property check reusing the mounted control, and fresh-instance confirmation only when the warm pass diverges (reading `instAB` properties immediately while still mounted before `instBA` replaces it on the shared host window so `Unloaded` popup closures cannot cause false failures).
- **`RuntimeFault`.** Records any exception thrown by a property setter, visual-state transition, synthetic interaction, render pass, or uncaught `async void` callback instead of dropping errors silently. When baseline `s0` and two consecutive transitions all throw hard render exceptions, the runner short-circuits the unrenderable control cleanly after recording the faults.
- **`SpecOracle` and `DesignTokenSpecOracle`.** Accepts any `Func<object, ComponentState, RenderArtifact, IReadOnlyList<string>>` callback on `ModelTestOptions`. Use `DesignTokenContract.Load("tokens.json")` with `DesignTokenSpecOracle.CreateMbtSpecOracle(contract)` to validate W3C/Figma `$value` / `$type` tokens (with `{alias}` resolution), dimensions, corner radii, font sizes, and WCAG 2.1 contrast ratios automatically at every state.

### 4. Async-void fault containment and single-core WPF CPU optimization

Unmodified UI libraries sometimes trigger `async void` property-changed handlers when state properties flip (for example, `UraniumUI.Material.Attachments.BackdropView.SlideToState`). `LibraryModelTestRunner` installs a scoped `CapturingSynchronizationContext` around transitions so uncaught `async void` exceptions are contained and drained into `ModelOracleKind.RuntimeFault` violations instead of terminating the test runner process.

`TimeToTestRunner.RunAllLibraries` runs all 9 libraries in a single process by default (`parallelWpf: false`) so total processor time stays minimal instead of multiplying CPU work across cold worker processes. Four single-core optimizations cut WPF MBT CPU time from `45.05 s` to `20.93 s` (`-53.5%` CPU) and total 9-library runtime from `51.79 s` wall (`49.60 s` CPU sum) to `24.44 s` wall (`24.23 s` CPU sum):

1. Detaching the headless window's `PlatformWindowTarget` from `MediaContext` (`UnregisterICompositionTarget`) stops `PumpDispatcher()` from running duplicate full-window software raster passes before `RenderTargetBitmap.Render(...)`.
2. Skipping `LayoutNode` tree materialization in CI hash mode (`WriteLayoutJson: false`) via a zero-allocation `CountVisualTreeNodes` pass eliminates per-render visual tree transform allocations.
3. Caching warm-host brushes, `Win32HeadlessShim.Configure` state, and strongly typed `TimeManager`/`TestTimingClock` delegates removes per-frame reflection and boxing.
4. Skipping duplicate Step 2 edges in Step 3 (without reducing Step 3's planned transition budget) and running commutativity warm-first avoids 4 cold WPF template mounts per component while matching always-cold verification with 0 missed violations across all 9 libraries.

Pass `--parallel-wpf` (and optionally `--workers=N`) when wall-clock latency matters more than total CPU time and you want LPT-ordered multi-process WPF sharding.

## Running Time to test on all 9 libraries

```bash
dotnet build XamlHeadless.slnx -c Release
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build -- --time-to-test
# Optional flags: --exhaustive, --parallel-wpf, --workers=2, --violations
```

Measured in `Release` mode on Linux x64 (`.NET 10.0.15`, 4 vCPUs, `360x180` CI hash mode, 12-state and 24-transition cap, single-process execution):

| Framework | Library | Components (rendered / discovered) | Exhaustive / constructible | States | Live transitions | Oracle checks (passed / total) | Violations | Time to test |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| WPF | WPF-UI `4.3.0` | `65 / 66` | `40 / 65` | `429` | `971` | `1,401 / 1,407` | `6` | `4.08 s` |
| WPF | MaterialDesignInXAML `5.4.0` | `42 / 43` | `27 / 42` | `294` | `677` | `965 / 966` | `1` | `3.06 s` |
| WPF | MahApps.Metro `3.0.0` | `69 / 78` | `40 / 69` | `512` | `1,025` | `1,823 / 1,823` | `0` | `4.08 s` |
| WPF | HandyControl `3.5.1` | `118 / 123` | `92 / 118` | `671` | `1,601` | `2,262 / 2,267` | `5` | `6.93 s` |
| WPF | ModernWpfUI `0.9.6` | `41 / 44` | `24 / 41` | `297` | `682` | `956 / 986` | `30` | `2.78 s` |
| .NET MAUI | UraniumUI.Material `3.0.0` | `22 / 24` | `11 / 22` | `187` | `433` | `632 / 656` | `24` | `841 ms` |
| .NET MAUI | AlohaKit `1.0.100` | `18 / 20` | `13 / 19` | `118` | `276` | `406 / 409` | `3` | `363 ms` |
| .NET MAUI | Syncfusion.Maui.Toolkit `1.0.13` | `43 / 55` | `10 / 44` | `454` | `970` | `1,716 / 1,725` | `9` | `1.96 s` |
| .NET MAUI | CommunityToolkit.Maui `14.2.2` | `8 / 9` | `6 / 8` | `50` | `124` | `165 / 168` | `3` | `135 ms` |
| **Total** | **9 unmodified libraries** | **`426 / 462`** | **`263 / 428`** | **`3,012`** | **`6,759`** | **`10,326 / 10,407`** | **`81`** | **`24.44 s` wall (`24.23 s` CPU)** |

## Running on your own design system (with W3C tokens and synthetic input)

```csharp
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;

using var engine = new HeadlessMauiEngine();
var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 360, 180, 1.0);
engine.ConfigureEnvironment(options, [new MyDesignSystemResources()]);

var contract = DesignTokenContract.Load("tokens.json");
var modelOptions = ModelTestOptions.Exhaustive(
    specOracle: DesignTokenSpecOracle.CreateMbtSpecOracle(contract)) with
{
    IncludeSyntheticInteractions = true
};

var report = LibraryModelTestRunner.RunForAssembly(
    libraryName: "MyDesignSystem",
    assembly: typeof(MyPrimaryButton).Assembly,
    framework: ".NET MAUI",
    baseControlType: typeof(Microsoft.Maui.Controls.View),
    renderState: (instance, state, sceneId) =>
        engine.RenderView("MyDesignSystem", sceneId, (Microsoft.Maui.Controls.View)instance, options, "output"),
    applyVisualState: (instance, stateName) =>
    {
        if (instance is Microsoft.Maui.Controls.VisualElement ve)
            HeadlessMauiEngine.GoToVisualState(ve, stateName);
    },
    testOptions: modelOptions,
    applyInteraction: (instance, kind) =>
    {
        if (instance is Microsoft.Maui.Controls.VisualElement ve)
            MauiSyntheticInput.Apply(ve, kind);
    });

Console.WriteLine($"{report.RenderedComponents} components ({report.ExhaustiveComponents} exhaustive), {report.LiveInstanceTransitions} live transitions, {report.OracleChecksPassed}/{report.OracleChecksTotal} oracle checks in {report.TotalElapsedMs:F0} ms");
```

