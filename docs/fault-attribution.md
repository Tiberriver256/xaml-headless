# Fault Attribution, Visual Diagnostics & Verification

When a headless UI render looks broken, the hardest question in visual testing is **blame**:

> *"Is this a bug in my design system / Figma-to-XAML compiler, an async animation settle quirk, or a bug in the headless renderer itself?"*

`xaml-headless` eliminates guesswork with a **3-layer verification architecture** in `src/XamlHeadless.Verification`:
1. **30-Test Synthetic Conformance Suite** (`18 MAUI + 12 WPF`, including 5× bit-exact SHA-256 determinism).
2. **Pixel-vs-Layout Fault Attribution (`VisualDiagnosticsAnalyzer`)** across every rendered scene.
3. **3 Controlled Fault-Injection Proofs** proving the analyzer catches and classifies every fault category reliably.

---

## How `VisualDiagnosticsAnalyzer` Classifies Faults

For every rendered scene, `VisualDiagnosticsAnalyzer.Analyze(...)` walks the arranged `LayoutNode` visual tree while sampling the actual rendered PNG pixels inside every leaf control's transformed bounding box:

```mermaid
flowchart TD
    IN["Inputs: LayoutNode Tree + Rendered PNG + dpiScale"] --> DEC{"PNG Decodes<br/>Cleanly?"}
    DEC -- No --> RND000["RND000 (Error)<br/>Attribution: RendererBug"]
    DEC -- Yes --> WALK["Walk Visible Leaf Nodes<br/>(Accumulate Opacity, TranslationX/Y, Scale)"]

    WALK --> SUP{"PainterCategory !=<br/>GenericFallback?"}
    SUP -- No --> RND002["RND002 (Warning)<br/>Attribution: RendererBug<br/>Unsupported control fallback"]
    SUP -- Yes --> OPAC{"Effective Opacity <= 0.01<br/>& Non-Dormant Layer?"}

    OPAC -- Yes --> ASY001["ASY001 (Error)<br/>Attribution: AsyncOrPlatformQuirk<br/>Stuck animation / FadeTo"]
    OPAC -- No --> ZERO{"Text Present &<br/>Width <= 0 or Height <= 0?"}

    ZERO -- Yes --> DS001["DS001 (Error)<br/>Attribution: DesignSystemOrXamlBug<br/>Layout collapse to 0×0"]
    ZERO -- No --> PIX{"Contrasting Pixel<br/>Ratio < 0.2%?"}

    PIX -- Yes --> RND001["RND001 (Error)<br/>Attribution: RendererBug<br/>Empty paint in supported rect"]
    PIX -- No --> OVL{"Pairwise Sibling Text<br/>Intersection > 30%?"}

    OVL -- Yes --> DS003["DS003 (Error)<br/>Attribution: DesignSystemOrXamlBug<br/>Text / floating-label overlap"]
    OVL -- No --> PASS["PASS — Clean Leaf"]
```

---

## Diagnostic Code Reference

All codes map to `XamlHeadless.Core.FaultAttribution` (`RendererBug`, `DesignSystemOrXamlBug`, `AsyncOrPlatformQuirk`, `Warning`):

| Code | Severity | `FaultAttribution` | Exact Trigger Condition | Typical Root Cause & Fix |
| :--- | :---: | :--- | :--- | :--- |
| **`RND000`** | Error | `RendererBug` | Rendered PNG fails to decode via `SKBitmap.Decode`. | Corrupt/empty encode stream or missing output directory. |
| **`RND001`** | Error | `RendererBug` | A supported, visible, opaque leaf control (`>= 4×4` px) expecting pixels paints `< 0.2%` contrasting pixels vs. both local corner and canvas background. | Missing painter branch, transparent foreground matching background, or broken `IDrawable` / `SKCanvasView` invocation. |
| **`RND002`** | Warning | `RendererBug` | Visible leaf control fell back to `PainterCategory == "GenericFallback"`. | Custom control type without a dedicated headless painter or `IDrawable` implementation. |
| **`ASY001`** | Error | `AsyncOrPlatformQuirk` | Visible leaf with `Width > 0 && Height > 0` has effective `Opacity <= 0.01` in the final frame (excluding intentional dormant WPF template layers). | Control initialized at `Opacity = 0` waiting on `Loaded`, `Task.Delay`, or `FadeTo` — increase `VirtualAnimationFrames` or `SettleDelayMs`. |
| **`DS001`** | Error | `DesignSystemOrXamlBug` | Visible text-bearing leaf collapsed to `Width <= 0` or `Height <= 0`. | `NaN` padding/font defaults, unconstrained parent container, or broken XAML template binding. |
| **`DS003`** | Error | `DesignSystemOrXamlBug` | Two non-ancestor text boxes overlap by `> 30%` of the smaller box's area (after applying `TranslationX/Y`, `Scale`, and inner-line inset for `Entry`/`TextBox`). | Floating label collision, negative margins, or broken layout spacing in the design system. |

### Dormant WPF `ControlTemplate` State-Layer Filtering

Real WPF `ControlTemplate`s (such as MaterialDesignInXAML's `Ripple` / `ClickEllipse` or Fluent/ModernWpf `MouseOver` / `Focus` / `DisabledVisual` / `OffContent` overlays) intentionally keep dormant visual-state overlays at `Opacity = 0` until interaction occurs. `VisualDiagnosticsAnalyzer.IsDormantWpfTemplateStateLayer` filters these known template-state layers so `ASY001` fires **only** on genuinely stuck content—achieving **zero false positives** across all 17 real design-system scenes.

---

## Verified Scorecard (100% Pass)

Running `dotnet run --project src/XamlHeadless.Verification/XamlHeadless.Verification.csproj -c Release` executes the full verification suite:

### 1. Synthetic Conformance Suite: `30 / 30 PASS (100.0%)`
- **18 .NET MAUI Conformance Tests:** Geometry/clipping, `ZIndex` draw ordering, `ScrollView` clipping & scroll offsets, `TextTransform`, `LineBreakMode`, `AppThemeBinding` (Light/Dark), `VisualStateManager` transitions, `GraphicsView` (`IDrawable`), `SKCanvasView`, embedded `FontImageSource`, Windows/Android/iOS metric differentiation, and **5× bit-exact SHA-256 determinism**.
- **12 WPF Conformance Tests:** Vector geometry & brushes, `ControlTemplate` & property triggers, `DataGrid` & `TabControl` layout, `FluentWindow` DWM Mica backdrop interception, open `Popup` overlay compositing, live Win32 P/Invoke shim verification, and **5× bit-exact SHA-256 determinism**.

### 2. Real Design-System Visual Diagnostics: `17 / 17 PASS`
- **9 Unmodified Libraries:** WPF-UI `4.3.0`, MaterialDesignInXAML `5.4.0`, MahApps.Metro `3.0.0`, HandyControl `3.5.1`, ModernWpfUI `0.9.6`, UraniumUI.Material `3.0.0`, AlohaKit `1.0.100`, Syncfusion.Maui.Toolkit `1.0.13`, CommunityToolkit.Maui `14.2.2` (+ `SkiaSharp.Views.Maui.Controls`).
- **Totals Audited:** `1,743` visual-tree nodes · `717` leaf controls · **`100.0%` engine coverage** · `0` errors · `0` warnings.

### 3. Controlled Fault-Injection Proofs: `3 / 3 PASS`
To prove the analyzer doesn't simply rubber-stamp everything as green, the suite intentionally injects three known defects and asserts exact detection & attribution:
1. **Injected Text Overlap** → caught as **`DS003`** (`DesignSystemOrXamlBug`).
2. **Injected Stuck `Opacity = 0` Control** → caught as **`ASY001`** (`AsyncOrPlatformQuirk`).
3. **Injected Unhandled Fallback Control** → caught as **`RND002`** (`RendererBug`).

---

## Using `VisualDiagnosticsAnalyzer` in Your Own CI Gate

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
