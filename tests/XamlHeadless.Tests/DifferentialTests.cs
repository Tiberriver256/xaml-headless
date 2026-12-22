using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using SkiaSharp;
using XamlHeadless.Core;
using XamlHeadless.Maui;
using XamlHeadless.Verification;
using XamlHeadless.Wpf;
using Xunit;
using MauiBorder = Microsoft.Maui.Controls.Border;
using MauiColors = Microsoft.Maui.Graphics.Colors;
using MauiColor = Microsoft.Maui.Graphics.Color;
using MauiGrid = Microsoft.Maui.Controls.Grid;
using MauiGridLength = Microsoft.Maui.GridLength;
using MauiGridUnitType = Microsoft.Maui.GridUnitType;
using MauiThickness = Microsoft.Maui.Thickness;
using WpfBorder = System.Windows.Controls.Border;
using WpfColor = System.Windows.Media.Color;
using WpfGrid = System.Windows.Controls.Grid;
using WpfGridLength = System.Windows.GridLength;
using WpfGridUnitType = System.Windows.GridUnitType;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfThickness = System.Windows.Thickness;

namespace XamlHeadless.Tests;

/// <summary>
/// Differential testing oracles comparing:
///   1. WPF vs .NET MAUI equivalent layouts (geometry and RGB pixel oracle)
///   2. WPF warm reused window vs ephemeral window (bit-exact SHA-256)
///   3. MAUI pooled vs fresh, PNG vs CI hash mode, and sequential vs 4-core parallel (bit-exact SHA-256)
///   4. MAUI 6-cell OS x Theme matrix differentiation
///   5. Causal profiler critical-path attribution + zero-box compiled IL hygiene
/// </summary>
[Collection("HeadlessSerial")]
public sealed class DifferentialTests : IDisposable
{
    private readonly string _tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xaml_headless_diff_" + Guid.NewGuid().ToString("N")[..8]);

    public DifferentialTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void CrossEngine_WpfVsMaui_EquivalentGridScene_MatchesGeometryAndSampledColors()
    {
        var mauiOpts = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiWindows, 400, 240, 1.0, TargetTheme.Light) with { BackgroundHex = "#FFFFFF" };
        var wpfOpts = HeadlessRenderOptions.ForWpf(400, 240, 1.0, TargetTheme.Light) with { BackgroundHex = "#FFFFFF" };

        // Equivalent 2x2 grid: Col0=120px, Col1=*, Row0=80px, Row1=*
        using var maui = new HeadlessMauiEngine();
        maui.ConfigureEnvironment(mauiOpts);
        var mauiGrid = new MauiGrid
        {
            Padding = new MauiThickness(20),
            ColumnDefinitions = { new Microsoft.Maui.Controls.ColumnDefinition(new MauiGridLength(120)), new Microsoft.Maui.Controls.ColumnDefinition(new MauiGridLength(1, MauiGridUnitType.Star)) },
            RowDefinitions = { new Microsoft.Maui.Controls.RowDefinition(new MauiGridLength(80)), new Microsoft.Maui.Controls.RowDefinition(new MauiGridLength(1, MauiGridUnitType.Star)) }
        };
        var mA = new MauiBorder { StyleId = "CellA", BackgroundColor = MauiColor.FromArgb("#2563EB") };
        var mB = new MauiBorder { StyleId = "CellB", BackgroundColor = MauiColor.FromArgb("#10B981") };
        var mC = new MauiBorder { StyleId = "CellC", BackgroundColor = MauiColor.FromArgb("#F59E0B") };
        mauiGrid.Add(mA, 0, 0);
        mauiGrid.Add(mB, 1, 0);
        mauiGrid.Add(mC, 1, 1);

        var (mauiArt, mauiTree) = maui.RenderViewWithTree("Diff", "GridOracle", mauiGrid, mauiOpts, _tempDir);

        var (wpfArt, wpfTree) = StaThreadRunner.Run(() =>
        {
            using var wpf = new HeadlessWpfEngine();
            var wpfGrid = new WpfGrid { Margin = new WpfThickness(20) };
            wpfGrid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new WpfGridLength(120) });
            wpfGrid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new WpfGridLength(1, WpfGridUnitType.Star) });
            wpfGrid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new WpfGridLength(80) });
            wpfGrid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new WpfGridLength(1, WpfGridUnitType.Star) });

            var wA = new WpfBorder { Name = "CellA", Background = new WpfSolidColorBrush(WpfColor.FromRgb(0x25, 0x63, 0xEB)) };
            var wB = new WpfBorder { Name = "CellB", Background = new WpfSolidColorBrush(WpfColor.FromRgb(0x10, 0xB9, 0x81)) };
            var wC = new WpfBorder { Name = "CellC", Background = new WpfSolidColorBrush(WpfColor.FromRgb(0xF5, 0x9E, 0x0B)) };
            WpfGrid.SetColumn(wA, 0); WpfGrid.SetRow(wA, 0);
            WpfGrid.SetColumn(wB, 1); WpfGrid.SetRow(wB, 0);
            WpfGrid.SetColumn(wC, 1); WpfGrid.SetRow(wC, 1);
            wpfGrid.Children.Add(wA);
            wpfGrid.Children.Add(wB);
            wpfGrid.Children.Add(wC);

            return wpf.RenderElementWithTree("Diff", "GridOracle", wpfGrid, wpfOpts, _tempDir);
        });

        // 1. Differential geometry check across WPF and MAUI
        foreach (string cell in new[] { "CellA", "CellB", "CellC" })
        {
            var mn = FindByName(mauiTree, cell)!;
            var wn = FindByName(wpfTree, cell)!;
            Assert.NotNull(mn);
            Assert.NotNull(wn);
            Assert.InRange(Math.Abs(mn.X - wn.X), 0, 1.5);
            Assert.InRange(Math.Abs(mn.Y - wn.Y), 0, 1.5);
            Assert.InRange(Math.Abs(mn.Width - wn.Width), 0, 1.5);
            Assert.InRange(Math.Abs(mn.Height - wn.Height), 0, 1.5);
        }

        // 2. Differential pixel RGB check at centers of each cell + empty cell
        using var mauiBmp = SKBitmap.Decode(mauiArt.PngPath);
        using var wpfBmp = SKBitmap.Decode(wpfArt.PngPath);
        Assert.Equal(mauiBmp.Width, wpfBmp.Width);
        Assert.Equal(mauiBmp.Height, wpfBmp.Height);

        var probes = new (int X, int Y)[] { (80, 60), (260, 60), (260, 160), (80, 160) };
        foreach (var (px, py) in probes)
        {
            var mc = mauiBmp.GetPixel(px, py);
            var wc = wpfBmp.GetPixel(px, py);
            Assert.InRange(Math.Abs(mc.Red - wc.Red), 0, 3);
            Assert.InRange(Math.Abs(mc.Green - wc.Green), 0, 3);
            Assert.InRange(Math.Abs(mc.Blue - wc.Blue), 0, 3);
        }
    }

    [Fact]
    public void Wpf_WarmReusedWindow_MatchesEphemeralWindow_BitForBit()
    {
        var opts = HeadlessRenderOptions.ForWpf(420, 260, 1.5, TargetTheme.Light).InCiHashMode();

        var (warmHash, ephHash, warmNodes, ephNodes) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            static FrameworkElement BuildScene()
            {
                var panel = new System.Windows.Controls.StackPanel { Margin = new WpfThickness(20) };
                panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "Warm vs Ephemeral", FontSize = 18 });
                panel.Children.Add(new System.Windows.Controls.Button { Content = "Submit", Width = 140, Height = 36, Margin = new WpfThickness(0, 10, 0, 0) });
                return panel;
            }

            // Warm up once, then compare warm vs ephemeral
            _ = engine.RenderElementWithTree("Diff", "Warmup", BuildScene(), opts, _tempDir, reuseHostWindow: true);
            var (warm, _) = engine.RenderElementWithTree("Diff", "Warm", BuildScene(), opts, _tempDir, reuseHostWindow: true);
            var (ephemeral, _) = engine.RenderElementWithTree("Diff", "Ephemeral", BuildScene(), opts, _tempDir, reuseHostWindow: false);
            return (warm.PixelSha256, ephemeral.PixelSha256, warm.NodeCount, ephemeral.NodeCount);
        });

        Assert.Equal(warmHash, ephHash);
        Assert.Equal(warmNodes, ephNodes);
    }

    [Fact]
    public void Maui_PooledVsFresh_HashVsPng_AndParallelVsSequential_AreBitExactIdentical()
    {
        var pngOpts = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 480, 320, 1.5, TargetTheme.Light);
        var hashOpts = pngOpts.InCiHashMode();

        static View BuildScene() => new MauiBorder
        {
            Margin = new MauiThickness(16),
            Padding = new MauiThickness(16),
            BackgroundColor = MauiColors.White,
            Stroke = new Microsoft.Maui.Controls.SolidColorBrush(MauiColor.FromArgb("#CBD5E1")),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new Microsoft.Maui.CornerRadius(12) },
            Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new Microsoft.Maui.Controls.Label { Text = "Differential Hash Oracle", FontSize = 16, FontAttributes = FontAttributes.Bold },
                    new Microsoft.Maui.Controls.Button { Text = "Run Gate" },
                    new Microsoft.Maui.Controls.Slider { Minimum = 0, Maximum = 100, Value = 42 }
                }
            }
        };

        using var pooled = new HeadlessMauiEngine();
        pooled.ConfigureEnvironment(pngOpts);

        var (pngArt, _) = pooled.RenderViewWithTree("Diff", "PngMode", BuildScene(), pngOpts, _tempDir);
        var (hashArt, _) = pooled.RenderViewWithTree("Diff", "HashMode", BuildScene(), hashOpts, _tempDir);

        using var fresh = new HeadlessMauiEngine();
        fresh.ConfigureEnvironment(hashOpts);
        var (freshArt, _) = fresh.RenderViewWithTree("Diff", "Fresh", BuildScene(), hashOpts, _tempDir);

        Assert.Equal(pngArt.PixelSha256, hashArt.PixelSha256);
        Assert.Equal(pngArt.PixelSha256, freshArt.PixelSha256);
        Assert.True(File.Exists(pngArt.PngPath));
        Assert.True(string.IsNullOrEmpty(hashArt.PngPath));

        // 4-core parallel workers must produce the exact same pixel digest as sequential
        var parallelHashes = new string[8];
        Parallel.For(0, parallelHashes.Length, i =>
        {
            using var worker = new HeadlessMauiEngine();
            parallelHashes[i] = worker.RenderView("Diff", $"Par_{i}", BuildScene(), hashOpts, _tempDir).PixelSha256!;
        });

        Assert.All(parallelHashes, h => Assert.Equal(pngArt.PixelSha256, h));
    }

    [Fact]
    public void Maui_RenderMatrix_ProducesSixDistinctProfileThemeCells()
    {
        using var engine = new HeadlessMauiEngine();
        var baseOpts = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiWindows, 440, 260, 1.5).InCiHashMode();

        var results = engine.RenderMatrix(
            designSystem: "Diff",
            sceneName: "Matrix",
            viewFactory: () => new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 12,
                Children =
                {
                    new Microsoft.Maui.Controls.Button { StyleId = "PrimaryBtn", Text = "Deploy" },
                    new Microsoft.Maui.Controls.Switch { IsToggled = true },
                    new Microsoft.Maui.Controls.Entry { Text = "token.accent" }
                }
            },
            baseOptions: baseOpts,
            outputDirectory: _tempDir);

        Assert.Equal(6, results.Count);
        Assert.Equal(6, results.Select(r => r.Artifact.PixelSha256).Distinct().Count());

        var winBtn = FindByName(results.First(r => r.Artifact.Profile.Contains("Windows") && r.Artifact.Theme == "Light").LayoutTree, "PrimaryBtn")!;
        var andBtn = FindByName(results.First(r => r.Artifact.Profile.Contains("Android") && r.Artifact.Theme == "Light").LayoutTree, "PrimaryBtn")!;
        var iosBtn = FindByName(results.First(r => r.Artifact.Profile.Contains("iOS") && r.Artifact.Theme == "Light").LayoutTree, "PrimaryBtn")!;
        Assert.True(andBtn.Height > iosBtn.Height && iosBtn.Height > winBtn.Height,
            $"Expected Android ({andBtn.Height}) > iOS ({iosBtn.Height}) > Windows ({winBtn.Height}) button heights.");
    }

    [Fact]
    public void CausalProfiler_And_IlHygieneAudit_ReportZeroHotPathBoxingAndValidShares()
    {
        // 1. Compiled IL hot-path audit: 0 box opcodes across hot methods
        var hotNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "PaintView", "DrawTextInRect", "DrawFormattedSpans", "ResolveUncached",
            "RenderViewWithTree", "GetDesiredSize", "ComputeNonUniformPixelRatio",
            "RenderElementWithTree", "RenderWindowWithTree", "ExtractLayoutTree"
        };

        var audits = new List<IlMethodAudit>();
        audits.AddRange(CausalProfiler.AuditAssemblyIl(typeof(HeadlessMauiEngine).Assembly, hotNames));
        audits.AddRange(CausalProfiler.AuditAssemblyIl(typeof(HeadlessWpfEngine).Assembly, hotNames));
        audits.AddRange(CausalProfiler.AuditAssemblyIl(typeof(VisualDiagnosticsAnalyzer).Assembly, hotNames));

        Assert.True(audits.Count >= 9);
        Assert.All(audits, a => Assert.Equal(0, a.BoxCount));

        // 2. Causal profiler virtual-speedup trial on MAUI pipeline
        using var engine = new HeadlessMauiEngine();
        var opts = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiWindows, 600, 400, 1.5).InCiHashMode();
        engine.ConfigureEnvironment(opts);

        var profile = CausalProfiler.ProfilePipeline(() =>
            engine.RenderView("Causal", "Bench", new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 8,
                Children = { new Microsoft.Maui.Controls.Label { Text = "Causal Profiler Probe" }, new Microsoft.Maui.Controls.Button { Text = "Run" } }
            }, opts, _tempDir).Timings!, warmupRuns: 1, measuredRuns: 4);

        Assert.Equal(6, profile.Count);
        Assert.InRange(profile.Sum(p => p.SharePercent), 70.0, 115.0);
        Assert.All(profile, p => Assert.True(p.PredictedMaxSpeedupAt50Pct >= 0));
    }

    private static LayoutNode? FindByName(LayoutNode root, string name)
    {
        if (root.Name == name) return root;
        foreach (var c in root.Children)
        {
            var found = FindByName(c, name);
            if (found is not null) return found;
        }
        return null;
    }
}
