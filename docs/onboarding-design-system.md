# Onboarding a design system

`xaml-headless` has no library-specific code in its engines. Point it at any WPF or .NET MAUI component library, including XAML emitted by a Figma-to-XAML compiler.

## 1. Add project references

```xml
<ItemGroup>
  <ProjectReference Include="path/to/src/XamlHeadless.Core/XamlHeadless.Core.csproj" />
  <ProjectReference Include="path/to/src/XamlHeadless.Wpf/XamlHeadless.Wpf.csproj" />
  <ProjectReference Include="path/to/src/XamlHeadless.Maui/XamlHeadless.Maui.csproj" />
  <ProjectReference Include="path/to/src/XamlHeadless.Verification/XamlHeadless.Verification.csproj" />
</ItemGroup>
```

## 2. Render WPF controls and windows

Load your `ResourceDictionary` instances and render any `FrameworkElement` inside the warm host window:

```csharp
using System.Windows;
using XamlHeadless.Core;
using XamlHeadless.Wpf;

using var engine = new HeadlessWpfEngine();

engine.LoadResourceDictionaries([
    new ResourceDictionary { Source = new Uri("pack://application:,,,/MyDesignSystem.Wpf;component/Themes/Generic.xaml") }
]);

var card = (FrameworkElement)engine.ParseXaml("""
    <StackPanel xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                Margin="24" Width="420">
        <TextBlock Text="Design System Tokens" FontSize="22" FontWeight="SemiBold" Margin="0,0,0,12"/>
        <Button Content="Primary Action" Height="40"/>
    </StackPanel>
    """);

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
```

For custom `Window` subclasses (such as `FluentWindow` or `MetroWindow`) that call DWM or UxTheme APIs during `SourceInitialized`, use `RenderWindowWithTree`:

```csharp
var myWindow = new MyCustomChromeWindow { Content = card };

var (artifact, tree) = engine.RenderWindowWithTree(
    designSystem: "MyDesignSystem",
    sceneName: "ChromeWindow",
    window: myWindow,
    options: options,
    outputDirectory: "output/wpf");

var state = Win32HeadlessShim.GetState();
Console.WriteLine($"Backdrop={state.DwmBackdropType}, InterceptedCalls={state.TotalCalls}");
```

## 3. Render .NET MAUI views across Windows, Android, and iOS

```csharp
using Microsoft.Maui.Controls;
using XamlHeadless.Core;
using XamlHeadless.Maui;

using var engine = new HeadlessMauiEngine();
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
    HeadlessMauiEngine.GoToVisualState(button, "PointerOver");

    var view = new VerticalStackLayout
    {
        Padding = 24,
        Spacing = 12,
        Children = { new Label { Text = $"{profile} ({theme})", FontSize = 20 }, button }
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

## 4. Fast CI regression pattern

Both engines produce identical `PixelSha256` digests across repeated runs. Split CI into two steps:

1. Run CI hash mode (`WritePng: false, WriteLayoutJson: false`) and compare `artifact.PixelSha256` against a committed `snapshots.lock.json`. This runs at 23.9 RPS single-threaded (38.7 RPS on 4 cores) for MAUI and 13.6 RPS for WPF.
2. When a digest changes, re-render only the changed scenes with `WritePng: true, WriteLayoutJson: true`, run `VisualDiagnosticsAnalyzer.Analyze(...)`, and upload the PNG, `.layout.json`, and `.diagnostics.json` as build artifacts.

## 5. Font determinism

Linux images ship with `Liberation Sans` and `DejaVu Sans`, not `Segoe UI`, `SF Pro`, or `Roboto`. To keep glyph widths identical across machines:

- Embed your brand `.ttf` or `.otf` files in your assembly (discovered by `HeadlessFontRegistry`) or set `HeadlessRenderOptions.FontDirectory`.
- Install `fonts-liberation` and `fonts-dejavu-core` in your CI container (matching `.github/workflows/ci.yml`).

## 6. Troubleshooting

| Symptom | Cause | Fix |
| :--- | :--- | :--- |
| `ASY001` error (opacity `0`) | Control runs `FadeTo` or `await Task.Delay(...)` on `Loaded`. | Keep `VirtualAnimationFrames >= 120` or set `SettleDelayMs: 120` for real wall-clock delays. |
| `DS003` error (text overlap > 30%) | Floating label did not lift or sibling spacing collapsed. | Inspect the two `NodePath` bounds in `.layout.json`. |
| `EntryPointNotFoundException` in WPF | Library calls a Win32 function not yet exported by `libwin32headless.so`. | Add the export to `src/XamlHeadless.Wpf/Native/win32_headless_shim.c`. See [Native Win32 shim](win32-shim.md#build-integration-and-adding-new-exports). |
| `RND002` warning (`GenericFallback`) | Custom MAUI control depends on a native OS view handler with no XAML or `IDrawable` path. | Provide an `IDrawable`, `SKCanvasView`, or XAML `ControlTemplate`, or add a branch in `SkiaMauiPainter.cs`. |
