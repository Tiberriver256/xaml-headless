using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using SkiaSharp;
using XamlHeadless.Core;
using XamlHeadless.Maui;
using XamlHeadless.Verification;
using XamlHeadless.Wpf;
using Xunit;

namespace XamlHeadless.Tests;

[Collection("HeadlessSerial")]
public sealed class DeepCoverageTests : IDisposable
{
    private readonly string _tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xaml_headless_deep_" + Guid.NewGuid().ToString("N")[..8]);

    public DeepCoverageTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    public interface ITestTextMeasurer
    {
        Microsoft.Maui.Graphics.Size MeasureText(string text, float fontSize);
        Microsoft.Maui.Graphics.Size MeasureTextWrapped(string text, double maxWidth, float fontSize, FontAttributes attrs, string family);
        Microsoft.Maui.Graphics.Size MeasureElement(string text, object textElement);
    }

    private sealed class FakeTextElement
    {
        public double FontSize => 16.0;
        public FontAttributes FontAttributes => FontAttributes.Bold;
        public string FontFamily => "Liberation Sans";
    }

    private sealed class CircleDrawable : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = Microsoft.Maui.Graphics.Colors.MediumPurple;
            canvas.FillCircle(dirtyRect.Width / 2f, dirtyRect.Height / 2f, 20f);
        }
    }

    private sealed class DirectDrawableView : ContentView, IDrawable
    {
        public string Text { get; set; } = "FallbackText";
        public Microsoft.Maui.Graphics.Color TextColor { get; set; } = Microsoft.Maui.Graphics.Colors.Navy;
        public string FontFamily { get; set; } = "Liberation Sans";
        public double FontSize { get; set; } = 14.0;
        public FontAttributes FontAttributes { get; set; } = FontAttributes.Bold;
        public string DrawingOrder { get; set; } = "BelowContent";

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = Microsoft.Maui.Graphics.Colors.LightSteelBlue;
            canvas.FillRectangle(dirtyRect);
            throw new NotImplementedException("Simulated multi-target bait DrawText");
        }
    }

    private sealed class DirectTextInputLayoutView : ContentView, IDrawable
    {
        public string Hint { get; set; } = "Floating Hint";
        public string DrawingOrder { get; set; } = "AboveContent";

        public void Draw(ICanvas canvas, RectF dirtyRect)
            => throw new NotImplementedException("Simulated TextInputLayout DrawText");
    }

    private sealed class EvenOddTemplateSelector(Microsoft.Maui.Controls.DataTemplate even, Microsoft.Maui.Controls.DataTemplate odd) : DataTemplateSelector
    {
        protected override Microsoft.Maui.Controls.DataTemplate OnSelectTemplate(object item, BindableObject container)
            => item is int n && n % 2 == 0 ? even : odd;
    }

    [Fact]
    public void Core_And_Diagnostics_CompleteContractCoverage()
    {
        // Cover all SnapshotMismatch and DiagnosticFinding properties
        var mismatch = new SnapshotMismatch("DS/S/W/L", "aaaa", "bbbb", 10, 12);
        Assert.Equal("DS/S/W/L", mismatch.Key);
        Assert.Equal("aaaa", mismatch.ExpectedSha256);
        Assert.Equal("bbbb", mismatch.ActualSha256);
        Assert.Equal(10, mismatch.ExpectedNodes);
        Assert.Equal(12, mismatch.ActualNodes);

        var finding = new DiagnosticFinding("DS003", FaultAttribution.DesignSystemOrXamlBug, "Error", "/Root/A", "Overlap", "Fix spacing");
        Assert.Equal("Error", finding.Severity);
        Assert.Equal("Overlap", finding.Message);
        Assert.Equal("Fix spacing", finding.SuggestedAction);

        // Cover VisualDiagnosticsAnalyzer Entry inner-line inset (lines 122-124)
        string pngPath = System.IO.Path.Combine(_tempDir, "entry_overlap.png");
        using (var bmp = new SKBitmap(300, 120))
        {
            bmp.Erase(SKColors.White);
            using var canvas = new SKCanvas(bmp);
            using var p = new SKPaint { Color = SKColors.Black };
            canvas.DrawRect(10, 10, 280, 100, p);
            using var fs = File.Create(pngPath);
            bmp.Encode(fs, SKEncodedImageFormat.Png, 100);
        }

        var entryRoot = new LayoutNode
        {
            Type = "Grid", Width = 300, Height = 120,
            Children =
            [
                new LayoutNode { Type = "Entry", Name = "E1", X = 20, Y = 20, Width = 180, Height = 44, FontSize = 14, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Hello" },
                new LayoutNode { Type = "Label", Name = "L1", X = 20, Y = 33, Width = 180, Height = 18, FontSize = 14, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Colliding" }
            ]
        };
        var rep = VisualDiagnosticsAnalyzer.Analyze("EntryOverlap", "MAUI", "Android", entryRoot, pngPath, 1.0);
        Assert.Contains(rep.Findings, f => f.Code == "DS003");

        // Cover CausalProfiler full-assembly audit (methodFilter: null) + all record properties
        var allAudits = CausalProfiler.AuditAssemblyIl(typeof(HeadlessRenderOptions).Assembly, methodFilter: null);
        Assert.NotEmpty(allAudits);
        var first = allAudits[0];
        Assert.Equal("XamlHeadless.Core", first.AssemblyName);
        Assert.False(string.IsNullOrEmpty(first.MethodName));
        Assert.True(first.IlBytes > 0);
        Assert.True(first.NewArrCount >= 0);
        Assert.True(first.CallVirtCount >= 0);

        Assert.Equal(2.0, MauiPlatformProfile.Ios.DefaultDpiScale);
        Assert.True(MauiPlatformProfile.Ios.SwitchHasFixedSize);

        var cp = new CausalPhaseProfile("Paint", 10.0, 50.0, 33.3, 30.0, 0.5);
        Assert.Equal("Paint", cp.Phase);
        Assert.Equal(10.0, cp.BaselineMeanMs);
        Assert.Equal(30.0, cp.MeasuredVirtualSpeedupAt50Pct);
        Assert.Equal(0.5, cp.CausalSensitivity);
    }

    [Fact]
    public void Maui_RuntimeServices_Fonts_Animations_Dispatcher_And_TextMeasurerProxy()
    {
        using var engine = new HeadlessMauiEngine();

        // Guard: LoadResourceDictionaries before ConfigureEnvironment throws
        Microsoft.Maui.Controls.Application.Current = null;
        Assert.Throws<InvalidOperationException>(() => engine.LoadResourceDictionaries([new Microsoft.Maui.Controls.ResourceDictionary()]));

        // Register real system font file + stream + directory
        string? sysFont = Directory.EnumerateFiles("/usr/share/fonts", "*.ttf", SearchOption.AllDirectories).FirstOrDefault();
        Assert.NotNull(sysFont);
        string fontDir = System.IO.Path.Combine(_tempDir, "fonts");
        Directory.CreateDirectory(fontDir);
        string copiedFont = System.IO.Path.Combine(fontDir, "MaterialSymbolsCustom.ttf");
        File.Copy(sysFont!, copiedFont);

        engine.Fonts.RegisterFontFile(copiedFont, "CustomAlias");
        engine.Fonts.RegisterFontFile(System.IO.Path.Combine(_tempDir, "missing.ttf"));
        using (var fs = File.OpenRead(copiedFont))
            engine.Fonts.RegisterFontStream(fs, "MaterialSymbolsOutlined", "MatOut");
        engine.Fonts.RegisterDirectory(fontDir);
        engine.Fonts.RegisterDirectory(null);
        engine.Fonts.RegisterAssemblyEmbeddedFonts();

        var winProfile = MauiPlatformProfile.Windows;
        Assert.NotNull(engine.Fonts.Resolve("CustomAlias", FontAttributes.None, winProfile));
        Assert.NotNull(engine.Fonts.Resolve("CustomAlias#Regular", FontAttributes.Bold | FontAttributes.Italic, winProfile));
        Assert.NotNull(engine.Fonts.Resolve("LiberationSans-Bold", FontAttributes.None, winProfile));
        Assert.NotNull(engine.Fonts.Resolve("LiberationSans-SemiBold", FontAttributes.None, winProfile));
        Assert.Null(engine.Fonts.ResolveImageFile(null));
        Assert.Null(engine.Fonts.ResolveImageFile(System.IO.Path.Combine(_tempDir, "missing.png")));

        var opts = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 520, 420, 1.5, TargetTheme.Light) with
        {
            FontDirectory = fontDir,
            SettleDelayMs = 5
        };
        engine.ConfigureEnvironment(opts);

        // Verify HeadlessDeviceInfo & HeadlessDeviceDisplay properties
        Assert.Equal("HeadlessVirtualDevice", DeviceInfo.Current.Model);
        Assert.Equal("XamlHeadless", DeviceInfo.Current.Manufacturer);
        Assert.Contains("Android", DeviceInfo.Current.Name);
        Assert.Equal("15.0", DeviceInfo.Current.VersionString);
        Assert.Equal(new Version(15, 0), DeviceInfo.Current.Version);
        Assert.Equal(DeviceIdiom.Phone, DeviceInfo.Current.Idiom);
        Assert.Equal(DeviceType.Virtual, DeviceInfo.Current.DeviceType);

        DeviceDisplay.Current.KeepScreenOn = true;
        Assert.True(DeviceDisplay.Current.KeepScreenOn);
        Assert.Equal(1.5, DeviceDisplay.Current.MainDisplayInfo.Density);

        // Verify HeadlessDispatcher & HeadlessDispatcherTimer
        var dispatcher = DispatcherProvider.Current.GetForCurrentThread()!;
        Assert.False(dispatcher.IsDispatchRequired);
        bool dispatched = false;
        Assert.True(dispatcher.Dispatch(() => dispatched = true));
        Assert.True(dispatched);
        bool delayed = false;
        Assert.True(dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(10), () => delayed = true));
        Assert.True(delayed);
        var timer = dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.IsRepeating = false;
        bool ticked = false;
        timer.Tick += (_, _) => ticked = true;
        timer.Start();
        Assert.True(timer.IsRunning);
        Assert.True(ticked);
        timer.Stop();
        Assert.False(timer.IsRunning);

        // Verify SkiaTextMeasurerProxy directly across all argument shapes
        var proxy = DispatchProxy.Create<ITestTextMeasurer, HeadlessMauiEngine.SkiaTextMeasurerProxy>();
        var raw = (HeadlessMauiEngine.SkiaTextMeasurerProxy)(object)proxy;
        Assert.Equal(Microsoft.Maui.Graphics.Size.Zero, proxy.MeasureText("uninitialized", 14f));
        raw.Configure(engine.Fonts, winProfile);

        var single = proxy.MeasureText("Hello World", 16f);
        Assert.True(single.Width > 30 && single.Height > 14);
        var empty = proxy.MeasureText("", 14f);
        Assert.Equal(0, empty.Width);
        var wrapped = proxy.MeasureTextWrapped("Word1 Word2 Word3 Word4 Word5 Word6", 60.0, 14f, FontAttributes.Bold, "Liberation Sans");
        Assert.True(wrapped.Height > single.Height);
        var elemMeasured = proxy.MeasureElement("ElementText", new FakeTextElement());
        Assert.True(elemMeasured.Width > 30);

        // Verify FadeTo animation + Loaded + GraphicsView + DirectDrawableView + FormattedText + DataTemplateSelector + LoadXaml + GoToVisualState
        var animatedBox = new BoxView { StyleId = "AnimBox", Color = Microsoft.Maui.Graphics.Colors.Orange, WidthRequest = 60, HeightRequest = 30, Opacity = 0.0 };
        animatedBox.Loaded += async (_, _) => await animatedBox.FadeToAsync(1.0, 200);

        var formatted = new Microsoft.Maui.Controls.Label { HorizontalTextAlignment = Microsoft.Maui.TextAlignment.Center, VerticalTextAlignment = Microsoft.Maui.TextAlignment.Center };
        var fsText = new FormattedString();
        fsText.Spans.Add(new Microsoft.Maui.Controls.Span { Text = "Red ", TextColor = Microsoft.Maui.Graphics.Colors.Red, BackgroundColor = Microsoft.Maui.Graphics.Colors.Yellow, TextDecorations = Microsoft.Maui.TextDecorations.Underline });
        fsText.Spans.Add(new Microsoft.Maui.Controls.Span { Text = "Strike", TextColor = Microsoft.Maui.Graphics.Colors.Blue, FontAttributes = FontAttributes.Bold, TextDecorations = Microsoft.Maui.TextDecorations.Strikethrough });
        formatted.FormattedText = fsText;

        var vsmBtn = engine.LoadXaml<Microsoft.Maui.Controls.Button>("""
            <Button xmlns="http://schemas.microsoft.com/dotnet/2021/maui" Text="VSM">
                <VisualStateManager.VisualStateGroups>
                    <VisualStateGroup Name="CommonStates">
                        <VisualState Name="PointerOver">
                            <VisualState.Setters>
                                <Setter Property="BackgroundColor" Value="#DC2626"/>
                            </VisualState.Setters>
                        </VisualState>
                    </VisualStateGroup>
                </VisualStateManager.VisualStateGroups>
            </Button>
            """);
        Assert.True(HeadlessMauiEngine.GoToVisualState(vsmBtn, "PointerOver"));

        var selector = new EvenOddTemplateSelector(
            new Microsoft.Maui.Controls.DataTemplate(() => new Microsoft.Maui.Controls.Label { Text = "Even" }),
            new Microsoft.Maui.Controls.DataTemplate(() => new Microsoft.Maui.Controls.Label { Text = "Odd" }));

        var root = new VerticalStackLayout
        {
            Padding = 12,
            Spacing = 8,
            Children =
            {
                animatedBox,
                formatted,
                vsmBtn,
                new GraphicsView { Drawable = new CircleDrawable(), WidthRequest = 60, HeightRequest = 60 },
                new DirectDrawableView { WidthRequest = 140, HeightRequest = 36 },
                new DirectTextInputLayoutView { WidthRequest = 160, HeightRequest = 44 },
                new CollectionView { HeightRequest = 70, ItemsSource = new[] { 0, 1 }, ItemTemplate = selector }
            }
        };

        var (art, _) = engine.RenderViewWithTree("Deep", "MauiFull", root, opts, _tempDir);
        Assert.True(File.Exists(art.PngPath));
        Assert.True(animatedBox.Opacity >= 0.99);
    }

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int TestDwmSetWindowAttribute(nint hwnd, int attr, ref int val, int size);

    [Fact]
    public void Wpf_DwmBackdrops_AllPopupPlacements_And_ResourceDictionaries()
    {
        var opts = HeadlessRenderOptions.ForWpf(480, 320, 1.0, TargetTheme.Dark);

        StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            var dict = new System.Windows.ResourceDictionary();
            dict["AccentBrush"] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3B, 0x82, 0xF6));
            engine.LoadResourceDictionaries([dict]);

            // Trigger Mica (2) + Rounded corners (2) via live Win32 shim
            int mica = 2;
            int round = 2;
            _ = TestDwmSetWindowAttribute(0x10001, 38, ref mica, 4);
            _ = TestDwmSetWindowAttribute(0x10001, 33, ref round, 4);

            var grad = new System.Windows.Media.LinearGradientBrush(
                System.Windows.Media.Colors.Indigo, System.Windows.Media.Colors.Teal, 45);
            var anchor = new System.Windows.Controls.Border
            {
                Width = 80,
                Height = 36,
                Background = grad,
                BorderBrush = System.Windows.Media.Brushes.White,
                CornerRadius = new System.Windows.CornerRadius(6),
                Margin = new System.Windows.Thickness(120, 100, 0, 0),
                Child = new System.Windows.Controls.TextBlock { Text = "Host", Foreground = System.Windows.Media.Brushes.White }
            };

            var panel = new System.Windows.Controls.Grid();
            panel.Children.Add(anchor);

            foreach (var mode in new[] { PlacementMode.Top, PlacementMode.Bottom, PlacementMode.Left, PlacementMode.Right, PlacementMode.Center })
            {
                panel.Children.Add(new Popup
                {
                    PlacementTarget = anchor,
                    Placement = mode,
                    IsOpen = true,
                    Child = new System.Windows.Controls.Border
                    {
                        Width = 48,
                        Height = 22,
                        Background = System.Windows.Media.Brushes.MediumSeaGreen,
                        Child = new System.Windows.Controls.TextBlock { Text = mode.ToString() }
                    }
                });
            }

            var art = engine.RenderElement("Deep", "WpfBackdropsAndPopups", panel, opts, _tempDir);
            Assert.True(File.Exists(art.PngPath));

            // Also cover Acrylic (3) on Light theme via RenderWindowWithTree
            int acrylic = 3;
            _ = TestDwmSetWindowAttribute(0x10001, 38, ref acrylic, 4);
            var lightWin = new System.Windows.Window
            {
                Background = System.Windows.Media.Brushes.Transparent,
                Content = new System.Windows.Controls.TextBlock { Text = "Acrylic Light" }
            };
            var (winArt, _) = engine.RenderWindowWithTree("Deep", "AcrylicLight", lightWin, opts.WithLightTheme().InCiHashMode(), _tempDir);
            Assert.False(string.IsNullOrEmpty(winArt.PixelSha256));
        });
    }
}
