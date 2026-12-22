using SkiaSharp;
using XamlHeadless.Core;

namespace XamlHeadless.Verification;

/// <summary>
/// Automated pixel-vs-layout fault attribution analyzer.
/// Compares the arranged LayoutNode visual tree against the actual rendered PNG bitmap to distinguish:
///   - RendererBug (empty paint inside a supported leaf's rect, missing control painter)
///   - AsyncOrPlatformQuirk (visible control stuck at Opacity=0, un-settled animations)
///   - DesignSystemOrXamlBug (layout collapse to 0x0, viewport overflow, overlapping text nodes)
/// </summary>
public static class VisualDiagnosticsAnalyzer
{
    public static DiagnosticsReport Analyze(
        string sceneName,
        string framework,
        string profile,
        LayoutNode root,
        string pngPath,
        double dpiScale)
    {
        var findings = new List<DiagnosticFinding>();
        using var bitmap = SKBitmap.Decode(pngPath);
        if (bitmap is null)
        {
            findings.Add(new DiagnosticFinding(
                "RND000", FaultAttribution.RendererBug, "Error", "/",
                $"Failed to decode rendered PNG at {pngPath}"));
            return new DiagnosticsReport(sceneName, framework, profile, 0, 0, 0, 0, 1, 0, false, findings);
        }

        // Sample canvas background color from corner (0, 0)
        SKColor bgColor = bitmap.GetPixel(0, 0);

        int totalNodes = 0;
        int leafNodes = 0;
        int supportedLeaves = 0;
        var textBoxes = new List<(string Path, string Type, string Text, double X, double Y, double W, double H)>();

        void Walk(LayoutNode node, string path, double inheritedOpacity, bool inheritedVisible, double accTx, double accTy)
        {
            totalNodes++;
            string nodePath = $"{path}/{node.Type}" + (node.Name is not null ? $"#{node.Name}" : "");
            bool visible = inheritedVisible && node.IsVisible;
            double effectiveOpacity = inheritedOpacity * node.Opacity;
            double effTx = accTx + node.TranslationX;
            double effTy = accTy + node.TranslationY;

            if (node.IsLeaf)
            {
                leafNodes++;
                bool supported = node.PainterCategory != "GenericFallback";
                if (supported) supportedLeaves++;

                if (!supported && visible)
                {
                    findings.Add(new DiagnosticFinding(
                        "RND002", FaultAttribution.RendererBug, "Warning", nodePath,
                        $"Leaf control '{node.Type}' fell back to GenericFallback (no dedicated painter).",
                        "Implement a headless painter or handler for this control type."));
                }

                if (visible)
                {
                    // Check 1: Stuck zero-opacity animation / lifecycle
                    // Skip intentional dormant WPF ControlTemplate VisualState layers (Hover, DisabledVisual, MouseOver,
                    // OffContent, SwitchKnobOff, Ripple/ClickEllipse, focus halos, determinate-mode indeterminate dots)
                    bool isDormantTemplateOverlay = framework == "WPF" && IsDormantWpfTemplateStateLayer(nodePath, node);

                    if (effectiveOpacity <= 0.01 && node.Width > 0 && node.Height > 0 && !isDormantTemplateOverlay)
                    {
                        findings.Add(new DiagnosticFinding(
                            "ASY001", FaultAttribution.AsyncOrPlatformQuirk, "Error", nodePath,
                            $"Visible leaf '{node.Type}' ({node.Width}x{node.Height}) has effective Opacity={effectiveOpacity:F2} (invisible in final frame).",
                            "Check Loaded/animation lifecycle stepping or FadeTo initial state."));
                    }

                    // Check 2: Zero-size layout collapse
                    if ((node.Width <= 0 || node.Height <= 0) && !string.IsNullOrEmpty(node.Text))
                    {
                        findings.Add(new DiagnosticFinding(
                            "DS001", FaultAttribution.DesignSystemOrXamlBug, "Error", nodePath,
                            $"Visible text leaf '{node.Type}' (\"{Truncate(node.Text, 24)}\") collapsed to {node.Width}x{node.Height}.",
                            "Check NaN padding/font defaults in handler or unconstrained parent layout."));
                    }

                    // Check 3: Pixel-vs-layout coverage check
                    if (effectiveOpacity > 0.05 && node.Width >= 4 && node.Height >= 4 && supported)
                    {
                        double effX = node.X + effTx;
                        double effY = node.Y + effTy;
                        bool expectsPixels = !string.IsNullOrWhiteSpace(node.Text) ||
                                             node.Type is "Button" or "Switch" or "CheckBox" or "RadioButton"
                                                 or "Slider" or "ProgressBar" or "GraphicsView" or "ToggleSwitch"
                                                 or "Rating" or "LinearGauge" or "Path" or "Ellipse" or "Rectangle";

                        if (expectsPixels)
                        {
                            double coverage = ComputeNonUniformPixelRatio(bitmap, effX, effY, node.Width, node.Height, dpiScale, bgColor);
                            if (coverage < 0.002)
                            {
                                findings.Add(new DiagnosticFinding(
                                    "RND001", FaultAttribution.RendererBug, "Error", nodePath,
                                    $"Supported leaf '{node.Type}' at ({effX:F0},{effY:F0} {node.Width:F0}x{node.Height:F0}) painted ~0% contrasting pixels.",
                                    "Inspect painter/drawable implementation or transparent foreground/background brushes."));
                            }
                        }
                    }

                    // Track text-bearing rects (applying Scale + inner-text inset for tall Entry/TextBox chrome)
                    if (effectiveOpacity > 0.05 && !string.IsNullOrWhiteSpace(node.Text) && node.Width > 2 && node.Height > 2)
                    {
                        double scale = double.IsFinite(node.Scale) && node.Scale > 0 ? node.Scale : 1.0;
                        double effX = node.X + effTx;
                        double effY = node.Y + effTy;
                        double effW = node.Width * scale;
                        double effH = node.Height * scale;
                        // For vertically centered single-line input boxes (e.g. Entry/EntryView/TextBox), measure the inner text line band rather than the outer 44px chrome box
                        if (node.Type.Contains("Entry", StringComparison.OrdinalIgnoreCase) || node.Type.Contains("TextBox", StringComparison.OrdinalIgnoreCase))
                        {
                            double lineH = Math.Min(effH, (node.FontSize ?? 14.0) * 1.3);
                            effY += (effH - lineH) / 2.0;
                            effH = lineH;
                        }
                        textBoxes.Add((nodePath, node.Type, node.Text!, effX, effY, effW, effH));
                    }
                }
            }

            foreach (var child in node.Children)
                Walk(child, nodePath, effectiveOpacity, visible, effTx, effTy);
        }

        Walk(root, "", 1.0, true, 0, 0);

        // Check 4: Pairwise text overlap detection (catches floating-label / text collisions!)
        for (int i = 0; i < textBoxes.Count; i++)
        {
            for (int j = i + 1; j < textBoxes.Count; j++)
            {
                var a = textBoxes[i];
                var b = textBoxes[j];
                // Skip parent-child relationships (e.g. Button containing a TextBlock in WPF visual tree)
                if (a.Path.StartsWith(b.Path + "/") || b.Path.StartsWith(a.Path + "/"))
                    continue;

                double ix1 = Math.Max(a.X, b.X);
                double iy1 = Math.Max(a.Y, b.Y);
                double ix2 = Math.Min(a.X + a.W, b.X + b.W);
                double iy2 = Math.Min(a.Y + a.H, b.Y + b.H);
                if (ix2 > ix1 && iy2 > iy1)
                {
                    double interArea = (ix2 - ix1) * (iy2 - iy1);
                    double minArea = Math.Min(a.W * a.H, b.W * b.H);
                    double overlapRatio = minArea > 0 ? interArea / minArea : 0;
                    if (overlapRatio > 0.30)
                    {
                        findings.Add(new DiagnosticFinding(
                            "DS003", FaultAttribution.DesignSystemOrXamlBug, "Error",
                            $"{a.Path} <-> {b.Path}",
                            $"Text overlap ({overlapRatio * 100:F0}% of smaller box): \"{Truncate(a.Text, 24)}\" ({a.X:F0},{a.Y:F0} {a.W:F0}x{a.H:F0}) overlaps \"{Truncate(b.Text, 24)}\" ({b.X:F0},{b.Y:F0} {b.W:F0}x{b.H:F0}).",
                            "Verify floating label animation settle time or layout spacing."));
                    }
                }
            }
        }

        int errors = findings.Count(f => f.Severity == "Error");
        int warnings = findings.Count(f => f.Severity == "Warning");
        double coveragePct = leafNodes > 0 ? Math.Round(100.0 * supportedLeaves / leafNodes, 1) : 100.0;

        return new DiagnosticsReport(
            SceneName: sceneName,
            Framework: framework,
            Profile: profile,
            TotalNodes: totalNodes,
            LeafNodes: leafNodes,
            SupportedLeafNodes: supportedLeaves,
            EngineCoveragePercent: coveragePct,
            ErrorCount: errors,
            WarningCount: warnings,
            Passed: errors == 0,
            Findings: findings
        );
    }

    private static double ComputeNonUniformPixelRatio(
        SKBitmap bmp, double x, double y, double w, double h, double dpiScale, SKColor rootBg)
    {
        int x0 = Math.Clamp((int)Math.Floor(x * dpiScale), 0, bmp.Width - 1);
        int y0 = Math.Clamp((int)Math.Floor(y * dpiScale), 0, bmp.Height - 1);
        int x1 = Math.Clamp((int)Math.Ceiling((x + w) * dpiScale), x0 + 1, bmp.Width);
        int y1 = Math.Clamp((int)Math.Ceiling((y + h) * dpiScale), y0 + 1, bmp.Height);

        ReadOnlySpan<byte> pixels = bmp.GetPixelSpan();
        int rowBytes = bmp.RowBytes;
        int bpp = bmp.BytesPerPixel;
        bool isBgra = bmp.ColorType == SKColorType.Bgra8888;
        if (pixels.IsEmpty || bpp < 3)
            return 0;

        static (byte R, byte G, byte B) ReadRgb(ReadOnlySpan<byte> buf, int offset, bool bgra)
            => bgra ? (buf[offset + 2], buf[offset + 1], buf[offset]) : (buf[offset], buf[offset + 1], buf[offset + 2]);

        var (lr, lg, lb) = ReadRgb(pixels, y0 * rowBytes + x0 * bpp, isBgra);
        byte rr = rootBg.Red, rg = rootBg.Green, rb = rootBg.Blue;

        int step = Math.Max(1, Math.Min(x1 - x0, y1 - y0) / 24);
        int sampled = 0;
        int contrasting = 0;

        for (int py = y0; py < y1; py += step)
        {
            int rowStart = py * rowBytes;
            for (int px = x0; px < x1; px += step)
            {
                sampled++;
                var (r, g, b) = ReadRgb(pixels, rowStart + px * bpp, isBgra);
                int diffLocal = Math.Abs(r - lr) + Math.Abs(g - lg) + Math.Abs(b - lb);
                int diffRoot = Math.Abs(r - rr) + Math.Abs(g - rg) + Math.Abs(b - rb);
                if (diffLocal > 12 || diffRoot > 12)
                    contrasting++;
            }
        }

        return sampled > 0 ? (double)contrasting / sampled : 0;
    }

    private static bool IsDormantWpfTemplateStateLayer(string nodePath, LayoutNode node)
    {
        static bool MatchesStateName(string text) =>
            text.Contains("halo", StringComparison.OrdinalIgnoreCase)
            || text.Contains("ClickEllipse", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Ripple", StringComparison.OrdinalIgnoreCase)
            || text.Contains("ToggleRectangle", StringComparison.OrdinalIgnoreCase)
            || text.Contains("ToggleEllipse", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Focus", StringComparison.OrdinalIgnoreCase)
            || text.Contains("DisabledVisual", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Hover", StringComparison.OrdinalIgnoreCase)
            || text.Contains("MouseOver", StringComparison.OrdinalIgnoreCase)
            || text.Contains("OffContent", StringComparison.OrdinalIgnoreCase)
            || text.Contains("SwitchKnobOff", StringComparison.OrdinalIgnoreCase)
            || text.Contains("OuterBorder", StringComparison.OrdinalIgnoreCase)
            || text.Contains("EllipseClip", StringComparison.OrdinalIgnoreCase);

        return (node.Name is not null && MatchesStateName(node.Name)) || MatchesStateName(nodePath);
    }

    private static string Truncate(string s, int max)
        => s.Length <= max ? s : s[..max] + "…";
}
