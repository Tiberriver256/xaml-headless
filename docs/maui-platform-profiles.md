# .NET MAUI Platform Profiles (Windows, Android, iOS)

One of the trickiest realities of .NET MAUI is that **the exact same XAML tree lays out and renders differently on Windows (WinUI 3), Android (Material 3), and iOS (UIKit)**—intrinsic button heights, default corner radii, switch dimensions, text entry chrome, shadow clipping rules, density scales, and `OnPlatform` branches all diverge across OS targets.

`XamlHeadless.Maui` models these differences explicitly via `MauiPlatformProfile` (`src/XamlHeadless.Maui/PlatformProfile.cs`), allowing you to render and regression-test **all three platforms simultaneously from a single Linux container**.

---

## Same XAML Tree → 3 OS Profiles

Below is the **exact same XAML component gallery** rendered headlessly under `MauiWindows`, `MauiAndroid`, and `MauiIos`:

| Windows (`WinUI 3`) | Android (`Material 3`) | iOS (`UIKit / Cupertino`) |
| :---: | :---: | :---: |
| ![Windows Profile](images/maui_gallery_expanded_components_windows_light.png) | ![Android Profile](images/maui_gallery_expanded_components_android_light.png) | ![iOS Profile](images/maui_gallery_expanded_components_ios_light.png) |

Notice the genuine platform differences visible across the three renders:
- **Buttons:** crisp 4px corners & 34px height on Windows, pill-shaped 20px corners & 44px height with elevation shadow on Android, 10px corners & 40px height on iOS.
- **Switches:** compact 40×20 WinUI pill on Windows, 52×32 Material 3 switch on Android, fixed 51×31 UIKit green/accent toggle on iOS.
- **CheckBoxes:** rounded square (3px radius) on Windows/Android vs. circular 11px-radius selection chrome on iOS.
- **Entries:** full outlined box on Windows/iOS vs. Material bottom-underline style on Android.
- **Surfaces & Accents:** WinUI `#0078D4` / `#F3F3F3`, Material 3 `#6750A4` / `#FEF7FF`, iOS `#007AFF` / `#F2F2F7`.

---

## Calibrated Profile Metrics Matrix

Every metric below is defined in `MauiPlatformProfile` and directly governs both **layout measurement** (`HeadlessViewHandler.GetDesiredSize`) and **Skia painting** (`SkiaMauiPainter`):

| Property | `MauiPlatformProfile.Windows` | `MauiPlatformProfile.Android` | `MauiPlatformProfile.Ios` |
| :--- | :---: | :---: | :---: |
| `PlatformProfileKind` | `MauiWindows` | `MauiAndroid` | `MauiIos` |
| `DevicePlatform` | `DevicePlatform.WinUI` | `DevicePlatform.Android` | `DevicePlatform.iOS` |
| `DeviceIdiom` | `DeviceIdiom.Desktop` | `DeviceIdiom.Phone` | `DeviceIdiom.Phone` |
| Virtual OS Version | `10.0.22621` | `15.0` | `18.0` |
| `DefaultDpiScale` | `1.5` | `2.0` | `2.0` |
| `DefaultFontFamily` | `Liberation Sans` | `DejaVu Sans` | `Liberation Sans` |
| `ButtonMinHeight` / `MinWidth` | `34` / `64` | `44` / `64` | `40` / `56` |
| `ButtonDefaultPadding` | `(14, 6)` | `(18, 10)` | `(14, 8)` |
| `ButtonDefaultCornerRadius` | `4` | `20` | `10` |
| `ButtonVerticalInset` | `0` | `3` | `0` |
| `ButtonDrawsShadowByDefault` | `false` | `true` | `false` |
| `EntryMinHeight` | `34` | `44` | `38` |
| `EntryDefaultCornerRadius` | `4` | `4` | `8` |
| `EntryUsesBottomUnderlineOnly` | `false` | `true` | `false` |
| `SwitchWidth × SwitchHeight` | `40 × 20` | `52 × 32` | `51 × 31` (`FixedSize: true`) |
| `CheckBoxSize` / `CornerRadius` | `20` / `3` | `22` / `3` | `22` / `11` |
| `ClipsShadowWhenRoundedWithoutWrapper` | `false` | `false` | `true` *(UIKit `CALayer.MasksToBounds`)* |
| `DefaultAccentHex` | `#0078D4` | `#6750A4` | `#007AFF` |
| `DefaultSurfaceLightHex` | `#F3F3F3` | `#FEF7FF` | `#F2F2F7` |
| `DefaultSurfaceDarkHex` | `#202020` | `#141218` | `#000000` |

> [!NOTE]
> `ClipsShadowWhenRoundedWithoutWrapper` on iOS models the classic UIKit `CALayer.MasksToBounds` quirk where setting both a rounded clip and a drop shadow on the same view clips the outer shadow—helping your design system catch iOS-specific clipping regressions before shipping to a Mac!

---

## Runtime Environment Injection (`OnPlatform`, `AppThemeBinding`, `VSM`)

When you call `engine.ConfigureEnvironment(options, dictionaries)`:

1. **`DeviceInfo.Current`** is switched to `HeadlessDeviceInfo(profile.DevicePlatform)`, so `<OnPlatform x:TypeArguments="...">` in XAML and `DeviceInfo.Platform` checks in C# execute the real Windows, Android, or iOS branch.
2. **`DeviceDisplay.Current`** is switched to `HeadlessDeviceDisplay(options.Width, options.Height, options.DpiScale)`, exposing realistic physical dimensions and density (`MainDisplayInfo`).
3. **`Application.Current.UserAppTheme`** is set to `AppTheme.Light` or `AppTheme.Dark`, triggering `{AppThemeBinding Light=..., Dark=...}` dynamically across the entire visual tree.
4. **`VisualStateManager` States:** Call `HeadlessMauiEngine.GoToVisualState(element, "PointerOver")` (or `"Pressed"`, `"Focused"`, `"Disabled"`) before rendering to snapshot interactive states deterministically.

---

## Rendering a 6-Cell Platform × Theme Matrix

```csharp
using XamlHeadless.Core;
using XamlHeadless.Maui;

using var engine = new HeadlessMauiEngine();

var profiles = new[]
{
    PlatformProfileKind.MauiWindows,
    PlatformProfileKind.MauiAndroid,
    PlatformProfileKind.MauiIos
};

foreach (var profile in profiles)
foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
{
    var options = new HeadlessRenderOptions(
        Width: 960,
        Height: 640,
        DpiScale: 1.5,
        Theme: theme,
        Profile: profile);

    engine.ConfigureEnvironment(options, LoadMyDesignSystemDictionaries());
    var view = BuildMyComponentCard();

    var (artifact, tree) = engine.RenderViewWithTree(
        designSystem: "MyDesignSystem",
        sceneName: "ButtonMatrix",
        content: view,
        options: options,
        outputDirectory: "output");

    Console.WriteLine($"{profile,-12} {theme,-5} -> {artifact.PixelSha256![..12]} ({artifact.RenderTimeMs} ms)");
}
```

---

## Fonts, `FontImageSource`, `IDrawable`, and `SKCanvasView`

- **Bundled Fonts:** Pass `FontDirectory: "/path/to/fonts"` in `HeadlessRenderOptions` or call `engine.Fonts.RegisterFontFile(...)` / `RegisterFontStream(...)`.
- **NuGet Embedded Icon Fonts:** `HeadlessFontRegistry` automatically discovers `.ttf` and `.otf` manifest resources inside loaded assemblies (e.g., `UraniumUI.Icons.MaterialSymbols`) and resolves `FontImageSource` glyphs cleanly on Linux.
- **Custom Vector Controls:** Any control built on MAUI `GraphicsView` (`IDrawable`, such as AlohaKit and Syncfusion Toolkit controls) or `SkiaSharp.Views.Maui.Controls.SKCanvasView` runs its genuine drawing implementation onto the scene canvas.
