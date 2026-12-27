# Public API reference

Public types and method signatures across `XamlHeadless.Core`, `XamlHeadless.Wpf`, `XamlHeadless.Maui`, `XamlHeadless.Diagnostics`, and `XamlHeadless.Cli`.

## `XamlHeadless.Core`

### `HeadlessRenderOptions`

```csharp
public sealed record HeadlessRenderOptions(
    int Width = 1000,
    int Height = 720,
    double DpiScale = 1.0,
    TargetTheme Theme = TargetTheme.Light,
    PlatformProfileKind Profile = PlatformProfileKind.WpfWindows,
    string? FontDirectory = null,
    string? BackgroundHex = null,
    int SettleDelayMs = 0,
    int VirtualAnimationFrames = 120,
    bool WriteLayoutJson = true,
    bool WritePng = true
);
```

- `PlatformProfileKind`: `WpfWindows`, `MauiWindows`, `MauiAndroid`, `MauiIos`.
- `TargetTheme`: `Light`, `Dark`.
- `SyntheticInteractionKind`: `Normal`, `PointerOver`, `Pressed`, `Focused`, `KeyActivate`.
- Presets and modifiers: `ForWpf(...)`, `ForMaui(...)`, `InCiHashMode()`, `WithDarkTheme()`, `WithLightTheme()`, `WithSize(w, h)`, `WithDpi(dpi)`, and `Validate()`.

### `SnapshotLockfile`

- `SnapshotLockfile.Load(string path)` / `Save(string path)` (atomic temp-file rename with ordinally sorted keys).
- `Record(RenderArtifact)` / `RecordAll(IEnumerable<RenderArtifact>)`.
- `Compare(IEnumerable<RenderArtifact>)` returning `SnapshotComparison` (`MatchedCount`, `Changed`, `Added`, `Removed`, `Passed`).

### `CalibrationSceneDefinitions`

- `CalibrationSceneDefinitions.WpfScenes` (5 deterministic WPF XAML calibration scenes across light, dark, vector, and 2x HiDPI).
- `CalibrationSceneDefinitions.MauiScenes` (3 deterministic .NET MAUI XAML calibration scenes across Windows, Android, and iOS).

### `RenderArtifact` and `RenderPhaseTimings`

```csharp
public sealed record RenderArtifact(
    string DesignSystem,
    string SceneName,
    string Framework,
    string Profile,
    string Theme,
    int PixelWidth,
    int PixelHeight,
    double DpiScale,
    string PngPath,
    string LayoutJsonPath,
    int NodeCount,
    long RenderTimeMs,
    RenderPhaseTimings? Timings = null,
    string? PixelSha256 = null
);

public sealed record RenderPhaseTimings(
    double SetupMs,
    double LayoutMs,
    double AnimationSettleMs,
    double PaintMs,
    double PngEncodeMs,
    double LayoutJsonMs,
    double TotalMs,
    long AllocatedBytes
);
```

### `LayoutNode` and `ArtifactSerializer`

`LayoutNode` stores `Type`, `Name`, `X`, `Y`, `Width`, `Height`, `TranslationX`, `TranslationY`, `Scale`, `Opacity`, `IsVisible`, `IsLeaf`, `PainterCategory`, `Text`, `Background`, `Foreground`, `BorderBrush`, `CornerRadius`, `FontFamily`, `FontSize`, and `Children`.

- `ArtifactSerializer.WriteLayoutJson(string path, LayoutNode root)`
- `ArtifactSerializer.WriteDiagnosticsJson(string path, DiagnosticsReport report)`
- `ArtifactSerializer.WriteManifest(string path, IReadOnlyList<RenderArtifact> artifacts)`
- `ArtifactSerializer.CountNodes(LayoutNode node)`

## `XamlHeadless.Wpf`

### `HeadlessWpfEngine : IDisposable`

| Member | Behavior |
| :--- | :--- |
| `new HeadlessWpfEngine()` | Installs `Win32HeadlessShim`, initializes `WPF-NT` `HeadlessPlatform`, and ensures `Application.Current`. |
| `EnsurePlatformInitialized()` | Thread-safe idempotent setup of `WpfNt.Platform.Headless.HeadlessPlatform`. |
| `EnsureApplication()` | Returns or creates `Application.Current` with `ShutdownMode.OnExplicitShutdown`. |
| `LoadResourceDictionaries(IEnumerable<ResourceDictionary>)` | Replaces `Application.Current.Resources.MergedDictionaries`. |
| `ParseXaml(string xaml, Uri? baseUri = null)` | Parses WPF XAML via `XamlReader` with an optional `ParserContext.BaseUri`. |
| `RenderElementWithTree(designSystem, sceneName, FrameworkElement, options, outputDir, bool reuseHostWindow = true)` | Renders a `FrameworkElement` inside a warm reusable or ephemeral `Window`, pools `RenderTargetBitmap`, composites open `Popup` overlays, and returns `(RenderArtifact, LayoutNode)`. |
| `RenderElement(...)` | Convenience overload returning `RenderArtifact`. |
| `RenderThemePair(designSystem, sceneName, Func<TargetTheme, FrameworkElement>, baseOptions, outputDir, configureTheme)` | Renders Light and Dark themes in one call. |
| `RenderWindowWithTree(designSystem, sceneName, Window, options, outputDir)` | Renders a custom `Window` subclass (`FluentWindow`, `MetroWindow`), firing `SourceInitialized` and `Loaded` through `Win32HeadlessShim` and compositing DWM backdrops and open `Popup` overlays. |

### `WpfSyntheticInput` and `WpfContainerHostHelper`

- `WpfSyntheticInput.Apply(FrameworkElement element, SyntheticInteractionKind kind)`. Drives live WPF VisualStateManager transitions, focus, `ButtonBase.OnClick` / `Command.Execute`, and `ToggleButton.IsChecked` toggles.
- `WpfContainerHostHelper.GetOrWrapHost(FrameworkElement element)` / `TryGetCachedHost(element, out host)`. Wraps child-only controls (`*Item` / `*Tab`, `TreeViewItem`, `TabItem`, `ListViewItem`, `ListBoxItem`, `ComboBoxItem`, `MenuItem`, `ToolBar`) in a matching `ItemsControl` or `ToolBarTray` host without hardcoding library names.

### `Win32HeadlessShim` and `Win32HeadlessState`

| Member | Behavior |
| :--- | :--- |
| `Win32HeadlessShim.IsInstalled` | `true` once `libwin32headless.so` is loaded and the global `DllImportResolver` is registered on Linux. |
| `Win32HeadlessShim.Install()` | Loads `libwin32headless.so` (probing app dir and `runtimes/linux-x64/native/`), hooks loaded third-party assemblies, and subscribes to `AppDomain.CurrentDomain.AssemblyLoad`. |
| `Win32HeadlessShim.Configure(width, height, dpiScale, isDark, accentArgb = 0xFF0078D4)` | Updates virtual monitor dimensions, DPI (`96 * dpiScale`), theme, and accent color in native state. |
| `Win32HeadlessShim.GetState()` | Returns `Win32HeadlessState` (`DwmBackdropType`, `DwmDarkMode`, `DwmCornerPreference`, `FrameMargin*`, `PreferredAppMode`, `TotalCalls`). |
| `Win32HeadlessShim.GetTelemetry()` | Returns `Dictionary<string, int>` mapping `"dll!FunctionName"` to call count. |
| `Win32HeadlessShim.ResetTelemetry()` | Clears accumulated P/Invoke call counts. |

## `XamlHeadless.Maui`

### `HeadlessMauiEngine : IDisposable`

| Member | Behavior |
| :--- | :--- |
| `Fonts` | Thread-safe `HeadlessFontRegistry` (`RegisterDirectory`, `RegisterFontFile`, `RegisterFontStream`, and embedded `.ttf` / `.otf` discovery). |
| `ConfigureEnvironment(options, IEnumerable<ResourceDictionary>? dictionaries = null)` | Configures `DeviceInfo.Current`, `DeviceDisplay.Current`, `Application.Current.UserAppTheme`, `FontDirectory`, and merged dictionaries. |
| `LoadResourceDictionaries(IEnumerable<ResourceDictionary>)` | Appends dictionaries to `Application.Current.Resources.MergedDictionaries`. |
| `LoadXaml<T>(string xaml)` | Loads XAML into a `BindableObject` via `LoadFromXaml`. |
| `HeadlessMauiEngine.GoToVisualState(VisualElement, string stateName)` | Applies a `VisualStateManager` state (`"PointerOver"`, `"Pressed"`, `"Focused"`, `"Disabled"`) before capture. |
| `RenderMatrix(designSystem, sceneName, Func<View>, baseOptions, outputDir, profiles, themes, dictionaryFactory)` | Renders a view factory across all requested `(PlatformProfileKind, TargetTheme)` combinations (defaults to 3 OS x 2 themes = 6 cells). |
| `RenderViewWithTree(designSystem, sceneName, View, options, outputDir)` | Runs layout, animation settle, and pooled `SKSurface` painting via `SkiaMauiPainter`, returning `(RenderArtifact, LayoutNode)`. |
| `RenderView(...)` | Convenience overload returning `RenderArtifact`. |

### `MauiPlatformProfile` and `MauiSyntheticInput`

- Built-in profiles: `MauiPlatformProfile.Windows`, `MauiPlatformProfile.Android`, `MauiPlatformProfile.Ios`. Lookup via `MauiPlatformProfile.FromKind(PlatformProfileKind)`.
- `MauiSyntheticInput.Apply(VisualElement element, SyntheticInteractionKind kind)`. Drives MAUI VSM states, `Focus()` / `Unfocus()`, `IButtonController.SendPressed` / `SendClicked`, `Switch.IsToggled`, `CheckBox.IsChecked`, and `TapGestureRecognizer` activation.

## `XamlHeadless.Diagnostics`

Standalone library (no showcase NuGet dependencies) containing fault attribution, perceptual diffing, HTML triage reporting, W3C design-token WCAG validation, cross-OS calibration, causal profiling, and stateful MBT.

### `VisualDiagnosticsAnalyzer`

```csharp
DiagnosticsReport report = VisualDiagnosticsAnalyzer.Analyze(
    string sceneName,
    string framework,
    string profile,
    LayoutNode root,
    string pngPath,
    double dpiScale);
```

### `VisualDiffEngine` and `VisualTriageReportGenerator`

- `VisualDiffEngine.Compare(string expectedPngPath, string actualPngPath, VisualDiffOptions? options = null, string? sideBySideOutputPath = null)`. Computes per-channel deltas with tolerance, changed bounding box, CIELAB/CIEDE2000 perceptual color difference (`MeanDeltaE`, `MaxBlockDeltaE`, `MaxBlockChromaDeltaE`), color-aware 8x8 windowed SSIM (`Ssim`, alongside `LuminanceSsim`), and optional 3-panel `Expected | Actual | Diff Heatmap` PNG. `VisualDiffOptions` accepts `ChannelTolerance`, `MaxDiffPixelRatio`, `MinSsim`, and optional `MaxMeanDeltaE` / `MaxBlockChromaDeltaE` gates.
- `VisualTriageReportGenerator.WriteHtmlReport(string outputHtmlPath, string title, IReadOnlyList<TriageReportEntry> entries, IReadOnlyList<LibraryTimeToTestReport>? modelReports = null)`. Emits a self-contained interactive HTML report with embedded PNG data URIs, ColorSSIM/LumSSIM/CIEDE2000 metrics, and status filters.

### `DesignTokenContract`, `DesignTokenSpecOracle`, and `WcagContrast`

- `WcagContrast.RelativeLuminance(SKColor)` and `WcagContrast.ContrastRatio(SKColor, SKColor)` implementing WCAG 2.1 contrast math.
- `DesignTokenContract.Load(string jsonPath)` / `ParseJson(string json)`. Parses W3C Design Tokens (`$value`, `$type`, `{alias}` references) and per-component expectations.
- `DesignTokenSpecOracle.Evaluate(LayoutNode root, DesignTokenContract contract, string? pngPath = null, double dpiScale = 1.0)` and `CreateMbtSpecOracle(contract)`.

### `CalibrationEvaluator`

- `CalibrationEvaluator.ComputeBoxIoU(...)` and `ComputeLayoutIoU(LayoutNode referenceRoot, LayoutNode candidateRoot, out double meanIoU, out double minIoU)`.
- `CalibrationEvaluator.CompareScene(..., double minSsim = 0.85, double minIoU = 0.85, double maxMeanDeltaE = 2.5, double maxBlockChromaDeltaE = 4.0)` and `CompareDirectories(string referenceDir, string candidateDir, string outputDir, double minSsim = 0.85, double minIoU = 0.85, double maxMeanDeltaE = 2.5, double maxBlockChromaDeltaE = 4.0)`. Gates each scene on color-aware SSIM, mean CIEDE2000, max 8x8 block chromaticity CIEDE2000, and mean layout IoU, writing `calibration_report.json`, `calibration_report.html`, `calibration_summary.md`, and diff heatmaps.

### `CausalProfiler`

- `CausalProfiler.ProfilePipeline(Func<RenderPhaseTimings> runOnce, int warmupRuns = 2, int measuredRuns = 6)`. Returns `List<CausalPhaseProfile>` with phase shares, Amdahl bounds, and virtual-speedup sensitivity.
- `CausalProfiler.AuditAssemblyIl(Assembly assembly, IReadOnlySet<string>? methodFilter = null)`. Returns `List<IlMethodAudit>` counting IL size, `box`, `newobj`, `newarr`, and `callvirt` opcodes.

### `ComponentStateMachineBuilder`, `LibraryModelTestRunner`, and `ModelTestOptions`

- `ComponentStateMachineBuilder.Build(Type componentType, int maxStatesPerComponent = 24, object? defaultInstance = null, bool tryEveryInputInEveryState = false)`. Anchors State 0 to real initial property values, reverse-engineers `StateAxis` (Boolean, Enum, VisualState), `ComponentState`, and Eulerian-ordered `StateTransition` edges, and sets `IsExhaustive` and `TotalPossibleEdges`.
- `ModelTestOptions` / `ModelTestOptions.Exhaustive(specOracle)`. Configures `MaxStatesPerComponent`, `MaxTransitionsPerComponent`, `TryEveryInputInEveryState`, `CheckPropertyConformance`, `CheckRoundTripVisualInvariance`, `CheckCommutativity`, `IncludeSyntheticInteractions`, and optional pluggable `SpecOracle`.
- `LibraryModelTestRunner.DiscoverComponentTypes(Assembly assembly, Type baseControlType, Func<Type, bool>? excludePredicate = null)`. Discovers all public concrete components in an assembly.
- `LibraryModelTestRunner.RunForAssembly(...)` / `RunForTypes(...)`. Synthesizes parameterized constructors, walks transitions and optional synthetic interactions on a single live control instance under a scoped `CapturingSynchronizationContext`, evaluates all configured `ModelOracleKind` checks (`PropertyConformance`, `RoundTripVisualInvariance`, `Commutativity`, `RuntimeFault`, `SpecOracle`), and returns `LibraryTimeToTestReport`.

## `XamlHeadless.Cli` (`xaml-headless` dotnet tool)

- `CliRunner.Run(string[] args, TextWriter? stdout = null, TextWriter? stderr = null)`. Supports `render`, `diff`, `test`, `calibrate compare`, `--help`, and `--version`.

