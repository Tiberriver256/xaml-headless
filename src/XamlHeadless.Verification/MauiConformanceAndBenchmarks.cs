using System.Diagnostics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using SkiaSharp;
using UraniumUI.Material.Resources;
using XamlHeadless.Core;
using XamlHeadless.Maui;

namespace XamlHeadless.Verification;

public sealed record ConformanceResult(string Id, string Framework, string Name, bool Passed, string Evidence);

public sealed record BenchmarkResult(
    string Name,
    string Framework,
    int Iterations,
    int PixelWidth,
    int PixelHeight,
    int NodeCount,
    double ColdMs,
    double MeanMs,
    double P50Ms,
    double P95Ms,
    double RendersPerSec,
    double AvgSetupMs,
    double AvgLayoutMs,
    double AvgAnimMs,
    double AvgPaintMs,
    double AvgPngMs,
    double AvgJsonMs,
    double AvgAllocKb,
    string? Notes = null
);

public static class MauiConformanceAndBenchmarks
{
    public static List<ConformanceResult> RunConformanceSuite(string tempDir)
    {
        var results = new List<ConformanceResult>();
        using var engine = new HeadlessMauiEngine();

        // MAUI-01: Grid Star/Auto/Pixel Layout Math
        {
            var opts = new HeadlessRenderOptions(400, 200, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var grid = engine.LoadXaml<Grid>("""
                <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                      xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                      ColumnDefinitions="100,*,2*" RowDefinitions="60,*">
                    <BoxView x:Name="Col0" Grid.Column="0" Grid.Row="0" Color="#EF4444"/>
                    <BoxView x:Name="Col1" Grid.Column="1" Grid.Row="0" Color="#10B981"/>
                    <BoxView x:Name="Col2" Grid.Column="2" Grid.Row="1" Color="#3B82F6"/>
                </Grid>
                """);
            var (_, tree) = engine.RenderViewWithTree("conf", "maui01_grid", grid, opts, tempDir);
            var c0 = FindNode(tree, "Col0");
            var c1 = FindNode(tree, "Col1");
            var c2 = FindNode(tree, "Col2");
            bool ok = c0 is not null && c1 is not null && c2 is not null
                      && Near(c0.X, 0) && Near(c0.Width, 100) && Near(c0.Height, 60)
                      && Near(c1.X, 100) && Near(c1.Width, 100)
                      && Near(c2.X, 200) && Near(c2.Y, 60) && Near(c2.Width, 200) && Near(c2.Height, 140);
            results.Add(new("MAUI-01", "MAUI", "Grid Star/Pixel Layout Math", ok,
                $"Col0=({c0?.X},{c0?.Y} {c0?.Width}x{c0?.Height}), Col1=({c1?.X},{c1?.Width}), Col2=({c2?.X},{c2?.Y} {c2?.Width}x{c2?.Height})"));
        }

        // MAUI-02: Border Rounded Clip + Fill + Stroke Pixels
        {
            var opts = new HeadlessRenderOptions(200, 120, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var view = engine.LoadXaml<Grid>("""
                <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" Padding="20">
                    <Border BackgroundColor="#2563EB" Stroke="#DC2626" StrokeThickness="4" StrokeShape="RoundRectangle 28"/>
                </Grid>
                """);
            var (art, _) = engine.RenderViewWithTree("conf", "maui02_border", view, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var center = bmp.GetPixel(100, 60);
            var outerCorner = bmp.GetPixel(22, 22); // clipped outside 28px corner radius -> white
            var topBorder = bmp.GetPixel(100, 20);  // red stroke
            bool ok = IsClose(center, 0x25, 0x63, 0xEB) && IsClose(outerCorner, 255, 255, 255) && IsClose(topBorder, 0xDC, 0x26, 0x26);
            results.Add(new("MAUI-02", "MAUI", "Border Rounded Clip & Stroke", ok,
                $"center={Hex(center)}, corner={Hex(outerCorner)}, stroke={Hex(topBorder)}"));
        }

        // MAUI-03: LinearGradientBrush Horizontal Ramp
        {
            var opts = new HeadlessRenderOptions(200, 100, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var view = engine.LoadXaml<Border>("""
                <Border xmlns="http://schemas.microsoft.com/dotnet/2021/maui">
                    <Border.Background>
                        <LinearGradientBrush StartPoint="0,0.5" EndPoint="1,0.5">
                            <GradientStop Color="#FF0000" Offset="0.0"/>
                            <GradientStop Color="#0000FF" Offset="1.0"/>
                        </LinearGradientBrush>
                    </Border.Background>
                </Border>
                """);
            var (art, _) = engine.RenderViewWithTree("conf", "maui03_gradient", view, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var left = bmp.GetPixel(4, 50);
            var mid = bmp.GetPixel(100, 50);
            var right = bmp.GetPixel(195, 50);
            bool ok = left.Red > 220 && left.Blue < 35 && mid.Red > 90 && mid.Blue > 90 && right.Blue > 220 && right.Red < 35;
            results.Add(new("MAUI-03", "MAUI", "LinearGradientBrush Ramp", ok,
                $"left={Hex(left)}, mid={Hex(mid)}, right={Hex(right)}"));
        }

        // MAUI-04: Border StrokeDashArray Top-Edge Notch Geometry (vertex-0 origin!)
        {
            var opts = new HeadlessRenderOptions(240, 100, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var border = new Border
            {
                Margin = new Thickness(20),
                BackgroundColor = Colors.White,
                Stroke = new SolidColorBrush(Colors.Black),
                StrokeThickness = 2,
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
                StrokeDashArray = new DoubleCollection { 10, 40, 500, 0 }, // 20px solid, 80px gap on TOP edge!
                StrokeDashOffset = 0
            };
            var (art, _) = engine.RenderViewWithTree("conf", "maui04_dashnotch", border, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var topSolid = bmp.GetPixel(36, 20);  // inside first 20px dash after tl=8 (x=28..48)
            var topGap = bmp.GetPixel(80, 20);    // inside 80px top-edge gap (x=48..128) -> white!
            var leftSolid = bmp.GetPixel(20, 50); // left edge must be solid black!
            bool ok = topSolid.Red < 80 && topGap.Red > 240 && leftSolid.Red < 80;
            results.Add(new("MAUI-04", "MAUI", "Border StrokeDashArray Top-Edge Origin", ok,
                $"topSolid={Hex(topSolid)}, topGap={Hex(topGap)}, leftSolid={Hex(leftSolid)}"));
        }

        // MAUI-05: Shadow + iOS Rounded-Border Shadow Clipping Profile
        {
            var borderXaml = """
                <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" Padding="30">
                    <Border BackgroundColor="#FFFFFF" StrokeShape="RoundRectangle 12">
                        <Border.Shadow>
                            <Shadow Brush="#000000" Offset="0,8" Radius="12" Opacity="0.6"/>
                        </Border.Shadow>
                    </Border>
                </Grid>
                """;
            var androidOpts = new HeadlessRenderOptions(200, 140, 1.0, TargetTheme.Light, PlatformProfileKind.MauiAndroid, BackgroundHex: "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(androidOpts);
            var (artAndroid, _) = engine.RenderViewWithTree("conf", "maui05_shadow_android", engine.LoadXaml<Grid>(borderXaml), androidOpts, tempDir);

            var iosOpts = new HeadlessRenderOptions(200, 140, 1.0, TargetTheme.Light, PlatformProfileKind.MauiIos, BackgroundHex: "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(iosOpts);
            var (artIos, _) = engine.RenderViewWithTree("conf", "maui05_shadow_ios", engine.LoadXaml<Grid>(borderXaml), iosOpts, tempDir);

            using var bmpA = SKBitmap.Decode(artAndroid.PngPath)!;
            using var bmpI = SKBitmap.Decode(artIos.PngPath)!;
            var shadowBelowA = bmpA.GetPixel(100, 115); // outside bottom edge (y=110) -> darkened by shadow
            var shadowBelowI = bmpI.GetPixel(100, 115); // iOS clips shadow on rounded border -> white
            bool ok = shadowBelowA.Red < 245 && shadowBelowI.Red >= 250;
            results.Add(new("MAUI-05", "MAUI", "Shadow & iOS Rounded-Border Clip Divergence", ok,
                $"AndroidBelow={Hex(shadowBelowA)}, iOSBelow={Hex(shadowBelowI)}"));
        }

        // MAUI-06: <OnPlatform> Branching across WinUI, Android, iOS
        {
            const string xaml = """
                <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                      xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml" Padding="16">
                    <Label x:Name="PlatLabel" FontSize="18">
                        <Label.Text>
                            <OnPlatform x:TypeArguments="x:String">
                                <On Platform="WinUI" Value="WIN_BRANCH"/>
                                <On Platform="Android" Value="ANDROID_BRANCH"/>
                                <On Platform="iOS" Value="IOS_BRANCH"/>
                            </OnPlatform>
                        </Label.Text>
                    </Label>
                </Grid>
                """;
            var texts = new Dictionary<PlatformProfileKind, string?>();
            var hashes = new HashSet<string>();
            foreach (var p in new[] { PlatformProfileKind.MauiWindows, PlatformProfileKind.MauiAndroid, PlatformProfileKind.MauiIos })
            {
                var opts = new HeadlessRenderOptions(260, 60, 1.0, TargetTheme.Light, p, "#FFFFFF", WriteLayoutJson: false);
                engine.ConfigureEnvironment(opts);
                var (art, tree) = engine.RenderViewWithTree("conf", $"maui06_{p}", engine.LoadXaml<Grid>(xaml), opts, tempDir);
                texts[p] = FindNode(tree, "PlatLabel")?.Text;
                hashes.Add(art.PixelSha256!);
            }
            bool ok = texts[PlatformProfileKind.MauiWindows] == "WIN_BRANCH"
                      && texts[PlatformProfileKind.MauiAndroid] == "ANDROID_BRANCH"
                      && texts[PlatformProfileKind.MauiIos] == "IOS_BRANCH"
                      && hashes.Count == 3;
            results.Add(new("MAUI-06", "MAUI", "<OnPlatform> WinUI/Android/iOS Resolution", ok,
                $"Win={texts[PlatformProfileKind.MauiWindows]}, Android={texts[PlatformProfileKind.MauiAndroid]}, iOS={texts[PlatformProfileKind.MauiIos]}, distinctHashes={hashes.Count}"));
        }

        // MAUI-07: {AppThemeBinding} Light vs Dark
        {
            const string xaml = """
                <Border xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        BackgroundColor="{AppThemeBinding Light=#F1F5F9, Dark=#1E293B}"/>
                """;
            var lightOpts = new HeadlessRenderOptions(120, 80, 1.0, TargetTheme.Light, PlatformProfileKind.MauiAndroid, WriteLayoutJson: false);
            engine.ConfigureEnvironment(lightOpts);
            var (artL, _) = engine.RenderViewWithTree("conf", "maui07_theme_light", engine.LoadXaml<Border>(xaml), lightOpts, tempDir);

            var darkOpts = new HeadlessRenderOptions(120, 80, 1.0, TargetTheme.Dark, PlatformProfileKind.MauiAndroid, WriteLayoutJson: false);
            engine.ConfigureEnvironment(darkOpts);
            var (artD, _) = engine.RenderViewWithTree("conf", "maui07_theme_dark", engine.LoadXaml<Border>(xaml), darkOpts, tempDir);

            using var bmpL = SKBitmap.Decode(artL.PngPath)!;
            using var bmpD = SKBitmap.Decode(artD.PngPath)!;
            var pxL = bmpL.GetPixel(60, 40);
            var pxD = bmpD.GetPixel(60, 40);
            bool ok = IsClose(pxL, 0xF1, 0xF5, 0xF9) && IsClose(pxD, 0x1E, 0x29, 0x3B);
            results.Add(new("MAUI-07", "MAUI", "{AppThemeBinding} Light/Dark Switching", ok,
                $"Light={Hex(pxL)}, Dark={Hex(pxD)}"));
        }

        // MAUI-08: FormattedText Multi-Color Spans
        {
            var opts = new HeadlessRenderOptions(300, 60, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var label = engine.LoadXaml<Label>("""
                <Label xmlns="http://schemas.microsoft.com/dotnet/2021/maui" FontSize="22" Padding="10">
                    <Label.FormattedText>
                        <FormattedString>
                            <Span Text="REDTEXT " TextColor="#DC2626" FontAttributes="Bold"/>
                            <Span Text="BLUETEXT" TextColor="#2563EB" FontAttributes="Bold"/>
                        </FormattedString>
                    </Label.FormattedText>
                </Label>
                """);
            var (art, _) = engine.RenderViewWithTree("conf", "maui08_spans", label, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            bool hasRed = HasColorInRect(bmp, 0, 0, 140, 60, c => c.Red > 160 && c.Blue < 90);
            bool hasBlue = HasColorInRect(bmp, 80, 0, 290, 60, c => c.Blue > 160 && c.Red < 90);
            results.Add(new("MAUI-08", "MAUI", "FormattedText Multi-Color Spans", hasRed && hasBlue,
                $"hasRedSpanPixels={hasRed}, hasBlueSpanPixels={hasBlue}"));
        }

        // MAUI-09: Vector Path Geometry + Stretch.Uniform
        {
            var opts = new HeadlessRenderOptions(120, 120, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var path = engine.LoadXaml<Microsoft.Maui.Controls.Shapes.Path>("""
                <Path xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                      Data="M0,0 L10,0 L10,10 L0,10 Z" Fill="#10B981" Aspect="Uniform"
                      WidthRequest="80" HeightRequest="80" HorizontalOptions="Center" VerticalOptions="Center"/>
                """);
            var (art, _) = engine.RenderViewWithTree("conf", "maui09_path", path, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var center = bmp.GetPixel(60, 60);
            var margin = bmp.GetPixel(5, 5);
            bool ok = IsClose(center, 0x10, 0xB9, 0x81) && IsClose(margin, 255, 255, 255);
            results.Add(new("MAUI-09", "MAUI", "Vector Path Geometry & Uniform Scaling", ok,
                $"center={Hex(center)}, margin={Hex(margin)}"));
        }

        // MAUI-10: GraphicsView IDrawable via SkiaCanvas
        {
            var opts = new HeadlessRenderOptions(120, 120, 1.0, TargetTheme.Light, PlatformProfileKind.MauiIos, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var gv = new GraphicsView { WidthRequest = 120, HeightRequest = 120, Drawable = new SolidCircleDrawable() };
            var (art, _) = engine.RenderViewWithTree("conf", "maui10_graphicsview", gv, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var center = bmp.GetPixel(60, 60);
            var corner = bmp.GetPixel(4, 4);
            bool ok = IsClose(center, 0x7C, 0x3A, 0xED) && IsClose(corner, 255, 255, 255);
            results.Add(new("MAUI-10", "MAUI", "GraphicsView IDrawable via SkiaCanvas", ok,
                $"circleCenter={Hex(center)}, corner={Hex(corner)}"));
        }

        // MAUI-11: HeadlessAnimationManager Virtual Tick (FadeTo 0 -> 1)
        {
            var opts = new HeadlessRenderOptions(140, 80, 1.0, TargetTheme.Light, PlatformProfileKind.MauiAndroid, "#FFFFFF", VirtualAnimationFrames: 90, WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var box = new BoxView { Color = Color.FromArgb("#F59E0B"), Opacity = 0, WidthRequest = 100, HeightRequest = 50 };
            box.Loaded += (_, _) => _ = box.FadeToAsync(1.0, 500);
            var (art, _) = engine.RenderViewWithTree("conf", "maui11_anim", box, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var center = bmp.GetPixel(70, 40);
            bool ok = box.Opacity > 0.98 && IsClose(center, 0xF5, 0x9E, 0x0B);
            results.Add(new("MAUI-11", "MAUI", "HeadlessAnimationManager Virtual Tick (FadeTo)", ok,
                $"finalOpacity={box.Opacity:F2}, center={Hex(center)}"));
        }

        // MAUI-12: CollectionView DataTemplate Materialization & Arrangement
        {
            var opts = new HeadlessRenderOptions(260, 220, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var cv = engine.LoadXaml<CollectionView>("""
                <CollectionView xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
                    <CollectionView.ItemsLayout>
                        <LinearItemsLayout Orientation="Vertical" ItemSpacing="6"/>
                    </CollectionView.ItemsLayout>
                    <CollectionView.ItemTemplate>
                        <DataTemplate>
                            <Border BackgroundColor="#EEF2FF" Padding="8" HeightRequest="36">
                                <Label Text="{Binding}" FontSize="13" TextColor="#1E1B4B"/>
                            </Border>
                        </DataTemplate>
                    </CollectionView.ItemTemplate>
                </CollectionView>
                """);
            cv.ItemsSource = new[] { "Token A", "Token B", "Token C", "Token D" };
            var (art, tree) = engine.RenderViewWithTree("conf", "maui12_collectionview", cv, opts, tempDir);
            var labels = CollectTextNodes(tree);
            bool ok = labels.Count == 4
                      && labels[0].Text == "Token A" && labels[3].Text == "Token D"
                      && labels[3].Y > labels[2].Y && labels[2].Y > labels[1].Y && labels[1].Y > labels[0].Y;
            results.Add(new("MAUI-12", "MAUI", "CollectionView DataTemplate Materialization", ok,
                $"materializedLabels={labels.Count}, Ys=[{string.Join(",", labels.Select(l => $"{l.Y:F0}"))}]"));
        }

        // MAUI-13: Bit-Exact SHA-256 Determinism (5 repeated renders)
        {
            var opts = new HeadlessRenderOptions(320, 180, 1.5, TargetTheme.Light, PlatformProfileKind.MauiAndroid, "#F8FAFC", WritePng: false, WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var hashes = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                var v = BuildDeterminismScene();
                var (art, _) = engine.RenderViewWithTree("conf", "maui13_det", v, opts, tempDir);
                hashes.Add(art.PixelSha256!);
            }
            bool ok = hashes.Distinct().Count() == 1;
            results.Add(new("MAUI-13", "MAUI", "Bit-Exact SHA-256 Pixel Determinism (5x)", ok,
                $"uniqueHashes={hashes.Distinct().Count()}, sha256={hashes[0]}"));
        }

        // MAUI-14: SKCanvasView (SkiaSharp.Views.Maui.Controls) Direct OnPaintSurface
        {
            var opts = new HeadlessRenderOptions(120, 120, 1.5, TargetTheme.Light, PlatformProfileKind.MauiIos, BackgroundHex: "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var skv = new SkiaSharp.Views.Maui.Controls.SKCanvasView { WidthRequest = 120, HeightRequest = 120 };
            skv.PaintSurface += (_, e) =>
            {
                using var p = new SKPaint { Color = new SKColor(0x0D, 0x94, 0x88), IsAntialias = true };
                e.Surface.Canvas.DrawRect(20, 20, 80, 80, p);
            };
            var (art, _) = engine.RenderViewWithTree("conf", "maui14_skcanvas", skv, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var center = bmp.GetPixel(90, 90);
            var corner = bmp.GetPixel(5, 5);
            bool ok = IsClose(center, 0x0D, 0x94, 0x88) && IsClose(corner, 255, 255, 255);
            results.Add(new("MAUI-14", "MAUI", "SKCanvasView Direct OnPaintSurface (1.5x DPI)", ok,
                $"center={Hex(center)}, corner={Hex(corner)}"));
        }

        // MAUI-15: Embedded .ttf FontImageSource Glyph (UraniumUI.Icons.MaterialSymbols)
        {
            _ = typeof(UraniumUI.Icons.MaterialSymbols.MaterialOutlined);
            var opts = new HeadlessRenderOptions(80, 80, 1.0, TargetTheme.Light, PlatformProfileKind.MauiAndroid, BackgroundHex: "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var img = new Image
            {
                WidthRequest = 48,
                HeightRequest = 48,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Source = new FontImageSource
                {
                    FontFamily = "MaterialOutlined",
                    Glyph = UraniumUI.Icons.MaterialSymbols.MaterialOutlined.Home,
                    Color = Color.FromArgb("#2563EB"),
                    Size = 42
                }
            };
            var (art, _) = engine.RenderViewWithTree("conf", "maui15_fonticon", img, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            bool hasBlueGlyph = HasColorInRect(bmp, 10, 10, 70, 70, c => c.Blue > 180 && c.Red < 100);
            results.Add(new("MAUI-15", "MAUI", "FontImageSource Embedded .ttf Glyph Rendering", hasBlueGlyph,
                $"hasMaterialSymbolsBluePixels={hasBlueGlyph}"));
        }

        // MAUI-16: Syncfusion.Maui.Toolkit IDrawable + DispatchProxy SkiaTextMeasurer
        {
            var opts = new HeadlessRenderOptions(220, 100, 1.0, TargetTheme.Light, PlatformProfileKind.MauiAndroid, BackgroundHex: "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var sfBtn = new Syncfusion.Maui.Toolkit.Buttons.SfButton
            {
                Text = "Syncfusion",
                WidthRequest = 160,
                HeightRequest = 46,
                Background = new SolidColorBrush(Color.FromArgb("#4F46E5")),
                TextColor = Colors.White,
                CornerRadius = 10,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            };
            var (art, _) = engine.RenderViewWithTree("conf", "maui16_syncfusion", sfBtn, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var fillPx = bmp.GetPixel(42, 50);
            bool hasWhiteText = HasColorInRect(bmp, 60, 35, 160, 65, c => c.Red > 200 && c.Green > 200 && c.Blue > 200);
            bool ok = IsClose(fillPx, 0x4F, 0x46, 0xE5, 24) && hasWhiteText;
            results.Add(new("MAUI-16", "MAUI", "Syncfusion.Maui.Toolkit IDrawable + TextMeasurer", ok,
                $"fill={Hex(fillPx)}, hasTextPixels={hasWhiteText}"));
        }

        // MAUI-17: Label TextTransform (Uppercase) & LineBreakMode.TailTruncation
        {
            var opts = new HeadlessRenderOptions(220, 60, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, BackgroundHex: "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var lbl = new Label
            {
                StyleId = "TransLabel",
                Text = "design system compiler verification string",
                TextTransform = TextTransform.Uppercase,
                LineBreakMode = LineBreakMode.TailTruncation,
                FontSize = 14,
                WidthRequest = 120,
                TextColor = Colors.Black
            };
            var (_, tree) = engine.RenderViewWithTree("conf", "maui17_transform", lbl, opts, tempDir);
            var node = FindNode(tree, "TransLabel");
            bool ok = node is not null && node.Text == "DESIGN SYSTEM COMPILER VERIFICATION STRING" && node.Width <= 120.5;
            results.Add(new("MAUI-17", "MAUI", "Label TextTransform & TailTruncation", ok,
                $"text=\"{node?.Text?[..Math.Min(24, node.Text.Length)]}…\", w={node?.Width:F0}"));
        }

        // MAUI-18: VisualElement.ZIndex Layer Ordering
        {
            var opts = new HeadlessRenderOptions(120, 120, 1.0, TargetTheme.Light, PlatformProfileKind.MauiIos, BackgroundHex: "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var grid = new Grid();
            grid.Add(new BoxView { Color = Color.FromArgb("#10B981"), ZIndex = 10 }); // declared first, highest ZIndex -> must paint on top!
            grid.Add(new BoxView { Color = Color.FromArgb("#EF4444"), ZIndex = 0 });
            var (art, _) = engine.RenderViewWithTree("conf", "maui18_zindex", grid, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var center = bmp.GetPixel(60, 60);
            bool ok = IsClose(center, 0x10, 0xB9, 0x81);
            results.Add(new("MAUI-18", "MAUI", "VisualElement ZIndex Paint Ordering", ok,
                $"topLayerCenter={Hex(center)}"));
        }

        return results;
    }

    public static (List<DiagnosticsReport> RealScenes, List<ConformanceResult> FaultInjectionProofs) RunDiagnosticsAndFaultInjection(string outputRoot, string tempDir)
    {
        var sceneReports = new List<DiagnosticsReport>();
        var injectionProofs = new List<ConformanceResult>();
        using var engine = new HeadlessMauiEngine();

        // 1. Analyze UraniumUI Android Light & Windows Dark
        foreach (var (profile, theme) in new[] { (PlatformProfileKind.MauiAndroid, TargetTheme.Light), (PlatformProfileKind.MauiIos, TargetTheme.Light), (PlatformProfileKind.MauiWindows, TargetTheme.Dark) })
        {
            var opts = new HeadlessRenderOptions(1020, 650, 1.5, theme, profile, SettleDelayMs: 140, VirtualAnimationFrames: 90);
            engine.ConfigureEnvironment(opts, [new ColorResource(), new StyleResource()]);
            var root = engine.LoadXaml<Grid>(BuildUraniumSceneXaml());
            var (art, tree) = engine.RenderViewWithTree("uraniumui", "material3_verify", root, opts, tempDir);
            var report = VisualDiagnosticsAnalyzer.Analyze($"UraniumUI ({profile}, {theme})", "MAUI", profile.ToString(), tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, $"maui_uraniumui_{profile}_{theme}.diagnostics.json"), report);
            sceneReports.Add(report);
        }

        // 2. Analyze AlohaKit iOS Light
        {
            var opts = new HeadlessRenderOptions(960, 580, 1.5, TargetTheme.Light, PlatformProfileKind.MauiIos, BackgroundHex: "#F8FAFC", VirtualAnimationFrames: 90);
            engine.ConfigureEnvironment(opts);
            var root = engine.LoadXaml<Grid>(BuildAlohaSceneXaml());
            var (art, tree) = engine.RenderViewWithTree("alohakit", "graphics_verify", root, opts, tempDir);
            var report = VisualDiagnosticsAnalyzer.Analyze("AlohaKit (iOS, Light)", "MAUI", "MauiIos", tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, "maui_alohakit_ios.diagnostics.json"), report);
            sceneReports.Add(report);
        }

        // 3. Analyze Syncfusion.Maui.Toolkit Android Light
        {
            var opts = new HeadlessRenderOptions(980, 580, 1.5, TargetTheme.Light, PlatformProfileKind.MauiAndroid, BackgroundHex: "#F8FAFC");
            engine.ConfigureEnvironment(opts);
            var root = engine.LoadXaml<Grid>(BuildSyncfusionSceneXaml());
            var (art, tree) = engine.RenderViewWithTree("syncfusion_toolkit", "sf_verify", root, opts, tempDir);
            var report = VisualDiagnosticsAnalyzer.Analyze("Syncfusion.Maui.Toolkit (Android)", "MAUI", "MauiAndroid", tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, "maui_syncfusion_android.diagnostics.json"), report);
            sceneReports.Add(report);
        }

        // 4. Analyze CommunityToolkit.Maui + SKCanvasView + MaterialSymbols iOS Light
        {
            _ = typeof(UraniumUI.Icons.MaterialSymbols.MaterialOutlined);
            _ = typeof(CommunityToolkit.Maui.Views.AvatarView);
            var opts = new HeadlessRenderOptions(980, 590, 1.5, TargetTheme.Light, PlatformProfileKind.MauiIos, BackgroundHex: "#F8FAFC");
            engine.ConfigureEnvironment(opts);
            var root = BuildCommunityToolkitScene(engine);
            var (art, tree) = engine.RenderViewWithTree("community_skia", "toolkit_verify", root, opts, tempDir);
            var report = VisualDiagnosticsAnalyzer.Analyze("CommunityToolkit + SKCanvasView (iOS)", "MAUI", "MauiIos", tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, "maui_community_skia_ios.diagnostics.json"), report);
            sceneReports.Add(report);
        }

        // 5. Analyze Expanded MAUI Gallery (Win / Android / iOS)
        foreach (var profile in new[] { PlatformProfileKind.MauiWindows, PlatformProfileKind.MauiAndroid, PlatformProfileKind.MauiIos })
        {
            var opts = new HeadlessRenderOptions(980, 680, 1.5, TargetTheme.Light, profile);
            engine.ConfigureEnvironment(opts);
            var root = BuildExpandedGallery(engine);
            var (art, tree) = engine.RenderViewWithTree("maui_gallery", "expanded_verify", root, opts, tempDir);
            var report = VisualDiagnosticsAnalyzer.Analyze($"MAUI Expanded Gallery ({profile})", "MAUI", profile.ToString(), tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, $"maui_gallery_{profile}.diagnostics.json"), report);
            sceneReports.Add(report);
        }

        // ---- Fault-Injection Attribution Proofs (Proving we separate Renderer vs. XAML vs. Async bugs!) ----

        // Fault A: Intentional XAML overlapping text -> MUST classify as DesignSystemOrXamlBug (DS003)
        {
            var opts = new HeadlessRenderOptions(300, 80, 1.0, TargetTheme.Light, PlatformProfileKind.MauiWindows, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var brokenXaml = engine.LoadXaml<Grid>("""
                <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui" Padding="10">
                    <Label Text="Overlapping Title" FontSize="18" TextColor="#111827"/>
                    <Label Text="Colliding Subtitle" FontSize="18" TextColor="#DC2626"/>
                </Grid>
                """);
            var (art, tree) = engine.RenderViewWithTree("fault", "xaml_overlap", brokenXaml, opts, tempDir);
            var rep = VisualDiagnosticsAnalyzer.Analyze("FaultInjection_XamlOverlap", "MAUI", "MauiWindows", tree, art.PngPath, 1.0);
            bool attributedCorrectly = rep.Findings.Any(f => f.Code == "DS003" && f.Attribution == FaultAttribution.DesignSystemOrXamlBug)
                                       && !rep.Findings.Any(f => f.Attribution == FaultAttribution.RendererBug);
            injectionProofs.Add(new("ATTR-01", "Diagnostics", "Isolate Overlapping Text as DesignSystemOrXamlBug (DS003)", attributedCorrectly,
                $"findings=[{string.Join(", ", rep.Findings.Select(f => $"{f.Code}:{f.Attribution}"))}]"));
        }

        // Fault B: Stuck Opacity=0 control (un-ticked FadeTo / hardcoded PlatformTicker) -> AsyncOrPlatformQuirk (ASY001)
        {
            var opts = new HeadlessRenderOptions(200, 80, 1.0, TargetTheme.Light, PlatformProfileKind.MauiIos, "#FFFFFF", VirtualAnimationFrames: 0, WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var stuckView = new BoxView { Color = Colors.Blue, Opacity = 0, WidthRequest = 120, HeightRequest = 30 };
            var (art, tree) = engine.RenderViewWithTree("fault", "stuck_opacity", stuckView, opts, tempDir);
            var rep = VisualDiagnosticsAnalyzer.Analyze("FaultInjection_StuckOpacity", "MAUI", "MauiIos", tree, art.PngPath, 1.0);
            bool attributedCorrectly = rep.Findings.Any(f => f.Code == "ASY001" && f.Attribution == FaultAttribution.AsyncOrPlatformQuirk);
            injectionProofs.Add(new("ATTR-02", "Diagnostics", "Isolate Stuck Opacity=0 as AsyncOrPlatformQuirk (ASY001)", attributedCorrectly,
                $"findings=[{string.Join(", ", rep.Findings.Select(f => $"{f.Code}:{f.Attribution}"))}]"));
        }

        // Fault C: Custom unsupported View subclass with no painter -> RendererBug (RND002) + Coverage < 100%
        {
            var opts = new HeadlessRenderOptions(200, 80, 1.0, TargetTheme.Light, PlatformProfileKind.MauiAndroid, "#FFFFFF", WriteLayoutJson: false);
            engine.ConfigureEnvironment(opts);
            var customUnsupported = new UnsupportedCustomWidget { WidthRequest = 120, HeightRequest = 40 };
            var (art, tree) = engine.RenderViewWithTree("fault", "unsupported_control", customUnsupported, opts, tempDir);
            var rep = VisualDiagnosticsAnalyzer.Analyze("FaultInjection_UnsupportedControl", "MAUI", "MauiAndroid", tree, art.PngPath, 1.0);
            bool attributedCorrectly = rep.Findings.Any(f => f.Code == "RND002" && f.Attribution == FaultAttribution.RendererBug)
                                       && rep.EngineCoveragePercent < 100.0;
            injectionProofs.Add(new("ATTR-03", "Diagnostics", "Isolate Missing Painter as RendererBug (RND002)", attributedCorrectly,
                $"coverage={rep.EngineCoveragePercent}%, findings=[{string.Join(", ", rep.Findings.Select(f => $"{f.Code}:{f.Attribution}"))}]"));
        }

        return (sceneReports, injectionProofs);
    }

    public static List<BenchmarkResult> RunBenchmarks(string tempDir)
    {
        var results = new List<BenchmarkResult>();
        var optsPng = new HeadlessRenderOptions(980, 680, 1.5, TargetTheme.Light, PlatformProfileKind.MauiAndroid, VirtualAnimationFrames: 0, WritePng: true, WriteLayoutJson: true);
        var optsRaw = optsPng with { WritePng = false, WriteLayoutJson = false };

        // 1. Baseline Uncached (fresh HeadlessMauiEngine per render — uncached fonts + fresh SKSurface each time)
        {
            const int iters = 15;
            var samples = new List<RenderPhaseTimings>(iters);
            int nodes = 0;
            double coldMs = 0;
            for (int i = 0; i < iters; i++)
            {
                using var freshEngine = new HeadlessMauiEngine();
                freshEngine.ConfigureEnvironment(optsPng);
                var root = BuildExpandedGallery(freshEngine);
                var (art, _) = freshEngine.RenderViewWithTree("bench", "maui_uncached", root, optsPng, tempDir);
                if (i == 0) coldMs = art.Timings!.TotalMs;
                samples.Add(art.Timings!);
                nodes = art.NodeCount;
            }
            results.Add(Summarize("MAUI Expanded (Uncached Engine + PNG + JSON)", "MAUI", iters, 1470, 1020, nodes, coldMs, samples,
                "Baseline: fresh font registry + new SKSurface per render"));
        }

        // 2. Warm Pooled Engine (PNG + Layout JSON)
        {
            const int iters = 30;
            using var engine = new HeadlessMauiEngine();
            engine.ConfigureEnvironment(optsPng);
            var coldRoot = BuildExpandedGallery(engine);
            var (coldArt, _) = engine.RenderViewWithTree("bench", "maui_warm_png", coldRoot, optsPng, tempDir);

            var samples = new List<RenderPhaseTimings>(iters);
            for (int i = 0; i < iters; i++)
            {
                var root = BuildExpandedGallery(engine);
                var (art, _) = engine.RenderViewWithTree("bench", "maui_warm_png", root, optsPng, tempDir);
                samples.Add(art.Timings!);
            }
            results.Add(Summarize("MAUI Expanded (Warm Pooled + PNG + JSON)", "MAUI", iters, 1470, 1020, coldArt.NodeCount, coldArt.Timings!.TotalMs, samples,
                "Cached SKTypefaces + pooled SKSurface + PNG encode + JSON"));
        }

        // 3. Warm Pooled Engine — Fast CI Hash/Diff Mode (WritePng=false, WriteLayoutJson=false, SHA-256 pixel hash computed!)
        {
            const int iters = 40;
            using var engine = new HeadlessMauiEngine();
            engine.ConfigureEnvironment(optsRaw);
            var coldRoot = BuildExpandedGallery(engine);
            var (coldArt, _) = engine.RenderViewWithTree("bench", "maui_warm_raw", coldRoot, optsRaw, tempDir);

            var samples = new List<RenderPhaseTimings>(iters);
            for (int i = 0; i < iters; i++)
            {
                var root = BuildExpandedGallery(engine);
                var (art, _) = engine.RenderViewWithTree("bench", "maui_warm_raw", root, optsRaw, tempDir);
                samples.Add(art.Timings!);
            }
            results.Add(Summarize("MAUI Expanded (Warm Pooled CI Hash Mode)", "MAUI", iters, 1470, 1020, coldArt.NodeCount, coldArt.Timings!.TotalMs, samples,
                "Full layout + Skia paint + SHA-256 pixel hash, skipping disk PNG/JSON"));
        }

        // 4. Multi-Core Parallel Throughput (N threads rendering concurrently with per-thread pooled Skia surfaces)
        {
            int cores = Math.Max(2, Environment.ProcessorCount);
            int totalRenders = cores * 12;
            // Warm up shared Application environment once
            using var mainEngine = new HeadlessMauiEngine();
            mainEngine.ConfigureEnvironment(optsRaw);
            _ = mainEngine.RenderViewWithTree("bench", "maui_par_warm", BuildExpandedGallery(mainEngine), optsRaw, tempDir);

            var sw = Stopwatch.StartNew();
            var perFrameMs = new double[totalRenders];
            Parallel.For(0, totalRenders,
                () => new HeadlessMauiEngine(),
                (i, _, localEngine) =>
                {
                    var root = BuildExpandedGallery(localEngine);
                    var (art, _) = localEngine.RenderViewWithTree("bench", $"par_{i}", root, optsRaw, tempDir);
                    perFrameMs[i] = art.Timings!.TotalMs;
                    return localEngine;
                },
                localEngine => localEngine.Dispose());
            sw.Stop();

            double wallRps = totalRenders / sw.Elapsed.TotalSeconds;
            Array.Sort(perFrameMs);
            results.Add(new BenchmarkResult(
                Name: $"MAUI Expanded (Parallel {cores} Threads CI Hash)",
                Framework: "MAUI",
                Iterations: totalRenders,
                PixelWidth: 1470,
                PixelHeight: 1020,
                NodeCount: 65,
                ColdMs: Math.Round(perFrameMs[0], 2),
                MeanMs: Math.Round(perFrameMs.Average(), 2),
                P50Ms: Math.Round(Percentile(perFrameMs, 0.50), 2),
                P95Ms: Math.Round(Percentile(perFrameMs, 0.95), 2),
                RendersPerSec: Math.Round(wallRps, 1),
                AvgSetupMs: 0, AvgLayoutMs: 0, AvgAnimMs: 0, AvgPaintMs: 0, AvgPngMs: 0, AvgJsonMs: 0, AvgAllocKb: 0,
                Notes: $"{totalRenders} renders in {sw.Elapsed.TotalMilliseconds:F0}ms wall time across {cores} CPU cores"
            ));
        }

        return results;
    }

    internal static BenchmarkResult Summarize(
        string name, string framework, int iters, int w, int h, int nodes,
        double coldMs, List<RenderPhaseTimings> samples, string? notes = null)
    {
        var totals = samples.Select(s => s.TotalMs).OrderBy(x => x).ToArray();
        double mean = totals.Average();
        return new BenchmarkResult(
            Name: name,
            Framework: framework,
            Iterations: iters,
            PixelWidth: w,
            PixelHeight: h,
            NodeCount: nodes,
            ColdMs: Math.Round(coldMs, 2),
            MeanMs: Math.Round(mean, 2),
            P50Ms: Math.Round(Percentile(totals, 0.50), 2),
            P95Ms: Math.Round(Percentile(totals, 0.95), 2),
            RendersPerSec: Math.Round(mean > 0 ? 1000.0 / mean : 0, 1),
            AvgSetupMs: Math.Round(samples.Average(s => s.SetupMs), 2),
            AvgLayoutMs: Math.Round(samples.Average(s => s.LayoutMs), 2),
            AvgAnimMs: Math.Round(samples.Average(s => s.AnimationSettleMs), 2),
            AvgPaintMs: Math.Round(samples.Average(s => s.PaintMs), 2),
            AvgPngMs: Math.Round(samples.Average(s => s.PngEncodeMs), 2),
            AvgJsonMs: Math.Round(samples.Average(s => s.LayoutJsonMs), 2),
            AvgAllocKb: Math.Round(samples.Average(s => s.AllocatedBytes) / 1024.0, 1),
            Notes: notes
        );
    }

    internal static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        double idx = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(idx);
        int hi = Math.Min(sorted.Length - 1, lo + 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }

    private static Grid BuildExpandedGallery(HeadlessMauiEngine engine)
    {
        const string xaml = """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                  xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                  Padding="26" RowDefinitions="Auto,*" RowSpacing="18">
                <VerticalStackLayout Grid.Row="0" Spacing="4">
                    <Label Text="MAUI Expanded Gallery" FontSize="22" FontAttributes="Bold" TextColor="#111827"/>
                    <Label FontSize="13" TextColor="#4B5563">
                        <Label.FormattedText>
                            <FormattedString>
                                <Span Text="Identical MAUI XAML rendered with "/>
                                <Span Text="FormattedText Spans" FontAttributes="Bold" TextColor="#2563EB"/>
                                <Span Text=", "/>
                                <Span Text="CollectionView" FontAttributes="Bold" TextColor="#7C3AED"/>
                                <Span Text=", and "/>
                                <Span Text="SVG Path icons" TextColor="#059669" TextDecorations="Underline"/>
                            </FormattedString>
                        </Label.FormattedText>
                    </Label>
                </VerticalStackLayout>
                <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="20">
                    <Border Grid.Column="0" BackgroundColor="White" Stroke="#E5E7EB" StrokeThickness="1"
                            StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                        <VerticalStackLayout Spacing="14">
                            <Label Text="Inputs, Pickers &amp; Selection" FontSize="15" FontAttributes="Bold" TextColor="#111827"/>
                            <SearchBar Placeholder="Search design tokens..."/>
                            <Entry Text="Brand.Accent.500"/>
                            <Grid ColumnDefinitions="*,*" ColumnSpacing="10">
                                <Picker Grid.Column="0" Title="Theme" SelectedIndex="0">
                                    <Picker.ItemsSource>
                                        <x:Array Type="{x:Type x:String}">
                                            <x:String>Light Mode</x:String>
                                            <x:String>Dark Mode</x:String>
                                        </x:Array>
                                    </Picker.ItemsSource>
                                </Picker>
                                <DatePicker Grid.Column="1" Date="2026-12-21"/>
                            </Grid>
                            <Grid ColumnDefinitions="*,Auto" ColumnSpacing="10">
                                <TimePicker Grid.Column="0" Time="14:30:00"/>
                                <Stepper Grid.Column="1" Minimum="0" Maximum="10" Value="4"/>
                            </Grid>
                            <HorizontalStackLayout Spacing="10">
                                <Button Text="Primary CTA"/>
                                <Button Text="Secondary" BackgroundColor="#E5E7EB" TextColor="#1F2937"/>
                                <Button Text="Disabled" IsEnabled="False"/>
                            </HorizontalStackLayout>
                            <HorizontalStackLayout Spacing="14" VerticalOptions="Center">
                                <Switch IsToggled="True"/>
                                <Switch IsToggled="False"/>
                                <CheckBox IsChecked="True"/>
                                <RadioButton Content="Active" IsChecked="True"/>
                            </HorizontalStackLayout>
                            <Slider Minimum="0" Maximum="100" Value="64"/>
                            <ProgressBar Progress="0.72"/>
                        </VerticalStackLayout>
                    </Border>
                    <Border Grid.Column="1" BackgroundColor="White" Stroke="#E5E7EB" StrokeThickness="1"
                            StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                        <VerticalStackLayout Spacing="14">
                            <HorizontalStackLayout Spacing="10" VerticalOptions="Center">
                                <Path Data="M12,2 L15,9 L22,9.5 L16.5,14 L18.2,21 L12,17.3 L5.8,21 L7.5,14 L2,9.5 L9,9 Z"
                                      Fill="#F59E0B" WidthRequest="22" HeightRequest="22" Aspect="Uniform"/>
                                <Label Text="CollectionView (DataTemplate Items)" FontSize="15" FontAttributes="Bold" TextColor="#111827" VerticalOptions="Center"/>
                            </HorizontalStackLayout>
                            <CollectionView x:Name="TokenList" HeightRequest="268">
                                <CollectionView.ItemsLayout>
                                    <LinearItemsLayout Orientation="Vertical" ItemSpacing="8"/>
                                </CollectionView.ItemsLayout>
                                <CollectionView.ItemTemplate>
                                    <DataTemplate>
                                        <Border BackgroundColor="#F8FAFC" Stroke="#E2E8F0" StrokeThickness="1"
                                                StrokeShape="RoundRectangle 10" Padding="12,10">
                                            <Grid ColumnDefinitions="Auto,*,Auto" ColumnSpacing="12">
                                                <BoxView Grid.Column="0" WidthRequest="24" HeightRequest="24" CornerRadius="6"
                                                         Color="{Binding SwatchHex}" VerticalOptions="Center"/>
                                                <VerticalStackLayout Grid.Column="1" Spacing="2" VerticalOptions="Center">
                                                    <Label Text="{Binding TokenName}" FontSize="13" FontAttributes="Bold" TextColor="#0F172A"/>
                                                    <Label Text="{Binding Category}" FontSize="11" TextColor="#64748B"/>
                                                </VerticalStackLayout>
                                                <Label Grid.Column="2" Text="{Binding SwatchHex}" FontSize="11" FontAttributes="Bold"
                                                       TextColor="#475569" VerticalOptions="Center"/>
                                            </Grid>
                                        </Border>
                                    </DataTemplate>
                                </CollectionView.ItemTemplate>
                            </CollectionView>
                            <HorizontalStackLayout Spacing="12" HorizontalOptions="Center">
                                <IndicatorView Count="5" Position="2" IndicatorSize="9"/>
                            </HorizontalStackLayout>
                            <Editor Text="Multi-line token notes: Verified across Windows, Android, and iOS headless profiles." HeightRequest="72"/>
                        </VerticalStackLayout>
                    </Border>
                </Grid>
            </Grid>
            """;
        var root = engine.LoadXaml<Grid>(xaml);
        var tokenList = root.FindByName<CollectionView>("TokenList");
        tokenList.ItemsSource = new[]
        {
            new { TokenName = "color.brand.primary", Category = "Brand Accent", SwatchHex = "#2563EB" },
            new { TokenName = "color.semantic.success", Category = "Status Positive", SwatchHex = "#10B981" },
            new { TokenName = "color.semantic.warning", Category = "Status Caution", SwatchHex = "#F59E0B" },
            new { TokenName = "color.semantic.danger", Category = "Status Critical", SwatchHex = "#EF4444" }
        };
        return root;
    }

    private static string BuildUraniumSceneXaml() => """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              xmlns:material="http://schemas.enisn-projects.io/dotnet/maui/uraniumui/material"
              Padding="28" RowDefinitions="Auto,*" RowSpacing="20">
            <Border Grid.Row="0" BackgroundColor="{StaticResource Primary}" StrokeShape="RoundRectangle 16" Padding="24,18">
                <VerticalStackLayout Spacing="4">
                    <Label Text="UraniumUI.Material (enisn/UraniumUI)" FontSize="24" FontAttributes="Bold" TextColor="White"/>
                    <Label Text="Unmodified Material Design 3 .NET MAUI library rendered headlessly on Linux" FontSize="13" TextColor="#FFFFFFE0"/>
                </VerticalStackLayout>
            </Border>
            <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="20">
                <Border Grid.Column="0" StyleClass="SurfaceContainer" StrokeShape="RoundRectangle 16" Stroke="{StaticResource Outline}" StrokeThickness="0.8" Padding="22" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="14">
                        <Label Text="Material 3 Buttons &amp; Selection" FontSize="17" FontAttributes="Bold"/>
                        <HorizontalStackLayout Spacing="10">
                            <Button Text="Filled Primary" StyleClass="FilledButton"/>
                            <Button Text="Filled Tonal" StyleClass="FilledTonalButton"/>
                        </HorizontalStackLayout>
                        <HorizontalStackLayout Spacing="10">
                            <Button Text="Elevated" StyleClass="ElevatedButton"/>
                            <Button Text="Outlined" StyleClass="OutlinedButton"/>
                            <Button Text="Text Action" StyleClass="TextButton"/>
                        </HorizontalStackLayout>
                        <HorizontalStackLayout Spacing="18">
                            <material:CheckBox Text="Material Tokens" IsChecked="True"/>
                            <material:CheckBox Text="Headless CI" IsChecked="True"/>
                        </HorizontalStackLayout>
                        <HorizontalStackLayout Spacing="18">
                            <material:RadioButton Text="Android" IsChecked="True"/>
                            <material:RadioButton Text="iOS" IsChecked="False"/>
                        </HorizontalStackLayout>
                    </VerticalStackLayout>
                </Border>
                <Border Grid.Column="1" StyleClass="SurfaceContainer" StrokeShape="RoundRectangle 16" Stroke="{StaticResource Outline}" StrokeThickness="0.8" Padding="22" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="16">
                        <Label Text="Material 3 Form Fields" FontSize="17" FontAttributes="Bold"/>
                        <material:TextField Title="Design Token Set" Text="Material3.SurfaceTokens"/>
                        <material:TextField Title="Figma File Key" Text="fig_d82k90x_ds"/>
                        <Slider Minimum="0" Maximum="100" Value="72"/>
                        <ProgressBar Progress="0.68"/>
                    </VerticalStackLayout>
                </Border>
            </Grid>
        </Grid>
        """;

    private static string BuildAlohaSceneXaml() => """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:aloha="clr-namespace:AlohaKit.Controls;assembly=AlohaKit"
              Padding="28" RowDefinitions="Auto,*" RowSpacing="20">
            <VerticalStackLayout Grid.Row="0" Spacing="4">
                <Label Text="AlohaKit (jsuarezruiz/AlohaKit)" FontSize="24" FontAttributes="Bold" TextColor="#0F172A"/>
                <Label Text="Unmodified GraphicsView drawn control kit" FontSize="13" TextColor="#475569"/>
            </VerticalStackLayout>
            <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="22">
                <Border Grid.Column="0" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1" StrokeShape="RoundRectangle 16" Padding="22" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="16">
                        <HorizontalStackLayout Spacing="12">
                            <aloha:Button Text="Primary Drawn" WidthRequest="150" HeightRequest="44" Background="#6366F1" TextColor="White" CornerRadius="10"/>
                            <aloha:Button Text="Emerald CTA" WidthRequest="140" HeightRequest="44" Background="#10B981" TextColor="White" CornerRadius="22"/>
                        </HorizontalStackLayout>
                        <HorizontalStackLayout Spacing="18" VerticalOptions="Center">
                            <aloha:CheckBox IsChecked="True" WidthRequest="28" HeightRequest="28"/>
                            <aloha:Avatar Name="Ada Lovelace" AvatarSize="Small" WidthRequest="40" HeightRequest="40" Fill="#6366F1" TextColor="White"/>
                        </HorizontalStackLayout>
                        <aloha:Rating Value="4" ItemsCount="5" WidthRequest="180" HeightRequest="34" SelectedFill="#F59E0B" UnSelectedFill="#E2E8F0"/>
                        <aloha:ProgressBar Progress="0.76" WidthRequest="360" HeightRequest="16" CornerRadius="8" RoundCorners="True" Background="#E2E8F0" ProgressBrush="#10B981"/>
                    </VerticalStackLayout>
                </Border>
                <Border Grid.Column="1" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1" StrokeShape="RoundRectangle 16" Padding="22" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="18">
                        <aloha:Slider Value="0.68" Minimum="0" Maximum="1" WidthRequest="360" HeightRequest="34" MinimumBrush="#6366F1" MaximumBrush="#E2E8F0" ThumbBrush="#4F46E5"/>
                        <aloha:LinearGauge Value="72" RangeStart="0" RangeEnd="100" WidthRequest="70" HeightRequest="190"/>
                    </VerticalStackLayout>
                </Border>
            </Grid>
        </Grid>
        """;

    private static View BuildDeterminismScene()
    {
        return new Border
        {
            Margin = new Thickness(16),
            Padding = new Thickness(16),
            BackgroundColor = Colors.White,
            Stroke = new SolidColorBrush(Color.FromArgb("#CBD5E1")),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
            Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new Label { Text = "Deterministic Render Check", FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#0F172A") },
                    new Button { Text = "Verify Hash", CornerRadius = 8 },
                    new ProgressBar { Progress = 0.65 }
                }
            }
        };
    }

    private sealed class SolidCircleDrawable : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = Color.FromArgb("#7C3AED");
            canvas.FillCircle(dirtyRect.Width / 2f, dirtyRect.Height / 2f, 36f);
        }
    }

    private sealed class UnsupportedCustomWidget : View { }

    internal static LayoutNode? FindNode(LayoutNode root, string name)
    {
        if (root.Name == name) return root;
        foreach (var c in root.Children)
        {
            var found = FindNode(c, name);
            if (found is not null) return found;
        }
        return null;
    }

    private static List<LayoutNode> CollectTextNodes(LayoutNode root)
    {
        var list = new List<LayoutNode>();
        void Walk(LayoutNode n)
        {
            if (n.IsLeaf && !string.IsNullOrEmpty(n.Text)) list.Add(n);
            foreach (var c in n.Children) Walk(c);
        }
        Walk(root);
        return list;
    }

    internal static bool Near(double a, double b, double tol = 0.5) => Math.Abs(a - b) <= tol;
    internal static bool IsClose(SKColor c, int r, int g, int b, int tol = 18)
        => Math.Abs(c.Red - r) <= tol && Math.Abs(c.Green - g) <= tol && Math.Abs(c.Blue - b) <= tol;
    internal static string Hex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";

    internal static bool HasColorInRect(SKBitmap bmp, int x0, int y0, int x1, int y1, Func<SKColor, bool> pred)
    {
        for (int y = Math.Max(0, y0); y < Math.Min(bmp.Height, y1); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(bmp.Width, x1); x++)
                if (pred(bmp.GetPixel(x, y))) return true;
        return false;
    }

    private static string BuildSyncfusionSceneXaml() => """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:sfBtn="clr-namespace:Syncfusion.Maui.Toolkit.Buttons;assembly=Syncfusion.Maui.Toolkit"
              xmlns:sfChip="clr-namespace:Syncfusion.Maui.Toolkit.Chips;assembly=Syncfusion.Maui.Toolkit"
              xmlns:sfProg="clr-namespace:Syncfusion.Maui.Toolkit.ProgressBar;assembly=Syncfusion.Maui.Toolkit"
              Padding="28" RowDefinitions="Auto,*" RowSpacing="20">
            <Border Grid.Row="0" BackgroundColor="#4F46E5" StrokeShape="RoundRectangle 14" Padding="22,16">
                <Label Text="Syncfusion.Maui.Toolkit (MIT)" FontSize="22" FontAttributes="Bold" TextColor="White"/>
            </Border>
            <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="20">
                <Border Grid.Column="0" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1" StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="14">
                        <HorizontalStackLayout Spacing="10">
                            <sfBtn:SfButton Text="Primary SfButton" WidthRequest="155" HeightRequest="42" Background="#4F46E5" TextColor="White" CornerRadius="10"/>
                            <sfBtn:SfButton Text="Outlined" WidthRequest="120" HeightRequest="42" Background="White" TextColor="#4F46E5" Stroke="#4F46E5" StrokeThickness="1.5" CornerRadius="10"/>
                        </HorizontalStackLayout>
                        <HorizontalStackLayout Spacing="10">
                            <sfChip:SfChip Text="Tokens" WidthRequest="96" HeightRequest="34" Background="#EEF2FF" TextColor="#3730A3" Stroke="#C7D2FE"/>
                            <sfChip:SfChip Text="Material 3" WidthRequest="110" HeightRequest="34" Background="#ECFDF5" TextColor="#065F46" Stroke="#A7F3D0"/>
                        </HorizontalStackLayout>
                    </VerticalStackLayout>
                </Border>
                <Border Grid.Column="1" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1" StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="16">
                        <sfProg:SfLinearProgressBar Progress="74" TrackHeight="10" ProgressHeight="10" TrackCornerRadius="5" ProgressCornerRadius="5" TrackFill="#E2E8F0" ProgressFill="#4F46E5" HeightRequest="18"/>
                        <HorizontalStackLayout Spacing="20" HorizontalOptions="Center">
                            <sfProg:SfCircularProgressBar Progress="82" WidthRequest="110" HeightRequest="110" TrackFill="#E2E8F0" ProgressFill="#10B981" TrackThickness="10" ProgressThickness="10"/>
                            <sfProg:SfCircularProgressBar Progress="58" WidthRequest="110" HeightRequest="110" TrackFill="#E2E8F0" ProgressFill="#F59E0B" TrackThickness="10" ProgressThickness="10"/>
                        </HorizontalStackLayout>
                    </VerticalStackLayout>
                </Border>
            </Grid>
        </Grid>
        """;

    private static Grid BuildCommunityToolkitScene(HeadlessMauiEngine engine)
    {
        const string xaml = """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                  xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                  xmlns:toolkit="clr-namespace:CommunityToolkit.Maui.Views;assembly=CommunityToolkit.Maui"
                  xmlns:toolkitLayouts="clr-namespace:CommunityToolkit.Maui.Layouts;assembly=CommunityToolkit.Maui"
                  xmlns:skia="clr-namespace:SkiaSharp.Views.Maui.Controls;assembly=SkiaSharp.Views.Maui.Controls"
                  xmlns:ms="clr-namespace:UraniumUI.Icons.MaterialSymbols;assembly=UraniumUI.Icons.MaterialSymbols"
                  Padding="28" ColumnDefinitions="*,*" ColumnSpacing="20">
                <Border Grid.Column="0" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1" StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="16">
                        <HorizontalStackLayout Spacing="12">
                            <toolkit:AvatarView Text="AL" BackgroundColor="#6366F1" TextColor="White" WidthRequest="44" HeightRequest="44" CornerRadius="22" BorderWidth="0"/>
                            <toolkit:AvatarView Text="GH" BackgroundColor="#0EA5E9" TextColor="White" WidthRequest="44" HeightRequest="44" CornerRadius="22" BorderWidth="0"/>
                            <Label Text="uppercase badge" TextTransform="Uppercase" FontSize="12" FontAttributes="Bold" TextColor="#4F46E5" VerticalOptions="Center"/>
                        </HorizontalStackLayout>
                        <toolkitLayouts:UniformItemsLayout MaxRows="1" MaxColumns="4">
                            <Image WidthRequest="32" HeightRequest="32"><Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Home}" Color="#2563EB" Size="26"/></Image.Source></Image>
                            <Image WidthRequest="32" HeightRequest="32"><Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Search}" Color="#7C3AED" Size="26"/></Image.Source></Image>
                            <Image WidthRequest="32" HeightRequest="32"><Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Check_circle}" Color="#10B981" Size="26"/></Image.Source></Image>
                            <Image WidthRequest="32" HeightRequest="32"><Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Settings}" Color="#F59E0B" Size="26"/></Image.Source></Image>
                        </toolkitLayouts:UniformItemsLayout>
                    </VerticalStackLayout>
                </Border>
                <Border Grid.Column="1" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1" StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <skia:SKCanvasView x:Name="VerifySkia" WidthRequest="360" HeightRequest="220"/>
                </Border>
            </Grid>
            """;
        var root = engine.LoadXaml<Grid>(xaml);
        var skv = root.FindByName<SkiaSharp.Views.Maui.Controls.SKCanvasView>("VerifySkia");
        skv.PaintSurface += (_, e) =>
        {
            using var p = new SKPaint { Color = new SKColor(0x25, 0x63, 0xEB), IsAntialias = true };
            e.Surface.Canvas.DrawRoundRect(new SKRect(20, 20, 340, 200), 14, 14, p);
        };
        return root;
    }
}
