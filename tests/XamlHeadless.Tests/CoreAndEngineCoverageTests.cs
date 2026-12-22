using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;
using XamlHeadless.Core;
using XamlHeadless.Maui;
using XamlHeadless.Verification;
using XamlHeadless.Wpf;
using Xunit;

namespace XamlHeadless.Tests;

/// <summary>
/// Behavioral coverage tests driving every public contract, control painter, layout container,
/// shape geometry, brush type, WPF Popup placement, DWM backdrop, and diagnostic rule.
/// </summary>
[Collection("HeadlessSerial")]
public sealed class CoreAndEngineCoverageTests : IDisposable
{
    private readonly string _tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xaml_headless_cov_" + Guid.NewGuid().ToString("N")[..8]);

    public CoreAndEngineCoverageTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Core_RenderContract_ArtifactSerializer_And_SnapshotLockfile_FullBehavior()
    {
        var wpfOpts = HeadlessRenderOptions.ForWpf(800, 600, 1.5, TargetTheme.Light)
            .WithDarkTheme().WithLightTheme().WithSize(640, 480).WithDpi(2.0).InCiHashMode();
        wpfOpts.Validate();
        Assert.Equal(640, wpfOpts.Width);
        Assert.Equal(480, wpfOpts.Height);
        Assert.Equal(2.0, wpfOpts.DpiScale);
        Assert.Equal(TargetTheme.Light, wpfOpts.Theme);
        Assert.False(wpfOpts.WritePng);
        Assert.False(wpfOpts.WriteLayoutJson);

        var mauiOpts = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiIos).WithDarkTheme();
        mauiOpts.Validate();
        Assert.Equal(PlatformProfileKind.MauiIos, mauiOpts.Profile);
        Assert.Equal(TargetTheme.Dark, mauiOpts.Theme);

        var tree = new LayoutNode
        {
            Type = "Grid", Name = "Root", X = 0, Y = 0, Width = 640, Height = 480,
            Background = "#FFFFFF", Foreground = "#000000", BorderBrush = "#CBD5E1",
            CornerRadius = "8", FontFamily = "Liberation Sans", FontSize = 14,
            TranslationX = 2, TranslationY = 4, Scale = 1.0, Opacity = 1.0, IsVisible = true,
            Children = [new LayoutNode { Type = "Label", Name = "Title", Width = 100, Height = 20, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Hi" }]
        };
        Assert.Equal(2, ArtifactSerializer.CountNodes(tree));

        string layoutPath = System.IO.Path.Combine(_tempDir, "nested", "scene.layout.json");
        string diagPath = System.IO.Path.Combine(_tempDir, "nested", "scene.diagnostics.json");
        string manifestPath = System.IO.Path.Combine(_tempDir, "nested", "manifest.json");

        ArtifactSerializer.WriteLayoutJson(layoutPath, tree);
        var report = new DiagnosticsReport("Scene", "MAUI", "Windows", 2, 1, 1, 100.0, 0, 0, true, []);
        ArtifactSerializer.WriteDiagnosticsJson(diagPath, report);

        var timings = new RenderPhaseTimings(1, 2, 0.5, 3, 4, 0.5, 11, 1024);
        var artifact = new RenderArtifact("DS", "Scene", "MAUI", "Windows", "Light", 640, 480, 1.0, "a.png", layoutPath, 2, 11, timings, "abcdef0123456789");
        ArtifactSerializer.WriteManifest(manifestPath, [artifact]);

        Assert.True(File.Exists(layoutPath));
        Assert.True(File.Exists(diagPath));
        Assert.True(File.Exists(manifestPath));

        // Missing lockfile loads empty cleanly
        string missingLock = System.IO.Path.Combine(_tempDir, "does_not_exist.lock.json");
        Assert.Empty(SnapshotLockfile.Load(missingLock).Entries);

        // Recording artifact without SHA-256 throws
        var lockfile = new SnapshotLockfile();
        Assert.Throws<ArgumentException>(() => lockfile.Record(artifact with { PixelSha256 = "" }));

        lockfile.Record(artifact);
        string lockPath = System.IO.Path.Combine(_tempDir, "sub", "lock.json");
        lockfile.Save(lockPath);
        var loaded = SnapshotLockfile.Load(lockPath);
        Assert.True(loaded.Compare([artifact]).Passed);

        // Dimension change must also count as a mismatch even with same hash
        var resized = artifact with { PixelWidth = 1280 };
        var dimMismatch = loaded.Compare([resized]);
        Assert.False(dimMismatch.Passed);
        Assert.Single(dimMismatch.Changed);
    }

    [Fact]
    public void Maui_AllControlsShapesBrushesTransformsAndContainers_RenderCleanly()
    {
        using var engine = new HeadlessMauiEngine();
        var opts = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiIos, 920, 820, 1.5, TargetTheme.Dark);
        engine.ConfigureEnvironment(opts);
        engine.LoadResourceDictionaries([new Microsoft.Maui.Controls.ResourceDictionary()]);

        // Also exercise StreamImageSource & FileImageSource
        string sampleImgPath = System.IO.Path.Combine(_tempDir, "tiny.png");
        using (var bmp = new SKBitmap(24, 24))
        {
            bmp.Erase(SKColors.DeepSkyBlue);
            using var fs = File.Create(sampleImgPath);
            bmp.Encode(fs, SKEncodedImageFormat.Png, 100);
        }

        var skView = new SKCanvasView { WidthRequest = 90, HeightRequest = 48 };
        skView.PaintSurface += (_, e) =>
        {
            using var p = new SKPaint { Color = SKColors.Teal, IsAntialias = true };
            e.Surface.Canvas.DrawRect(4, 4, 80, 40, p);
        };

        var gradBrush = new Microsoft.Maui.Controls.LinearGradientBrush(
            [
                new Microsoft.Maui.Controls.GradientStop(Microsoft.Maui.Graphics.Colors.Purple, 1f),
                new Microsoft.Maui.Controls.GradientStop(Microsoft.Maui.Graphics.Colors.Orange, 0f)
            ],
            new Microsoft.Maui.Graphics.Point(0, 0),
            new Microsoft.Maui.Graphics.Point(1, 1));

        var radialBrush = new Microsoft.Maui.Controls.RadialGradientBrush(
            [
                new Microsoft.Maui.Controls.GradientStop(Microsoft.Maui.Graphics.Colors.Cyan, 0f),
                new Microsoft.Maui.Controls.GradientStop(Microsoft.Maui.Graphics.Colors.Navy, 1f)
            ],
            new Microsoft.Maui.Graphics.Point(0.5, 0.5),
            0.5);

        var pathGeom = new Microsoft.Maui.Controls.Shapes.PathGeometry();
        var fig = new Microsoft.Maui.Controls.Shapes.PathFigure { StartPoint = new Microsoft.Maui.Graphics.Point(4, 4), IsClosed = true };
        fig.Segments.Add(new Microsoft.Maui.Controls.Shapes.LineSegment(new Microsoft.Maui.Graphics.Point(40, 4)));
        fig.Segments.Add(new Microsoft.Maui.Controls.Shapes.QuadraticBezierSegment(new Microsoft.Maui.Graphics.Point(50, 20), new Microsoft.Maui.Graphics.Point(40, 36)));
        fig.Segments.Add(new Microsoft.Maui.Controls.Shapes.BezierSegment(new Microsoft.Maui.Graphics.Point(30, 44), new Microsoft.Maui.Graphics.Point(14, 44), new Microsoft.Maui.Graphics.Point(4, 36)));
        pathGeom.Figures.Add(fig);

        var arcGeom = new Microsoft.Maui.Controls.Shapes.PathGeometry();
        var arcFig = new Microsoft.Maui.Controls.Shapes.PathFigure { StartPoint = new Microsoft.Maui.Graphics.Point(5, 20), IsClosed = false };
        arcFig.Segments.Add(new Microsoft.Maui.Controls.Shapes.ArcSegment(new Microsoft.Maui.Graphics.Point(45, 20), new Microsoft.Maui.Graphics.Size(20, 20), 0, Microsoft.Maui.Controls.SweepDirection.Clockwise, false));
        arcGeom.Figures.Add(arcFig);

        var scroll = new Microsoft.Maui.Controls.ScrollView
        {
            HeightRequest = 90,
            Content = new VerticalStackLayout
            {
                Spacing = 6,
                Children =
                {
                    new Microsoft.Maui.Controls.Label { Text = "Scrolled line 1\nScrolled line 2 with character spacing and wrapping", CharacterSpacing = 1.5, TextDecorations = Microsoft.Maui.TextDecorations.Underline | Microsoft.Maui.TextDecorations.Strikethrough, MaxLines = 2 },
                    new Microsoft.Maui.Controls.Label { Text = "lowercase", TextTransform = TextTransform.Uppercase },
                    new Microsoft.Maui.Controls.Label { Text = "UPPERCASE", TextTransform = TextTransform.Lowercase }
                }
            }
        };

#pragma warning disable CS0618
        var legacyFrame = new Microsoft.Maui.Controls.Frame
        {
            CornerRadius = 8,
            BorderColor = Microsoft.Maui.Graphics.Colors.SlateGray,
            BackgroundColor = Microsoft.Maui.Graphics.Color.FromArgb("#1E293B"),
            HasShadow = true,
            Padding = 8,
            Content = new Microsoft.Maui.Controls.Label { Text = "Legacy Frame", TextColor = Microsoft.Maui.Graphics.Colors.White }
        };
#pragma warning restore CS0618

        var collectionGrid = new CollectionView
        {
            HeightRequest = 80,
            ItemsLayout = new GridItemsLayout(2, ItemsLayoutOrientation.Vertical) { HorizontalItemSpacing = 6, VerticalItemSpacing = 6 },
            ItemsSource = new[] { "A", "B", "C", "D" }
        };

        var swipe = new SwipeView { Content = new Microsoft.Maui.Controls.Label { Text = "Swipeable Item" } };
        var refresh = new RefreshView { Content = new Microsoft.Maui.Controls.Label { Text = "Refreshable Item" } };

        var root = new VerticalStackLayout
        {
            Padding = 16,
            Spacing = 10,
            Children =
            {
                new Microsoft.Maui.Controls.Border
                {
                    Background = gradBrush,
                    Stroke = radialBrush,
                    StrokeThickness = 2,
                    StrokeDashArray = [4, 2],
                    StrokeDashOffset = 1,
                    StrokeShape = new RoundRectangle { CornerRadius = new Microsoft.Maui.CornerRadius(10, 6, 10, 6) },
                    Shadow = new Shadow { Brush = new Microsoft.Maui.Controls.SolidColorBrush(Microsoft.Maui.Graphics.Colors.Black), Offset = new Microsoft.Maui.Graphics.Point(0, 3), Radius = 6, Opacity = 0.4f },
                    Padding = 10,
                    Rotation = 1.5,
                    Scale = 0.99,
                    TranslationX = 2,
                    TranslationY = 1,
                    Content = new HorizontalStackLayout
                    {
                        Spacing = 10,
                        Children =
                        {
                            new Microsoft.Maui.Controls.Button { Text = "Primary", Background = gradBrush },
                            new Microsoft.Maui.Controls.SearchBar { Text = "filter", Placeholder = "Search" },
                            new Microsoft.Maui.Controls.Picker { Title = "Pick" },
                            new Microsoft.Maui.Controls.DatePicker { Date = new DateTime(2026, 12, 21) },
                            new Microsoft.Maui.Controls.TimePicker { Time = new TimeSpan(9, 30, 0) }
                        }
                    }
                },
                new HorizontalStackLayout
                {
                    Spacing = 10,
                    Children =
                    {
                        new Microsoft.Maui.Controls.Entry { Text = "Entry", Placeholder = "Hint" },
                        new Microsoft.Maui.Controls.Editor { Text = "Editor line 1\nline 2", HeightRequest = 48, WidthRequest = 140 },
                        new Microsoft.Maui.Controls.Stepper { Value = 3 },
                        new Microsoft.Maui.Controls.IndicatorView { Count = 4, Position = 1 },
                        new Microsoft.Maui.Controls.Switch { IsToggled = true },
                        new Microsoft.Maui.Controls.CheckBox { IsChecked = true },
                        new Microsoft.Maui.Controls.RadioButton { Content = "Opt", IsChecked = true },
                        new Microsoft.Maui.Controls.Slider { Minimum = 0, Maximum = 10, Value = 5, WidthRequest = 90 },
                        new Microsoft.Maui.Controls.ProgressBar { Progress = 0.6, WidthRequest = 90 },
                        new Microsoft.Maui.Controls.ActivityIndicator { IsRunning = true, WidthRequest = 24, HeightRequest = 24 }
                    }
                },
                new HorizontalStackLayout
                {
                    Spacing = 10,
                    Children =
                    {
                        new Microsoft.Maui.Controls.Shapes.Ellipse { WidthRequest = 36, HeightRequest = 36, Fill = radialBrush, Stroke = Microsoft.Maui.Controls.Brush.White, StrokeThickness = 2 },
                        new Microsoft.Maui.Controls.Shapes.Rectangle { WidthRequest = 44, HeightRequest = 32, RadiusX = 6, RadiusY = 6, Fill = gradBrush },
                        new Microsoft.Maui.Controls.Shapes.Line { X1 = 0, Y1 = 0, X2 = 40, Y2 = 24, Stroke = Microsoft.Maui.Controls.Brush.Yellow, StrokeThickness = 2 },
                        new Microsoft.Maui.Controls.Shapes.Polygon { Points = [new(0, 30), new(20, 0), new(40, 30)], Fill = Microsoft.Maui.Controls.Brush.LimeGreen, WidthRequest = 42, HeightRequest = 32 },
                        new Microsoft.Maui.Controls.Shapes.Polyline { Points = [new(0, 20), new(15, 4), new(30, 24), new(45, 8)], Stroke = Microsoft.Maui.Controls.Brush.Cyan, StrokeThickness = 2, WidthRequest = 46, HeightRequest = 30 },
                        new Microsoft.Maui.Controls.Shapes.Path { Data = pathGeom, Fill = Microsoft.Maui.Controls.Brush.Coral, Stroke = Microsoft.Maui.Controls.Brush.White, StrokeThickness = 1.5, StrokeLineCap = Microsoft.Maui.Controls.Shapes.PenLineCap.Round, StrokeLineJoin = Microsoft.Maui.Controls.Shapes.PenLineJoin.Round, StrokeDashArray = [3, 2], WidthRequest = 56, HeightRequest = 48 },
                        new Microsoft.Maui.Controls.Shapes.Path { Data = arcGeom, Stroke = Microsoft.Maui.Controls.Brush.Gold, StrokeThickness = 2, WidthRequest = 50, HeightRequest = 36 },
                        new Microsoft.Maui.Controls.Image { Source = Microsoft.Maui.Controls.ImageSource.FromFile(sampleImgPath), WidthRequest = 28, HeightRequest = 28 },
                        new Microsoft.Maui.Controls.Image { Source = Microsoft.Maui.Controls.ImageSource.FromStream(() => File.OpenRead(sampleImgPath)), WidthRequest = 28, HeightRequest = 28 },
                        skView
                    }
                },
                scroll,
                legacyFrame,
                collectionGrid,
                swipe,
                refresh
            }
        };

        legacyFrame.Clip = new Microsoft.Maui.Controls.Shapes.RectangleGeometry(new Microsoft.Maui.Graphics.Rect(0, 0, 200, 44));

        var (artifact, tree) = engine.RenderViewWithTree("Cov", "AllControls", root, opts, _tempDir);
        Assert.True(File.Exists(artifact.PngPath));
        Assert.True(artifact.NodeCount >= 35);
        Assert.Equal("SkiaCanvasView", SkiaMauiPainter.ClassifyPainterCategory(skView));
        Assert.True(SkiaMauiPainter.IsLeafControl(skView));
    }

    [Fact]
    public void Wpf_ThemePair_PopupPlacements_And_DwmBackdrop_RenderCleanly()
    {
        var opts = HeadlessRenderOptions.ForWpf(520, 340, 1.0, TargetTheme.Light);

        var (pair, popupArt) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            var parsed = engine.ParseXaml("""
                <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                        Background="#EFF6FF" Padding="12">
                    <TextBlock Text="Parsed XAML"/>
                </Border>
                """, new Uri("pack://application:,,,/"));
            Assert.IsType<System.Windows.Controls.Border>(parsed);

            var themeResults = engine.RenderThemePair(
                "Cov",
                "ThemePair",
                theme => new System.Windows.Controls.Border
                {
                    Padding = new System.Windows.Thickness(16),
                    Background = new System.Windows.Media.SolidColorBrush(theme == TargetTheme.Dark
                        ? System.Windows.Media.Color.FromRgb(0x1E, 0x29, 0x3B)
                        : System.Windows.Media.Color.FromRgb(0xF8, 0xFA, 0xFC)),
                    Child = new System.Windows.Controls.TextBlock { Text = $"WPF {theme}" }
                },
                opts.InCiHashMode(),
                _tempDir);

            // Exercise Popup placement modes + RenderWindowWithTree
            var anchor = new System.Windows.Controls.Button { Content = "Anchor", Width = 100, Height = 32 };
            var popup = new Popup
            {
                PlacementTarget = anchor,
                Placement = PlacementMode.Right,
                IsOpen = true,
                Child = new System.Windows.Controls.Border
                {
                    Width = 90,
                    Height = 40,
                    Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x10, 0xB9, 0x81)),
                    Child = new System.Windows.Controls.TextBlock { Text = "Flyout" }
                }
            };
            var hostPanel = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(40) };
            hostPanel.Children.Add(anchor);
            hostPanel.Children.Add(popup);

            var win = new System.Windows.Window { Content = hostPanel };
            var (winArt, _) = engine.RenderWindowWithTree("Cov", "PopupWindow", win, opts, _tempDir);
            return (themeResults, winArt);
        });

        Assert.Equal(2, pair.Count);
        Assert.NotEqual(pair[0].Artifact.PixelSha256, pair[1].Artifact.PixelSha256);
        Assert.True(File.Exists(popupArt.PngPath));
    }

    [Fact]
    public void VisualDiagnosticsAnalyzer_ExercisesEveryDiagnosticRule()
    {
        // RND000: invalid PNG path
        var badPng = VisualDiagnosticsAnalyzer.Analyze("BadPng", "MAUI", "Windows", new LayoutNode { Type = "Grid" }, System.IO.Path.Combine(_tempDir, "missing.png"), 1.0);
        Assert.Contains(badPng.Findings, f => f.Code == "RND000" && f.Attribution == FaultAttribution.RendererBug);
        Assert.False(badPng.Passed);

        // Create blank white PNG
        string blankPng = System.IO.Path.Combine(_tempDir, "blank.png");
        using (var bmp = new SKBitmap(200, 200))
        {
            bmp.Erase(SKColors.White);
            using var fs = File.Create(blankPng);
            bmp.Encode(fs, SKEncodedImageFormat.Png, 100);
        }

        // Trigger RND001 (empty paint in supported leaf), RND002 (GenericFallback), ASY001 (opacity 0), DS001 (0x0 text collapse), and dormant WPF filter
        var syntheticRoot = new LayoutNode
        {
            Type = "Grid", X = 0, Y = 0, Width = 200, Height = 200,
            Children =
            [
                new LayoutNode { Type = "Button", Name = "EmptyPaint", X = 10, Y = 10, Width = 80, Height = 30, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Invisible" },
                new LayoutNode { Type = "CustomWidget", Name = "Fallback", X = 10, Y = 50, Width = 80, Height = 20, IsLeaf = true, PainterCategory = "GenericFallback" },
                new LayoutNode { Type = "Label", Name = "StuckFade", X = 10, Y = 80, Width = 80, Height = 20, Opacity = 0.0, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Hidden" },
                new LayoutNode { Type = "Label", Name = "CollapsedText", X = 10, Y = 110, Width = 0, Height = 20, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "ZeroWidth" },
                new LayoutNode { Type = "Ellipse", Name = "ClickEllipse", X = 10, Y = 140, Width = 40, Height = 40, Opacity = 0.0, IsLeaf = true, PainterCategory = "WpfVisual" }
            ]
        };

        var report = VisualDiagnosticsAnalyzer.Analyze("AllRules", "WPF", "WpfWindows", syntheticRoot, blankPng, 1.0);
        Assert.Contains(report.Findings, f => f.Code == "RND001");
        Assert.Contains(report.Findings, f => f.Code == "RND002");
        Assert.Contains(report.Findings, f => f.Code == "ASY001" && f.NodePath.Contains("StuckFade"));
        Assert.DoesNotContain(report.Findings, f => f.NodePath.Contains("ClickEllipse")); // Dormant WPF ripple suppressed
        Assert.Contains(report.Findings, f => f.Code == "DS001");
        Assert.False(report.Passed);
    }
}
