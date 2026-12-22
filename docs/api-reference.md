# Public API Reference

Quick reference for every public type and method across `XamlHeadless.Core`, `XamlHeadless.Wpf`, `XamlHeadless.Maui`, and `XamlHeadless.Verification`.

---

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

- **`PlatformProfileKind`:** `WpfWindows` | `MauiWindows` | `MauiAndroid` | `MauiIos`
- **`TargetTheme`:** `Light` | `Dark`
- **`WritePng` / `WriteLayoutJson`:** Set both to `false` for **CI Hash Mode** (in-memory `PixelSha256` + `LayoutNode` tree with zero disk I/O).

### `RenderArtifact` & `RenderPhaseTimings`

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

### `LayoutNode` & `ArtifactSerializer`

- `LayoutNode` captures arranged geometry (`X`, `Y`, `Width`, `Height`), transforms (`TranslationX`, `TranslationY`, `Scale`), visibility (`IsVisible`, `Opacity`), classification (`IsLeaf`, `PainterCategory`), typography (`Text`, `FontFamily`, `FontSize`), styling (`Background`, `Foreground`, `BorderBrush`, `CornerRadius`), and recursive `Children`.
- `ArtifactSerializer.WriteLayoutJson(path, root)`
- `ArtifactSerializer.WriteDiagnosticsJson(path, report)`
- `ArtifactSerializer.WriteManifest(path, artifacts)`
- `ArtifactSerializer.CountNodes(node)`

---

## `XamlHeadless.Wpf`

### `HeadlessWpfEngine : IDisposable`

| Member | Description |
| :--- | :--- |
| `new HeadlessWpfEngine()` | Installs `Win32HeadlessShim`, initializes `WPF-NT` `HeadlessPlatform`, and ensures `Application.Current`. |
| `EnsurePlatformInitialized()` | Thread-safe idempotent initialization of `WpfNt.Platform.Headless.HeadlessPlatform`. |
| `EnsureApplication()` | Returns or creates `Application.Current` with `ShutdownMode.OnExplicitShutdown`. |
| `LoadResourceDictionaries(IEnumerable<ResourceDictionary>)` | Replaces `Application.Current.Resources.MergedDictionaries` with the provided dictionaries. |
| `ParseXaml(string xaml, Uri? baseUri = null)` | Parses WPF XAML into live objects using `XamlReader` (supporting optional `ParserContext.BaseUri`). |
| `RenderElementWithTree(designSystem, sceneName, FrameworkElement, options, outputDir, bool reuseHostWindow = true)` | Renders any `FrameworkElement` inside a warm reusable (or ephemeral) `Window`, compositing open `Popup` overlays and returning `(RenderArtifact, LayoutNode)`. |
| `RenderElement(...)` | Convenience overload returning only `RenderArtifact`. |
| `RenderWindowWithTree(designSystem, sceneName, Window, options, outputDir)` | Renders a custom `Window` subclass (e.g. `FluentWindow`, `MetroWindow`), firing `SourceInitialized`/`Loaded` through `Win32HeadlessShim`, compositing live DWM Mica/Acrylic backdrops and open `Popup`s. |

### `Win32HeadlessShim` & `Win32HeadlessState`

| Member | Description |
| :--- | :--- |
| `Win32HeadlessShim.IsInstalled` | `true` once `libwin32headless.so` is loaded and the global `DllImportResolver` is active on Linux. |
| `Win32HeadlessShim.Install()` | Loads `libwin32headless.so`, hooks all loaded third-party assemblies, and subscribes to `AppDomain.CurrentDomain.AssemblyLoad`. |
| `Win32HeadlessShim.Configure(width, height, dpiScale, isDark, accentArgb = 0xFF0078D4)` | Updates virtual monitor geometry, DPI (`96 * dpiScale`), dark mode, and accent color in native state. |
| `Win32HeadlessShim.GetState()` | Returns a `Win32HeadlessState` snapshot (`DwmBackdropType`, `DwmDarkMode`, `DwmCornerPreference`, `FrameMargin*`, `PreferredAppMode`, `TotalCalls`). |
| `Win32HeadlessShim.GetTelemetry()` | Returns `Dictionary<string, int>` mapping `"dll!FunctionName"` → live call count. |
| `Win32HeadlessShim.ResetTelemetry()` | Clears accumulated P/Invoke call counters. |

---

## `XamlHeadless.Maui`

### `HeadlessMauiEngine : IDisposable`

| Member | Description |
| :--- | :--- |
| `Fonts` | The engine's thread-safe `HeadlessFontRegistry` (supports `RegisterDirectory`, `RegisterFontFile`, `RegisterFontStream`, and automatic embedded NuGet `.ttf`/`.otf` discovery). |
| `ConfigureEnvironment(options, IEnumerable<ResourceDictionary>? dictionaries = null)` | Configures `DeviceInfo.Current`, `DeviceDisplay.Current`, `Application.Current.UserAppTheme`, font directory, and merged resource dictionaries for the target OS profile. |
| `LoadResourceDictionaries(IEnumerable<ResourceDictionary>)` | Appends resource dictionaries to `Application.Current.Resources.MergedDictionaries`. |
| `LoadXaml<T>(string xaml)` | Hydrates a `BindableObject` via `Microsoft.Maui.Controls.Xaml.Extensions.LoadFromXaml`. |
| `HeadlessMauiEngine.GoToVisualState(VisualElement, string stateName)` | Transitions any control into a `VisualStateManager` state (`"PointerOver"`, `"Pressed"`, `"Focused"`, `"Disabled"`, etc.) prior to rendering. |
| `RenderViewWithTree(designSystem, sceneName, View, options, outputDir)` | Runs layout, animation/async settle, pooled `SKSurface` painting (`SkiaMauiPainter`), and returns `(RenderArtifact, LayoutNode)`. |
| `RenderView(...)` | Convenience overload returning only `RenderArtifact`. |

### `MauiPlatformProfile`

- Built-in calibrated profiles: `MauiPlatformProfile.Windows`, `MauiPlatformProfile.Android`, `MauiPlatformProfile.Ios`
- Lookup helper: `MauiPlatformProfile.FromKind(PlatformProfileKind)`

---

## `XamlHeadless.Verification`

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

Returns a `DiagnosticsReport` (`TotalNodes`, `LeafNodes`, `SupportedLeafNodes`, `EngineCoveragePercent`, `ErrorCount`, `WarningCount`, `Passed`, `Findings`). See [Fault Attribution & Verification](fault-attribution.md) for every diagnostic code (`RND000`, `RND001`, `RND002`, `ASY001`, `DS001`, `DS003`).
