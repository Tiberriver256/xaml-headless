using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using XamlHeadless.Core;

namespace XamlHeadless.Diagnostics;

/// <summary>
/// WCAG 2.1 relative luminance and contrast ratio calculator for layout-tree colors and rendered pixels.
/// </summary>
public static class WcagContrast
{
    public static double RelativeLuminance(SKColor color)
    {
        static double Linearize(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(color.Red)
             + 0.7152 * Linearize(color.Green)
             + 0.0722 * Linearize(color.Blue);
    }

    public static double ContrastRatio(SKColor a, SKColor b)
    {
        double la = RelativeLuminance(a);
        double lb = RelativeLuminance(b);
        double lighter = Math.Max(la, lb);
        double darker = Math.Min(la, lb);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static bool TryParseHexColor(string? hex, out SKColor color)
    {
        color = SKColors.Transparent;
        if (string.IsNullOrWhiteSpace(hex))
            return false;
        string s = hex.Trim();
        if (s[0] == '#') s = s[1..];

        if (s.Length == 3
            && byte.TryParse(new string(s[0], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r3)
            && byte.TryParse(new string(s[1], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g3)
            && byte.TryParse(new string(s[2], 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b3))
        {
            color = new SKColor(r3, g3, b3, 255);
            return true;
        }
        if (s.Length == 6
            && byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r6)
            && byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g6)
            && byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b6))
        {
            color = new SKColor(r6, g6, b6, 255);
            return true;
        }
        if (s.Length == 8
            && byte.TryParse(s[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a8)
            && byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r8)
            && byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g8)
            && byte.TryParse(s[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b8))
        {
            color = new SKColor(r8, g8, b8, a8);
            return true;
        }
        return false;
    }

    public static SKColor CompositeOver(SKColor foreground, SKColor background)
    {
        if (foreground.Alpha == 255) return foreground;
        double a = foreground.Alpha / 255.0;
        byte r = (byte)Math.Clamp(Math.Round(foreground.Red * a + background.Red * (1.0 - a)), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round(foreground.Green * a + background.Green * (1.0 - a)), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round(foreground.Blue * a + background.Blue * (1.0 - a)), 0, 255);
        return new SKColor(r, g, b, 255);
    }
}

public sealed record ComponentTokenSpec(
    string ComponentType,
    double? MinWidth = null,
    double? MinHeight = null,
    string? ExpectedBackground = null,
    string? ExpectedForeground = null,
    double? ExpectedCornerRadius = null,
    double? ExpectedFontSize = null,
    double? MinContrastRatio = null,
    int ColorTolerance = 4,
    double NumericTolerance = 0.5
);

/// <summary>
/// Parses W3C Design Tokens Format ($value / $type nested JSON with {group.token} alias references)
/// and per-component expectations exported by design-system compilers (such as Figma token pipelines).
/// </summary>
public sealed class DesignTokenContract
{
    private readonly Dictionary<string, string> _tokens;
    private readonly Dictionary<string, ComponentTokenSpec> _components;

    public IReadOnlyDictionary<string, string> Tokens => _tokens;
    public IReadOnlyDictionary<string, ComponentTokenSpec> Components => _components;
    public double? GlobalMinContrastRatio { get; }

    public DesignTokenContract(
        Dictionary<string, string> tokens,
        Dictionary<string, ComponentTokenSpec> components,
        double? globalMinContrastRatio = null)
    {
        _tokens = tokens;
        _components = components;
        GlobalMinContrastRatio = globalMinContrastRatio;
    }

    public string? ResolveToken(string pathOrLiteral)
    {
        if (string.IsNullOrWhiteSpace(pathOrLiteral))
            return null;

        string current = pathOrLiteral.Trim();
        for (int depth = 0; depth < 8; depth++)
        {
            if (current.Length >= 3 && current[0] == '{' && current[^1] == '}')
            {
                string key = current[1..^1].Trim();
                if (_tokens.TryGetValue(key, out var resolved))
                {
                    current = resolved.Trim();
                    continue;
                }
                return null;
            }
            if (_tokens.TryGetValue(current, out var direct))
            {
                current = direct.Trim();
                continue;
            }
            return current;
        }
        return current;
    }

    public static DesignTokenContract Load(string jsonPath)
        => ParseJson(File.ReadAllText(jsonPath));

    public static DesignTokenContract ParseJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var components = new Dictionary<string, ComponentTokenSpec>(StringComparer.OrdinalIgnoreCase);
        double? globalContrast = null;

        // First pass: collect W3C $value tokens recursively (skipping the "components" block)
        CollectTokens(root, string.Empty, tokens);

        // Resolve aliases in collected tokens
        var resolvedTokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tempContract = new DesignTokenContract(tokens, components);
        foreach (var (k, v) in tokens)
            resolvedTokens[k] = tempContract.ResolveToken(v) ?? v;

        var resolver = new DesignTokenContract(resolvedTokens, components);

        if (root.TryGetProperty("minContrastRatio", out var gcr) && gcr.ValueKind == JsonValueKind.Number)
            globalContrast = gcr.GetDouble();

        if (root.TryGetProperty("components", out var compsEl) && compsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in compsEl.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object)
                    continue;
                var obj = prop.Value;
                var spec = new ComponentTokenSpec(
                    ComponentType: prop.Name,
                    MinWidth: ReadDouble(obj, "minWidth", resolver),
                    MinHeight: ReadDouble(obj, "minHeight", resolver),
                    ExpectedBackground: ReadString(obj, "background", resolver),
                    ExpectedForeground: ReadString(obj, "foreground", resolver),
                    ExpectedCornerRadius: ReadDouble(obj, "cornerRadius", resolver),
                    ExpectedFontSize: ReadDouble(obj, "fontSize", resolver),
                    MinContrastRatio: ReadDouble(obj, "minContrastRatio", resolver),
                    ColorTolerance: (int)(ReadDouble(obj, "colorTolerance", resolver) ?? 4),
                    NumericTolerance: ReadDouble(obj, "numericTolerance", resolver) ?? 0.5);
                components[prop.Name] = spec;
            }
        }

        return new DesignTokenContract(resolvedTokens, components, globalContrast);
    }

    private static void CollectTokens(JsonElement element, string prefix, Dictionary<string, string> tokens)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return;

        if (element.TryGetProperty("$value", out var valEl))
        {
            if (!string.IsNullOrEmpty(prefix))
                tokens[prefix] = valEl.ValueKind == JsonValueKind.String ? valEl.GetString() ?? "" : valEl.GetRawText();
            return;
        }

        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Name.StartsWith('$') || (string.IsNullOrEmpty(prefix) && string.Equals(prop.Name, "components", StringComparison.OrdinalIgnoreCase)))
                continue;
            string next = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
            CollectTokens(prop.Value, next, tokens);
        }
    }

    private static string? ReadString(JsonElement obj, string propName, DesignTokenContract resolver)
    {
        if (!obj.TryGetProperty(propName, out var el))
            return null;
        string? raw = el.ValueKind == JsonValueKind.String ? el.GetString() : el.GetRawText();
        return raw is null ? null : resolver.ResolveToken(raw);
    }

    private static double? ReadDouble(JsonElement obj, string propName, DesignTokenContract resolver)
    {
        if (!obj.TryGetProperty(propName, out var el))
            return null;
        if (el.ValueKind == JsonValueKind.Number)
            return el.GetDouble();
        if (el.ValueKind == JsonValueKind.String)
        {
            string? resolved = resolver.ResolveToken(el.GetString() ?? "");
            if (TryParseCssNumber(resolved, out double parsed))
                return parsed;
        }
        return null;
    }

    internal static bool TryParseCssNumber(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        string s = text.Trim();
        if (s.EndsWith("px", StringComparison.OrdinalIgnoreCase) || s.EndsWith("dp", StringComparison.OrdinalIgnoreCase) || s.EndsWith("pt", StringComparison.OrdinalIgnoreCase))
            s = s[..^2].Trim();
        int commaIdx = s.IndexOf(',');
        if (commaIdx > 0)
            s = s[..commaIdx].Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>
/// Evaluates a rendered LayoutNode tree (and optional PNG bitmap) against a W3C/Figma DesignTokenContract,
/// verifying dimensions, colors, corner radii, font sizes, and WCAG 2.1 contrast ratios.
/// </summary>
public static class DesignTokenSpecOracle
{
    public static IReadOnlyList<string> Evaluate(
        LayoutNode root,
        DesignTokenContract contract,
        string? pngPath = null,
        double dpiScale = 1.0)
    {
        var violations = new List<string>();
        SKBitmap? bitmap = null;
        SKColor canvasBg = SKColors.White;

        if (!string.IsNullOrWhiteSpace(pngPath) && File.Exists(pngPath))
        {
            bitmap = SKBitmap.Decode(pngPath);
            if (bitmap is not null && bitmap.Width > 0 && bitmap.Height > 0)
                canvasBg = bitmap.GetPixel(0, 0);
        }

        try
        {
            Walk(root, string.Empty, canvasBg, contract, bitmap, dpiScale, violations);
        }
        finally
        {
            bitmap?.Dispose();
        }

        return violations;
    }

    public static Func<object, ComponentState, RenderArtifact, IReadOnlyList<string>> CreateMbtSpecOracle(
        DesignTokenContract contract,
        Func<RenderArtifact, LayoutNode?>? treeLoader = null)
    {
        return (_, _, artifact) =>
        {
            LayoutNode? root = treeLoader?.Invoke(artifact);
            if (root is null && !string.IsNullOrWhiteSpace(artifact.LayoutJsonPath) && File.Exists(artifact.LayoutJsonPath))
            {
                try { root = JsonSerializer.Deserialize<LayoutNode>(File.ReadAllText(artifact.LayoutJsonPath)); }
                catch { return []; }
            }
            if (root is null)
                return [];
            return Evaluate(root, contract, artifact.PngPath, artifact.DpiScale);
        };
    }

    private static void Walk(
        LayoutNode node,
        string path,
        SKColor inheritedBg,
        DesignTokenContract contract,
        SKBitmap? bitmap,
        double dpiScale,
        List<string> violations)
    {
        string nodePath = $"{path}/{node.Type}" + (node.Name is not null ? $"#{node.Name}" : "");
        SKColor effectiveBg = inheritedBg;
        if (WcagContrast.TryParseHexColor(node.Background, out var parsedBg) && parsedBg.Alpha > 0)
            effectiveBg = WcagContrast.CompositeOver(parsedBg, inheritedBg);

        if (node.IsVisible && node.Opacity > 0.05)
        {
            if (contract.Components.TryGetValue(node.Type, out var spec))
                ValidateComponentSpec(node, nodePath, effectiveBg, spec, bitmap, dpiScale, violations);
            else if (contract.GlobalMinContrastRatio is { } globalMin && !string.IsNullOrWhiteSpace(node.Text))
                ValidateContrast(node, nodePath, effectiveBg, globalMin, violations);
        }

        foreach (var child in node.Children)
            Walk(child, nodePath, effectiveBg, contract, bitmap, dpiScale, violations);
    }

    private static void ValidateComponentSpec(
        LayoutNode node,
        string nodePath,
        SKColor effectiveBg,
        ComponentTokenSpec spec,
        SKBitmap? bitmap,
        double dpiScale,
        List<string> violations)
    {
        if (spec.MinWidth is { } minW && node.Width + spec.NumericTolerance < minW)
            violations.Add($"{nodePath}: width {node.Width:F1}px < minWidth {minW:F1}px");

        if (spec.MinHeight is { } minH && node.Height + spec.NumericTolerance < minH)
            violations.Add($"{nodePath}: height {node.Height:F1}px < minHeight {minH:F1}px");

        if (spec.ExpectedBackground is not null && WcagContrast.TryParseHexColor(spec.ExpectedBackground, out var expBg))
        {
            SKColor actualBg = effectiveBg;
            if (!WcagContrast.TryParseHexColor(node.Background, out var directBg) || directBg.Alpha == 0)
            {
                if (bitmap is not null)
                {
                    int sx = Math.Clamp((int)Math.Round((node.X + 2) * dpiScale), 0, bitmap.Width - 1);
                    int sy = Math.Clamp((int)Math.Round((node.Y + 2) * dpiScale), 0, bitmap.Height - 1);
                    actualBg = bitmap.GetPixel(sx, sy);
                }
            }
            if (!ColorsWithinTolerance(actualBg, expBg, spec.ColorTolerance))
                violations.Add($"{nodePath}: background {FormatHex(actualBg)} != expected token {FormatHex(expBg)}");
        }

        if (spec.ExpectedForeground is not null && WcagContrast.TryParseHexColor(spec.ExpectedForeground, out var expFg))
        {
            if (WcagContrast.TryParseHexColor(node.Foreground, out var actualFg))
            {
                if (!ColorsWithinTolerance(actualFg, expFg, spec.ColorTolerance))
                    violations.Add($"{nodePath}: foreground {FormatHex(actualFg)} != expected token {FormatHex(expFg)}");
            }
        }

        if (spec.ExpectedCornerRadius is { } expRadius)
        {
            if (!DesignTokenContract.TryParseCssNumber(node.CornerRadius, out double actualRadius)
                || Math.Abs(actualRadius - expRadius) > spec.NumericTolerance)
            {
                violations.Add($"{nodePath}: cornerRadius '{node.CornerRadius ?? "none"}' != expected token {expRadius:F1}px");
            }
        }

        if (spec.ExpectedFontSize is { } expFont)
        {
            if (node.FontSize is not { } actualFont || Math.Abs(actualFont - expFont) > spec.NumericTolerance)
                violations.Add($"{nodePath}: fontSize {node.FontSize?.ToString("F1") ?? "unset"} != expected token {expFont:F1}px");
        }

        if (spec.MinContrastRatio is { } minContrast && !string.IsNullOrWhiteSpace(node.Text))
            ValidateContrast(node, nodePath, effectiveBg, minContrast, violations);
    }

    private static void ValidateContrast(
        LayoutNode node,
        string nodePath,
        SKColor effectiveBg,
        double minContrastRatio,
        List<string> violations)
    {
        if (!WcagContrast.TryParseHexColor(node.Foreground, out var fg))
            return;
        var compositedFg = WcagContrast.CompositeOver(fg, effectiveBg);
        double ratio = WcagContrast.ContrastRatio(compositedFg, effectiveBg);
        if (ratio + 0.01 < minContrastRatio)
        {
            violations.Add($"{nodePath}: WCAG contrast {ratio:F2}:1 ({FormatHex(compositedFg)} on {FormatHex(effectiveBg)}) < required {minContrastRatio:F1}:1");
        }
    }

    private static bool ColorsWithinTolerance(SKColor a, SKColor b, int tol)
        => Math.Abs(a.Red - b.Red) <= tol
        && Math.Abs(a.Green - b.Green) <= tol
        && Math.Abs(a.Blue - b.Blue) <= tol;

    private static string FormatHex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
}
