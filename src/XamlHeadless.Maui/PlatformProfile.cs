using System.Collections.Concurrent;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Graphics;
using SkiaSharp;
using XamlHeadless.Core;

namespace XamlHeadless.Maui;

/// <summary>
/// Captures calibrated intrinsic sizing, chrome rules, and OS identity differences
/// across .NET MAUI's three primary native platforms: Windows (WinUI 3), Android (Material 3), and iOS (UIKit).
/// </summary>
public sealed record MauiPlatformProfile(
    PlatformProfileKind Kind,
    DevicePlatform DevicePlatform,
    string DisplayName,
    double DefaultDpiScale,
    string DefaultFontFamily,
    // Button intrinsic metrics & chrome
    double ButtonMinHeight,
    double ButtonMinWidth,
    Thickness ButtonDefaultPadding,
    double ButtonDefaultCornerRadius,
    double ButtonVerticalInset,
    bool ButtonDrawsShadowByDefault,
    // Entry / Editor / Picker / SearchBar chrome
    double EntryMinHeight,
    double EntryDefaultCornerRadius,
    bool EntryUsesBottomUnderlineOnly,
    // Switch fixed/default metrics
    double SwitchWidth,
    double SwitchHeight,
    bool SwitchHasFixedSize,
    // CheckBox metrics
    double CheckBoxSize,
    double CheckBoxCornerRadius,
    // Shadow + CornerRadius compositing quirk (iOS CALayer MasksToBounds clips outer shadow)
    bool ClipsShadowWhenRoundedWithoutWrapper,
    // Default accent & surface colors
    string DefaultAccentHex,
    string DefaultSurfaceLightHex,
    string DefaultSurfaceDarkHex
)
{
    public static MauiPlatformProfile FromKind(PlatformProfileKind kind) => kind switch
    {
        PlatformProfileKind.MauiAndroid => Android,
        PlatformProfileKind.MauiIos => Ios,
        _ => Windows
    };

    public static MauiPlatformProfile Windows { get; } = new(
        Kind: PlatformProfileKind.MauiWindows,
        DevicePlatform: DevicePlatform.WinUI,
        DisplayName: "Windows (WinUI 3)",
        DefaultDpiScale: 1.5,
        DefaultFontFamily: "Liberation Sans",
        ButtonMinHeight: 34,
        ButtonMinWidth: 64,
        ButtonDefaultPadding: new Thickness(14, 6),
        ButtonDefaultCornerRadius: 4,
        ButtonVerticalInset: 0,
        ButtonDrawsShadowByDefault: false,
        EntryMinHeight: 34,
        EntryDefaultCornerRadius: 4,
        EntryUsesBottomUnderlineOnly: false,
        SwitchWidth: 40,
        SwitchHeight: 20,
        SwitchHasFixedSize: false,
        CheckBoxSize: 20,
        CheckBoxCornerRadius: 3,
        ClipsShadowWhenRoundedWithoutWrapper: false,
        DefaultAccentHex: "#0078D4",
        DefaultSurfaceLightHex: "#F3F3F3",
        DefaultSurfaceDarkHex: "#202020"
    );

    public static MauiPlatformProfile Android { get; } = new(
        Kind: PlatformProfileKind.MauiAndroid,
        DevicePlatform: DevicePlatform.Android,
        DisplayName: "Android (Material 3)",
        DefaultDpiScale: 2.0,
        DefaultFontFamily: "DejaVu Sans",
        ButtonMinHeight: 44,
        ButtonMinWidth: 64,
        ButtonDefaultPadding: new Thickness(18, 10),
        ButtonDefaultCornerRadius: 20,
        ButtonVerticalInset: 3,
        ButtonDrawsShadowByDefault: true,
        EntryMinHeight: 44,
        EntryDefaultCornerRadius: 4,
        EntryUsesBottomUnderlineOnly: true,
        SwitchWidth: 52,
        SwitchHeight: 32,
        SwitchHasFixedSize: false,
        CheckBoxSize: 22,
        CheckBoxCornerRadius: 3,
        ClipsShadowWhenRoundedWithoutWrapper: false,
        DefaultAccentHex: "#6750A4",
        DefaultSurfaceLightHex: "#FEF7FF",
        DefaultSurfaceDarkHex: "#141218"
    );

    public static MauiPlatformProfile Ios { get; } = new(
        Kind: PlatformProfileKind.MauiIos,
        DevicePlatform: DevicePlatform.iOS,
        DisplayName: "iOS (UIKit)",
        DefaultDpiScale: 2.0,
        DefaultFontFamily: "Liberation Sans",
        ButtonMinHeight: 40,
        ButtonMinWidth: 56,
        ButtonDefaultPadding: new Thickness(14, 8),
        ButtonDefaultCornerRadius: 10,
        ButtonVerticalInset: 0,
        ButtonDrawsShadowByDefault: false,
        EntryMinHeight: 38,
        EntryDefaultCornerRadius: 8,
        EntryUsesBottomUnderlineOnly: false,
        SwitchWidth: 51,
        SwitchHeight: 31,
        SwitchHasFixedSize: true,
        CheckBoxSize: 22,
        CheckBoxCornerRadius: 11,
        ClipsShadowWhenRoundedWithoutWrapper: true,
        DefaultAccentHex: "#007AFF",
        DefaultSurfaceLightHex: "#F2F2F7",
        DefaultSurfaceDarkHex: "#000000"
    );
}

internal sealed class HeadlessDeviceInfo(DevicePlatform platform) : IDeviceInfo
{
    public string Model => "HeadlessVirtualDevice";
    public string Manufacturer => "XamlHeadless";
    public string Name => $"Headless-{platform}";
    public string VersionString => platform == DevicePlatform.iOS ? "18.0" : platform == DevicePlatform.Android ? "15.0" : "10.0.22621";
    public Version Version => Version.Parse(VersionString);
    public DevicePlatform Platform => platform;
    public DeviceIdiom Idiom => platform == DevicePlatform.WinUI ? DeviceIdiom.Desktop : DeviceIdiom.Phone;
    public DeviceType DeviceType => DeviceType.Virtual;
}

internal sealed class HeadlessDeviceDisplay(double width, double height, double density) : IDeviceDisplay
{
    public bool KeepScreenOn { get; set; }
    public DisplayInfo MainDisplayInfo => new(
        width * density,
        height * density,
        density,
        DisplayOrientation.Portrait,
        DisplayRotation.Rotation0,
        60f);
#pragma warning disable CS0067
    public event EventHandler<DisplayInfoChangedEventArgs>? MainDisplayInfoChanged;
#pragma warning restore CS0067
}

/// <summary>
/// Thread-safe, cached SkiaSharp typeface registry.
/// Caching SKTypeface lookups avoids expensive fontconfig IPC on every Measure/Paint call.
/// </summary>
public sealed class HeadlessFontRegistry
{
    private readonly ConcurrentDictionary<string, SKTypeface> _byAlias = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Key, FontAttributes Attrs, PlatformProfileKind Profile), SKTypeface> _resolveCache = new();
    private readonly ConcurrentDictionary<(SKTypeface Typeface, int SizeTenths), SKFont> _fontCache = new();
    private readonly ConcurrentDictionary<string, SKBitmap> _imageCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _scannedAssemblies = new(StringComparer.Ordinal);

    public void RegisterFontFile(string filePath, string? alias = null)
    {
        if (!File.Exists(filePath)) return;
        var tf = SKTypeface.FromFile(filePath);
        if (tf is null) return;
        RegisterTypeface(tf, Path.GetFileNameWithoutExtension(filePath), alias);
    }

    public void RegisterFontStream(Stream stream, string stem, string? alias = null)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;
        var tf = SKTypeface.FromStream(ms);
        if (tf is null) return;
        RegisterTypeface(tf, stem, alias);
    }

    private void RegisterTypeface(SKTypeface tf, string stem, string? alias)
    {
        if (!string.IsNullOrWhiteSpace(alias))
            _byAlias[alias] = tf;
        if (!string.IsNullOrWhiteSpace(stem))
        {
            _byAlias.TryAdd(stem, tf);
            // Common UraniumUI MaterialSymbols short aliases (e.g. MaterialSymbolsOutlined -> MaterialOutlined)
            if (stem.StartsWith("MaterialSymbols", StringComparison.OrdinalIgnoreCase))
                _byAlias.TryAdd("Material" + stem["MaterialSymbols".Length..], tf);
        }
        if (!string.IsNullOrWhiteSpace(tf.FamilyName))
            _byAlias.TryAdd(tf.FamilyName, tf);
        _resolveCache.Clear();
    }

    public void RegisterAssemblyEmbeddedFonts()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.IsDynamic) continue;
            string asmName = asm.GetName().Name ?? string.Empty;
            if (!_scannedAssemblies.TryAdd(asmName, 0)) continue;
            if (asmName.StartsWith("System.", StringComparison.Ordinal) || asmName.StartsWith("Microsoft.", StringComparison.Ordinal))
                continue;

            string[] resources;
            try { resources = asm.GetManifestResourceNames(); }
            catch { continue; }

            foreach (var res in resources)
            {
                if (!res.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) &&
                    !res.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                    continue;

                using var stream = asm.GetManifestResourceStream(res);
                if (stream is null) continue;
                // Extract filename stem from dot-separated resource name (e.g. "...Fonts.MaterialSymbolsOutlined.ttf")
                string withoutExt = res[..^4];
                int lastDot = withoutExt.LastIndexOf('.');
                string stem = lastDot >= 0 ? withoutExt[(lastDot + 1)..] : withoutExt;
                RegisterFontStream(stream, stem);
            }
        }
    }

    public void RegisterDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return;
        foreach (var file in Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
            {
                RegisterFontFile(file);
            }
        }
    }

    public SKBitmap? ResolveImageFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;
        return _imageCache.GetOrAdd(filePath, p => SKBitmap.Decode(p)!);
    }

    public SKTypeface Resolve(string? family, FontAttributes attributes, MauiPlatformProfile profile)
    {
        string key = family ?? string.Empty;
        return _resolveCache.GetOrAdd((key, attributes, profile.Kind), k => ResolveUncached(k.Key, k.Attrs, profile));
    }

    public SKFont ResolveFont(string? family, FontAttributes attributes, double fontSize, MauiPlatformProfile profile)
    {
        var tf = Resolve(family, attributes, profile);
        int tenths = Math.Max(10, (int)Math.Round(fontSize * 10.0));
        return _fontCache.GetOrAdd((tf, tenths), k => new SKFont(k.Typeface, k.SizeTenths / 10f)
        {
            Subpixel = true,
            Edging = SKFontEdging.Antialias
        });
    }

    private SKTypeface ResolveUncached(string family, FontAttributes attributes, MauiPlatformProfile profile)
    {
        var weight = (attributes & FontAttributes.Bold) != 0 ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
        var slant = (attributes & FontAttributes.Italic) != 0 ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        var style = new SKFontStyle(weight, SKFontStyleWidth.Normal, slant);

        if (!string.IsNullOrWhiteSpace(family))
        {
            if (_byAlias.TryGetValue(family, out var custom))
                return custom;

            var cleanFamily = family.Split('#')[0];
            if (_byAlias.TryGetValue(cleanFamily, out var customClean))
                return customClean;

            // Lazy-scan loaded NuGet assemblies for embedded .ttf/.otf icon fonts (e.g. UraniumUI.Icons.MaterialSymbols)
            RegisterAssemblyEmbeddedFonts();
            if (_byAlias.TryGetValue(family, out var embedded))
                return embedded;
            if (_byAlias.TryGetValue(cleanFamily, out var embeddedClean))
                return embeddedClean;

            if (cleanFamily.Contains("Bold", StringComparison.OrdinalIgnoreCase) && !cleanFamily.Contains("Semi", StringComparison.OrdinalIgnoreCase))
                style = new SKFontStyle(SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, slant);
            else if (cleanFamily.Contains("SemiBold", StringComparison.OrdinalIgnoreCase) || cleanFamily.Contains("Medium", StringComparison.OrdinalIgnoreCase))
                style = new SKFontStyle(SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, slant);

            var sys = SKTypeface.FromFamilyName(cleanFamily, style);
            if (sys is not null && !string.Equals(sys.FamilyName, "DejaVu Sans", StringComparison.OrdinalIgnoreCase))
                return sys;
        }

        return SKTypeface.FromFamilyName(profile.DefaultFontFamily, style)
            ?? SKTypeface.FromFamilyName("DejaVu Sans", style)
            ?? SKTypeface.Default;
    }
}
