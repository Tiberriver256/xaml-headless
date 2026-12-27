using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SkiaSharp;
using WpfNt.Platform;
using WpfNt.Platform.Headless;
using XamlHeadless.Core;

namespace XamlHeadless.Wpf;

/// <summary>
/// Transferable, high-performance headless WPF rendering engine backed by IceTeaGroup.WPF-NT.
/// Features:
///   - Global Win32 P/Invoke shim (user32, dwmapi, uxtheme, gdi32, shcore, ntdll, kernel32)
///   - Warm reusable headless Window hosting + DWM Mica/Acrylic backdrop compositing
///   - Deterministic virtual-time WPF TimeManager clock for Storyboards & VisualTransitions
///   - Open Popup overlay compositing (ComboBox dropdowns, PopupBox, Menus, ToolTips)
///   - Phase-level timing & allocation telemetry, zero-copy Skia PNG encoding, and LayoutNode JSON export
/// </summary>
public sealed class HeadlessWpfEngine : IDisposable
{
    private static bool _platformInitialized;
    private static HeadlessPlatform? _headless;
    private static readonly object InitLock = new();

    private static readonly Type? MediaContextType =
        typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext");
    private static readonly MethodInfo? MediaContextFromMethod =
        MediaContextType?.GetMethod("From", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, [typeof(Dispatcher)]);
    private static readonly MethodInfo? MediaContextUnregisterTargetMethod =
        MediaContextType?.GetMethod("UnregisterICompositionTarget", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly PropertyInfo? MediaContextTimeManagerProp =
        MediaContextType?.GetProperty("TimeManager", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly Type? TimeManagerType =
        typeof(Visual).Assembly.GetType("System.Windows.Media.Animation.TimeManager");
    private static readonly PropertyInfo? TimeManagerClockProp =
        TimeManagerType?.GetProperty("Clock", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly MethodInfo? TimeManagerGetNextTickNeededMethod =
        TimeManagerType?.GetMethod("GetNextTickNeeded", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);
    private static readonly MethodInfo? TimeManagerTickMethod =
        TimeManagerType?.GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);
    private static readonly MethodInfo? TimeManagerCleanupClocksMethod =
        TimeManagerType?.GetMethod("CleanupClocks", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);
    private static readonly Type? TestTimingClockType =
        typeof(Visual).Assembly.GetType("System.Windows.Media.Animation.TimeManager+TestTimingClock");
    private static readonly PropertyInfo? TestClockCurrentTimeProp =
        TestTimingClockType?.GetProperty("CurrentTime", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private Window? _warmWindow;
    private Border? _warmRootBorder;
    private RenderTargetBitmap? _pooledRtb;
    private int _pooledRtbW;
    private int _pooledRtbH;
    private double _pooledRtbDpi;
    private byte[]? _pixelScratch;
    private Color _cachedBgColor;
    private Brush? _cachedBgBrush;
    private bool _win32Configured;
    private int _cachedWin32W;
    private int _cachedWin32H;
    private double _cachedWin32Dpi;
    private bool _cachedWin32Dark;
    private int _warmW;
    private int _warmH;
    private Brush? _warmBgBrush;
    private bool _warmCornerNonZero;
    private object? _timeManager;
    private object? _virtualClock;
    private Action? _tmTickDelegate;
    private Action? _tmRaiseEventsDelegate;
    private Action? _tmCleanupClocksDelegate;
    private Func<TimeSpan>? _tmGetNextTickDelegate;
    private Action<TimeSpan>? _clockSetCurrentTimeDelegate;
    private TimeSpan _virtualClockTime = TimeSpan.FromSeconds(1);

    public HeadlessWpfEngine()
    {
        Win32HeadlessShim.Install();
        EnsurePlatformInitialized();
        EnsureApplication();
    }

    public void Dispose()
    {
        if (_warmRootBorder is not null)
            _warmRootBorder.Child = null;
        if (_warmWindow is not null)
        {
            _warmWindow.Close();
            _warmWindow = null;
            _warmRootBorder = null;
            _warmBgBrush = null;
            _warmW = 0;
            _warmH = 0;
            _warmCornerNonZero = false;
            PumpDispatcher();
        }
        _pooledRtb = null;
    }

    public static HeadlessPlatform EnsurePlatformInitialized()
    {
        lock (InitLock)
        {
            if (!_platformInitialized)
            {
                _headless = new HeadlessPlatform();
                PlatformServices.Use(_headless);
                _platformInitialized = true;
            }
            return _headless!;
        }
    }

    public Application EnsureApplication()
    {
        if (Application.Current is not null)
            return Application.Current;

        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };
        return app;
    }

    public void LoadResourceDictionaries(IEnumerable<ResourceDictionary> dictionaries)
    {
        if (_warmRootBorder is not null)
            _warmRootBorder.Child = null;
        var app = EnsureApplication();
        app.Resources.MergedDictionaries.Clear();
        app.Resources.Clear();
        foreach (var dict in dictionaries)
            app.Resources.MergedDictionaries.Add(dict);
    }

    public object ParseXaml(string xaml, Uri? baseUri = null)
    {
        EnsureApplication();
        if (baseUri is not null)
        {
            var ctx = new ParserContext { BaseUri = baseUri };
            using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xaml));
            return XamlReader.Load(ms, ctx);
        }
        return XamlReader.Parse(xaml);
    }

    private RenderTargetBitmap GetOrCreateRtb(int pixelWidth, int pixelHeight, double dpi)
    {
        if (_pooledRtb is not null && _pooledRtbW == pixelWidth && _pooledRtbH == pixelHeight && Math.Abs(_pooledRtbDpi - dpi) < 0.01)
        {
            _pooledRtb.Clear();
            return _pooledRtb;
        }

        _pooledRtb = new RenderTargetBitmap(pixelWidth, pixelHeight, dpi, dpi, PixelFormats.Pbgra32);
        _pooledRtbW = pixelWidth;
        _pooledRtbH = pixelHeight;
        _pooledRtbDpi = dpi;
        return _pooledRtb;
    }

    private static string ComputeSha256Hex16(ReadOnlySpan<byte> pixels)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.TryHashData(pixels, digest, out _);
        return Convert.ToHexStringLower(digest[..8]);
    }

    public List<(RenderArtifact Artifact, LayoutNode LayoutTree)> RenderThemePair(
        string designSystem,
        string sceneName,
        Func<TargetTheme, FrameworkElement> elementFactory,
        HeadlessRenderOptions baseOptions,
        string outputDirectory,
        Action<TargetTheme>? configureTheme = null)
    {
        baseOptions.Validate();
        var results = new List<(RenderArtifact, LayoutNode)>(2);
        foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
        {
            configureTheme?.Invoke(theme);
            var cellOptions = baseOptions with { Theme = theme };
            results.Add(RenderElementWithTree(designSystem, sceneName, elementFactory(theme), cellOptions, outputDirectory));
        }
        return results;
    }

    public (RenderArtifact Artifact, LayoutNode LayoutTree) RenderElementWithTree(
        string designSystem,
        string sceneName,
        FrameworkElement content,
        HeadlessRenderOptions options,
        string outputDirectory,
        bool reuseHostWindow = true)
    {
        var (artifact, tree) = RenderElementCore(designSystem, sceneName, content, options, outputDirectory, reuseHostWindow, extractLayoutTree: true);
        return (artifact, tree!);
    }

    public RenderArtifact RenderElement(
        string designSystem,
        string sceneName,
        FrameworkElement content,
        HeadlessRenderOptions options,
        string outputDirectory)
        => RenderElementCore(designSystem, sceneName, content, options, outputDirectory, reuseHostWindow: true, extractLayoutTree: options.WriteLayoutJson).Artifact;

    private (RenderArtifact Artifact, LayoutNode? LayoutTree) RenderElementCore(
        string designSystem,
        string sceneName,
        FrameworkElement content,
        HeadlessRenderOptions options,
        string outputDirectory,
        bool reuseHostWindow,
        bool extractLayoutTree)
    {
        options.Validate();
        EnsureApplication();
        bool isDark = options.Theme == TargetTheme.Dark;
        if (!_win32Configured
            || _cachedWin32W != options.Width
            || _cachedWin32H != options.Height
            || Math.Abs(_cachedWin32Dpi - options.DpiScale) > 0.0001
            || _cachedWin32Dark != isDark)
        {
            Win32HeadlessShim.Configure(options.Width, options.Height, options.DpiScale, isDark);
            _cachedWin32W = options.Width;
            _cachedWin32H = options.Height;
            _cachedWin32Dpi = options.DpiScale;
            _cachedWin32Dark = isDark;
            _win32Configured = true;
        }

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var totalSw = Stopwatch.StartNew();
        var phaseSw = Stopwatch.StartNew();

        Color bgColor = options.BackgroundHex is not null
            ? (Color)ColorConverter.ConvertFromString(options.BackgroundHex)
            : (isDark
                ? Color.FromRgb(0x18, 0x18, 0x1B)
                : Color.FromRgb(0xF8, 0xFA, 0xFC));

        Brush bgBrush;
        if (_cachedBgBrush is not null && _cachedBgColor == bgColor)
        {
            bgBrush = _cachedBgBrush;
        }
        else
        {
            var fresh = new SolidColorBrush(bgColor);
            fresh.Freeze();
            _cachedBgColor = bgColor;
            _cachedBgBrush = fresh;
            bgBrush = fresh;
        }

        Window window;
        Border rootContainer;
        bool ephemeralWindow = !reuseHostWindow;
        bool wasAlreadyMounted = false;
        bool hostSizeChanged = false;
        if (reuseHostWindow)
        {
            if (_warmWindow is null || _warmRootBorder is null)
            {
                _warmRootBorder = new Border
                {
                    Width = options.Width,
                    Height = options.Height,
                    Background = bgBrush,
                    Child = content
                };
                _warmWindow = new Window
                {
                    Width = options.Width,
                    Height = options.Height,
                    WindowStyle = WindowStyle.None,
                    ResizeMode = ResizeMode.NoResize,
                    Background = bgBrush,
                    Content = _warmRootBorder,
                    ShowInTaskbar = false
                };
                _warmWindow.Show();
                SuppressDuplicateWindowRasterization(_warmWindow);
                _warmW = options.Width;
                _warmH = options.Height;
                _warmBgBrush = bgBrush;
                _warmCornerNonZero = false;
                hostSizeChanged = true;
            }
            else
            {
                if (_warmW != options.Width)
                {
                    _warmRootBorder.Width = options.Width;
                    _warmWindow.Width = options.Width;
                    _warmW = options.Width;
                    hostSizeChanged = true;
                }
                if (_warmH != options.Height)
                {
                    _warmRootBorder.Height = options.Height;
                    _warmWindow.Height = options.Height;
                    _warmH = options.Height;
                    hostSizeChanged = true;
                }
                if (!ReferenceEquals(_warmBgBrush, bgBrush))
                {
                    _warmRootBorder.Background = bgBrush;
                    _warmWindow.Background = bgBrush;
                    _warmBgBrush = bgBrush;
                }
                if (_warmCornerNonZero)
                {
                    _warmRootBorder.CornerRadius = new CornerRadius(0);
                    _warmCornerNonZero = false;
                }
                if (ReferenceEquals(_warmRootBorder.Child, content))
                {
                    wasAlreadyMounted = true;
                }
                else
                {
                    _warmRootBorder.Child = null;
                    PumpDispatcher();
                    CleanupOrphanedClocks();
                    _warmRootBorder.Child = content;
                }
            }
            window = _warmWindow;
            rootContainer = _warmRootBorder;
        }
        else
        {
            if (_warmRootBorder is not null && ReferenceEquals(_warmRootBorder.Child, content))
                _warmRootBorder.Child = null;

            rootContainer = new Border
            {
                Width = options.Width,
                Height = options.Height,
                Background = bgBrush,
                Child = content
            };
            window = new Window
            {
                Width = options.Width,
                Height = options.Height,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                Background = bgBrush,
                Content = rootContainer,
                ShowInTaskbar = false
            };
            window.Show();
            SuppressDuplicateWindowRasterization(window);
            hostSizeChanged = true;
        }
        double setupMs = phaseSw.Elapsed.TotalMilliseconds;

        double layoutMs, animMs, paintMs, pngMs, jsonMs;
        int pixelWidth, pixelHeight;
        string pngPath = string.Empty;
        string jsonPath = string.Empty;
        string pixelHash;
        LayoutNode? layoutTree = null;
        int nodeCount;

        try
        {
            // Layout + Dispatcher settle (with MediaContext detached from host window, PumpDispatcher delivers
            // Loaded/bindings/DataTemplate work without triggering a redundant full-window software raster pass)
            phaseSw.Restart();
            if (!wasAlreadyMounted || hostSizeChanged)
            {
                if (!wasAlreadyMounted)
                    PumpDispatcher();
                var size = new Size(options.Width, options.Height);
                rootContainer.Measure(size);
                rootContainer.Arrange(new Rect(new Point(0, 0), size));
            }
            rootContainer.UpdateLayout();
            PumpDispatcher();

            // Check if library invoked DwmSetWindowAttribute / SetWindowCompositionAttribute for Mica/Acrylic backdrop
            var win32State = Win32HeadlessShim.GetState();
            if (win32State.DwmBackdropType is 2 or 3 or 4)
            {
                rootContainer.Background = CreateDwmBackdropBrush(win32State.DwmBackdropType, isDark);
                if (reuseHostWindow)
                    _warmBgBrush = null;
                if (win32State.DwmCornerPreference is 2 or 3)
                {
                    rootContainer.CornerRadius = new CornerRadius(win32State.DwmCornerPreference == 3 ? 4 : 8);
                    if (reuseHostWindow)
                        _warmCornerNonZero = true;
                }
                rootContainer.UpdateLayout();
            }
            layoutMs = phaseSw.Elapsed.TotalMilliseconds;

            // Deterministic virtual-time Storyboard / VisualTransition settle
            phaseSw.Restart();
            SettleWpfAnimations(rootContainer, options.VirtualAnimationFrames);
            animMs = phaseSw.Elapsed.TotalMilliseconds;

            // Rasterization via MILCore synchronous RenderTargetBitmap (pooled when dimensions match)
            phaseSw.Restart();
            pixelWidth = (int)Math.Round(options.Width * options.DpiScale);
            pixelHeight = (int)Math.Round(options.Height * options.DpiScale);
            double dpi = 96.0 * options.DpiScale;

            var rtb = GetOrCreateRtb(pixelWidth, pixelHeight, dpi);
            rtb.Render(rootContainer);

            int stride = pixelWidth * 4;
            int byteCount = stride * pixelHeight;
            if (_pixelScratch is null || _pixelScratch.Length < byteCount)
                _pixelScratch = new byte[byteCount];
            rtb.CopyPixels(_pixelScratch, stride, 0);

            // Composite any open WPF Popups (ComboBox dropdowns, PopupBox, Menus, ToolTips, Flyouts)
            var openPopups = FindOpenPopups(rootContainer);
            if (openPopups.Count > 0)
                CompositeOpenPopups(_pixelScratch, pixelWidth, pixelHeight, stride, options.DpiScale, rootContainer, openPopups);

            paintMs = phaseSw.Elapsed.TotalMilliseconds;

            // Pixel SHA-256 + PNG encode
            phaseSw.Restart();
            if (options.WritePng || options.WriteLayoutJson)
            {
                Directory.CreateDirectory(outputDirectory);
                string themeTag = isDark ? "dark" : "light";
                string safeName = SanitizeFileName($"{designSystem}_{sceneName}_{themeTag}");
                pngPath = Path.Combine(outputDirectory, $"{safeName}.png");
                jsonPath = Path.Combine(outputDirectory, $"{safeName}.layout.json");
            }

            pixelHash = ComputeSha256Hex16(_pixelScratch.AsSpan(0, byteCount));

            if (options.WritePng)
                EncodePbgra32ToPng(_pixelScratch, pixelWidth, pixelHeight, stride, pngPath);
            pngMs = phaseSw.Elapsed.TotalMilliseconds;

            // Layout JSON extraction (skip full tree allocation in CI hash mode when caller only needs RenderArtifact)
            phaseSw.Restart();
            if (extractLayoutTree || options.WriteLayoutJson)
            {
                layoutTree = ExtractLayoutTree(rootContainer, rootContainer);
                nodeCount = ArtifactSerializer.CountNodes(layoutTree);
                if (options.WriteLayoutJson)
                    ArtifactSerializer.WriteLayoutJson(jsonPath, layoutTree);
            }
            else
            {
                nodeCount = CountVisualTreeNodes(rootContainer);
            }
            jsonMs = phaseSw.Elapsed.TotalMilliseconds;
        }
        catch
        {
            if (!ephemeralWindow)
            {
                rootContainer.Child = null;
                try
                {
                    _warmWindow?.Close();
                    _warmWindow = null;
                    _warmRootBorder = null;
                    _warmBgBrush = null;
                    _warmW = 0;
                    _warmH = 0;
                    _warmCornerNonZero = false;
                    _pooledRtb = null;
                    PumpDispatcher();
                    CleanupOrphanedClocks();
                }
                catch { }
            }
            throw;
        }
        finally
        {
            if (ephemeralWindow)
            {
                window.Close();
                PumpDispatcher();
            }
        }

        totalSw.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        var timings = new RenderPhaseTimings(
            SetupMs: Math.Round(setupMs, 2),
            LayoutMs: Math.Round(layoutMs, 2),
            AnimationSettleMs: Math.Round(animMs, 2),
            PaintMs: Math.Round(paintMs, 2),
            PngEncodeMs: Math.Round(pngMs, 2),
            LayoutJsonMs: Math.Round(jsonMs, 2),
            TotalMs: Math.Round(totalSw.Elapsed.TotalMilliseconds, 2),
            AllocatedBytes: allocated
        );

        var artifact = new RenderArtifact(
            DesignSystem: designSystem,
            SceneName: sceneName,
            Framework: "WPF (WPF-NT Headless)",
            Profile: options.Profile.ToString(),
            Theme: options.Theme.ToString(),
            PixelWidth: pixelWidth,
            PixelHeight: pixelHeight,
            DpiScale: options.DpiScale,
            PngPath: pngPath,
            LayoutJsonPath: jsonPath,
            NodeCount: nodeCount,
            RenderTimeMs: totalSw.ElapsedMilliseconds,
            Timings: timings,
            PixelSha256: pixelHash
        );

        return (artifact, layoutTree);
    }

    private static void SuppressDuplicateWindowRasterization(Window window)
    {
        if (MediaContextUnregisterTargetMethod is null)
            return;
        try
        {
            var target = PresentationSource.FromVisual(window)?.CompositionTarget;
            if (target is not null)
                MediaContextUnregisterTargetMethod.Invoke(null, [Dispatcher.CurrentDispatcher, target]);
        }
        catch { }
    }

    private static int CountVisualTreeNodes(DependencyObject element)
    {
        int count = 1;
        int children = VisualTreeHelper.GetChildrenCount(element);
        for (int i = 0; i < children; i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is not null)
                count += CountVisualTreeNodes(child);
        }
        return count;
    }

    private static readonly MethodInfo? TimeManagerStopMethod =
        TimeManagerType?.GetMethod("Stop", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);
    private static readonly MethodInfo? TimeManagerStartMethod =
        TimeManagerType?.GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);
    private static readonly MethodInfo? TimeManagerRaiseEventsMethod =
        TimeManagerType?.GetMethod("RaiseEnqueuedEvents", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, Type.EmptyTypes);

    private void SettleWpfAnimations(FrameworkElement root, int virtualAnimationFrames)
    {
        if (virtualAnimationFrames <= 0
            || MediaContextFromMethod is null
            || MediaContextTimeManagerProp is null
            || TimeManagerClockProp is null
            || TimeManagerTickMethod is null
            || TestTimingClockType is null
            || TestClockCurrentTimeProp is null)
            return;

        if (_timeManager is null || _virtualClock is null)
        {
            var mc = MediaContextFromMethod.Invoke(null, [Dispatcher.CurrentDispatcher]);
            if (mc is null) return;
            var tm = MediaContextTimeManagerProp.GetValue(mc);
            if (tm is null) return;

            var existingClock = TimeManagerClockProp.GetValue(tm);
            if (existingClock is not null && existingClock.GetType() == TestTimingClockType)
            {
                _virtualClock = existingClock;
                if (TestClockCurrentTimeProp.GetValue(existingClock) is TimeSpan ts && ts > _virtualClockTime)
                    _virtualClockTime = ts;
            }
            else
            {
                var clock = Activator.CreateInstance(TestTimingClockType, nonPublic: true);
                if (clock is null) return;
                TestClockCurrentTimeProp.SetValue(clock, _virtualClockTime);
                TimeManagerStopMethod?.Invoke(tm, null);
                TimeManagerClockProp.SetValue(tm, clock);
                TimeManagerStartMethod?.Invoke(tm, null);
                _virtualClock = clock;
            }
            _timeManager = tm;
            _tmTickDelegate = TimeManagerTickMethod.CreateDelegate<Action>(tm);
            _tmRaiseEventsDelegate = TimeManagerRaiseEventsMethod?.CreateDelegate<Action>(tm);
            _tmCleanupClocksDelegate = TimeManagerCleanupClocksMethod?.CreateDelegate<Action>(tm);
            _tmGetNextTickDelegate = TimeManagerGetNextTickNeededMethod?.CreateDelegate<Func<TimeSpan>>(tm);
            var setTimeMethod = TestClockCurrentTimeProp.GetSetMethod(nonPublic: true);
            _clockSetCurrentTimeDelegate = setTimeMethod?.CreateDelegate<Action<TimeSpan>>(_virtualClock);
            TickTimeManager();
        }

        // Tick 1: activate any newly queued Storyboards / VisualTransitions
        _virtualClockTime += TimeSpan.FromMilliseconds(16);
        SetVirtualClockTime(_virtualClockTime);
        TickTimeManager();

        // Fast path: TimeManager.GetNextTickNeeded() returns negative (-1 ticks) when no animations need future ticks
        if (_tmGetNextTickDelegate is not null && _tmGetNextTickDelegate() < TimeSpan.Zero)
            return;

        // Tick 2: settle finite animations through the configured virtual frame window
        _virtualClockTime += TimeSpan.FromMilliseconds(virtualAnimationFrames * 16.6667);
        SetVirtualClockTime(_virtualClockTime);
        TickTimeManager();

        root.UpdateLayout();
        PumpDispatcher();
    }

    private void SetVirtualClockTime(TimeSpan time)
    {
        if (_clockSetCurrentTimeDelegate is not null)
            _clockSetCurrentTimeDelegate(time);
        else if (_virtualClock is not null)
            TestClockCurrentTimeProp?.SetValue(_virtualClock, time);
    }

    private void CleanupOrphanedClocks()
    {
        if (_tmCleanupClocksDelegate is not null)
            _tmCleanupClocksDelegate();
        else if (_timeManager is not null)
            TimeManagerCleanupClocksMethod?.Invoke(_timeManager, null);
    }

    private void TickTimeManager()
    {
        _tmTickDelegate?.Invoke();
        _tmRaiseEventsDelegate?.Invoke();
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }),
            null);
        Dispatcher.PushFrame(frame);
    }

    private static LayoutNode ExtractLayoutTree(DependencyObject element, Visual rootVisual)
    {
        double x = 0, y = 0, w = 0, h = 0, opacity = 1.0;
        bool isVisible = true;
        string? name = null;
        string? text = null;
        string? bg = null;
        string? fg = null;
        string? borderBrush = null;
        string? cornerRadius = null;
        string? fontFamily = null;
        double? fontSize = null;

        if (element is FrameworkElement fe)
        {
            name = string.IsNullOrEmpty(fe.Name) ? null : fe.Name;
            w = Math.Round(fe.ActualWidth, 2);
            h = Math.Round(fe.ActualHeight, 2);
            opacity = Math.Round(fe.Opacity, 3);
            isVisible = fe.Visibility == Visibility.Visible;
            try
            {
                var pt = fe.TransformToAncestor(rootVisual).Transform(new Point(0, 0));
                x = Math.Round(pt.X, 2);
                y = Math.Round(pt.Y, 2);
            }
            catch { }
        }

        switch (element)
        {
            case TextBlock tb:
                text = tb.Text;
                fg = BrushToString(tb.Foreground);
                bg = BrushToString(tb.Background);
                fontFamily = tb.FontFamily?.Source;
                fontSize = tb.FontSize;
                break;
            case TextBox tbox:
                text = tbox.Text;
                fg = BrushToString(tbox.Foreground);
                bg = BrushToString(tbox.Background);
                borderBrush = BrushToString(tbox.BorderBrush);
                fontFamily = tbox.FontFamily?.Source;
                fontSize = tbox.FontSize;
                break;
            case Border b:
                bg = BrushToString(b.Background);
                borderBrush = BrushToString(b.BorderBrush);
                cornerRadius = b.CornerRadius.ToString();
                break;
            case Control ctrl:
                bg = BrushToString(ctrl.Background);
                fg = BrushToString(ctrl.Foreground);
                borderBrush = BrushToString(ctrl.BorderBrush);
                fontFamily = ctrl.FontFamily?.Source;
                fontSize = ctrl.FontSize;
                if (ctrl is ContentControl cc && cc.Content is string s)
                    text = s;
                break;
            case Panel p:
                bg = BrushToString(p.Background);
                break;
        }

        var children = new List<LayoutNode>();
        int count = VisualTreeHelper.GetChildrenCount(element);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is not null)
                children.Add(ExtractLayoutTree(child, rootVisual));
        }

        bool isLeaf = children.Count == 0;
        return new LayoutNode
        {
            Type = element.GetType().Name,
            Name = name,
            X = x,
            Y = y,
            Width = w,
            Height = h,
            Opacity = opacity,
            IsVisible = isVisible,
            IsLeaf = isLeaf,
            PainterCategory = isLeaf ? "WpfMilCoreLeaf" : "WpfMilCoreContainer",
            Text = text,
            Background = bg,
            Foreground = fg,
            BorderBrush = borderBrush,
            CornerRadius = cornerRadius,
            FontFamily = fontFamily,
            FontSize = fontSize,
            Children = children
        };
    }

    private static string? BrushToString(Brush? brush) => brush switch
    {
        SolidColorBrush scb => scb.Color.ToString(),
        LinearGradientBrush lgb => $"LinearGradient({lgb.GradientStops.Count} stops)",
        RadialGradientBrush rgb => $"RadialGradient({rgb.GradientStops.Count} stops)",
        null => null,
        _ => brush.GetType().Name
    };

    /// <summary>
    /// Renders a WPF Window subclass (e.g. WPF-UI FluentWindow or MahApps MetroWindow) headlessly,
    /// firing its SourceInitialized/Loaded lifecycle with our Win32 shim intercepting DWM/UxTheme/User32 P/Invokes.
    /// </summary>
    public (RenderArtifact Artifact, LayoutNode LayoutTree) RenderWindowWithTree(
        string designSystem,
        string sceneName,
        Window window,
        HeadlessRenderOptions options,
        string outputDirectory)
    {
        EnsureApplication();
        Win32HeadlessShim.Configure(options.Width, options.Height, options.DpiScale, options.Theme == TargetTheme.Dark);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var totalSw = Stopwatch.StartNew();
        var phaseSw = Stopwatch.StartNew();

        window.Width = options.Width;
        window.Height = options.Height;
        window.ShowInTaskbar = false;
        window.Show();
        SuppressDuplicateWindowRasterization(window);
        double setupMs = phaseSw.Elapsed.TotalMilliseconds;

        phaseSw.Restart();
        PumpDispatcher();
        var size = new Size(options.Width, options.Height);
        window.Measure(size);
        window.Arrange(new Rect(new Point(0, 0), size));
        window.UpdateLayout();
        PumpDispatcher();

        var win32State = Win32HeadlessShim.GetState();
        if (win32State.DwmBackdropType is 2 or 3 or 4 &&
            (window.Background is null || (window.Background is SolidColorBrush scb && scb.Color.A < 255)))
        {
            window.Background = CreateDwmBackdropBrush(win32State.DwmBackdropType, options.Theme == TargetTheme.Dark);
            window.UpdateLayout();
        }
        double layoutMs = phaseSw.Elapsed.TotalMilliseconds;

        phaseSw.Restart();
        SettleWpfAnimations(window, options.VirtualAnimationFrames);
        double animMs = phaseSw.Elapsed.TotalMilliseconds;

        phaseSw.Restart();
        int pixelWidth = (int)Math.Round(options.Width * options.DpiScale);
        int pixelHeight = (int)Math.Round(options.Height * options.DpiScale);
        double dpi = 96.0 * options.DpiScale;

        var rtb = GetOrCreateRtb(pixelWidth, pixelHeight, dpi);
        rtb.Render(window);

        int stride = pixelWidth * 4;
        int byteCount = stride * pixelHeight;
        if (_pixelScratch is null || _pixelScratch.Length < byteCount)
            _pixelScratch = new byte[byteCount];
        rtb.CopyPixels(_pixelScratch, stride, 0);

        var openPopups = FindOpenPopups(window);
        if (openPopups.Count > 0)
            CompositeOpenPopups(_pixelScratch, pixelWidth, pixelHeight, stride, options.DpiScale, window, openPopups);

        double paintMs = phaseSw.Elapsed.TotalMilliseconds;

        phaseSw.Restart();
        string pngPath = string.Empty;
        string jsonPath = string.Empty;
        if (options.WritePng || options.WriteLayoutJson)
        {
            Directory.CreateDirectory(outputDirectory);
            string themeTag = options.Theme == TargetTheme.Dark ? "dark" : "light";
            string safeName = SanitizeFileName($"{designSystem}_{sceneName}_{themeTag}");
            pngPath = Path.Combine(outputDirectory, $"{safeName}.png");
            jsonPath = Path.Combine(outputDirectory, $"{safeName}.layout.json");
        }

        string pixelHash = ComputeSha256Hex16(_pixelScratch.AsSpan(0, byteCount));
        if (options.WritePng)
            EncodePbgra32ToPng(_pixelScratch, pixelWidth, pixelHeight, stride, pngPath);
        double pngMs = phaseSw.Elapsed.TotalMilliseconds;

        phaseSw.Restart();
        var layoutTree = ExtractLayoutTree(window, window);
        if (options.WriteLayoutJson)
            ArtifactSerializer.WriteLayoutJson(jsonPath, layoutTree);
        double jsonMs = phaseSw.Elapsed.TotalMilliseconds;

        window.Close();
        PumpDispatcher();
        totalSw.Stop();

        var timings = new RenderPhaseTimings(
            SetupMs: Math.Round(setupMs, 2),
            LayoutMs: Math.Round(layoutMs, 2),
            AnimationSettleMs: Math.Round(animMs, 2),
            PaintMs: Math.Round(paintMs, 2),
            PngEncodeMs: Math.Round(pngMs, 2),
            LayoutJsonMs: Math.Round(jsonMs, 2),
            TotalMs: Math.Round(totalSw.Elapsed.TotalMilliseconds, 2),
            AllocatedBytes: GC.GetAllocatedBytesForCurrentThread() - allocBefore
        );

        var artifact = new RenderArtifact(
            DesignSystem: designSystem,
            SceneName: sceneName,
            Framework: "WPF (WPF-NT + Win32 Shim)",
            Profile: options.Profile.ToString(),
            Theme: options.Theme.ToString(),
            PixelWidth: pixelWidth,
            PixelHeight: pixelHeight,
            DpiScale: options.DpiScale,
            PngPath: pngPath,
            LayoutJsonPath: jsonPath,
            NodeCount: ArtifactSerializer.CountNodes(layoutTree),
            RenderTimeMs: totalSw.ElapsedMilliseconds,
            Timings: timings,
            PixelSha256: pixelHash
        );
        return (artifact, layoutTree);
    }

    private static Brush CreateDwmBackdropBrush(int backdropType, bool isDark)
    {
        // Emulate Windows 11 Mica / MicaAlt / Acrylic subtle ambient wallpaper tinting
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };
        if (isDark)
        {
            brush.GradientStops.Add(new GradientStop(backdropType == 3 ? Color.FromRgb(0x22, 0x26, 0x33) : Color.FromRgb(0x1E, 0x22, 0x2B), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x20, 0x20, 0x24), 0.55));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x25, 0x21, 0x2B), 1.0));
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(backdropType == 3 ? Color.FromRgb(0xE8, 0xF0, 0xFA) : Color.FromRgb(0xEE, 0xF3, 0xF9), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xF3, 0xF3, 0xF5), 0.55));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xF4, 0xEE, 0xF8), 1.0));
        }
        brush.Freeze();
        return brush;
    }

    private readonly List<Popup> _popupScratch = [];
    private readonly HashSet<DependencyObject> _popupVisited = [];

    private List<Popup> FindOpenPopups(DependencyObject root)
    {
        _popupScratch.Clear();
        _popupVisited.Clear();
        FindOpenPopupsWalk(root, _popupVisited, _popupScratch);
        return _popupScratch;
    }

    private static void FindOpenPopupsWalk(DependencyObject node, HashSet<DependencyObject> visited, List<Popup> popups)
    {
        if (node is null || !visited.Add(node)) return;
        if (node is Popup p && p.IsOpen && p.Child is FrameworkElement)
            popups.Add(p);

        if (node is Visual)
        {
            int vCount = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < vCount; i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is not null)
                    FindOpenPopupsWalk(child, visited, popups);
            }
        }

        if (node is System.Windows.Shapes.Shape or TextBlock or Image)
            return;

        foreach (var logicalChild in LogicalTreeHelper.GetChildren(node))
        {
            if (logicalChild is DependencyObject dep)
                FindOpenPopupsWalk(dep, visited, popups);
        }
    }

    private static unsafe void CompositeOpenPopups(
        byte[] hostBuffer, int hostW, int hostH, int hostStride,
        double dpiScale, UIElement rootVisual, List<Popup> openPopups)
    {
        double dpi = 96.0 * dpiScale;
        var hostInfo = new SKImageInfo(hostW, hostH, SKColorType.Bgra8888, SKAlphaType.Premul);
        fixed (byte* hostPtr = hostBuffer)
        {
            using var hostSurface = SKSurface.Create(hostInfo, (nint)hostPtr, hostStride);
            if (hostSurface is null) return;
            var canvas = hostSurface.Canvas;

            foreach (var popup in openPopups)
            {
                if (popup.Child is not FrameworkElement child) continue;

                // Measure & arrange the popup child cleanly
                child.Measure(new Size(hostW / dpiScale, hostH / dpiScale));
                var desired = child.DesiredSize;
                double cw = double.IsFinite(desired.Width) && desired.Width > 0 ? desired.Width : 180;
                double ch = double.IsFinite(desired.Height) && desired.Height > 0 ? desired.Height : 100;
                child.Arrange(new Rect(0, 0, cw, ch));
                child.UpdateLayout();

                // Compute placement relative to PlacementTarget (or popup parent)
                double px = popup.HorizontalOffset;
                double py = popup.VerticalOffset;
                var target = popup.PlacementTarget ?? (popup.Parent as UIElement);
                if (target is FrameworkElement tfe && rootVisual.IsAncestorOf(tfe))
                {
                    var origin = tfe.TranslatePoint(new Point(0, 0), rootVisual);
                    switch (popup.Placement)
                    {
                        case PlacementMode.Top:
                            px += origin.X;
                            py += origin.Y - ch;
                            break;
                        case PlacementMode.Right:
                            px += origin.X + tfe.ActualWidth;
                            py += origin.Y;
                            break;
                        case PlacementMode.Left:
                            px += origin.X - cw;
                            py += origin.Y;
                            break;
                        case PlacementMode.Center:
                            px += origin.X + (tfe.ActualWidth - cw) / 2.0;
                            py += origin.Y + (tfe.ActualHeight - ch) / 2.0;
                            break;
                        default: // Bottom / Relative / Mouse / Custom fallback
                            px += origin.X;
                            py += origin.Y + tfe.ActualHeight;
                            break;
                    }
                }

                int pw = Math.Max(1, (int)Math.Round(cw * dpiScale));
                int ph = Math.Max(1, (int)Math.Round(ch * dpiScale));
                var popupRtb = new RenderTargetBitmap(pw, ph, dpi, dpi, PixelFormats.Pbgra32);
                popupRtb.Render(child);

                int pStride = pw * 4;
                var pBytes = new byte[pStride * ph];
                popupRtb.CopyPixels(pBytes, pStride, 0);

                float drawX = (float)Math.Clamp(px * dpiScale, 0, Math.Max(0, hostW - pw));
                float drawY = (float)Math.Clamp(py * dpiScale, 0, Math.Max(0, hostH - ph));

                // Draw subtle elevation shadow behind composited Popup
                using (var shadowPaint = new SKPaint
                {
                    Color = new SKColor(0, 0, 0, 42),
                    ImageFilter = SKImageFilter.CreateDropShadowOnly(0, (float)(4 * dpiScale), (float)(8 * dpiScale), (float)(8 * dpiScale), new SKColor(0, 0, 0, 48)),
                    IsAntialias = true
                })
                {
                    canvas.DrawRoundRect(new SKRect(drawX, drawY, drawX + pw, drawY + ph), (float)(6 * dpiScale), (float)(6 * dpiScale), shadowPaint);
                }

                var pInfo = new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul);
                fixed (byte* pPtr = pBytes)
                {
                    using var pPixmap = new SKPixmap(pInfo, (nint)pPtr, pStride);
                    using var pImg = SKImage.FromPixels(pPixmap);
                    if (pImg is not null)
                        canvas.DrawImage(pImg, drawX, drawY, SKSamplingOptions.Default);
                }
            }
            canvas.Flush();
        }
    }

    private static unsafe void EncodePbgra32ToPng(byte[] buffer, int width, int height, int stride, string pngPath)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        fixed (byte* ptr = buffer)
        {
            using var pixmap = new SKPixmap(info, (nint)ptr, stride);
            using var fs = File.Create(pngPath);
            pixmap.Encode(fs, new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, zLibLevel: 1));
        }
    }

    private static string SanitizeFileName(string input)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            input = input.Replace(c, '_');
        return input.Replace(' ', '_');
    }
}
