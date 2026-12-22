# Onboarding Your Design System (or Figma-to-XAML Compiler)

`xaml-headless` is designed to be **100% library-agnostic**. Whether you maintain a hand-authored enterprise component kit or a compiler that emits WPF and .NET MAUI XAML directly from Figma tokens, you can plug it into a headless Linux CI pipeline in minutes.

---

## 1. Reference the Engine Package(s)

Add project references to `XamlHeadless.Core` plus whichever engine(s) your design system targets:

```xml
<ItemGroup>
  <ProjectReference Include="path/to/src/XamlHeadless.Core/XamlHeadless.Core.csproj" />
  <ProjectReference Include="path/to/src/XamlHeadless.Wpf/XamlHeadless.Wpf.csproj" />
  <ProjectReference Include="path/to/src/XamlHeadless.Maui/XamlHeadless.Maui.csproj" />
  <!-- Optional: automated pixel-vs-layout fault attribution -->
  <ProjectReference Include="path/to/src/XamlHeadless.Verification/XamlHeadless.Verification.csproj" />
</ItemGroup>
```

---

## 2. Render a WPF Design System

### A. Rendering Styles, Templates & Controls (`RenderElementWithTree`)

```csharp
using System.Windows;
using XamlHeadless.Core;
using XamlHeadless.Wpf;

using var engine = new HeadlessWpfEngine();

// 1. Merge your design system's ResourceDictionaries into Application.Current
engine.LoadResourceDictionaries([
    new ResourceDictionary { Source = new Uri("pack://application:,,,/MyDesignSystem.Wpf;component/Themes/Generic.xaml") }
]);

// 2. Parse compiled or raw XAML (or construct controls in C#)
var card = (FrameworkElement)engine.ParseXaml("""
    <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                Margin="24" Width="420">
        <TextBlock Text="Design System Tokens" FontSize="22" FontWeight="SemiBold" Margin="0,0,0,12"/>
        <Button Content="Primary Action" Height="40"/>
    </StackPanel>
    """);

// 3. Render headlessly with warm window reuse + Win32 shim
var options = new HeadlessRenderOptions(
    Width: 800,
    Height: 480,
    DpiScale: 1.5,
    Theme: TargetTheme.Light,
    Profile: PlatformProfileKind.WpfWindows);

var (artifact, layoutTree) = engine.RenderElementWithTree(
    designSystem: "MyDesignSystem",
    sceneName: "PrimaryButtonCard",
    content: card,
    options: options,
    outputDirectory: "output/wpf");

Console.WriteLine($"PNG: {artifact.PngPath} | SHA-256: {artifact.PixelSha256} | {artifact.RenderTimeMs} ms");
```

### B. Rendering Custom `Window` Subclasses (`RenderWindowWithTree`)

If your design system ships a custom chrome window (like `FluentWindow` or `MetroWindow`) that invokes DWM / UxTheme P/Invokes during `SourceInitialized`:

```csharp
var myWindow = new MyCustomChromeWindow
{
    Content = card
};

var (artifact, tree) = engine.RenderWindowWithTree(
    designSystem: "MyDesignSystem",
    sceneName: "ChromeWindow",
    window: myWindow,
    options: options,
    outputDirectory: "output/wpf");

// Optional: inspect which Win32 APIs your window invoked
var state = Win32HeadlessShim.GetState();
Console.WriteLine($"DWM Backdrop={state.DwmBackdropType}, Intercepted Win32 Calls={state.TotalCalls}");
```

---

## 3. Render a .NET MAUI Design System Across Windows, Android & iOS

```csharp
using Microsoft.Maui.Controls;
using XamlHeadless.Core;
using XamlHeadless.Maui;

using var engine = new HeadlessMauiEngine();

// Optional: register your design system's custom .ttf/.otf font directory
engine.Fonts.RegisterDirectory("assets/fonts");

foreach (var profile in new[] { PlatformProfileKind.MauiWindows, PlatformProfileKind.MauiAndroid, PlatformProfileKind.MauiIos })
foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
{
    var options = new HeadlessRenderOptions(
        Width: 800,
        Height: 520,
        DpiScale: 1.5,
        Theme: theme,
        Profile: profile,
        VirtualAnimationFrames: 120);

    engine.ConfigureEnvironment(options, [new MyDesignSystemResources()]);

    var button = new Button { Text = "Deploy Release" };
    // Snapshot an interactive VisualStateManager state deterministically
    HeadlessMauiEngine.GoToVisualState(button, "PointerOver");

    var view = new VerticalStackLayout
    {
        Padding = 24,
        Spacing = 12,
        Children = { new Label { Text = $"{profile} · {theme}", FontSize = 20 }, button }
    };

    var (artifact, tree) = engine.RenderViewWithTree(
        designSystem: "MyDesignSystem",
        sceneName: $"ButtonHover_{profile}_{theme}",
        content: view,
        options: options,
        outputDirectory: "output/maui");

    Console.WriteLine($"{artifact.SceneName}: {artifact.PixelSha256![..16]} ({artifact.RenderTimeMs} ms)");
}
```

---

## 4. Ultra-Fast CI Regression Pattern (Hash Lockfiles)

Because `xaml-headless` produces **bit-exact deterministic SHA-256 pixel hashes** (verified 5× consecutively across both WPF and MAUI), you can run a 2-tier CI pipeline:

1. **Fast Gate (CI Hash Mode):** Set `WritePng: false, WriteLayoutJson: false` in `HeadlessRenderOptions`. Compare `artifact.PixelSha256` against a committed `snapshots.lock.json` file.
   - Runs at **~23.9 RPS** single-threaded / **~38.7 RPS** on 4 cores (MAUI) and **~13.6 RPS** (WPF).
2. **Diff & Diagnose on Mismatch:** Only when a hash diverges from `snapshots.lock.json`, re-render that specific scene with `WritePng: true, WriteLayoutJson: true`, run `VisualDiagnosticsAnalyzer.Analyze(...)`, and upload the PNG + `.layout.json` + `.diagnostics.json` as GitHub Actions artifacts!

---

## 5. Typography Determinism Best Practices

Linux containers ship with `Liberation Sans` and `DejaVu Sans`, whereas Windows/macOS ship `Segoe UI` / `SF Pro` / `Roboto`. For **pixel-exact cross-OS typography** in your design system:

- Ship your brand `.ttf` / `.otf` files as embedded assembly resources (discovered automatically by `HeadlessFontRegistry`) or point `HeadlessRenderOptions.FontDirectory` at your font folder.
- Install `fonts-liberation` and `fonts-dejavu-core` in your Linux CI image (see `.github/workflows/ci.yml`) so fallback font metrics never drift between runner images.

---

## 6. Troubleshooting Checklist

| Symptom | Diagnostic / Cause | Fix |
| :--- | :--- | :--- |
| **`ASY001` error** (visible control stuck at `Opacity = 0`) | Control uses `FadeTo` or `await Task.Delay(...)` inside `Loaded`. | Ensure `VirtualAnimationFrames >= 120` (default) or set `SettleDelayMs: 120` for real wall-clock `Task.Delay` controls (like UraniumUI `InputField`). |
| **`DS003` error** (text overlap `> 30%`) | Floating label didn't lift or layout spacing collapsed. | Inspect the `.layout.json` bounds for the two `NodePath`s listed in the finding. |
| **`EntryPointNotFoundException`** in a WPF library | Library P/Invokes a specialized Win32 export not yet in `win32_headless_shim.c`. | Add the C export in `src/XamlHeadless.Wpf/Native/win32_headless_shim.c` (see [Win32 Shim Guide](win32-shim.md#adding-a-new-win32-api)). |
| **`RND002` warning** (`GenericFallback`) | Custom MAUI control relies on a native `UIView` / `Android.Views.View` handler with no XAML template or `IDrawable`. | Provide a cross-platform `IDrawable` / `SKCanvasView` / XAML `ControlTemplate` implementation or add a custom painter branch in `SkiaMauiPainter.cs`. |
