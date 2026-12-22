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

### 1. Component discovery

`LibraryModelTestRunner.DiscoverComponentTypes(assembly, baseControlType)` scans every public concrete subclass of `System.Windows.FrameworkElement` (WPF) or `Microsoft.Maui.Controls.View` (.NET MAUI) in the target assembly. Abstract classes, open generic definitions, and types without a public parameterless constructor are counted in `DiscoveredComponents` and skipped cleanly.

### 2. Reverse-engineered state machine and exhaustive vs bounded coverage

For each constructible component, `ComponentStateMachineBuilder.Build(type, maxStatesPerComponent, defaultInstance, tryEveryInputInEveryState)` anchors State 0 to the component's real initial property values and discovers three kinds of `StateAxis`:

- **Boolean axes (`StateAxisKind.Boolean`).** Public read/write `bool` and `bool?` state properties declared by the library (skipping read-only WPF `DependencyProperty` wrappers) plus core control flags (`IsEnabled`, `IsChecked`, `IsToggled`, `IsIndeterminate`, `IsSelected`, `IsExpanded`, `IsReadOnly`, `IsRunning`, `IsPassword`, `IsThreeState`, `IsDefault`, `IsCancel`, `IsPressed`). When a nullable property defaults to `null`, `null` is preserved at index `0` of `Values`.
- **Enum axes (`StateAxisKind.Enum`).** Public read/write enum and nullable enum properties (`2` to `12` variants) such as severity, appearance, shape, size, orientation, or placement.
- **Visual state axes (`StateAxisKind.VisualState`).** States declared via `[TemplateVisualState(GroupName=..., Name=...)]` metadata, anchored at index `0` to the live `VisualStateGroup.CurrentState` (or canonical default state names such as `Normal`, `Default`, `Inactive`, `Closed`) rather than arbitrary attribute order.

When `RawStateSpaceSize <= maxStatesPerComponent`, `ComponentStateMachine.IsExhaustive` is `true` and `tryEveryInputInEveryState: true` emits every single-axis input edge from every state (`States.Count * sum(axis.Values.Count - 1)` directed transitions) ordered via Hierholzer's Eulerian circuit algorithm so consecutive transitions chain with zero redundant state seeks. When a component exceeds the state cap, `IsExhaustive` is `false` and the generator guarantees **100% coverage of every individual value on every axis** while avoiding conflicting `Minimum*` / `Maximum*` range mutations in the same bucket. Pass `ModelTestOptions.Exhaustive()` (or `--exhaustive` on the CLI) to remove both the state and transition caps.

### 3. Live stateful transition walks and five oracles

Instead of creating a fresh control per state, `LibraryModelTestRunner` skips self-hosted elements whose `Parent` is already set by their constructor, mounts and renders `s0` once so implicit WPF/MAUI `Style` setters are captured in the baseline state, keeps the live control mounted across transitions (settling both WPF `TimeManager` and MAUI `IAnimationManager` animations via deterministic virtual clocks), and checks five oracles:

- **`PropertyConformance`.** After every transition, reads back each mutated property from the live instance and flags silently ignored setters or unexpected clobbering while respecting framework-declared WPF `CoerceValueCallback` and MAUI `BindableProperty.CoerceValue` callbacks.
- **`RoundTripVisualInvariance`.** Runs `s0 -> sK -> s0` on the clean baseline instance before the multi-transition walk, guarding against intentional domain-data side effects (`Value`, `Text`, `DisplayTime`, `Selected*`) and verifying visual determinism via a self-consistency re-render so only genuine dirty-invalidation or visual-state leaks are flagged.
- **`Commutativity`.** Runs `Set A then Set B` on one live instance and `Set B then Set A` on a second live instance for non-conflicting axis pairs, verifying determinism on pixel divergences and flagging order-dependent setters.
- **`RuntimeFault`.** Records any exception thrown by a property setter, visual-state transition, render pass, or uncaught `async void` callback instead of dropping errors silently. When baseline `s0` and two consecutive transitions all throw hard render exceptions, the runner short-circuits the unrenderable control cleanly after recording the faults.
- **`SpecOracle`.** Accepts an optional `Func<object, ComponentState, RenderArtifact, IReadOnlyList<string>>` callback on `ModelTestOptions` so a design-system compiler can assert exact Figma or token expectations at every step.

### 4. Async-void fault containment

Unmodified UI libraries sometimes trigger `async void` property-changed handlers when state properties flip (for example, `UraniumUI.Material.Attachments.BackdropView.SlideToState`). `LibraryModelTestRunner` installs a scoped `CapturingSynchronizationContext` around transitions so uncaught `async void` exceptions are contained and drained into `ModelOracleKind.RuntimeFault` violations instead of terminating the test runner process.

## Running Time to test on all 9 libraries

```bash
dotnet build XamlHeadless.slnx -c Release
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build -- --time-to-test
# Pass --exhaustive to remove the 12-state and 24-transition per-component caps:
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build -- --time-to-test --exhaustive
```

Measured in `Release` mode on Linux x64 (`.NET 10.0.15`, 4 vCPUs, `360x180` CI hash mode, 12-state and 24-transition cap with exhaustive coverage reported explicitly):

| Framework | Library | Components (rendered / discovered) | Exhaustive / constructible | States | Live transitions | Oracle checks (passed / total) | Violations | Time to test |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| WPF | WPF-UI `4.3.0` | `64 / 66` | `40 / 64` | `420` | `1,032` | `1,235 / 1,240` | `5` | `4.85 s` |
| WPF | MaterialDesignInXAML `5.4.0` | `42 / 44` | `27 / 42` | `294` | `714` | `833 / 838` | `5` | `5.80 s` |
| WPF | MahApps.Metro `3.0.0` | `69 / 78` | `40 / 69` | `512` | `1,076` | `1,583 / 1,584` | `1` | `5.37 s` |
| WPF | HandyControl `3.5.1` | `118 / 124` | `92 / 118` | `671` | `1,763` | `2,033 / 2,038` | `5` | `7.65 s` |
| WPF | ModernWpfUI `0.9.6` | `40 / 44` | `24 / 41` | `286` | `718` | `840 / 868` | `28` | `3.01 s` |
| .NET MAUI | UraniumUI.Material `3.0.0` | `21 / 24` | `10 / 21` | `185` | `466` | `585 / 605` | `20` | `885 ms` |
| .NET MAUI | AlohaKit `1.0.100` | `18 / 20` | `13 / 19` | `118` | `302` | `362 / 365` | `3` | `349 ms` |
| .NET MAUI | Syncfusion.Maui.Toolkit `1.0.13` | `43 / 55` | `10 / 44` | `454` | `996` | `1,493 / 1,501` | `8` | `1.72 s` |
| .NET MAUI | CommunityToolkit.Maui `14.2.2` | `8 / 9` | `6 / 8` | `50` | `136` | `149 / 152` | `3` | `140 ms` |
| **Total** | **9 unmodified libraries** | **`423 / 464`** | **`262 / 426`** | **`2,990`** | **`7,203`** | **`9,113 / 9,191`** | **`78`** | **`29.77 s`** |

## Running on your own design system (with a custom spec oracle)

```csharp
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;

using var engine = new HeadlessMauiEngine();
var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 360, 180, 1.0).InCiHashMode();
engine.ConfigureEnvironment(options, [new MyDesignSystemResources()]);

var modelOptions = ModelTestOptions.Exhaustive(specOracle: (instance, state, artifact) =>
{
    if (state.Assignments.TryGetValue("IsDanger", out var v) && v is true
        && instance is Microsoft.Maui.Controls.VisualElement ve
        && ve.BackgroundColor != MyTokens.DangerFill)
    {
        return [$"Expected DangerFill in IsDanger=true, got {ve.BackgroundColor}"];
    }
    return [];
});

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
    testOptions: modelOptions);

Console.WriteLine($"{report.RenderedComponents} components ({report.ExhaustiveComponents} exhaustive), {report.LiveInstanceTransitions} live transitions, {report.OracleChecksPassed}/{report.OracleChecksTotal} oracle checks in {report.TotalElapsedMs:F0} ms");
```
