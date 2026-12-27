using System.IO;
using System.Text.Json;
using SkiaSharp;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using Xunit;

namespace XamlHeadless.Tests;

public class CalibrationTests : IDisposable
{
    private readonly string _tempDir;

    public CalibrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "xaml_headless_cal_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void ComputeBoxIoU_ReturnsExpectedOverlapForIdenticalShiftedAndDisjointBoxes()
    {
        Assert.Equal(1.0, CalibrationEvaluator.ComputeBoxIoU(10, 20, 100, 50, 10, 20, 100, 50), precision: 6);

        // Half horizontal overlap: intersection = 50*50 = 2500, union = 5000 + 5000 - 2500 = 7500 -> 1/3
        Assert.Equal(1.0 / 3.0, CalibrationEvaluator.ComputeBoxIoU(10, 20, 100, 50, 60, 20, 100, 50), precision: 6);

        // Disjoint boxes -> 0.0
        Assert.Equal(0.0, CalibrationEvaluator.ComputeBoxIoU(10, 20, 100, 50, 300, 300, 40, 40), precision: 6);
    }

    [Fact]
    public void ComputeLayoutIoU_ScoresMatchedTreeNodesAndDetectsLayoutDrift()
    {
        var refTree = new LayoutNode
        {
            Type = "Grid",
            Name = "Root",
            X = 0,
            Y = 0,
            Width = 400,
            Height = 200,
            IsVisible = true,
            Background = "#FFFFFFFF",
            Children =
            [
                new LayoutNode
                {
                    Type = "Button",
                    Name = "PrimaryBtn",
                    X = 20,
                    Y = 20,
                    Width = 120,
                    Height = 40,
                    IsVisible = true,
                    Text = "Save",
                    Background = "#FF0066CC",
                    Foreground = "#FFFFFFFF",
                    FontSize = 14
                },
                new LayoutNode
                {
                    Type = "TextBlock",
                    Name = "TitleLabel",
                    X = 20,
                    Y = 80,
                    Width = 200,
                    Height = 24,
                    IsVisible = true,
                    Text = "Settings",
                    Foreground = "#FF111111",
                    FontSize = 16
                }
            ]
        };

        var exactMatches = CalibrationEvaluator.ComputeLayoutIoU(refTree, refTree, out double exactMean, out double exactMin);
        Assert.Equal(3, exactMatches.Count);
        Assert.Equal(1.0, exactMean, precision: 6);
        Assert.Equal(1.0, exactMin, precision: 6);

        // Shifted button by 60px horizontally -> IoU on button drops to 1/3
        var driftedTree = new LayoutNode
        {
            Type = "Grid",
            Name = "Root",
            X = 0,
            Y = 0,
            Width = 400,
            Height = 200,
            IsVisible = true,
            Background = "#FFFFFFFF",
            Children =
            [
                new LayoutNode
                {
                    Type = "Button",
                    Name = "PrimaryBtn",
                    X = 80,
                    Y = 20,
                    Width = 120,
                    Height = 40,
                    IsVisible = true,
                    Text = "Save",
                    Background = "#FF0066CC",
                    Foreground = "#FFFFFFFF",
                    FontSize = 14
                },
                refTree.Children[1]
            ]
        };

        var driftMatches = CalibrationEvaluator.ComputeLayoutIoU(refTree, driftedTree, out double driftMean, out double driftMin);
        Assert.Equal(3, driftMatches.Count);
        Assert.True(driftMin < 0.4, $"Expected shifted button IoU < 0.4, got {driftMin}");
        Assert.True(driftMean < 0.85, $"Expected drifted tree mean IoU < 0.85, got {driftMean}");
    }

    [Fact]
    public void CompareDirectories_ProducesJsonHtmlAndMarkdownCalibrationReport()
    {
        string refDir = Path.Combine(_tempDir, "ref");
        string candDir = Path.Combine(_tempDir, "cand");
        string outDir = Path.Combine(_tempDir, "report");
        Directory.CreateDirectory(refDir);
        Directory.CreateDirectory(candDir);

        string refPng = Path.Combine(refDir, "scene_a.png");
        string candPng = Path.Combine(candDir, "scene_a.png");
        WriteSolidRectPng(refPng, 200, 120, SKColors.White, new SKRectI(20, 20, 140, 80), SKColors.RoyalBlue);
        WriteSolidRectPng(candPng, 200, 120, SKColors.White, new SKRectI(20, 20, 140, 80), SKColors.RoyalBlue);

        var tree = new LayoutNode
        {
            Type = "Grid",
            Name = "Root",
            X = 0,
            Y = 0,
            Width = 200,
            Height = 120,
            IsVisible = true,
            Background = "#FFFFFFFF",
            Children =
            [
                new LayoutNode
                {
                    Type = "Border",
                    Name = "Card",
                    X = 20,
                    Y = 20,
                    Width = 120,
                    Height = 60,
                    IsVisible = true,
                    Background = "#FF4169E1"
                }
            ]
        };

        File.WriteAllText(Path.Combine(refDir, "scene_a.layout.json"), JsonSerializer.Serialize(tree));
        File.WriteAllText(Path.Combine(candDir, "scene_a.layout.json"), JsonSerializer.Serialize(tree));

        var refManifest = new CalibrationManifest(
            PlatformOs: "Windows-Native-Reference",
            FrameworkRuntime: ".NET 10.0",
            GeneratedUtc: DateTime.UtcNow,
            Scenes: [new CalibrationSceneManifestEntry("scene_a", "WPF", "WpfWindows", "Light", 200, 120, 1.0, "scene_a.png", "scene_a.layout.json", "aaa")]);
        var candManifest = refManifest with { PlatformOs = "Linux-Headless" };

        File.WriteAllText(Path.Combine(refDir, "calibration_manifest.json"), JsonSerializer.Serialize(refManifest));
        File.WriteAllText(Path.Combine(candDir, "calibration_manifest.json"), JsonSerializer.Serialize(candManifest));

        var report = CalibrationEvaluator.CompareDirectories(refDir, candDir, outDir, minSsim: 0.90, minIoU: 0.90);

        Assert.True(report.Passed);
        Assert.Equal(1, report.TotalCount);
        Assert.Equal(1, report.PassedCount);
        Assert.True(report.MeanSsim >= 0.999);
        Assert.Equal(1.0, report.MeanLayoutIoU, precision: 6);
        Assert.True(File.Exists(Path.Combine(outDir, "calibration_report.json")));
        Assert.True(File.Exists(Path.Combine(outDir, "calibration_report.html")));
        Assert.True(File.Exists(Path.Combine(outDir, "calibration_summary.md")));

        string md = File.ReadAllText(Path.Combine(outDir, "calibration_summary.md"));
        Assert.Contains("scene_a", md);
        Assert.Contains("PASS", md);
    }

    [Fact]
    public void CalibrationSceneDefinitions_ProvidesValidWpfAndMauiScenes()
    {
        Assert.True(CalibrationSceneDefinitions.WpfScenes.Count >= 5);
        Assert.True(CalibrationSceneDefinitions.MauiScenes.Count >= 3);
        foreach (var scene in CalibrationSceneDefinitions.WpfScenes)
        {
            Assert.False(string.IsNullOrWhiteSpace(scene.SceneId));
            Assert.False(string.IsNullOrWhiteSpace(scene.Xaml));
            Assert.True(scene.Width > 0 && scene.Height > 0);
        }
    }

    [Fact]
    public void CompareScene_RejectsSixVisiblyRedderUiScenesEvenWhenLayoutMatches()
    {
        var layout = new LayoutNode
        {
            Type = "Grid",
            Name = "Root",
            X = 0,
            Y = 0,
            Width = 200,
            Height = 120,
            IsVisible = true
        };

        // 6 representative Figma UI color regressions with visibly stronger red values:
        var scenarios = new (string Name, SKColor BaseBg, SKColor BaseCard, SKColor RedBg, SKColor RedCard)[]
        {
            ("figma_light_surface_red_cast",    new SKColor(220, 220, 220), new SKColor(200, 205, 215), new SKColor(240, 220, 220), new SKColor(225, 205, 215)),
            ("figma_white_bg_redder_card",      SKColors.White,             new SKColor(215, 220, 228), SKColors.White,             new SKColor(245, 220, 228)),
            ("figma_dark_slate_red_cast",       new SKColor(15, 23, 42),    new SKColor(30, 41, 59),    new SKColor(40, 23, 42),    new SKColor(60, 41, 59)),
            ("figma_blue_button_redder",        SKColors.White,             new SKColor(37, 99, 235),   SKColors.White,             new SKColor(92, 99, 235)),
            ("figma_white_bg_pink_tint",        new SKColor(248, 250, 252), new SKColor(226, 232, 240), new SKColor(255, 232, 234), new SKColor(248, 220, 228)),
            ("figma_iso_luminant_blue_to_red",  SKColors.White,             new SKColor(37, 99, 235),   SKColors.White,             new SKColor(200, 59, 43)),
        };

        foreach (var (name, baseBg, baseCard, redBg, redCard) in scenarios)
        {
            string refPng = Path.Combine(_tempDir, $"{name}_ref.png");
            string candPng = Path.Combine(_tempDir, $"{name}_cand.png");
            WriteSolidRectPng(refPng, 200, 120, baseBg, new SKRectI(24, 24, 176, 96), baseCard);
            WriteSolidRectPng(candPng, 200, 120, redBg, new SKRectI(24, 24, 176, 96), redCard);

            var score = CalibrationEvaluator.CompareScene(
                name, "WPF", "WpfWindows", refPng, candPng, layout, layout, minSsim: 0.80, minIoU: 0.85);

            Assert.False(score.Passed, $"Scene '{name}' with visibly stronger red should FAIL calibration (SSIM={score.Ssim}, MeanDE={score.MeanDeltaE}, MaxBlockChromaDE={score.MaxBlockChromaDeltaE})");
        }

        // Positive control: neutral grayscale stroke anti-aliasing difference on a small 8x8 glyph area should still pass
        string textRef = Path.Combine(_tempDir, "aa_ref.png");
        string textCand = Path.Combine(_tempDir, "aa_cand.png");
        WriteSolidRectPng(textRef, 200, 120, SKColors.White, new SKRectI(16, 16, 24, 24), new SKColor(170, 170, 170));
        WriteSolidRectPng(textCand, 200, 120, SKColors.White, new SKRectI(16, 16, 24, 24), new SKColor(150, 150, 150));

        var aaScore = CalibrationEvaluator.CompareScene(
            "neutral_aa_control", "WPF", "WpfWindows", textRef, textCand, layout, layout, minSsim: 0.80, minIoU: 0.85);
        Assert.True(aaScore.Passed, $"Neutral gray AA variance should PASS calibration: {aaScore.Summary}");
        Assert.True(aaScore.MaxBlockChromaDeltaE < 0.5, $"Neutral AA chroma deltaE should be ~0, got {aaScore.MaxBlockChromaDeltaE}");
    }

    private static void WriteSolidRectPng(string path, int w, int h, SKColor bg, SKRectI rect, SKColor fg)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(bg);
        using var paint = new SKPaint { Color = fg, Style = SKPaintStyle.Fill };
        canvas.DrawRect(rect, paint);
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.OpenWrite(path);
        data.SaveTo(fs);
    }
}
