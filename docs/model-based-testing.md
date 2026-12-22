# Model-based testing and Time to test

`XamlHeadless.Diagnostics` includes a reflection-based model-based test runner (`ComponentStateMachineBuilder` and `LibraryModelTestRunner`) that reverse-engineers a finite state machine for every component in any WPF or .NET MAUI assembly, traverses every discovered state transition headlessly, and measures the total wall-clock **Time to test** for the entire library.

## How it works

```mermaid
flowchart LR
    ASM["Any Unmodified WPF or<br/>.NET MAUI Assembly (.dll)"] --> DISC["LibraryModelTestRunner.DiscoverComponentTypes<br/>Public Concrete FrameworkElement / View Subclasses"]
    DISC --> FSM["ComponentStateMachineBuilder.Build<br/>Reflect Boolean Props, Enum Props,<br/>and TemplateVisualState Attributes"]
    FSM --> GEN["State Space Generator<br/>Exhaustive Product (if <= cap)<br/>or 100% Axis-Value + Pairwise Covering"]
    GEN --> RUN["Scoped CapturingSynchronizationContext<br/>Apply State Transitions -> Headless CI Hash Render"]
    RUN --> REP["LibraryTimeToTestReport<br/>Components, Axes, States, Transitions,<br/>Distinct Visual Digests, Wall-Clock Time"]
```

### 1. Component discovery

`LibraryModelTestRunner.DiscoverComponentTypes(assembly, baseControlType)` scans every public concrete subclass of `System.Windows.FrameworkElement` (WPF) or `Microsoft.Maui.Controls.View` (.NET MAUI) in the target assembly. Abstract classes, open generic definitions, and types without a public parameterless constructor are counted in `DiscoveredComponents` and skipped cleanly.

### 2. Reverse-engineered state machine

For each constructible component, `ComponentStateMachineBuilder.Build(type, maxStatesPerComponent)` discovers three kinds of `StateAxis`:

- **Boolean axes (`StateAxisKind.Boolean`).** Public read/write `bool` state properties declared by the library plus core control flags (`IsEnabled`, `IsChecked`, `IsToggled`, `IsIndeterminate`, `IsSelected`, `IsExpanded`, `IsReadOnly`, `IsRunning`, `IsPassword`, `IsThreeState`, `IsDefault`, `IsCancel`, `IsPressed`).
- **Enum axes (`StateAxisKind.Enum`).** Public read/write enum properties (`2` to `12` variants) such as severity, appearance, shape, size, orientation, or placement.
- **Visual state axes (`StateAxisKind.VisualState`).** States declared via `[TemplateVisualState(GroupName=..., Name=...)]` metadata.

When a component's Cartesian product fits within `maxStatesPerComponent`, the generator emits the exhaustive product of every combination. When a component has high dimensionality (for example, 10 booleans = 1,024 states), the generator guarantees **100% coverage of every individual value on every axis** first and fills remaining slots with 2-wise pairwise interactions.

### 3. Async-void fault containment

Unmodified UI libraries frequently trigger `async void` property-changed handlers when state properties flip (for example, `UraniumUI.Material.Attachments.BackdropView.SlideToState`). `LibraryModelTestRunner` installs a scoped `CapturingSynchronizationContext` around state transitions so uncaught `async void` exceptions are contained cleanly instead of crashing the .NET ThreadPool.

## Running Time to test on all 9 libraries

```bash
dotnet build XamlHeadless.slnx -c Release
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build -- --time-to-test
```

Measured in `Release` mode on Linux x64 (`.NET 10.0.15`, 4 vCPUs, `360x180` CI hash mode, up to 12 states per component with 100% axis-value coverage):

| Framework | Library | Components (rendered / discovered) | State axes | States rendered | Transitions | Distinct digests | Time to test |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| WPF | WPF-UI `4.3.0` | `63 / 68` | `194` | `434` | `371` | `153` | `3.76 s` |
| WPF | MaterialDesignInXAML `5.4.0` | `41 / 44` | `134` | `292` | `251` | `69` | `4.85 s` |
| WPF | MahApps.Metro `3.0.0` | `69 / 78` | `344` | `517` | `448` | `114` | `5.00 s` |
| WPF | HandyControl `3.5.1` | `117 / 124` | `290` | `679` | `562` | `171` | `4.88 s` |
| WPF | ModernWpfUI `0.9.6` | `39 / 44` | `145` | `279` | `240` | `41` | `2.34 s` |
| .NET MAUI | UraniumUI.Material `3.0.0` | `20 / 24` | `75` | `175` | `155` | `43` | `610 ms` |
| .NET MAUI | AlohaKit `1.0.100` | `18 / 20` | `75` | `116` | `98` | `47` | `155 ms` |
| .NET MAUI | Syncfusion.Maui.Toolkit `1.0.13` | `43 / 55` | `293` | `465` | `422` | `80` | `1.38 s` |
| .NET MAUI | CommunityToolkit.Maui `14.2.2` | `8 / 9` | `21` | `52` | `44` | `14` | `78 ms` |
| **Total** | **9 unmodified libraries** | **`418 / 466`** | **`1,571`** | **`3,009`** | **`2,591`** | **`732`** | **`23.05 s`** |

## Running on your own design system

```csharp
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;

using var engine = new HeadlessMauiEngine();
var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 360, 180, 1.0).InCiHashMode();
engine.ConfigureEnvironment(options, [new MyDesignSystemResources()]);

var report = LibraryModelTestRunner.RunForAssembly(
    libraryName: "MyDesignSystem",
    assembly: typeof(MyPrimaryButton).Assembly,
    framework: ".NET MAUI",
    baseControlType: typeof(Microsoft.Maui.Controls.View),
    renderState: (instance, state, sceneId) =>
        engine.RenderView("MyDesignSystem", sceneId, (Microsoft.Maui.Controls.View)instance, options, "output"),
    maxStatesPerComponent: 12,
    applyVisualState: (instance, stateName) =>
    {
        if (instance is Microsoft.Maui.Controls.VisualElement ve)
            HeadlessMauiEngine.GoToVisualState(ve, stateName);
    });

Console.WriteLine($"{report.RenderedComponents} components, {report.TotalStatesRendered} states in {report.TotalElapsedMs:F0} ms");
```
