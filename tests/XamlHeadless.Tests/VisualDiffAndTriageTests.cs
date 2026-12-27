using SkiaSharp;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using Xunit;

namespace XamlHeadless.Tests;

public sealed class VisualDiffAndTriageTests : IDisposable
{
    private readonly string _tempDir;

    public VisualDiffAndTriageTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "xaml-headless-vdiff-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private string SaveSolidImage(string name, int width, int height, SKColor bg, Action<SKCanvas>? draw = null)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(bg);
        draw?.Invoke(canvas);
        canvas.Flush();
        string path = Path.Combine(_tempDir, name);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(path);
        data.SaveTo(fs);
        return path;
    }

    [Fact]
    public void VisualDiffEngine_IdenticalImages_ReturnsPerfectSsimAndZeroDiff()
    {
        string p1 = SaveSolidImage("a.png", 64, 48, SKColors.White, c =>
        {
            using var paint = new SKPaint { Color = new SKColor(0x00, 0x78, 0xD4) };
            c.DrawRect(8, 8, 48, 32, paint);
        });
        string p2 = SaveSolidImage("b.png", 64, 48, SKColors.White, c =>
        {
            using var paint = new SKPaint { Color = new SKColor(0x00, 0x78, 0xD4) };
            c.DrawRect(8, 8, 48, 32, paint);
        });

        var result = VisualDiffEngine.Compare(p1, p2);

        Assert.True(result.DimensionsMatch);
        Assert.True(result.Passed);
        Assert.Equal(0, result.DiffPixels);
        Assert.Equal(0.0, result.DiffPixelRatio);
        Assert.Equal(0, result.MaxChannelDelta);
        Assert.Equal(1.0, result.Ssim, precision: 6);
        Assert.Null(result.ChangedBounds);
    }

    [Fact]
    public void VisualDiffEngine_SmallChannelJitter_PassesWithinTolerance_FailsWhenStrict()
    {
        string p1 = SaveSolidImage("base.png", 64, 48, new SKColor(240, 240, 240));
        string p2 = SaveSolidImage("jitter.png", 64, 48, new SKColor(240, 240, 240), c =>
        {
            using var paint = new SKPaint { Color = new SKColor(242, 240, 240) }; // delta = 2 on R channel
            c.DrawRect(10, 10, 4, 4, paint);
        });

        var strict = VisualDiffEngine.Compare(p1, p2, new VisualDiffOptions(ChannelTolerance: 0, MaxDiffPixelRatio: 0.0, MinSsim: 1.0));
        var tolerant = VisualDiffEngine.Compare(p1, p2, new VisualDiffOptions(ChannelTolerance: 2, MaxDiffPixelRatio: 0.01, MinSsim: 0.99));

        Assert.False(strict.Passed);
        Assert.Equal(16, strict.DiffPixels);
        Assert.Equal(2, strict.MaxChannelDelta);
        Assert.True(tolerant.Passed);
        Assert.Equal(0, tolerant.DiffPixels);
    }

    [Fact]
    public void VisualDiffEngine_ChangedRegion_ReportsExactBoundsAndWritesSideBySidePng()
    {
        string p1 = SaveSolidImage("exp.png", 80, 60, SKColors.White);
        string p2 = SaveSolidImage("act.png", 80, 60, SKColors.White, c =>
        {
            using var paint = new SKPaint { Color = SKColors.Crimson };
            c.DrawRect(20, 15, 10, 12, paint); // pixels x=[20..29], y=[15..26]
        });
        string diffPng = Path.Combine(_tempDir, "triage_diff.png");

        var result = VisualDiffEngine.Compare(p1, p2, new VisualDiffOptions(ChannelTolerance: 0, MaxDiffPixelRatio: 0.0, MinSsim: 0.99), diffPng);

        Assert.False(result.Passed);
        Assert.Equal(120, result.DiffPixels);
        Assert.NotNull(result.ChangedBounds);
        Assert.Equal(new VisualDiffBounds(20, 15, 29, 26), result.ChangedBounds);
        Assert.True(result.Ssim < 1.0);
        Assert.Equal(diffPng, result.SideBySidePngPath);
        Assert.True(File.Exists(diffPng));

        using var sideBySide = SKBitmap.Decode(diffPng);
        Assert.NotNull(sideBySide);
        // 3 panels (Expected | Actual | Diff Heatmap) with 1px separators
        Assert.Equal(80 * 3 + 2, sideBySide!.Width);
        Assert.Equal(60, sideBySide.Height);
    }

    [Fact]
    public void VisualDiffEngine_MismatchedDimensions_ReturnsFailedResult()
    {
        string p1 = SaveSolidImage("small.png", 40, 40, SKColors.White);
        string p2 = SaveSolidImage("large.png", 80, 40, SKColors.White);

        var result = VisualDiffEngine.Compare(p1, p2);

        Assert.False(result.DimensionsMatch);
        Assert.False(result.Passed);
        Assert.Equal(0.0, result.Ssim);
    }

    [Fact]
    public void VisualTriageReportGenerator_WritesSelfContainedHtmlWithEmbeddedPngs()
    {
        string exp = SaveSolidImage("card_exp.png", 64, 40, SKColors.White);
        string act = SaveSolidImage("card_act.png", 64, 40, SKColors.White, c =>
        {
            using var paint = new SKPaint { Color = SKColors.DodgerBlue };
            c.DrawRect(4, 4, 20, 20, paint);
        });
        string diffPath = Path.Combine(_tempDir, "card_diff.png");
        var diff = VisualDiffEngine.Compare(exp, act, new VisualDiffOptions(ChannelTolerance: 0), diffPath);

        string htmlPath = Path.Combine(_tempDir, "triage.html");
        VisualTriageReportGenerator.WriteHtmlReport(
            htmlPath,
            "Design System Visual Triage",
            [
                new TriageReportEntry("DS/Button/WpfWindows/Light", "WPF", "Passed", "aaaa1111bbbb2222", "aaaa1111bbbb2222", exp, exp, null, "Exact SHA-256 match"),
                new TriageReportEntry("DS/Card/MauiAndroid/Light", "MAUI", "Changed", "1111222233334444", "5555666677778888", exp, act, diff, "Primary token updated")
            ]);

        Assert.True(File.Exists(htmlPath));
        string html = File.ReadAllText(htmlPath);
        Assert.Contains("Design System Visual Triage", html);
        Assert.Contains("DS/Card/MauiAndroid/Light", html);
        Assert.Contains("data:image/png;base64,", html);
        Assert.Contains("SSIM", html);
        Assert.Contains("filterEntries", html);
    }

    [Fact]
    public void VisualDiffEngine_StrongerRedTintAndIsoLuminantHueSwap_DropColorSsimAndSpikeDeltaE()
    {
        // Global +20 red tint on neutral light surface: luminance SSIM was ~0.9998 (blind to color!).
        string neutral = SaveSolidImage("neutral.png", 96, 64, new SKColor(220, 220, 220));
        string redTint = SaveSolidImage("red_tint.png", 96, 64, new SKColor(240, 220, 220));

        var tintDiff = VisualDiffEngine.Compare(neutral, redTint, new VisualDiffOptions(ChannelTolerance: 6, MaxDiffPixelRatio: 1.0, MinSsim: 0.80));
        Assert.False(tintDiff.Passed);
        Assert.True(tintDiff.Ssim < 0.80, $"Expected Color-aware SSIM < 0.80 for +20R tint, got {tintDiff.Ssim}");
        Assert.True(tintDiff.MeanDeltaE > 5.0, $"Expected MeanDeltaE > 5.0 for +20R tint, got {tintDiff.MeanDeltaE}");
        Assert.True(tintDiff.MaxBlockChromaDeltaE > 5.0, $"Expected MaxBlockChromaDeltaE > 5.0, got {tintDiff.MaxBlockChromaDeltaE}");

        // Equal-luminance hue swap (#2563EB blue -> #C83B2B red): luminance SSIM was ~0.9964!
        string blue = SaveSolidImage("blue.png", 96, 64, new SKColor(37, 99, 235));
        string red = SaveSolidImage("red.png", 96, 64, new SKColor(200, 59, 43));

        var swapDiff = VisualDiffEngine.Compare(blue, red, new VisualDiffOptions(ChannelTolerance: 6, MaxDiffPixelRatio: 1.0, MinSsim: 0.80));
        Assert.False(swapDiff.Passed);
        Assert.True(swapDiff.Ssim < 0.25, $"Expected Color-aware SSIM < 0.25 for iso-luminant blue->red swap, got {swapDiff.Ssim}");
        Assert.True(swapDiff.MeanDeltaE > 30.0, $"Expected MeanDeltaE > 30.0, got {swapDiff.MeanDeltaE}");
    }
}

