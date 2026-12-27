using System.Text.Json;
using System.Text.Json.Serialization;

namespace XamlHeadless.Core;

public enum TargetTheme
{
    Light,
    Dark
}

public enum PlatformProfileKind
{
    WpfWindows,
    MauiWindows,
    MauiAndroid,
    MauiIos
}

public enum SyntheticInteractionKind
{
    Normal,
    PointerOver,
    Pressed,
    Focused,
    KeyActivate
}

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
)
{
    public static HeadlessRenderOptions ForWpf(
        int width = 1000,
        int height = 720,
        double dpiScale = 1.0,
        TargetTheme theme = TargetTheme.Light)
        => new(width, height, dpiScale, theme, PlatformProfileKind.WpfWindows);

    public static HeadlessRenderOptions ForMaui(
        PlatformProfileKind profile = PlatformProfileKind.MauiWindows,
        int width = 1000,
        int height = 720,
        double dpiScale = 1.5,
        TargetTheme theme = TargetTheme.Light)
    {
        if (profile == PlatformProfileKind.WpfWindows)
            throw new ArgumentException("Use a MAUI profile (MauiWindows, MauiAndroid, or MauiIos).", nameof(profile));
        return new(width, height, dpiScale, theme, profile);
    }

    public HeadlessRenderOptions InCiHashMode() => this with { WritePng = false, WriteLayoutJson = false };
    public HeadlessRenderOptions WithDarkTheme() => this with { Theme = TargetTheme.Dark };
    public HeadlessRenderOptions WithLightTheme() => this with { Theme = TargetTheme.Light };
    public HeadlessRenderOptions WithSize(int width, int height) => this with { Width = width, Height = height };
    public HeadlessRenderOptions WithDpi(double dpiScale) => this with { DpiScale = dpiScale };

    /// <summary>
    /// Validates options at the engine entry boundary so internal layout and painting paths stay guard-free.
    /// </summary>
    public void Validate()
    {
        if (Width <= 0)
            throw new ArgumentOutOfRangeException(nameof(Width), Width, "Width must be positive.");
        if (Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(Height), Height, "Height must be positive.");
        if (!double.IsFinite(DpiScale) || DpiScale <= 0 || DpiScale > 8.0)
            throw new ArgumentOutOfRangeException(nameof(DpiScale), DpiScale, "DpiScale must be finite and in (0, 8].");
        if (SettleDelayMs < 0)
            throw new ArgumentOutOfRangeException(nameof(SettleDelayMs), SettleDelayMs, "SettleDelayMs must be non-negative.");
        if (VirtualAnimationFrames < 0)
            throw new ArgumentOutOfRangeException(nameof(VirtualAnimationFrames), VirtualAnimationFrames, "VirtualAnimationFrames must be non-negative.");
        if (BackgroundHex is not null && !IsValidHexColor(BackgroundHex))
            throw new ArgumentException($"Invalid BackgroundHex '{BackgroundHex}'. Expected #RGB, #RRGGBB, or #AARRGGBB.", nameof(BackgroundHex));
    }

    private static bool IsValidHexColor(string hex)
    {
        if (hex.Length is not (4 or 7 or 9) || hex[0] != '#')
            return false;
        for (int i = 1; i < hex.Length; i++)
        {
            if (!Uri.IsHexDigit(hex[i]))
                return false;
        }
        return true;
    }
}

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

public sealed class LayoutNode
{
    public required string Type { get; init; }
    public string? Name { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public double TranslationX { get; init; }
    public double TranslationY { get; init; }
    public double Scale { get; init; } = 1.0;
    public double Opacity { get; init; } = 1.0;
    public bool IsVisible { get; init; } = true;
    public bool IsLeaf { get; init; }
    public string? PainterCategory { get; init; }
    public string? Text { get; init; }
    public string? Background { get; init; }
    public string? Foreground { get; init; }
    public string? BorderBrush { get; init; }
    public string? CornerRadius { get; init; }
    public string? FontFamily { get; init; }
    public double? FontSize { get; init; }
    public List<LayoutNode> Children { get; init; } = [];
}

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

public enum FaultAttribution
{
    RendererBug,
    DesignSystemOrXamlBug,
    AsyncOrPlatformQuirk,
    Warning
}

public sealed record DiagnosticFinding(
    string Code,
    FaultAttribution Attribution,
    string Severity,
    string NodePath,
    string Message,
    string? SuggestedAction = null
);

public sealed record DiagnosticsReport(
    string SceneName,
    string Framework,
    string Profile,
    int TotalNodes,
    int LeafNodes,
    int SupportedLeafNodes,
    double EngineCoveragePercent,
    int ErrorCount,
    int WarningCount,
    bool Passed,
    List<DiagnosticFinding> Findings
);

public static class ArtifactSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        MaxDepth = 256,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void WriteLayoutJson(string path, LayoutNode root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(root, JsonOptions));
    }

    public static void WriteDiagnosticsJson(string path, DiagnosticsReport report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(report, JsonOptions));
    }

    public static void WriteManifest(string path, IReadOnlyList<RenderArtifact> artifacts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(artifacts, JsonOptions));
    }

    public static int CountNodes(LayoutNode node)
    {
        int count = 1;
        foreach (var child in node.Children)
            count += CountNodes(child);
        return count;
    }
}
