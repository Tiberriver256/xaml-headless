using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MaterialDesignColors;
using MaterialDesignThemes.Wpf;
using SkiaSharp;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;
using XamlHeadless.Core;
using XamlHeadless.Wpf;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using ResourceDictionary = System.Windows.ResourceDictionary;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using Window = System.Windows.Window;

namespace XamlHeadless.Verification;

public static class WpfConformanceAndBenchmarks
{
    public static List<ConformanceResult> RunConformanceSuite(string tempDir)
    {
        var results = new List<ConformanceResult>();
        using var engine = new HeadlessWpfEngine();
        engine.LoadResourceDictionaries([]);

        // WPF-01: Grid Star/Pixel Layout Math
        {
            var opts = new HeadlessRenderOptions(400, 200, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, "#FFFFFF", WriteLayoutJson: false);
            var grid = (FrameworkElement)engine.ParseXaml("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="100"/>
                        <ColumnDefinition Width="*"/>
                        <ColumnDefinition Width="2*"/>
                    </Grid.ColumnDefinitions>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="60"/>
                        <RowDefinition Height="*"/>
                    </Grid.RowDefinitions>
                    <Border x:Name="Col0" Grid.Column="0" Grid.Row="0" Background="#EF4444"/>
                    <Border x:Name="Col1" Grid.Column="1" Grid.Row="0" Background="#10B981"/>
                    <Border x:Name="Col2" Grid.Column="2" Grid.Row="1" Background="#3B82F6"/>
                </Grid>
                """);
            var (_, tree) = engine.RenderElementWithTree("conf", "wpf01_grid", grid, opts, tempDir);
            var c0 = MauiConformanceAndBenchmarks.FindNode(tree, "Col0");
            var c1 = MauiConformanceAndBenchmarks.FindNode(tree, "Col1");
            var c2 = MauiConformanceAndBenchmarks.FindNode(tree, "Col2");
            bool ok = c0 is not null && c1 is not null && c2 is not null
                      && MauiConformanceAndBenchmarks.Near(c0.X, 0) && MauiConformanceAndBenchmarks.Near(c0.Width, 100) && MauiConformanceAndBenchmarks.Near(c0.Height, 60)
                      && MauiConformanceAndBenchmarks.Near(c1.X, 100) && MauiConformanceAndBenchmarks.Near(c1.Width, 100)
                      && MauiConformanceAndBenchmarks.Near(c2.X, 200) && MauiConformanceAndBenchmarks.Near(c2.Y, 60) && MauiConformanceAndBenchmarks.Near(c2.Width, 200) && MauiConformanceAndBenchmarks.Near(c2.Height, 140);
            results.Add(new("WPF-01", "WPF", "Grid Star/Pixel Layout Math", ok,
                $"Col0=({c0?.X},{c0?.Y} {c0?.Width}x{c0?.Height}), Col1=({c1?.X},{c1?.Width}), Col2=({c2?.X},{c2?.Y} {c2?.Width}x{c2?.Height})"));
        }

        // WPF-02: Border CornerRadius + Background + BorderBrush
        {
            var opts = new HeadlessRenderOptions(200, 120, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, "#FFFFFF", WriteLayoutJson: false);
            var fe = (FrameworkElement)engine.ParseXaml("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Margin="20">
                    <Border Background="#2563EB" BorderBrush="#DC2626" BorderThickness="4" CornerRadius="28"/>
                </Grid>
                """);
            var (art, _) = engine.RenderElementWithTree("conf", "wpf02_border", fe, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var center = bmp.GetPixel(100, 60);
            var corner = bmp.GetPixel(22, 22);
            var stroke = bmp.GetPixel(100, 21);
            bool ok = MauiConformanceAndBenchmarks.IsClose(center, 0x25, 0x63, 0xEB)
                      && MauiConformanceAndBenchmarks.IsClose(corner, 255, 255, 255)
                      && MauiConformanceAndBenchmarks.IsClose(stroke, 0xDC, 0x26, 0x26);
            results.Add(new("WPF-02", "WPF", "Border CornerRadius & Stroke", ok,
                $"center={MauiConformanceAndBenchmarks.Hex(center)}, corner={MauiConformanceAndBenchmarks.Hex(corner)}, stroke={MauiConformanceAndBenchmarks.Hex(stroke)}"));
        }

        // WPF-03: LinearGradientBrush Horizontal Ramp
        {
            var opts = new HeadlessRenderOptions(200, 100, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, "#FFFFFF", WriteLayoutJson: false);
            var fe = (FrameworkElement)engine.ParseXaml("""
                <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <Border.Background>
                        <LinearGradientBrush StartPoint="0,0.5" EndPoint="1,0.5">
                            <GradientStop Color="#FF0000" Offset="0.0"/>
                            <GradientStop Color="#0000FF" Offset="1.0"/>
                        </LinearGradientBrush>
                    </Border.Background>
                </Border>
                """);
            var (art, _) = engine.RenderElementWithTree("conf", "wpf03_gradient", fe, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var left = bmp.GetPixel(4, 50);
            var mid = bmp.GetPixel(100, 50);
            var right = bmp.GetPixel(195, 50);
            bool ok = left.Red > 220 && left.Blue < 35 && mid.Red > 90 && mid.Blue > 90 && right.Blue > 220 && right.Red < 35;
            results.Add(new("WPF-03", "WPF", "LinearGradientBrush Ramp", ok,
                $"left={MauiConformanceAndBenchmarks.Hex(left)}, mid={MauiConformanceAndBenchmarks.Hex(mid)}, right={MauiConformanceAndBenchmarks.Hex(right)}"));
        }

        // WPF-04: DropShadowEffect Rasterization
        {
            var opts = new HeadlessRenderOptions(200, 140, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, "#FFFFFF", WriteLayoutJson: false);
            var fe = (FrameworkElement)engine.ParseXaml("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Margin="30">
                    <Border Background="#FFFFFF" CornerRadius="8">
                        <Border.Effect>
                            <DropShadowEffect Color="Black" Direction="270" ShadowDepth="8" BlurRadius="14" Opacity="0.6"/>
                        </Border.Effect>
                    </Border>
                </Grid>
                """);
            var (art, _) = engine.RenderElementWithTree("conf", "wpf04_shadow", fe, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var below = bmp.GetPixel(100, 115);
            bool ok = below.Red < 245;
            results.Add(new("WPF-04", "WPF", "DropShadowEffect Rasterization", ok,
                $"pixelBelowCard={MauiConformanceAndBenchmarks.Hex(below)}"));
        }

        // WPF-05: Custom ControlTemplate Instantiation
        {
            var opts = new HeadlessRenderOptions(220, 80, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, "#FFFFFF", WriteLayoutJson: false);
            var fe = (FrameworkElement)engine.ParseXaml("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Margin="16">
                    <Button Content="Templated">
                        <Button.Template>
                            <ControlTemplate TargetType="Button">
                                <Border Background="#059669" CornerRadius="12" Padding="14,8">
                                    <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
                """);
            var (art, tree) = engine.RenderElementWithTree("conf", "wpf05_template", fe, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var px = bmp.GetPixel(30, 40);
            bool ok = MauiConformanceAndBenchmarks.IsClose(px, 0x05, 0x96, 0x69) && art.NodeCount >= 5;
            results.Add(new("WPF-05", "WPF", "Custom ControlTemplate & ContentPresenter", ok,
                $"fillPixel={MauiConformanceAndBenchmarks.Hex(px)}, visualTreeNodes={art.NodeCount}"));
        }

        // WPF-06: DynamicResource Live Theme Swap
        {
            var opts = new HeadlessRenderOptions(160, 80, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, "#FFFFFF", WriteLayoutJson: false);
            const string xaml = """
                <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                        Background="{DynamicResource SurfaceTokenBrush}"/>
                """;
            Application.Current.Resources["SurfaceTokenBrush"] = new SolidColorBrush(Color.FromRgb(0xFE, 0xF3, 0xC7));
            var (artL, _) = engine.RenderElementWithTree("conf", "wpf06_dyn_light", (FrameworkElement)engine.ParseXaml(xaml), opts, tempDir);
            Application.Current.Resources["SurfaceTokenBrush"] = new SolidColorBrush(Color.FromRgb(0x1E, 0x1B, 0x4B));
            var (artD, _) = engine.RenderElementWithTree("conf", "wpf06_dyn_dark", (FrameworkElement)engine.ParseXaml(xaml), opts, tempDir);

            using var bmpL = SKBitmap.Decode(artL.PngPath)!;
            using var bmpD = SKBitmap.Decode(artD.PngPath)!;
            var pxL = bmpL.GetPixel(80, 40);
            var pxD = bmpD.GetPixel(80, 40);
            bool ok = MauiConformanceAndBenchmarks.IsClose(pxL, 0xFE, 0xF3, 0xC7) && MauiConformanceAndBenchmarks.IsClose(pxD, 0x1E, 0x1B, 0x4B);
            results.Add(new("WPF-06", "WPF", "DynamicResource Live Theme Swap", ok,
                $"Light={MauiConformanceAndBenchmarks.Hex(pxL)}, Dark={MauiConformanceAndBenchmarks.Hex(pxD)}"));
        }

        // WPF-07: Bit-Exact SHA-256 Determinism (5 repeated renders)
        {
            var opts = new HeadlessRenderOptions(320, 160, 1.5, TargetTheme.Light, PlatformProfileKind.WpfWindows, "#F8FAFC", WritePng: false, WriteLayoutJson: false);
            const string xaml = """
                <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                        Margin="16" Padding="16" Background="White" BorderBrush="#CBD5E1" BorderThickness="1" CornerRadius="10">
                    <StackPanel>
                        <TextBlock Text="Deterministic WPF Check" FontSize="16" FontWeight="SemiBold" Margin="0,0,0,8"/>
                        <ProgressBar Value="68" Height="8"/>
                    </StackPanel>
                </Border>
                """;
            var hashes = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                var (art, _) = engine.RenderElementWithTree("conf", "wpf07_det", (FrameworkElement)engine.ParseXaml(xaml), opts, tempDir);
                hashes.Add(art.PixelSha256!);
            }
            bool ok = hashes.Distinct().Count() == 1;
            results.Add(new("WPF-07", "WPF", "Bit-Exact SHA-256 Pixel Determinism (5x)", ok,
                $"uniqueHashes={hashes.Distinct().Count()}, sha256={hashes[0]}"));
        }

        // WPF-08: Win32 P/Invoke Shim — ntdll!RtlGetVersion & user32!GetDpiForWindow
        {
            Win32HeadlessShim.Configure(1040, 620, 1.5, isDark: false);
            var osInfo = new OsVersionInfoW { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<OsVersionInfoW>() };
            int ntStatus = RtlGetVersion(ref osInfo);
            uint dpi = GetDpiForWindow(new nint(0x30001));
            bool ok = ntStatus == 0 && osInfo.Major == 10 && osInfo.Build >= 22631 && dpi == 144;
            results.Add(new("WPF-08", "WPF", "Win32 Shim: ntdll!RtlGetVersion & GetDpiForWindow", ok,
                $"Win={osInfo.Major}.{osInfo.Minor}.{osInfo.Build}, dpi={dpi}"));
        }

        // WPF-09: Win32 P/Invoke Shim — dwmapi!DwmSetWindowAttribute (Mica) & uxtheme!#135
        {
            Win32HeadlessShim.Configure(400, 200, 1.0, isDark: false);
            int micaVal = 2; // DWMSBT_MAINWINDOW (Mica)
            int hr = DwmSetWindowAttribute(new nint(0x30001), 38, ref micaVal, 4);
            int prevMode = UxThemeSetPreferredAppMode(2);
            var st = Win32HeadlessShim.GetState();
            bool ok = hr == 0 && st.DwmBackdropType == 2 && st.PreferredAppMode == 2 && prevMode >= 0;
            results.Add(new("WPF-09", "WPF", "Win32 Shim: dwmapi!DwmSetWindowAttribute & uxtheme!#135", ok,
                $"hr=0x{hr:X}, backdrop={st.DwmBackdropType}, uxthemeAppMode={st.PreferredAppMode}"));
        }

        // WPF-10: Open WPF Popup Overlay Compositing
        {
            var opts = new HeadlessRenderOptions(260, 180, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, BackgroundHex: "#FFFFFF", WriteLayoutJson: false);
            var fe = (FrameworkElement)engine.ParseXaml("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Margin="16">
                    <StackPanel>
                        <Border x:Name="Anchor" Height="30" Background="#E2E8F0"/>
                        <Popup IsOpen="True" PlacementTarget="{Binding ElementName=Anchor}" Placement="Bottom" VerticalOffset="4">
                            <Border Width="140" Height="50" Background="#10B981"/>
                        </Popup>
                    </StackPanel>
                </Grid>
                """);
            var (art, _) = engine.RenderElementWithTree("conf", "wpf10_popup", fe, opts, tempDir);
            using var bmp = SKBitmap.Decode(art.PngPath)!;
            var popupPx = bmp.GetPixel(60, 72); // inside green composited Popup below Anchor (y=16+30+4=50..100)
            bool ok = MauiConformanceAndBenchmarks.IsClose(popupPx, 0x10, 0xB9, 0x81);
            results.Add(new("WPF-10", "WPF", "Open WPF Popup Overlay Compositing", ok,
                $"compositedPopupPixel={MauiConformanceAndBenchmarks.Hex(popupPx)}"));
        }

        // WPF-11: Real WPF-UI FluentWindow Hosting + Intercepted DWM P/Invokes
        {
            LoadWpfUiResources(engine, TargetTheme.Light);
            int beforeCalls = Win32HeadlessShim.GetState().TotalCalls;
            var fw = (Window)engine.ParseXaml("""
                <ui:FluentWindow xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                 xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"
                                 WindowBackdropType="Mica" WindowCornerPreference="Round" ExtendsContentIntoTitleBar="True">
                    <ui:Card Margin="20" Padding="16"><TextBlock Text="FluentWindow Live"/></ui:Card>
                </ui:FluentWindow>
                """);
            var opts = new HeadlessRenderOptions(420, 220, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, WriteLayoutJson: false);
            var (art, _) = engine.RenderWindowWithTree("conf", "wpf11_fluentwin", fw, opts, tempDir);
            var st = Win32HeadlessShim.GetState();
            bool ok = art.NodeCount >= 10 && st.TotalCalls > beforeCalls && st.DwmCornerPreference == 2;
            results.Add(new("WPF-11", "WPF", "WPF-UI FluentWindow + Live DWM Interception", ok,
                $"nodes={art.NodeCount}, pinvokeCalls=+{st.TotalCalls - beforeCalls}, corners={st.DwmCornerPreference}"));
        }

        // WPF-12: Multi-Library Stress (MahApps.Metro + HandyControl + ModernWpfUI)
        {
            int loadedKits = 0;
            LoadMahAppsResources(engine, TargetTheme.Light);
            var mahArt = engine.RenderElement("conf", "wpf12_mah", (FrameworkElement)engine.ParseXaml("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:mah="http://metro.mahapps.com/winfx/xaml/controls" Margin="12">
                    <mah:Tile Title="MahApps" Count="42" Width="120" Height="80"/>
                </Grid>
                """), new HeadlessRenderOptions(200, 120, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, WriteLayoutJson: false), tempDir);
            if (mahArt.NodeCount > 5) loadedKits++;

            LoadHandyControlResources(engine);
            var hcArt = engine.RenderElement("conf", "wpf12_hc", (FrameworkElement)engine.ParseXaml("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:hc="https://handyorg.github.io/handycontrol" Margin="12">
                    <hc:CircleProgressBar Value="75" Width="80" Height="80"/>
                </Grid>
                """), new HeadlessRenderOptions(200, 120, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, WriteLayoutJson: false), tempDir);
            if (hcArt.NodeCount > 5) loadedKits++;

            LoadModernWpfResources(engine);
            var mwArt = engine.RenderElement("conf", "wpf12_mw", (FrameworkElement)engine.ParseXaml("""
                <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                      xmlns:uic="clr-namespace:ModernWpf.Controls;assembly=ModernWpf.Controls" Margin="12">
                    <uic:ToggleSwitch Header="WinUI 2" IsOn="True"/>
                </Grid>
                """), new HeadlessRenderOptions(200, 120, 1.0, TargetTheme.Light, PlatformProfileKind.WpfWindows, WriteLayoutJson: false), tempDir);
            if (mwArt.NodeCount > 5) loadedKits++;

            results.Add(new("WPF-12", "WPF", "Multi-Library Stress (MahApps + HandyControl + ModernWpf)", loadedKits == 3,
                $"kitsPassed={loadedKits}/3 (MahApps={mahArt.NodeCount}, Handy={hcArt.NodeCount}, ModernWpf={mwArt.NodeCount} nodes)"));
        }

        return results;
    }

    public static List<DiagnosticsReport> RunSceneDiagnostics(string outputRoot, string tempDir)
    {
        var reports = new List<DiagnosticsReport>();
        using var engine = new HeadlessWpfEngine();

        // 1. WPF-UI Fluent Light & Dark
        foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
        {
            LoadWpfUiResources(engine, theme);
            var opts = new HeadlessRenderOptions(1040, 620, 1.5, theme, PlatformProfileKind.WpfWindows, BackgroundHex: theme == TargetTheme.Dark ? "#202020" : "#F3F3F3");
            var root = (FrameworkElement)engine.ParseXaml(BuildWpfUiFluentXaml());
            var (art, tree) = engine.RenderElementWithTree("wpfui", "fluent_verify", root, opts, tempDir);
            var rep = VisualDiagnosticsAnalyzer.Analyze($"WPF-UI Fluent ({theme})", "WPF", "WpfWindows", tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, $"wpf_wpfui_fluent_{theme}.diagnostics.json"), rep);
            reports.Add(rep);
        }

        // 2. MaterialDesignInXAML Light & Dark
        foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
        {
            LoadMaterialResources(engine, theme);
            var opts = new HeadlessRenderOptions(1040, 620, 1.5, theme, PlatformProfileKind.WpfWindows, BackgroundHex: theme == TargetTheme.Dark ? "#121212" : "#FAFAFA");
            var root = (FrameworkElement)engine.ParseXaml(BuildMaterialXaml());
            var (art, tree) = engine.RenderElementWithTree("materialdesigninxaml", "material_verify", root, opts, tempDir);
            var rep = VisualDiagnosticsAnalyzer.Analyze($"MaterialDesignInXAML ({theme})", "WPF", "WpfWindows", tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, $"wpf_material_{theme}.diagnostics.json"), rep);
            reports.Add(rep);
        }

        // 3. MahApps.Metro Light & Dark
        foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
        {
            LoadMahAppsResources(engine, theme);
            var opts = new HeadlessRenderOptions(1040, 580, 1.5, theme, PlatformProfileKind.WpfWindows, BackgroundHex: theme == TargetTheme.Dark ? "#1E1E1E" : "#F5F5F5");
            var root = (FrameworkElement)engine.ParseXaml(BuildMahAppsXaml());
            var (art, tree) = engine.RenderElementWithTree("mahapps_metro", "metro_verify", root, opts, tempDir);
            var rep = VisualDiagnosticsAnalyzer.Analyze($"MahApps.Metro 3.0 ({theme})", "WPF", "WpfWindows", tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, $"wpf_mahapps_{theme}.diagnostics.json"), rep);
            reports.Add(rep);
        }

        // 4. HandyControl 3.5.1 Light
        {
            LoadHandyControlResources(engine);
            var opts = new HeadlessRenderOptions(1040, 560, 1.5, TargetTheme.Light, PlatformProfileKind.WpfWindows, BackgroundHex: "#F8FAFC");
            var root = (FrameworkElement)engine.ParseXaml(BuildHandyControlXaml());
            var (art, tree) = engine.RenderElementWithTree("handycontrol", "hc_verify", root, opts, tempDir);
            var rep = VisualDiagnosticsAnalyzer.Analyze("HandyControl 3.5.1 (Light)", "WPF", "WpfWindows", tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, "wpf_handycontrol_Light.diagnostics.json"), rep);
            reports.Add(rep);
        }

        // 5. ModernWpfUI 0.9.6 Light
        {
            LoadModernWpfResources(engine);
            var opts = new HeadlessRenderOptions(1040, 540, 1.5, TargetTheme.Light, PlatformProfileKind.WpfWindows, BackgroundHex: "#F3F3F3");
            var root = (FrameworkElement)engine.ParseXaml(BuildModernWpfXaml());
            var (art, tree) = engine.RenderElementWithTree("modernwpf", "winui2_verify", root, opts, tempDir);
            var rep = VisualDiagnosticsAnalyzer.Analyze("ModernWpfUI 0.9.6 (Light)", "WPF", "WpfWindows", tree, art.PngPath, opts.DpiScale);
            ArtifactSerializer.WriteDiagnosticsJson(System.IO.Path.Combine(outputRoot, "wpf_modernwpf_Light.diagnostics.json"), rep);
            reports.Add(rep);
        }

        return reports;
    }

    public static List<BenchmarkResult> RunBenchmarks(string tempDir)
    {
        var results = new List<BenchmarkResult>();
        using var engine = new HeadlessWpfEngine();
        LoadWpfUiResources(engine, TargetTheme.Light);

        string xaml = BuildWpfUiFluentXaml();
        var optsPng = new HeadlessRenderOptions(1040, 620, 1.5, TargetTheme.Light, PlatformProfileKind.WpfWindows, "#F3F3F3", WritePng: true, WriteLayoutJson: true);
        var optsRaw = optsPng with { WritePng = false, WriteLayoutJson = false };

        // 1. Before optimization: Ephemeral new Window() per render (PNG + JSON)
        {
            const int iters = 12;
            var coldRoot = (FrameworkElement)engine.ParseXaml(xaml);
            var (coldArt, _) = engine.RenderElementWithTree("bench", "wpf_ephem", coldRoot, optsPng, tempDir, reuseHostWindow: false);

            var samples = new List<RenderPhaseTimings>(iters);
            for (int i = 0; i < iters; i++)
            {
                var root = (FrameworkElement)engine.ParseXaml(xaml);
                var (art, _) = engine.RenderElementWithTree("bench", "wpf_ephem", root, optsPng, tempDir, reuseHostWindow: false);
                samples.Add(art.Timings!);
            }
            results.Add(MauiConformanceAndBenchmarks.Summarize("WPF-UI Fluent (Ephemeral Window + PNG + JSON)", "WPF", iters, 1560, 930, coldArt.NodeCount, coldArt.Timings!.TotalMs, samples,
                "Before optimization: creates & closes Window on every frame"));
        }

        // 2. After optimization: Warm reused _warmWindow (PNG + JSON)
        {
            const int iters = 15;
            var warmColdRoot = (FrameworkElement)engine.ParseXaml(xaml);
            var (coldArt, _) = engine.RenderElementWithTree("bench", "wpf_warm_png", warmColdRoot, optsPng, tempDir, reuseHostWindow: true);

            var samples = new List<RenderPhaseTimings>(iters);
            for (int i = 0; i < iters; i++)
            {
                var root = (FrameworkElement)engine.ParseXaml(xaml);
                var (art, _) = engine.RenderElementWithTree("bench", "wpf_warm_png", root, optsPng, tempDir, reuseHostWindow: true);
                samples.Add(art.Timings!);
            }
            results.Add(MauiConformanceAndBenchmarks.Summarize("WPF-UI Fluent (Warm Reused Window + PNG + JSON)", "WPF", iters, 1560, 930, coldArt.NodeCount, coldArt.Timings!.TotalMs, samples,
                "After optimization: reused headless Window + scratch pixel buffer"));
        }

        // 3. Warm reused _warmWindow — Fast CI Hash/Diff Mode (WritePng=false, WriteLayoutJson=false)
        {
            const int iters = 20;
            var samples = new List<RenderPhaseTimings>(iters);
            int nodes = 0;
            double firstMs = 0;
            for (int i = 0; i < iters; i++)
            {
                var root = (FrameworkElement)engine.ParseXaml(xaml);
                var (art, _) = engine.RenderElementWithTree("bench", "wpf_warm_raw", root, optsRaw, tempDir, reuseHostWindow: true);
                if (i == 0) firstMs = art.Timings!.TotalMs;
                samples.Add(art.Timings!);
                nodes = art.NodeCount;
            }
            results.Add(MauiConformanceAndBenchmarks.Summarize("WPF-UI Fluent (Warm Reused Window CI Hash Mode)", "WPF", iters, 1560, 930, nodes, firstMs, samples,
                "Full MILCore raster + SHA-256 pixel hash, skipping disk PNG/JSON"));
        }

        return results;
    }

    private static void LoadWpfUiResources(HeadlessWpfEngine engine, TargetTheme theme)
    {
        var appTheme = theme == TargetTheme.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        var accent = Color.FromRgb(0x00, 0x78, 0xD4);
        var light1 = Color.FromRgb(0x4C, 0xC2, 0xFF);
        var light2 = Color.FromRgb(0x60, 0xCD, 0xFF);
        var dark1 = Color.FromRgb(0x00, 0x5A, 0x9E);
        var accentDict = new ResourceDictionary
        {
            ["SystemAccentColor"] = accent,
            ["SystemAccentColorPrimary"] = theme == TargetTheme.Dark ? light1 : accent,
            ["SystemAccentColorSecondary"] = theme == TargetTheme.Dark ? light2 : dark1,
            ["SystemAccentColorTertiary"] = dark1,
            ["SystemAccentColorBrush"] = new SolidColorBrush(accent),
            ["SystemAccentColorPrimaryBrush"] = new SolidColorBrush(theme == TargetTheme.Dark ? light1 : accent),
            ["SystemAccentColorSecondaryBrush"] = new SolidColorBrush(theme == TargetTheme.Dark ? light2 : dark1),
            ["SystemAccentColorTertiaryBrush"] = new SolidColorBrush(dark1),
        };
        engine.LoadResourceDictionaries([accentDict]);
        foreach (var key in accentDict.Keys)
            Application.Current.Resources[key] = accentDict[key];
        Application.Current.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = appTheme });
        Application.Current.Resources.MergedDictionaries.Add(new ControlsDictionary());
        ApplicationAccentColorManager.Apply(accent, appTheme);
    }

    private static void LoadMaterialResources(HeadlessWpfEngine engine, TargetTheme theme)
    {
        var bundledTheme = new BundledTheme
        {
            BaseTheme = theme == TargetTheme.Dark ? BaseTheme.Dark : BaseTheme.Light,
            PrimaryColor = PrimaryColor.DeepPurple,
            SecondaryColor = SecondaryColor.Lime
        };
        var mdDefaults = new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign2.Defaults.xaml")
        };
        engine.LoadResourceDictionaries([bundledTheme, mdDefaults]);
    }

    private static string BuildWpfUiFluentXaml() => """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"
              Margin="32">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>
            <StackPanel Grid.Row="0" Margin="0,0,0,24">
                <TextBlock Text="WPF-UI (lepoco/wpfui)" FontSize="26" FontWeight="SemiBold" Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>
                <TextBlock Text="Unmodified GitHub Fluent Design System rendered headlessly on Linux" FontSize="13" Margin="0,4,0,0" Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
            </StackPanel>
            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="20"/>
                    <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>
                <ui:Card Grid.Column="0" VerticalAlignment="Top" Padding="20">
                    <StackPanel>
                        <TextBlock Text="Actions &amp; Status" FontSize="16" FontWeight="SemiBold" Margin="0,0,0,14" Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>
                        <WrapPanel Margin="0,0,0,16">
                            <ui:Button Content="Primary Action" Appearance="Primary" Margin="0,0,8,8"/>
                            <ui:Button Content="Secondary" Appearance="Secondary" Margin="0,0,8,8"/>
                            <ui:Button Content="Success" Appearance="Success" Margin="0,0,8,8"/>
                            <ui:Button Content="Danger" Appearance="Danger" Margin="0,0,8,8"/>
                        </WrapPanel>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,12">
                            <ui:ToggleSwitch Content="Auto-Sync" IsChecked="True" Margin="0,0,16,0"/>
                            <CheckBox Content="Emit Dark Theme" IsChecked="True"/>
                        </StackPanel>
                        <Slider Minimum="0" Maximum="100" Value="68" Margin="0,4,0,12"/>
                        <ProgressBar Minimum="0" Maximum="100" Value="74" Height="6"/>
                    </StackPanel>
                </ui:Card>
                <ui:Card Grid.Column="2" VerticalAlignment="Top" Padding="20">
                    <StackPanel>
                        <TextBlock Text="Inputs &amp; Feedback" FontSize="16" FontWeight="SemiBold" Margin="0,0,0,14" Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>
                        <ui:TextBox Text="Acme Design Tokens v2" Margin="0,0,0,14"/>
                        <ComboBox SelectedIndex="0" Margin="0,0,0,14">
                            <ComboBoxItem Content="WPF (.NET 10)"/>
                            <ComboBoxItem Content=".NET MAUI"/>
                        </ComboBox>
                        <ui:InfoBar Title="Headless Render Ready" Message="Measured and rasterized without a display server." Severity="Success" IsOpen="True" IsClosable="False"/>
                    </StackPanel>
                </ui:Card>
            </Grid>
        </Grid>
        """;

    private static string BuildMaterialXaml() => """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:materialDesign="http://materialdesigninxaml.net/winfx/xaml/themes"
              Margin="32"
              TextElement.Foreground="{DynamicResource MaterialDesign.Brush.Foreground}">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>
            <materialDesign:ColorZone Grid.Row="0" Mode="PrimaryMid" Padding="20,16" CornerRadius="8" Margin="0,0,0,22">
                <StackPanel>
                    <TextBlock Text="MaterialDesignInXAML Toolkit" FontSize="24" FontWeight="Medium"/>
                    <TextBlock Text="Unmodified MaterialDesignThemes.Wpf NuGet binary rendered headlessly" FontSize="13" Opacity="0.88" Margin="0,4,0,0"/>
                </StackPanel>
            </materialDesign:ColorZone>
            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="20"/>
                    <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>
                <materialDesign:Card Grid.Column="0" Padding="20" UniformCornerRadius="10" VerticalAlignment="Top">
                    <StackPanel>
                        <WrapPanel Margin="0,0,0,14">
                            <Button Style="{StaticResource MaterialDesignRaisedButton}" Content="RAISED PRIMARY" Margin="0,0,10,10"/>
                            <Button Style="{StaticResource MaterialDesignOutlinedButton}" Content="OUTLINED" Margin="0,0,10,10"/>
                            <materialDesign:Chip Content="Headless WPF" IsDeletable="True" Margin="0,0,8,8"/>
                        </WrapPanel>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,14">
                            <CheckBox Style="{StaticResource MaterialDesignCheckBox}" Content="Material Check" IsChecked="True" Margin="0,0,16,0"/>
                            <ToggleButton Style="{StaticResource MaterialDesignSwitchToggleButton}" IsChecked="True"/>
                        </StackPanel>
                        <ProgressBar Value="62" Height="6"/>
                    </StackPanel>
                </materialDesign:Card>
                <materialDesign:Card Grid.Column="2" Padding="20" UniformCornerRadius="10" VerticalAlignment="Top">
                    <StackPanel>
                        <TextBox Style="{StaticResource MaterialDesignOutlinedTextBox}" materialDesign:HintAssist.Hint="Component Name" Text="PrimaryButton" Margin="0,0,0,18"/>
                        <TextBox Style="{StaticResource MaterialDesignFilledTextBox}" materialDesign:HintAssist.Hint="Figma Node ID" Text="142:8841" Margin="0,0,0,18"/>
                        <Slider Minimum="0" Maximum="100" Value="45"/>
                    </StackPanel>
                </materialDesign:Card>
            </Grid>
        </Grid>
        """;

    private static void LoadMahAppsResources(HeadlessWpfEngine engine, TargetTheme theme)
    {
        string themeFile = theme == TargetTheme.Dark ? "Dark.Crimson.xaml" : "Light.Blue.xaml";
        engine.LoadResourceDictionaries([
            new ResourceDictionary { Source = new Uri("pack://application:,,,/MahApps.Metro;component/Styles/Controls.xaml") },
            new ResourceDictionary { Source = new Uri("pack://application:,,,/MahApps.Metro;component/Styles/Fonts.xaml") },
            new ResourceDictionary { Source = new Uri($"pack://application:,,,/MahApps.Metro;component/Styles/Themes/{themeFile}") }
        ]);
    }

    private static void LoadHandyControlResources(HeadlessWpfEngine engine)
    {
        engine.LoadResourceDictionaries([
            new ResourceDictionary { Source = new Uri("pack://application:,,,/HandyControl;component/Themes/SkinDefault.xaml") },
            new ResourceDictionary { Source = new Uri("pack://application:,,,/HandyControl;component/Themes/Theme.xaml") }
        ]);
    }

    private static void LoadModernWpfResources(HeadlessWpfEngine engine)
    {
        var accent = Color.FromRgb(0x00, 0x78, 0xD4);
        var accentBrush = new SolidColorBrush(accent);
        accentBrush.Freeze();
        ModernWpf.ThemeManager.Current.ApplicationTheme = ModernWpf.ApplicationTheme.Light;
        ModernWpf.ThemeManager.Current.AccentColor = accent;
        engine.LoadResourceDictionaries([
            new ModernWpf.ThemeResources(),
            new ModernWpf.Controls.XamlControlsResources()
        ]);
        Application.Current.Resources["SystemAccentColor"] = accent;
        Application.Current.Resources["SystemControlHighlightAccentBrush"] = accentBrush;
        Application.Current.Resources["SystemControlBackgroundAccentBrush"] = accentBrush;
        Application.Current.Resources["SystemControlForegroundAccentBrush"] = accentBrush;
        Application.Current.Resources["AccentButtonBackground"] = accentBrush;
        Application.Current.Resources["ToggleSwitchFillOn"] = accentBrush;
        Application.Current.Resources["CheckBoxCheckBackgroundFillChecked"] = accentBrush;
        Application.Current.Resources["RadioButtonOuterEllipseCheckedStroke"] = accentBrush;
        Application.Current.Resources["SliderTrackValueFill"] = accentBrush;
        Application.Current.Resources["SliderThumbBackground"] = accentBrush;
        Application.Current.Resources["ProgressBarForeground"] = accentBrush;
        Application.Current.Resources["ProgressRingForeground"] = accentBrush;
    }

    private static string BuildMahAppsXaml() => """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:mah="http://metro.mahapps.com/winfx/xaml/controls"
              Margin="28" TextElement.Foreground="{DynamicResource MahApps.Brushes.ThemeForeground}">
            <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="20"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
            <StackPanel Grid.Column="0">
                <WrapPanel Margin="0,0,0,12">
                    <Button Content="Accent Action" Style="{DynamicResource MahApps.Styles.Button.Square.Accent}" Margin="0,0,10,8" Padding="14,6"/>
                    <mah:Badged Badge="7" Margin="0,2,10,8"><Button Content="Updates" Padding="14,6"/></mah:Badged>
                </WrapPanel>
                <mah:ToggleSwitch Header="Auto Sync" IsOn="True" Margin="0,0,0,12"/>
                <StackPanel Orientation="Horizontal" Margin="0,0,0,12">
                    <mah:Tile Title="Tokens" Count="142" Width="130" Height="90" Margin="0,0,10,0"/>
                    <mah:Tile Title="Themes" Count="8" Width="130" Height="90" Background="#0F766E"/>
                </StackPanel>
                <mah:MetroProgressBar Value="68" Minimum="0" Maximum="100" Height="8"/>
            </StackPanel>
            <StackPanel Grid.Column="2">
                <TextBox Text="MahApps.DesignSystem" Margin="0,0,0,12"/>
                <mah:NumericUpDown Value="24" Minimum="0" Maximum="100" Margin="0,0,0,14"/>
                <mah:RangeSlider Minimum="0" Maximum="100" LowerValue="20" UpperValue="80"/>
            </StackPanel>
        </Grid>
        """;

    private static string BuildHandyControlXaml() => """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:hc="https://handyorg.github.io/handycontrol" Margin="28">
            <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="20"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
            <StackPanel Grid.Column="0">
                <WrapPanel Margin="0,0,0,12">
                    <Button Content="Primary" Style="{StaticResource ButtonPrimary}" Margin="0,0,8,8"/>
                    <Button Content="Success" Style="{StaticResource ButtonSuccess}" Margin="0,0,8,8"/>
                    <hc:Shield Subject="Engine" Status="Passing" Color="#10B981" Margin="0,0,10,6"/>
                </WrapPanel>
                <hc:StepBar StepIndex="2">
                    <hc:StepBarItem Content="Parse"/><hc:StepBarItem Content="Layout"/><hc:StepBarItem Content="Raster"/>
                </hc:StepBar>
            </StackPanel>
            <StackPanel Grid.Column="2">
                <hc:SearchBar Text="Design Tokens" Style="{StaticResource SearchBarPlus}" Margin="0,0,0,14"/>
                <StackPanel Orientation="Horizontal" Margin="0,0,0,14">
                    <hc:CircleProgressBar Value="78" Width="88" Height="88" Margin="0,0,18,0"/>
                    <hc:Rate Value="4.5" AllowHalf="True" VerticalAlignment="Center"/>
                </StackPanel>
                <hc:Pagination MaxPageCount="8" PageIndex="3" HorizontalAlignment="Left"/>
            </StackPanel>
        </Grid>
        """;

    private static string BuildModernWpfXaml() => """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:ui="http://schemas.modernwpf.com/2019"
              xmlns:uic="clr-namespace:ModernWpf.Controls;assembly=ModernWpf.Controls"
              Margin="28" ui:ThemeManager.RequestedTheme="Light">
            <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="20"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
            <StackPanel Grid.Column="0">
                <Button Content="Accent Button" Style="{StaticResource AccentButtonStyle}" HorizontalAlignment="Left" Margin="0,0,0,12"/>
                <uic:ToggleSwitch Header="Fluent Motion" IsOn="True" Margin="0,0,0,12"/>
                <CheckBox Content="WinUI CheckBox" IsChecked="True" Margin="0,0,0,12"/>
                <ProgressBar Value="72" Minimum="0" Maximum="100"/>
            </StackPanel>
            <StackPanel Grid.Column="2">
                <TextBox ui:ControlHelper.Header="Package" Text="ModernWpf.Controls" Margin="0,0,0,12"/>
                <uic:NumberBox Header="Radius" Value="8" SpinButtonPlacementMode="Inline"/>
            </StackPanel>
        </Grid>
        """;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct OsVersionInfoW
    {
        public uint Size;
        public uint Major;
        public uint Minor;
        public uint Build;
        public uint PlatformId;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 128)]
        public string CsdVersion;
    }

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    private static extern int RtlGetVersion(ref OsVersionInfoW versionInfo);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, uint attr, ref int value, uint size);

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern int UxThemeSetPreferredAppMode(int mode);
}
