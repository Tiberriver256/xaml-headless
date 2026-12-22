using System.Collections;
using Microsoft.Maui;
using Microsoft.Maui.Animations;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using SkiaSharp;

namespace XamlHeadless.Maui;

/// <summary>
/// Backing node representing a platform view's arranged frame and optional materialized CollectionView children.
/// </summary>
public sealed class HeadlessPlatformNode
{
    public IView? VirtualView { get; set; }
    public Rect Frame { get; set; }
    public List<View>? MaterializedItems { get; set; }
}

internal sealed class HeadlessDispatcher : IDispatcher
{
    [ThreadStatic]
    private static int _delayedDepth;

    public bool IsDispatchRequired => false;

    public bool Dispatch(Action action)
    {
        action();
        return true;
    }

    public bool DispatchDelayed(TimeSpan delay, Action action)
    {
        if (_delayedDepth >= 4)
            return false;
        _delayedDepth++;
        try { action(); }
        finally { _delayedDepth--; }
        return true;
    }

    public IDispatcherTimer CreateTimer() => new HeadlessDispatcherTimer();

    private sealed class HeadlessDispatcherTimer : IDispatcherTimer
    {
        private bool _ticking;
        public TimeSpan Interval { get; set; }
        public bool IsRepeating { get; set; }
        public bool IsRunning { get; private set; }
        public event EventHandler? Tick;
        public void Start()
        {
            IsRunning = true;
            if (_ticking) return;
            _ticking = true;
            try { Tick?.Invoke(this, EventArgs.Empty); }
            finally { _ticking = false; }
        }
        public void Stop() => IsRunning = false;
    }
}

internal sealed class HeadlessDispatcherProvider : IDispatcherProvider
{
    private readonly HeadlessDispatcher _dispatcher = new();
    public IDispatcher? GetForCurrentThread() => _dispatcher;
}

/// <summary>
/// Deterministic virtual-time IAnimationManager that invokes Microsoft.Maui.Animations.Animation.Tick(dtMs)
/// (matching Microsoft's AnimationManager.OnFire) in fixed 16.67ms virtual steps instead of real wall-clock time.
/// </summary>
internal sealed class HeadlessAnimationManager : IAnimationManager
{
    private const int MaxTicksPerCall = 300;
    private readonly List<Microsoft.Maui.Animations.Animation> _animations = [];
    private bool _isStepping;
    public double SpeedModifier { get; set; } = 1.0;
    public bool AutoStartTicker { get; set; } = true;
    public ITicker Ticker { get; } = new HeadlessTicker();
    public int ActiveAnimationCount => _animations.Count;
    public int TotalTicksExecuted { get; private set; }

    public void Add(Microsoft.Maui.Animations.Animation animation)
    {
        if (!_animations.Contains(animation))
            _animations.Add(animation);
        if (!_isStepping)
            StepVirtualTime(1500.0);
    }

    public void Remove(Microsoft.Maui.Animations.Animation animation)
    {
        _animations.Remove(animation);
    }

    public int StepVirtualTime(double totalMilliseconds = 1500.0, double dtMilliseconds = 16.6667)
    {
        if (_animations.Count == 0 || _isStepping)
            return 0;

        _isStepping = true;
        int executed = 0;
        try
        {
            int steps = Math.Max(1, (int)Math.Ceiling(totalMilliseconds / dtMilliseconds));
            for (int s = 0; s < steps && _animations.Count > 0 && executed < MaxTicksPerCall; s++)
            {
                var snapshot = _animations.ToArray();
                foreach (var anim in snapshot)
                {
                    if (executed >= MaxTicksPerCall)
                        break;

                    if (anim.HasFinished)
                    {
                        _animations.Remove(anim);
                        continue;
                    }

                    anim.Tick(dtMilliseconds * SpeedModifier);
                    executed++;
                    TotalTicksExecuted++;

                    if (anim.HasFinished)
                        _animations.Remove(anim);
                }
            }
        }
        finally
        {
            _isStepping = false;
        }
        return executed;
    }
}

internal sealed class HeadlessTicker : ITicker
{
    public int MaxFps { get; set; } = 60;
    public bool IsRunning { get; private set; }
    public bool SystemEnabled => true;
    public Action? Fire { get; set; }
    public void Start() => IsRunning = true;
    public void Stop() => IsRunning = false;
}

#pragma warning disable CS0612
internal sealed class HeadlessFontNamedSizeService : Microsoft.Maui.Controls.Internals.IFontNamedSizeService
{
    public double GetNamedSize(NamedSize size, Type targetElementType, bool useOldSizes) => size switch
    {
        NamedSize.Micro => 10,
        NamedSize.Small => 12,
        NamedSize.Medium => 14,
        NamedSize.Large => 18,
        NamedSize.Body => 14,
        NamedSize.Caption => 12,
        NamedSize.Header => 34,
        NamedSize.Subtitle => 16,
        NamedSize.Title => 22,
        _ => 14
    };
}

internal sealed class HeadlessSystemResourcesProvider : Microsoft.Maui.Controls.Internals.ISystemResourcesProvider
{
    private readonly ResourceDictionary _sys = new();
    public Microsoft.Maui.Controls.Internals.IResourceDictionary GetSystemResources() => _sys;
}
#pragma warning restore CS0612

/// <summary>
/// Transferable headless IViewHandler that delegates container layout to real Microsoft.Maui.Controls
/// (CrossPlatformMeasure / CrossPlatformArrange) and computes calibrated SkiaSharp + platform-profile
/// intrinsic measurements for leaf controls and CollectionView item templates.
/// </summary>
public sealed class HeadlessViewHandler : IViewHandler
{
    private readonly HeadlessMauiContext _context;

    public HeadlessViewHandler(HeadlessMauiContext context)
    {
        _context = context;
        PlatformView = new HeadlessPlatformNode();
    }

    public IView? VirtualView { get; private set; }
    public object? PlatformView { get; private set; }
    public IMauiContext? MauiContext => _context;
    public bool HasContainer { get; set; }
    public object? ContainerView { get; set; }

    IElement? IElementHandler.VirtualView => VirtualView;

    public void SetMauiContext(IMauiContext mauiContext) { }

    public void SetVirtualView(IElement view)
    {
        if (view is IView v)
            SetVirtualView(v);
    }

    public void SetVirtualView(IView view)
    {
        VirtualView = view;
        if (PlatformView is HeadlessPlatformNode node)
            node.VirtualView = view;
    }

    public void UpdateValue(string property)
    {
        _context.NotifyVisualMutation();
    }

    public void Invoke(string command, object? args = null)
    {
        if (args is FocusRequest focusRequest)
        {
            focusRequest.TrySetResult(true);
        }
        else if (args is DisplayDensityRequest densityRequest)
        {
            densityRequest.TrySetResult((float)_context.Profile.DefaultDpiScale);
        }
        else if (string.Equals(command, "Invalidate", StringComparison.Ordinal))
        {
            _context.NotifyVisualMutation();
        }
    }

    public void DisconnectHandler()
    {
        VirtualView = null;
        if (PlatformView is HeadlessPlatformNode node)
            node.VirtualView = null;
    }

    public void PlatformArrange(Rect frame)
    {
        if (PlatformView is HeadlessPlatformNode node)
            node.Frame = frame;

        if (VirtualView is null) return;

        var localBounds = new Rect(0, 0, frame.Width, frame.Height);

        if (VirtualView is RadioButton rb && rb.ControlTemplate is null && ((IContentView)rb).PresentedContent is not IView)
            return;

        if (VirtualView is CollectionView cv)
        {
            ArrangeCollectionView(cv, frame);
            return;
        }

        if (VirtualView is ICrossPlatformLayout cpl)
        {
            cpl.CrossPlatformArrange(localBounds);
        }
        else if (VirtualView is IContentView contentView && contentView.PresentedContent is IView content)
        {
            EnsureHandlerTree(content, _context);
            var pad = SafeThickness(contentView.Padding, Thickness.Zero);
            var contentRect = new Rect(
                pad.Left,
                pad.Top,
                Math.Max(0, frame.Width - pad.HorizontalThickness),
                Math.Max(0, frame.Height - pad.VerticalThickness));
            content.Arrange(contentRect);
        }
    }

    public Size GetDesiredSize(double widthConstraint, double heightConstraint)
    {
        if (VirtualView is null) return Size.Zero;

        double wConstraint = double.IsNaN(widthConstraint) ? double.PositiveInfinity : widthConstraint;
        double hConstraint = double.IsNaN(heightConstraint) ? double.PositiveInfinity : heightConstraint;

        if (VirtualView.Width >= 0 && double.IsFinite(VirtualView.Width))
            wConstraint = Math.Min(wConstraint, VirtualView.Width);
        if (double.IsFinite(VirtualView.MaximumWidth) && VirtualView.MaximumWidth >= 0)
            wConstraint = Math.Min(wConstraint, VirtualView.MaximumWidth);
        if (VirtualView.Height >= 0 && double.IsFinite(VirtualView.Height))
            hConstraint = Math.Min(hConstraint, VirtualView.Height);
        if (double.IsFinite(VirtualView.MaximumHeight) && VirtualView.MaximumHeight >= 0)
            hConstraint = Math.Min(hConstraint, VirtualView.MaximumHeight);

        AttachChildrenHandlers(VirtualView, _context);

        Size measured;

        if (VirtualView is RadioButton rb && rb.ControlTemplate is null && ((IContentView)rb).PresentedContent is not IView)
        {
            measured = MeasureLeafView(VirtualView, wConstraint, hConstraint);
        }
        else if (VirtualView is CollectionView cv)
        {
            measured = MeasureCollectionView(cv, wConstraint, hConstraint);
        }
        else if (VirtualView is ICrossPlatformLayout cpl)
        {
            measured = cpl.CrossPlatformMeasure(wConstraint, hConstraint);
        }
        else if (VirtualView is IContentView contentView && contentView.PresentedContent is IView content)
        {
            EnsureHandlerTree(content, _context);
            var pad = SafeThickness(contentView.Padding, Thickness.Zero);
            double innerW = double.IsInfinity(wConstraint) ? double.PositiveInfinity : Math.Max(0, wConstraint - pad.HorizontalThickness);
            double innerH = double.IsInfinity(hConstraint) ? double.PositiveInfinity : Math.Max(0, hConstraint - pad.VerticalThickness);
            var childSize = content.Measure(innerW, innerH);
            measured = new Size(childSize.Width + pad.HorizontalThickness, childSize.Height + pad.VerticalThickness);
        }
        else
        {
            measured = MeasureLeafView(VirtualView, wConstraint, hConstraint);
        }

        if (VirtualView is VisualElement ve)
        {
            double w = double.IsFinite(measured.Width) ? measured.Width : 0;
            double h = double.IsFinite(measured.Height) ? measured.Height : 0;

            if (double.IsFinite(ve.WidthRequest) && ve.WidthRequest >= 0) w = ve.WidthRequest;
            if (double.IsFinite(ve.HeightRequest) && ve.HeightRequest >= 0) h = ve.HeightRequest;

            if (double.IsFinite(ve.MinimumWidthRequest) && ve.MinimumWidthRequest >= 0) w = Math.Max(w, ve.MinimumWidthRequest);
            if (double.IsFinite(ve.MinimumHeightRequest) && ve.MinimumHeightRequest >= 0) h = Math.Max(h, ve.MinimumHeightRequest);

            if (double.IsFinite(ve.MaximumWidthRequest) && ve.MaximumWidthRequest >= 0)
                w = Math.Min(w, ve.MaximumWidthRequest);
            if (double.IsFinite(ve.MaximumHeightRequest) && ve.MaximumHeightRequest >= 0)
                h = Math.Min(h, ve.MaximumHeightRequest);

            if (!double.IsInfinity(wConstraint)) w = Math.Min(w, wConstraint);
            if (!double.IsInfinity(hConstraint)) h = Math.Min(h, hConstraint);

            measured = new Size(Math.Max(0, w), Math.Max(0, h));
        }

        return measured;
    }

    private List<View> MaterializeCollectionItems(CollectionView cv)
    {
        if (PlatformView is not HeadlessPlatformNode node)
            return [];

        if (node.MaterializedItems is not null)
            return node.MaterializedItems;

        var list = new List<View>();
        if (cv.ItemsSource is IEnumerable items)
        {
            foreach (var item in items)
            {
                View? view = null;
                if (cv.ItemTemplate is DataTemplate dt)
                {
                    var template = dt is DataTemplateSelector sel ? sel.SelectTemplate(item, cv) : dt;
                    if (template?.CreateContent() is View templatedView)
                    {
                        templatedView.BindingContext = item;
                        view = templatedView;
                    }
                }
                view ??= new Label { Text = item?.ToString() ?? string.Empty, Padding = new Thickness(8, 6) };
                view.Parent = cv;
                EnsureHandlerTree(view, _context);
                list.Add(view);
            }
        }
        node.MaterializedItems = list;
        return list;
    }

    private Size MeasureCollectionView(CollectionView cv, double wConstraint, double hConstraint)
    {
        var items = MaterializeCollectionItems(cv);
        if (items.Count == 0)
            return new Size(double.IsInfinity(wConstraint) ? 200 : wConstraint, 40);

        if (cv.ItemsLayout is GridItemsLayout gridLayout && gridLayout.Orientation == ItemsLayoutOrientation.Vertical)
        {
            int span = Math.Max(1, gridLayout.Span);
            double hSpace = gridLayout.HorizontalItemSpacing;
            double vSpace = gridLayout.VerticalItemSpacing;
            double totalW = double.IsInfinity(wConstraint) ? 400 : wConstraint;
            double cellW = Math.Max(1, (totalW - hSpace * (span - 1)) / span);
            double totalH = 0;
            for (int r = 0; r < items.Count; r += span)
            {
                double rowH = 0;
                for (int c = 0; c < span && r + c < items.Count; c++)
                {
                    var s = ((IView)items[r + c]).Measure(cellW, double.PositiveInfinity);
                    rowH = Math.Max(rowH, s.Height);
                }
                totalH += rowH + (r > 0 ? vSpace : 0);
            }
            return new Size(totalW, totalH);
        }

        if (cv.ItemsLayout is LinearItemsLayout linH && linH.Orientation == ItemsLayoutOrientation.Horizontal)
        {
            double space = linH.ItemSpacing;
            double sumW = 0, maxH = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var s = ((IView)items[i]).Measure(double.PositiveInfinity, hConstraint);
                sumW += s.Width + (i > 0 ? space : 0);
                maxH = Math.Max(maxH, s.Height);
            }
            return new Size(double.IsInfinity(wConstraint) ? sumW : Math.Min(sumW, wConstraint), maxH);
        }

        double vSpacing = cv.ItemsLayout is LinearItemsLayout linV ? linV.ItemSpacing : 4;
        double availW = double.IsInfinity(wConstraint) ? 300 : wConstraint;
        double sumH = 0, maxW = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var s = ((IView)items[i]).Measure(availW, double.PositiveInfinity);
            maxW = Math.Max(maxW, s.Width);
            sumH += s.Height + (i > 0 ? vSpacing : 0);
        }
        return new Size(double.IsInfinity(wConstraint) ? maxW : availW, sumH);
    }

    private void ArrangeCollectionView(CollectionView cv, Rect frame)
    {
        var items = MaterializeCollectionItems(cv);
        if (items.Count == 0) return;

        if (cv.ItemsLayout is GridItemsLayout gridLayout && gridLayout.Orientation == ItemsLayoutOrientation.Vertical)
        {
            int span = Math.Max(1, gridLayout.Span);
            double hSpace = gridLayout.HorizontalItemSpacing;
            double vSpace = gridLayout.VerticalItemSpacing;
            double cellW = Math.Max(1, (frame.Width - hSpace * (span - 1)) / span);
            double y = 0;
            for (int r = 0; r < items.Count; r += span)
            {
                double rowH = 0;
                for (int c = 0; c < span && r + c < items.Count; c++)
                {
                    var s = ((IView)items[r + c]).Measure(cellW, double.PositiveInfinity);
                    rowH = Math.Max(rowH, s.Height);
                }
                for (int c = 0; c < span && r + c < items.Count; c++)
                {
                    double x = c * (cellW + hSpace);
                    ((IView)items[r + c]).Arrange(new Rect(x, y, cellW, rowH));
                }
                y += rowH + vSpace;
            }
            return;
        }

        if (cv.ItemsLayout is LinearItemsLayout linH && linH.Orientation == ItemsLayoutOrientation.Horizontal)
        {
            double space = linH.ItemSpacing;
            double x = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var s = ((IView)items[i]).Measure(double.PositiveInfinity, frame.Height);
                ((IView)items[i]).Arrange(new Rect(x, 0, s.Width, frame.Height));
                x += s.Width + space;
            }
            return;
        }

        double vSpacing = cv.ItemsLayout is LinearItemsLayout linV ? linV.ItemSpacing : 4;
        double curY = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var s = ((IView)items[i]).Measure(frame.Width, double.PositiveInfinity);
            ((IView)items[i]).Arrange(new Rect(0, curY, frame.Width, s.Height));
            curY += s.Height + vSpacing;
        }
    }

    internal static Thickness SafeThickness(Thickness t, Thickness fallback)
    {
        if (!double.IsFinite(t.Left) || !double.IsFinite(t.Top) || !double.IsFinite(t.Right) || !double.IsFinite(t.Bottom))
            return fallback;
        return t;
    }

    internal static double SafeFontSize(double fontSize, double fallback = 14)
        => double.IsFinite(fontSize) && fontSize > 0 ? fontSize : fallback;

    private Size MeasureLeafView(IView view, double wConstraint, double hConstraint)
    {
        var profile = _context.Profile;

        switch (view)
        {
            case Label label:
                return MeasureTextBlock(
                    GetLabelText(label),
                    label.FontFamily,
                    SafeFontSize(label.FontSize),
                    label.FontAttributes,
                    double.IsFinite(label.LineHeight) && label.LineHeight > 0 ? label.LineHeight : 1.25,
                    double.IsFinite(label.CharacterSpacing) ? label.CharacterSpacing : 0,
                    SafeThickness(label.Padding, Thickness.Zero),
                    label.MaxLines,
                    wConstraint,
                    profile);

            case Button button:
            {
                var pad = SafeThickness(button.Padding, profile.ButtonDefaultPadding);
                if (pad == Thickness.Zero) pad = profile.ButtonDefaultPadding;
                var textSize = MeasureTextBlock(
                    button.Text ?? string.Empty,
                    button.FontFamily,
                    SafeFontSize(button.FontSize),
                    button.FontAttributes,
                    1.2,
                    double.IsFinite(button.CharacterSpacing) ? button.CharacterSpacing : 0,
                    Thickness.Zero,
                    1,
                    double.IsInfinity(wConstraint) ? double.PositiveInfinity : Math.Max(0, wConstraint - pad.HorizontalThickness),
                    profile);
                double w = Math.Max(profile.ButtonMinWidth, textSize.Width + pad.HorizontalThickness);
                double h = Math.Max(profile.ButtonMinHeight, textSize.Height + pad.VerticalThickness);
                return new Size(w, h);
            }

            case Entry entry:
            {
                string sample = !string.IsNullOrEmpty(entry.Text) ? entry.Text : (entry.Placeholder ?? "Text");
                var textSize = MeasureTextBlock(
                    sample,
                    entry.FontFamily,
                    SafeFontSize(entry.FontSize),
                    entry.FontAttributes,
                    1.2,
                    double.IsFinite(entry.CharacterSpacing) ? entry.CharacterSpacing : 0,
                    new Thickness(10, 6),
                    1,
                    wConstraint,
                    profile);
                double w = double.IsInfinity(wConstraint) ? Math.Max(140, textSize.Width) : wConstraint;
                double h = Math.Max(profile.EntryMinHeight, textSize.Height);
                return new Size(w, h);
            }

            case SearchBar sb:
            {
                double w = double.IsInfinity(wConstraint) ? 220 : wConstraint;
                return new Size(w, Math.Max(profile.EntryMinHeight + 2, 38));
            }

            case Picker:
            case DatePicker:
            case TimePicker:
            {
                double w = double.IsInfinity(wConstraint) ? 180 : wConstraint;
                return new Size(w, Math.Max(profile.EntryMinHeight, 36));
            }

            case Editor:
            {
                double w = double.IsInfinity(wConstraint) ? 200 : wConstraint;
                return new Size(w, 84);
            }

            case Stepper:
                return new Size(94, 32);

            case IndicatorView iv:
            {
                int count = Math.Max(1, iv.Count);
                double sz = iv.IndicatorSize > 0 ? iv.IndicatorSize : 8;
                return new Size(count * (sz + 6), sz + 4);
            }

            case Switch:
                return new Size(profile.SwitchWidth, profile.SwitchHeight);

            case CheckBox:
                return new Size(profile.CheckBoxSize, profile.CheckBoxSize);

            case RadioButton rb:
            {
                string text = rb.Content?.ToString() ?? string.Empty;
                var ts = MeasureTextBlock(text, rb.FontFamily, SafeFontSize(rb.FontSize), rb.FontAttributes, 1.2, 0, Thickness.Zero, 1, wConstraint, profile);
                return new Size(profile.CheckBoxSize + (string.IsNullOrEmpty(text) ? 0 : 8 + ts.Width), Math.Max(profile.CheckBoxSize, ts.Height));
            }

            case Slider:
                return new Size(double.IsInfinity(wConstraint) ? 180 : wConstraint, 28);

            case ProgressBar:
                return new Size(double.IsInfinity(wConstraint) ? 180 : wConstraint, 6);

            case ActivityIndicator:
                return new Size(28, 28);

            case BoxView:
                return new Size(40, 40);

            case SkiaSharp.Views.Maui.Controls.SKCanvasView skv:
            {
                double w = double.IsFinite(skv.WidthRequest) && skv.WidthRequest >= 0 ? skv.WidthRequest : (double.IsInfinity(wConstraint) ? 160 : wConstraint);
                double h = double.IsFinite(skv.HeightRequest) && skv.HeightRequest >= 0 ? skv.HeightRequest : (double.IsInfinity(hConstraint) ? 100 : Math.Min(100, hConstraint));
                return new Size(w, h);
            }

            case GraphicsView gv:
            {
                double w = double.IsFinite(gv.WidthRequest) && gv.WidthRequest >= 0 ? gv.WidthRequest : (double.IsInfinity(wConstraint) ? 120 : wConstraint);
                double h = double.IsFinite(gv.HeightRequest) && gv.HeightRequest >= 0 ? gv.HeightRequest : (double.IsInfinity(hConstraint) ? 44 : Math.Min(44, hConstraint));
                return new Size(w, h);
            }

            case IDrawable when view is VisualElement dve:
            {
                double w = double.IsFinite(dve.WidthRequest) && dve.WidthRequest >= 0 ? dve.WidthRequest : (double.IsInfinity(wConstraint) ? 120 : wConstraint);
                double h = double.IsFinite(dve.HeightRequest) && dve.HeightRequest >= 0 ? dve.HeightRequest : (double.IsInfinity(hConstraint) ? 44 : Math.Min(44, hConstraint));
                return new Size(w, h);
            }

            case Microsoft.Maui.Controls.Shapes.Path path:
            {
                if (double.IsFinite(path.WidthRequest) && path.WidthRequest >= 0 &&
                    double.IsFinite(path.HeightRequest) && path.HeightRequest >= 0)
                    return new Size(path.WidthRequest, path.HeightRequest);
                var bounds = SkiaMauiPainter.MeasureGeometryBounds(path.Data);
                double w = double.IsFinite(path.WidthRequest) && path.WidthRequest >= 0 ? path.WidthRequest : (bounds.Width > 0 ? bounds.Width : 24);
                double h = double.IsFinite(path.HeightRequest) && path.HeightRequest >= 0 ? path.HeightRequest : (bounds.Height > 0 ? bounds.Height : 24);
                return new Size(w, h);
            }

            case Shape shape:
                return new Size(
                    double.IsFinite(shape.WidthRequest) && shape.WidthRequest >= 0 ? shape.WidthRequest : 24,
                    double.IsFinite(shape.HeightRequest) && shape.HeightRequest >= 0 ? shape.HeightRequest : 24);

            case Image img:
            {
                if (double.IsFinite(img.WidthRequest) && img.WidthRequest >= 0 &&
                    double.IsFinite(img.HeightRequest) && img.HeightRequest >= 0)
                    return new Size(img.WidthRequest, img.HeightRequest);
                if (img.Source is FontImageSource fontSrc)
                {
                    double sz = SafeFontSize(fontSrc.Size, 24);
                    return new Size(
                        double.IsFinite(img.WidthRequest) && img.WidthRequest >= 0 ? img.WidthRequest : sz,
                        double.IsFinite(img.HeightRequest) && img.HeightRequest >= 0 ? img.HeightRequest : sz);
                }
                if (img.Source is FileImageSource fis)
                {
                    var bmp = _context.Fonts.ResolveImageFile(fis.File);
                    if (bmp is not null)
                        return new Size(bmp.Width, bmp.Height);
                }
                return new Size(24, 24);
            }

            default:
                return new Size(0, 0);
        }
    }

    internal static string GetLabelText(Label label)
    {
        string raw = label.FormattedText is { Spans.Count: > 0 } formatted
            ? string.Concat(formatted.Spans.Select(s => s.Text))
            : (label.Text ?? string.Empty);
        return label.TextTransform switch
        {
            TextTransform.Uppercase => raw.ToUpperInvariant(),
            TextTransform.Lowercase => raw.ToLowerInvariant(),
            _ => raw
        };
    }

    private Size MeasureTextBlock(
        string text,
        string? fontFamily,
        double fontSize,
        FontAttributes attrs,
        double lineHeightMultiplier,
        double characterSpacing,
        Thickness padding,
        int maxLines,
        double wConstraint,
        MauiPlatformProfile profile)
    {
        var font = _context.Fonts.ResolveFont(fontFamily, attrs, fontSize, profile);
        var metrics = font.Metrics;
        float baseLineHeight = Math.Max((float)(fontSize * 1.15), (-metrics.Ascent + metrics.Descent + metrics.Leading));
        float lineHeight = (float)(baseLineHeight * (lineHeightMultiplier > 0 ? lineHeightMultiplier : 1.0));

        if (string.IsNullOrEmpty(text))
            return new Size(padding.HorizontalThickness, lineHeight + padding.VerticalThickness);

        double availW = double.IsInfinity(wConstraint)
            ? double.PositiveInfinity
            : Math.Max(1, wConstraint - padding.HorizontalThickness);

        // Fast single-line path: avoids Split/List allocations for 95% of UI labels/buttons
        if (text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
        {
            float singleW = SkiaMauiPainter.MeasureLineWidth(text, font, (float)characterSpacing);
            if (double.IsInfinity(availW) || singleW <= availW)
                return new Size(singleW + padding.HorizontalThickness, lineHeight + padding.VerticalThickness);
        }

        var lines = SkiaMauiPainter.WrapText(text, font, (float)availW, (float)characterSpacing, maxLines);
        float maxW = 0;
        foreach (var line in lines)
        {
            float w = SkiaMauiPainter.MeasureLineWidth(line, font, (float)characterSpacing);
            if (w > maxW) maxW = w;
        }

        double totalW = Math.Ceiling(maxW) + padding.HorizontalThickness + 1;
        double totalH = Math.Ceiling(lines.Count * lineHeight) + padding.VerticalThickness;
        return new Size(totalW, totalH);
    }

    public static void EnsureHandlerTree(IView view, HeadlessMauiContext context)
    {
        if (view.Handler is null)
        {
            var handler = new HeadlessViewHandler(context);
            handler.SetVirtualView(view);
            view.Handler = handler;
        }
        AttachChildrenHandlers(view, context, recurseAttached: true);
    }

    private static void AttachChildrenHandlers(IView view, HeadlessMauiContext context, bool recurseAttached = false)
    {
        static void AttachChild(IView child, HeadlessMauiContext ctx, bool recurse)
        {
            if (child.Handler is null || recurse)
                EnsureHandlerTree(child, ctx);
        }

        if (view is Microsoft.Maui.ILayout layout)
        {
            for (int i = 0; i < layout.Count; i++)
                AttachChild(layout[i], context, recurseAttached);
        }
        else if (view is IContentView cv && cv.PresentedContent is IView content)
        {
            AttachChild(content, context, recurseAttached);
        }
        else if (view is IBorderView bv && bv.PresentedContent is IView bContent)
        {
            AttachChild(bContent, context, recurseAttached);
        }
        else if (view is IScrollView sv && sv.PresentedContent is IView sContent)
        {
            AttachChild(sContent, context, recurseAttached);
        }
        else if (view is IVisualTreeElement vte)
        {
            foreach (var child in vte.GetVisualChildren())
            {
                if (child is IView childView)
                    AttachChild(childView, context, recurseAttached);
            }
        }
    }
}

public sealed class HeadlessMauiContext : IMauiContext
{
    public MauiPlatformProfile Profile { get; }
    public HeadlessFontRegistry Fonts { get; }
    public IServiceProvider Services { get; }
    public IMauiHandlersFactory Handlers { get; }
    internal HeadlessAnimationManager Animations { get; }
    public int TotalAnimationTicks => Animations.TotalTicksExecuted;
    public int VisualMutationVersion { get; private set; }
    internal void NotifyVisualMutation() => VisualMutationVersion++;

    public HeadlessMauiContext(MauiPlatformProfile profile, HeadlessFontRegistry fonts)
    {
        Profile = profile;
        Fonts = fonts;
        Animations = new HeadlessAnimationManager();
        Services = new HeadlessServiceProvider(this, Animations);
        Handlers = new HeadlessHandlersFactory(this);
    }

    public int AdvanceVirtualFrames(int frameCount = 120) => Animations.StepVirtualTime(frameCount * 16.6667);

    private sealed class HeadlessServiceProvider(HeadlessMauiContext ctx, HeadlessAnimationManager animManager) : IServiceProvider
    {
        private readonly HeadlessDispatcher _dispatcher = new();

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IDispatcher)) return _dispatcher;
            if (serviceType == typeof(IAnimationManager)) return animManager;
            if (serviceType == typeof(IMauiHandlersFactory)) return ctx.Handlers;
            return null;
        }
    }

    private sealed class HeadlessHandlersFactory(HeadlessMauiContext ctx) : IMauiHandlersFactory
    {
        private readonly HeadlessHandlersCollection _collection = new();
        public IMauiHandlersCollection GetCollection() => _collection;
        public Type? GetHandlerType(Type iview) => typeof(HeadlessViewHandler);
        public IElementHandler? GetHandler(Type type) => new HeadlessViewHandler(ctx);
        public IElementHandler? GetHandler<T>() where T : IElement => new HeadlessViewHandler(ctx);
        public object? GetService(Type serviceType) => ctx.Services.GetService(serviceType);
    }

    private sealed class HeadlessHandlersCollection : List<Microsoft.Extensions.DependencyInjection.ServiceDescriptor>, IMauiHandlersCollection
    {
        public bool TryGetService(Type serviceType, out Microsoft.Extensions.DependencyInjection.ServiceDescriptor? descriptor)
        {
            descriptor = this.FirstOrDefault(d => d.ServiceType == serviceType);
            return descriptor is not null;
        }
    }
}
