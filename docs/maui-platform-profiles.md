# .NET MAUI platform profiles

The same .NET MAUI XAML tree lays out and paints differently on Windows (WinUI 3), Android (Material 3), and iOS (UIKit). Intrinsic button heights, default corner radii, switch sizes, text entry chrome, shadow clipping, display density, and `OnPlatform` branches all vary by OS.

`MauiPlatformProfile` (`src/XamlHeadless.Maui/PlatformProfile.cs`) encodes those differences as data so one Linux runner can test all three platforms.

## Same XAML across 3 OS profiles

| Windows (WinUI 3) | Android (Material 3) | iOS (UIKit) |
| :---: | :---: | :---: |
| ![Windows profile](images/maui_gallery_expanded_components_windows_light.png) | ![Android profile](images/maui_gallery_expanded_components_android_light.png) | ![iOS profile](images/maui_gallery_expanded_components_ios_light.png) |

Visible differences produced by the profiles:

- Buttons use 4 px radius and 34 px min height on Windows, 20 px radius and 44 px min height with shadow on Android, and 10 px radius and 40 px min height on iOS.
- Switches measure 40x20 on Windows, 52x32 on Android, and fixed 51x31 on iOS.
- CheckBoxes use a 3 px rounded square on Windows and Android and an 11 px circle on iOS.
- Entries draw a full outline on Windows and iOS and a bottom underline on Android.
- Default accents and light backgrounds match each OS (`#0078D4` / `#F3F3F3`, `#6750A4` / `#FEF7FF`, `#007AFF` / `#F2F2F7`).

## Calibrated metric table

Both `HeadlessViewHandler.GetDesiredSize` and `SkiaMauiPainter` read directly from `MauiPlatformProfile`:

| Property | `Windows` | `Android` | `Ios` |
| :--- | :---: | :---: | :---: |
| `PlatformProfileKind` | `MauiWindows` | `MauiAndroid` | `MauiIos` |
| `DevicePlatform` | `DevicePlatform.WinUI` | `DevicePlatform.Android` | `DevicePlatform.iOS` |
| `DeviceIdiom` | `DeviceIdiom.Desktop` | `DeviceIdiom.Phone` | `DeviceIdiom.Phone` |
| Virtual OS version | `10.0.22621` | `15.0` | `18.0` |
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
| `SwitchWidth x SwitchHeight` | `40 x 20` | `52 x 32` | `51 x 31` (`SwitchHasFixedSize: true`) |
| `CheckBoxSize` / `CornerRadius` | `20` / `3` | `22` / `3` | `22` / `11` |
| `ClipsShadowWhenRoundedWithoutWrapper` | `false` | `false` | `true` |
| `DefaultAccentHex` | `#0078D4` | `#6750A4` | `#007AFF` |
| `DefaultSurfaceLightHex` | `#F3F3F3` | `#FEF7FF` | `#F2F2F7` |
| `DefaultSurfaceDarkHex` | `#202020` | `#141218` | `#000000` |

`ClipsShadowWhenRoundedWithoutWrapper` reproduces UIKit's `CALayer.MasksToBounds` behavior where combining a rounded clip and a drop shadow on one view clips the outer shadow.

## Runtime environment injection

Calling `engine.ConfigureEnvironment(options, dictionaries)` configures four MAUI hooks:

1. `DeviceInfo.Current` uses `HeadlessDeviceInfo(profile.DevicePlatform)` so XAML `<OnPlatform>` and C# `DeviceInfo.Platform` execute the matching OS branch.
2. `DeviceDisplay.Current` uses `HeadlessDeviceDisplay(options.Width, options.Height, options.DpiScale)` for `MainDisplayInfo`.
3. `Application.Current.UserAppTheme` sets `AppTheme.Light` or `AppTheme.Dark` for `{AppThemeBinding}`.
4. `HeadlessMauiEngine.GoToVisualState(element, stateName)` transitions any view into `"PointerOver"`, `"Pressed"`, `"Focused"`, or `"Disabled"` before capture.

## Rendering a 6-cell platform and theme matrix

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

    Console.WriteLine($"{profile,-12} {theme,-5} {artifact.PixelSha256![..12]} ({artifact.RenderTimeMs} ms)");
}
```

## Fonts and custom drawing

- Pass `FontDirectory` in `HeadlessRenderOptions` or call `engine.Fonts.RegisterFontFile` / `RegisterFontStream` for brand fonts.
- `HeadlessFontRegistry` scans loaded NuGet assemblies for embedded `.ttf` and `.otf` resources (such as `UraniumUI.Icons.MaterialSymbols`) and resolves `FontImageSource` glyphs.
- `GraphicsView` (`IDrawable`) and `SKCanvasView` run their real drawing callbacks on the target SkiaSharp canvas.
