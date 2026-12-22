# Fault attribution and verification

When a headless render looks broken, teams need to know whether the fault sits in the design system, in an async animation lifecycle, or in the renderer.

`src/XamlHeadless.Verification` separates those causes using three layers:

1. A 30-test synthetic conformance suite (18 MAUI and 12 WPF, including 5 consecutive bit-exact SHA-256 runs).
2. `VisualDiagnosticsAnalyzer`, which compares arranged `LayoutNode` geometry against the rendered PNG pixels.
3. Three controlled fault-injection proofs verifying each failure bucket fires on demand.

## Analyzer decision flow

`VisualDiagnosticsAnalyzer.Analyze(...)` walks every visible leaf node while sampling the decoded PNG inside each transformed bounding box:

```mermaid
flowchart TD
    IN["Inputs: LayoutNode Tree, PNG, dpiScale"] --> DEC{"PNG Decodes?"}
    DEC -- No --> RND000["RND000 (Error)<br/>RendererBug"]
    DEC -- Yes --> WALK["Walk Visible Leaf Nodes<br/>(Accumulate Opacity, Translation, Scale)"]

    WALK --> SUP{"PainterCategory !=<br/>GenericFallback?"}
    SUP -- No --> RND002["RND002 (Warning)<br/>RendererBug"]
    SUP -- Yes --> OPAC{"Opacity <= 0.01<br/>and Non-Dormant?"}

    OPAC -- Yes --> ASY001["ASY001 (Error)<br/>AsyncOrPlatformQuirk"]
    OPAC -- No --> ZERO{"Text Present and<br/>Width <= 0 or Height <= 0?"}

    ZERO -- Yes --> DS001["DS001 (Error)<br/>DesignSystemOrXamlBug"]
    ZERO -- No --> PIX{"Contrasting Pixels<br/>< 0.2%?"}

    PIX -- Yes --> RND001["RND001 (Error)<br/>RendererBug"]
    PIX -- No --> OVL{"Sibling Text Overlap<br/>> 30%?"}

    OVL -- Yes --> DS003["DS003 (Error)<br/>DesignSystemOrXamlBug"]
    OVL -- No --> PASS["PASS"]
```

## Diagnostic codes

Every finding carries a `XamlHeadless.Core.FaultAttribution` value (`RendererBug`, `DesignSystemOrXamlBug`, `AsyncOrPlatformQuirk`, or `Warning`):

| Code | Severity | Attribution | Trigger condition | Typical fix |
| :--- | :---: | :--- | :--- | :--- |
| `RND000` | Error | `RendererBug` | `SKBitmap.Decode` fails to read the PNG. | Check output directory and PNG encoder stream. |
| `RND001` | Error | `RendererBug` | Supported, visible leaf (`>= 4x4` px) paints under 0.2% contrasting pixels vs corner and canvas background. | Fix painter branch, transparent brushes, or `IDrawable` / `SKCanvasView` call. |
| `RND002` | Warning | `RendererBug` | Visible leaf fell back to `GenericFallback`. | Add a painter or `IDrawable` implementation for the control. |
| `ASY001` | Error | `AsyncOrPlatformQuirk` | Non-dormant visible leaf with positive size has effective opacity `<= 0.01`. | Raise `VirtualAnimationFrames` or `SettleDelayMs` for `Loaded` / `FadeTo` controls. |
| `DS001` | Error | `DesignSystemOrXamlBug` | Visible text leaf collapsed to `Width <= 0` or `Height <= 0`. | Fix `NaN` padding/font defaults, unconstrained parents, or broken templates. |
| `DS003` | Error | `DesignSystemOrXamlBug` | Two non-ancestor text boxes overlap by more than 30% of the smaller box area. | Fix floating label animation settle time or layout spacing. |

`VisualDiagnosticsAnalyzer.IsDormantWpfTemplateStateLayer` skips WPF `ControlTemplate` layers that remain at opacity `0` until interaction (`Ripple`, `ClickEllipse`, `MouseOver`, `Focus`, `DisabledVisual`, `OffContent`). This prevents false `ASY001` errors on unmodified WPF themes.

## Measured verification results

Run the suite with:

```bash
dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release --no-build
```

- **Synthetic conformance.** 30 of 30 pass (18 MAUI and 12 WPF). Covers geometry, clipping, `ZIndex`, `ScrollView` offsets, `TextTransform`, `LineBreakMode`, `AppThemeBinding`, `VisualStateManager`, `IDrawable`, `SKCanvasView`, `FontImageSource`, `FluentWindow` Mica DWM interception, open `Popup` compositing, and 5x bit-exact SHA-256 determinism.
- **Real design systems.** 17 of 17 scenes across 9 unmodified libraries pass with 100.0% engine coverage, 1,743 visual nodes, 717 leaves, 0 errors, and 0 warnings.
- **Fault-injection proofs.** 3 of 3 pass. Intentional text overlap triggers `DS003`, intentional opacity `0` triggers `ASY001`, and an unhandled fallback control triggers `RND002`.

## Running the analyzer in CI

```csharp
using XamlHeadless.Core;
using XamlHeadless.Verification;

var (artifact, tree) = engine.RenderViewWithTree(
    "MyDesignSystem", "CheckoutCard", view, options, outputDir);

DiagnosticsReport report = VisualDiagnosticsAnalyzer.Analyze(
    sceneName: artifact.SceneName,
    framework: artifact.Framework,
    profile: artifact.Profile,
    root: tree,
    pngPath: artifact.PngPath,
    dpiScale: artifact.DpiScale);

ArtifactSerializer.WriteDiagnosticsJson(
    Path.Combine(outputDir, $"{artifact.SceneName}.diagnostics.json"), report);

if (!report.Passed)
{
    foreach (var f in report.Findings)
        Console.Error.WriteLine($"[{f.Code} | {f.Attribution}] {f.NodePath}: {f.Message}");
    Environment.Exit(1);
}
```
