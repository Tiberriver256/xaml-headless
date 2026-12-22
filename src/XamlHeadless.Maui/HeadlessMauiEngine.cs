using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using SkiaSharp;
using XamlHeadless.Core;

namespace XamlHeadless.Maui;

/// <summary>
/// Transferable, high-performance headless .NET MAUI rendering engine built over real Microsoft.Maui.Controls + SkiaSharp.
/// Features:
///   - Reusable SKSurface pooling for low-allocation batch rendering
///   - Thread-safe SKTypeface & image caching
///   - Deterministic virtual-time Animation.Tick(dtMs) stepping + optional async settle pump (for Task.Delay controls)
///   - Phase-level timing & managed allocation telemetry + bit-exact pixel SHA-256 digests
/// </summary>
public sealed class HeadlessMauiEngine : IDisposable
{
    public HeadlessFontRegistry Fonts { get; } = new();
    private static bool _dispatcherInstalled;
    private static readonly object StaticLock = new();

    private SKSurface? _pooledSurface;
    private int _pooledW;
    private int _pooledH;

    public HeadlessMauiEngine()
    {
        EnsureDispatcherInstalled();
    }

    public void Dispose()
    {
        _pooledSurface?.Dispose();
        _pooledSurface = null;
    }

    private static void EnsureDispatcherInstalled()
    {
        lock (StaticLock)
        {
            if (_dispatcherInstalled) return;
            DispatcherProvider.SetCurrent(new HeadlessDispatcherProvider());
#pragma warning disable CS0612
            DependencyService.RegisterSingleton<Microsoft.Maui.Controls.Internals.IFontNamedSizeService>(new HeadlessFontNamedSizeService());
            DependencyService.RegisterSingleton<Microsoft.Maui.Controls.Internals.ISystemResourcesProvider>(new HeadlessSystemResourcesProvider());
#pragma warning restore CS0612
            _dispatcherInstalled = true;
        }
    }

    public Application ConfigureEnvironment(HeadlessRenderOptions options, IEnumerable<ResourceDictionary>? dictionaries = null)
    {
        options.Validate();
        EnsureDispatcherInstalled();

        var profile = MauiPlatformProfile.FromKind(options.Profile);
        SetStaticCurrent(typeof(DeviceInfo), new HeadlessDeviceInfo(profile.DevicePlatform));
        SetStaticCurrent(typeof(DeviceDisplay), new HeadlessDeviceDisplay(options.Width, options.Height, options.DpiScale));

        if (!string.IsNullOrWhiteSpace(options.FontDirectory))
            Fonts.RegisterDirectory(options.FontDirectory);

        var app = new HeadlessMauiApplication
        {
            UserAppTheme = options.Theme == TargetTheme.Dark ? AppTheme.Dark : AppTheme.Light
        };

        Application.Current = app;
        if (dictionaries is not null)
        {
            foreach (var dict in dictionaries)
                app.Resources.MergedDictionaries.Add(dict);
        }
        return app;
    }

    public void LoadResourceDictionaries(IEnumerable<ResourceDictionary> dictionaries)
    {
        if (Application.Current is null)
            throw new InvalidOperationException("Call ConfigureEnvironment before loading ResourceDictionaries.");
        foreach (var dict in dictionaries)
            Application.Current.Resources.MergedDictionaries.Add(dict);
    }

    public T LoadXaml<T>(string xaml) where T : BindableObject, new()
    {
        var obj = new T();
        obj.LoadFromXaml(xaml);
        return obj;
    }

    /// <summary>
    /// Helper to programmatically transition any VisualElement into a VisualStateManager state
    /// (e.g., "PointerOver", "Pressed", "Disabled", "Focused") before snapshotting.
    /// </summary>
    public static bool GoToVisualState(VisualElement element, string stateName)
        => VisualStateManager.GoToState(element, stateName);

    /// <summary>
    /// Renders a view factory across every requested (PlatformProfileKind, TargetTheme) pair.
    /// Defaults to all 3 MAUI OS profiles (Windows, Android, iOS) x Light and Dark (6 renders).
    /// </summary>
    public List<(RenderArtifact Artifact, LayoutNode LayoutTree)> RenderMatrix(
        string designSystem,
        string sceneName,
        Func<View> viewFactory,
        HeadlessRenderOptions baseOptions,
        string outputDirectory,
        IEnumerable<PlatformProfileKind>? profiles = null,
        IEnumerable<TargetTheme>? themes = null,
        Func<PlatformProfileKind, TargetTheme, IEnumerable<ResourceDictionary>>? dictionaryFactory = null)
    {
        baseOptions.Validate();
        var targetProfiles = profiles ?? [PlatformProfileKind.MauiWindows, PlatformProfileKind.MauiAndroid, PlatformProfileKind.MauiIos];
        var targetThemes = themes ?? [TargetTheme.Light, TargetTheme.Dark];

        var results = new List<(RenderArtifact, LayoutNode)>();
        foreach (var profile in targetProfiles)
        {
            foreach (var theme in targetThemes)
            {
                var cellOptions = baseOptions with { Profile = profile, Theme = theme };
                var dicts = dictionaryFactory?.Invoke(profile, theme);
                ConfigureEnvironment(cellOptions, dicts);
                results.Add(RenderViewWithTree(designSystem, sceneName, viewFactory(), cellOptions, outputDirectory));
            }
        }
        return results;
    }

    public (RenderArtifact Artifact, LayoutNode LayoutTree) RenderViewWithTree(
        string designSystem,
        string sceneName,
        View content,
        HeadlessRenderOptions options,
        string outputDirectory)
    {
        options.Validate();
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var totalSw = Stopwatch.StartNew();
        var phaseSw = Stopwatch.StartNew();

        var profile = MauiPlatformProfile.FromKind(options.Profile);
        if (Application.Current is null)
            ConfigureEnvironment(options);
        InjectToolkitTextMeasurers(profile);

        Color bgColor = options.BackgroundHex is not null
            ? Color.FromArgb(options.BackgroundHex)
            : Color.FromArgb(options.Theme == TargetTheme.Dark
                ? profile.DefaultSurfaceDarkHex
                : profile.DefaultSurfaceLightHex);

        HeadlessMauiContext context;
        ContentPage page;
        Window window;

        if (content.Parent is ContentPage existingPage
            && ReferenceEquals(existingPage.Content, content)
            && existingPage.Parent is Window existingWindow
            && existingPage.Handler is HeadlessViewHandler { MauiContext: HeadlessMauiContext existingCtx }
            && existingCtx.Profile.Kind == profile.Kind)
        {
            page = existingPage;
            window = existingWindow;
            context = existingCtx;
            page.BackgroundColor = bgColor;
        }
        else
        {
            context = new HeadlessMauiContext(profile, Fonts);
            page = new ContentPage
            {
                BackgroundColor = bgColor,
                Content = content
            };

            window = new Window();
            var windowHandler = new HeadlessWindowHandler(context);
            windowHandler.SetVirtualView(window);
            window.Handler = windowHandler;

            if (Application.Current is HeadlessMauiApplication headlessApp)
            {
                headlessApp.Handler ??= new HeadlessViewHandler(context);
                headlessApp.SetActiveWindow(window, page);
            }
            else
            {
                window.Page = page;
            }
        }

        HeadlessViewHandler.EnsureHandlerTree(page, context);
        double setupMs = phaseSw.Elapsed.TotalMilliseconds;

        // Layout pass 1
        phaseSw.Restart();
        var rootSize = new Size(options.Width, options.Height);
        ((IView)page).Measure(rootSize.Width, rootSize.Height);
        ((IView)page).Arrange(new Rect(0, 0, rootSize.Width, rootSize.Height));
        double layoutMs = phaseSw.Elapsed.TotalMilliseconds;

        // Animation & async-void settle pass (e.g., UraniumUI InputField's await Task.Delay(100) + AlohaKit FadeTo)
        phaseSw.Restart();
        int animTicksBefore = context.TotalAnimationTicks;
        bool anyLoaded = NotifyLoadedRecursive(page);
        if (options.SettleDelayMs > 0)
            Thread.Sleep(options.SettleDelayMs);
        if (options.VirtualAnimationFrames > 0)
            context.AdvanceVirtualFrames(options.VirtualAnimationFrames);
        double animMs = phaseSw.Elapsed.TotalMilliseconds;

        // Re-layout settle pass when any view newly fired Loaded, wall-clock settle ran, or animations ticked
        if (anyLoaded || options.SettleDelayMs > 0 || context.TotalAnimationTicks > animTicksBefore)
        {
            phaseSw.Restart();
            HeadlessViewHandler.EnsureHandlerTree(page, context);
            ((IView)page).Measure(rootSize.Width, rootSize.Height);
            ((IView)page).Arrange(new Rect(0, 0, rootSize.Width, rootSize.Height));
            layoutMs += phaseSw.Elapsed.TotalMilliseconds;
        }

        // Paint pass (reusing pooled SKSurface when dimensions match!)
        phaseSw.Restart();
        int pixelWidth = (int)Math.Round(options.Width * options.DpiScale);
        int pixelHeight = (int)Math.Round(options.Height * options.DpiScale);

        var surface = GetOrCreateSurface(pixelWidth, pixelHeight);
        var canvas = surface.Canvas;
        canvas.Save();
        canvas.ResetMatrix();
        canvas.Clear(SkiaMauiPainter.ToSKColor(bgColor));
        canvas.Scale((float)options.DpiScale, (float)options.DpiScale);

        int mutBeforePaint = context.VisualMutationVersion;
        int animBeforePaint = context.TotalAnimationTicks;
        using (var painter = new SkiaMauiPainter(context, options.Theme))
        {
            painter.PaintView(canvas, page);
        }
        if (context.VisualMutationVersion != mutBeforePaint || context.TotalAnimationTicks != animBeforePaint)
        {
            if (options.VirtualAnimationFrames > 0)
                context.AdvanceVirtualFrames(options.VirtualAnimationFrames);
            HeadlessViewHandler.EnsureHandlerTree(page, context);
            ((IView)page).Measure(rootSize.Width, rootSize.Height);
            ((IView)page).Arrange(new Rect(0, 0, rootSize.Width, rootSize.Height));
            canvas.Clear(SkiaMauiPainter.ToSKColor(bgColor));
            using var convergePainter = new SkiaMauiPainter(context, options.Theme);
            convergePainter.PaintView(canvas, page);
        }
        canvas.Restore();
        double paintMs = phaseSw.Elapsed.TotalMilliseconds;

        // Pixel SHA-256 + PNG encode
        phaseSw.Restart();
        string pngPath = string.Empty;
        string jsonPath = string.Empty;
        if (options.WritePng || options.WriteLayoutJson)
        {
            Directory.CreateDirectory(outputDirectory);
            string profileTag = options.Profile switch
            {
                PlatformProfileKind.MauiAndroid => "android",
                PlatformProfileKind.MauiIos => "ios",
                PlatformProfileKind.MauiWindows => "windows",
                _ => "wpfwindows"
            };
            string themeTag = options.Theme == TargetTheme.Dark ? "dark" : "light";
            string safeName = SanitizeFileName($"{designSystem}_{sceneName}_{profileTag}_{themeTag}");
            pngPath = System.IO.Path.Combine(outputDirectory, $"{safeName}.png");
            jsonPath = System.IO.Path.Combine(outputDirectory, $"{safeName}.layout.json");
        }

        string pixelHash;
        using (var pixmap = surface.PeekPixels())
        {
            pixelHash = ComputePixelSha256(pixmap);
            if (options.WritePng && pixmap is not null)
            {
                using var fs = File.Create(pngPath);
                pixmap.Encode(fs, new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, zLibLevel: 1));
            }
        }
        double pngMs = phaseSw.Elapsed.TotalMilliseconds;

        // Layout JSON extraction & write
        phaseSw.Restart();
        var layoutTree = ExtractLayoutTree(page, 0, 0);
        if (options.WriteLayoutJson)
            ArtifactSerializer.WriteLayoutJson(jsonPath, layoutTree);
        double jsonMs = phaseSw.Elapsed.TotalMilliseconds;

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
            Framework: ".NET MAUI (Headless Skia Engine)",
            Profile: profile.DisplayName,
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

    public RenderArtifact RenderView(
        string designSystem,
        string sceneName,
        View content,
        HeadlessRenderOptions options,
        string outputDirectory)
        => RenderViewWithTree(designSystem, sceneName, content, options, outputDirectory).Artifact;

    private SKSurface GetOrCreateSurface(int width, int height)
    {
        if (_pooledSurface is not null && _pooledW == width && _pooledH == height)
            return _pooledSurface;

        _pooledSurface?.Dispose();
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        _pooledSurface = SKSurface.Create(info);
        _pooledW = width;
        _pooledH = height;
        return _pooledSurface;
    }

    private static string ComputePixelSha256(SKPixmap? pixmap)
    {
        if (pixmap is null) return string.Empty;
        unsafe
        {
            var span = new ReadOnlySpan<byte>((void*)pixmap.GetPixels(), pixmap.BytesSize);
            Span<byte> digest = stackalloc byte[32];
            SHA256.TryHashData(span, digest, out _);
            return Convert.ToHexStringLower(digest[..8]);
        }
    }

    private static LayoutNode ExtractLayoutTree(IView view, double parentAbsX, double parentAbsY)
    {
        var frame = SkiaMauiPainter.GetViewFrame(view);
        double absX = parentAbsX + frame.X;
        double absY = parentAbsY + frame.Y;

        string? name = (view as Element)?.StyleId;
        string? text = null;
        string? bg = null;
        string? fg = null;
        string? borderBrush = null;
        string? cornerRadius = null;
        string? fontFamily = null;
        double? fontSize = null;
        double opacity = 1.0;
        double tx = 0, ty = 0, scale = 1.0;
        bool visible = view.Visibility == Visibility.Visible;

        if (view is VisualElement ve)
        {
            opacity = ve.Opacity;
            visible = ve.IsVisible;
            tx = ve.TranslationX;
            ty = ve.TranslationY;
            scale = ve.Scale;
            bg = BrushToString(ve.Background, ve.BackgroundColor);
        }

        switch (view)
        {
            case Label l:
                text = HeadlessViewHandler.GetLabelText(l);
                fg = l.TextColor?.ToArgbHex();
                fontFamily = l.FontFamily;
                fontSize = l.FontSize;
                break;
            case Button b:
                text = b.Text;
                fg = b.TextColor?.ToArgbHex();
                borderBrush = b.BorderColor?.ToArgbHex();
                cornerRadius = b.CornerRadius >= 0 ? b.CornerRadius.ToString() : null;
                fontFamily = b.FontFamily;
                fontSize = b.FontSize;
                break;
            case Entry e:
                text = string.IsNullOrEmpty(e.Text) ? e.Placeholder : e.Text;
                fg = e.TextColor?.ToArgbHex();
                fontFamily = e.FontFamily;
                fontSize = e.FontSize;
                break;
            case SearchBar sb:
                text = string.IsNullOrEmpty(sb.Text) ? sb.Placeholder : sb.Text;
                fg = sb.TextColor?.ToArgbHex();
                fontFamily = sb.FontFamily;
                fontSize = sb.FontSize;
                break;
            case Picker pk:
                text = pk.SelectedItem?.ToString() ?? pk.Title;
                fg = pk.TextColor?.ToArgbHex();
                fontFamily = pk.FontFamily;
                fontSize = pk.FontSize;
                break;
            case RadioButton rb:
                text = rb.Content?.ToString();
                fg = rb.TextColor?.ToArgbHex();
                fontFamily = rb.FontFamily;
                fontSize = rb.FontSize;
                break;
            case Border br:
                borderBrush = BrushToString(br.Stroke, null);
                if (br.StrokeShape is RoundRectangle rr)
                    cornerRadius = $"{rr.CornerRadius.TopLeft},{rr.CornerRadius.TopRight},{rr.CornerRadius.BottomRight},{rr.CornerRadius.BottomLeft}";
                break;
        }

        var children = new List<LayoutNode>();
        if (view is CollectionView cv && cv.Handler?.PlatformView is HeadlessPlatformNode { MaterializedItems: { Count: > 0 } items })
        {
            foreach (var item in items)
                children.Add(ExtractLayoutTree(item, absX, absY));
        }
        else if (view is Microsoft.Maui.ILayout layout)
        {
            for (int i = 0; i < layout.Count; i++)
                children.Add(ExtractLayoutTree(layout[i], absX, absY));
        }
        else if (view is IContentView contentView && contentView.PresentedContent is IView child &&
                 !(view is RadioButton rb2 && rb2.ControlTemplate is null))
        {
            children.Add(ExtractLayoutTree(child, absX, absY));
        }
        else if (view is IBorderView bv && bv.PresentedContent is IView bChild)
        {
            children.Add(ExtractLayoutTree(bChild, absX, absY));
        }
        else if (view is IScrollView sv && sv.PresentedContent is IView sChild)
        {
            children.Add(ExtractLayoutTree(sChild, absX, absY));
        }

        static double Safe(double d) => double.IsFinite(d) ? Math.Round(d, 2) : 0;
        static double? SafeOpt(double? d) => d.HasValue && double.IsFinite(d.Value) ? Math.Round(d.Value, 2) : null;

        return new LayoutNode
        {
            Type = view.GetType().Name,
            Name = name,
            X = Safe(absX),
            Y = Safe(absY),
            Width = Safe(frame.Width),
            Height = Safe(frame.Height),
            TranslationX = Safe(tx),
            TranslationY = Safe(ty),
            Scale = double.IsFinite(scale) ? Math.Round(scale, 3) : 1.0,
            Opacity = double.IsFinite(opacity) ? Math.Round(opacity, 3) : 1.0,
            IsVisible = visible,
            IsLeaf = SkiaMauiPainter.IsLeafControl(view),
            PainterCategory = SkiaMauiPainter.ClassifyPainterCategory(view),
            Text = text,
            Background = bg,
            Foreground = fg,
            BorderBrush = borderBrush,
            CornerRadius = cornerRadius,
            FontFamily = fontFamily,
            FontSize = SafeOpt(fontSize),
            Children = children
        };
    }

    private static string? BrushToString(Brush? brush, Color? fallback)
    {
        if (brush is not null && !Brush.IsNullOrEmpty(brush))
        {
            return brush switch
            {
                SolidColorBrush scb when scb.Color is not null => scb.Color.ToArgbHex(),
                LinearGradientBrush lgb => $"LinearGradient({lgb.GradientStops.Count} stops)",
                RadialGradientBrush rgb => $"RadialGradient({rgb.GradientStops.Count} stops)",
                _ => null
            };
        }
        return fallback?.ToArgbHex();
    }

    private static readonly MethodInfo? SendLoadedMethod =
        typeof(VisualElement).GetMethod("SendLoaded", BindingFlags.Instance | BindingFlags.NonPublic, binder: null, Type.EmptyTypes, modifiers: null);

    private static bool NotifyLoadedRecursive(IView view)
    {
        bool anyLoaded = false;
        if (view is VisualElement ve && !ve.IsLoaded)
        {
            SendLoadedMethod?.Invoke(ve, null);
            anyLoaded = true;
        }

        if (view is CollectionView cv && cv.Handler?.PlatformView is HeadlessPlatformNode { MaterializedItems: { Count: > 0 } items })
        {
            foreach (var item in items)
                anyLoaded |= NotifyLoadedRecursive(item);
        }
        else if (view is Microsoft.Maui.ILayout layout)
        {
            for (int i = 0; i < layout.Count; i++)
                anyLoaded |= NotifyLoadedRecursive(layout[i]);
        }
        else if (view is IContentView cv2 && cv2.PresentedContent is IView child)
        {
            anyLoaded |= NotifyLoadedRecursive(child);
        }
        else if (view is IBorderView bv && bv.PresentedContent is IView bChild)
        {
            anyLoaded |= NotifyLoadedRecursive(bChild);
        }
        else if (view is IScrollView sv && sv.PresentedContent is IView sChild)
        {
            anyLoaded |= NotifyLoadedRecursive(sChild);
        }
        return anyLoaded;
    }

    private static void SetStaticCurrent(Type essentialsType, object instance)
    {
        var method = essentialsType.GetMethod("SetCurrent", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (method is not null)
        {
            method.Invoke(null, [instance]);
            return;
        }
        var field = essentialsType.GetField("currentImplementation", BindingFlags.Static | BindingFlags.NonPublic);
        field?.SetValue(null, instance);
    }

    private static string SanitizeFileName(string input)
    {
        foreach (var c in System.IO.Path.GetInvalidFileNameChars())
            input = input.Replace(c, '_');
        return input.Replace(' ', '_');
    }

    private sealed class HeadlessMauiApplication : Application
    {
        private Window? _window;

        public void SetActiveWindow(Window window, Page page)
        {
            _window = window;
            ((IApplication)this).CreateWindow(null);
            window.Page = page;
        }

        protected override Window CreateWindow(IActivationState? activationState)
            => _window ?? base.CreateWindow(activationState);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _patchedTextMeasurerAssemblies = new(StringComparer.Ordinal);
    private static int _assemblyLoadGeneration = 1;
    private static bool _assemblyLoadHooked;
    private int _lastScannedGeneration;

    private void InjectToolkitTextMeasurers(MauiPlatformProfile profile)
    {
        if (!_assemblyLoadHooked)
        {
            lock (StaticLock)
            {
                if (!_assemblyLoadHooked)
                {
                    AppDomain.CurrentDomain.AssemblyLoad += (_, _) => Interlocked.Increment(ref _assemblyLoadGeneration);
                    _assemblyLoadHooked = true;
                }
            }
        }

        int currentGen = Volatile.Read(ref _assemblyLoadGeneration);
        if (_lastScannedGeneration == currentGen)
            return;
        _lastScannedGeneration = currentGen;

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.IsDynamic) continue;
            string name = asm.GetName().Name ?? string.Empty;
            if (name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.Ordinal))
                continue;
            if (!_patchedTextMeasurerAssemblies.TryAdd(name, 0))
                continue;

            var tmType = asm.GetType("Syncfusion.Maui.Toolkit.Graphics.Internals.TextMeasurer")
                         ?? asm.GetTypes().FirstOrDefault(t => t.Name == "TextMeasurer" && t.GetField("instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public) is not null);
            if (tmType is null) continue;

            var field = tmType.GetField("instance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (field is null || !field.FieldType.IsInterface) continue;

            try
            {
                var createMethod = typeof(DispatchProxy).GetMethod(nameof(DispatchProxy.Create), Type.EmptyTypes)!
                    .MakeGenericMethod(field.FieldType, typeof(SkiaTextMeasurerProxy));
                var proxy = createMethod.Invoke(null, null);
                if (proxy is SkiaTextMeasurerProxy skiaProxy)
                {
                    skiaProxy.Fonts = Fonts;
                    skiaProxy.Profile = profile;
                    field.SetValue(null, proxy);
                }
            }
            catch
            {
                // Ignore if a library's TextMeasurer has an incompatible shape.
            }
        }
    }

    public class SkiaTextMeasurerProxy : DispatchProxy
    {
        internal HeadlessFontRegistry? Fonts;
        internal MauiPlatformProfile? Profile;

        public void Configure(HeadlessFontRegistry fonts, MauiPlatformProfile profile)
        {
            Fonts = fonts;
            Profile = profile;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod is null || Fonts is null || Profile is null)
                return Size.Zero;

            string text = args is { Length: > 0 } ? args[0]?.ToString() ?? string.Empty : string.Empty;
            double fontSize = 14.0;
            FontAttributes attrs = FontAttributes.None;
            string? fontFamily = null;
            double maxWidth = double.PositiveInfinity;

            if (args is not null)
            {
                foreach (var arg in args.Skip(1))
                {
                    switch (arg)
                    {
                        case float f when f > 0:
                            fontSize = f;
                            break;
                        case double d when d > 0:
                            maxWidth = d;
                            break;
                        case FontAttributes fa:
                            attrs = fa;
                            break;
                        case string s:
                            fontFamily = s;
                            break;
                        case not null:
                        {
                            // Extract FontSize/FontFamily/FontAttributes from ITextElement via reflection
                            var t = arg.GetType();
                            if (t.GetProperty("FontSize")?.GetValue(arg) is double fs && double.IsFinite(fs) && fs > 0)
                                fontSize = fs;
                            if (t.GetProperty("FontAttributes")?.GetValue(arg) is FontAttributes efa)
                                attrs = efa;
                            if (t.GetProperty("FontFamily")?.GetValue(arg) is string eff)
                                fontFamily = eff;
                            break;
                        }
                    }
                }
            }

            var font = Fonts.ResolveFont(fontFamily, attrs, fontSize, Profile);
            var metrics = font.Metrics;
            float lineH = Math.Max((float)(fontSize * 1.2), -metrics.Ascent + metrics.Descent + metrics.Leading);
            if (string.IsNullOrEmpty(text))
                return new Size(0, lineH);

            if (double.IsFinite(maxWidth) && maxWidth > 0)
            {
                var lines = SkiaMauiPainter.WrapText(text, font, (float)maxWidth, 0f, -1);
                float w = 0;
                foreach (var l in lines) w = Math.Max(w, font.MeasureText(l));
                return new Size(w, lines.Count * lineH);
            }
            return new Size(font.MeasureText(text), lineH);
        }
    }

    private sealed class HeadlessWindowHandler(HeadlessMauiContext context) : IElementHandler
    {
        public object? PlatformView { get; } = new object();
        public IElement? VirtualView { get; private set; }
        public IMauiContext? MauiContext => context;
        public void SetMauiContext(IMauiContext mauiContext) { }
        public void SetVirtualView(IElement view) => VirtualView = view;
        public void UpdateValue(string property) { }
        public void Invoke(string command, object? args = null) { }
        public void DisconnectHandler() => VirtualView = null;
    }
}
