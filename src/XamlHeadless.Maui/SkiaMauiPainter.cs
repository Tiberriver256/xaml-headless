using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Graphics.Skia;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using XamlHeadless.Core;

namespace XamlHeadless.Maui;

/// <summary>
/// Full SkiaSharp visual tree painter for .NET MAUI views arranged by real Microsoft.Maui.Controls layout.
/// Uses SKPathBuilder (zero obsolete SkiaSharp 4 warnings) and supports:
///   - Solid, LinearGradient, RadialGradient brushes (properly checking Brush.IsNullOrEmpty)
///   - Border with RoundRectangle/Ellipse/Path + StrokeDashArray/StrokeDashOffset (vertex-0 top-edge origin)
///   - VisualElement.Clip geometry, Shadow, Opacity, Translation/Scale/Rotation transforms, ZIndex ordering
///   - Rich FormattedText / Span inline typography, Label TextTransform & LineBreakMode truncation
///   - GraphicsView & generic IDrawable views (AlohaKit, Syncfusion.Maui.Toolkit SfView/SfDrawableView)
///   - SKCanvasView (SkiaSharp.Views.Maui.Controls) direct OnPaintSurface rendering
///   - CollectionView materialized items, Image (FontImageSource/FileImageSource/StreamImageSource),
///     Picker, DatePicker, TimePicker, SearchBar, Stepper, IndicatorView, Polygon/Polyline, and OS profiles
/// </summary>
public sealed class SkiaMauiPainter(HeadlessMauiContext context, TargetTheme theme) : IDisposable
{
    private readonly MauiPlatformProfile _profile = context.Profile;
    private readonly HeadlessFontRegistry _fonts = context.Fonts;
    private readonly bool _isDark = theme == TargetTheme.Dark;

    private readonly SKPaint _fillPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _strokePaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _textPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _layerPaint = new();

    public void Dispose()
    {
        _fillPaint.Dispose();
        _strokePaint.Dispose();
        _textPaint.Dispose();
        _layerPaint.Dispose();
    }

#pragma warning disable CS0618
    public static string ClassifyPainterCategory(IView view) => view switch
    {
        Border or Frame => "SupportedContainer",
        CollectionView or SwipeView or RefreshView => "SupportedContainer",
        SKCanvasView => "SkiaCanvasView",
        GraphicsView => "GraphicsViewDrawable",
        IDrawable => "GraphicsViewDrawable",
        Microsoft.Maui.ILayout or IContentView or IScrollView => "SupportedContainer",
        Button or Label or Entry or Editor or Switch or CheckBox or RadioButton
            or Slider or ProgressBar or ActivityIndicator or BoxView or Image
            or Picker or DatePicker or TimePicker or SearchBar or Stepper or IndicatorView
            or Shape => "SupportedNativeControl",
        _ => "GenericFallback"
    };
#pragma warning restore CS0618

    public static bool IsLeafControl(IView view) => view switch
    {
        RadioButton rb => rb.ControlTemplate is null && ((IContentView)rb).PresentedContent is not IView,
        SKCanvasView or GraphicsView => true,
        CollectionView or SwipeView or RefreshView => false,
        Microsoft.Maui.ILayout or IContentView or IBorderView or IScrollView => false,
        _ => true
    };

    public static bool HasVisibleBrush(Brush? brush, Color? fallbackColor)
    {
        if (brush is not null && !Brush.IsNullOrEmpty(brush))
        {
            if (brush is SolidColorBrush scb)
                return scb.Color is not null && scb.Color != Colors.Transparent && scb.Color.Alpha > 0f;
            if (brush is GradientBrush gb)
                return gb.GradientStops.Count > 0;
            return true;
        }
        return fallbackColor is not null && fallbackColor != Colors.Transparent && fallbackColor.Alpha > 0f;
    }

    public void PaintView(SKCanvas canvas, IView view)
    {
        if (view is VisualElement ve && !ve.IsVisible)
            return;
        if (view.Visibility != Visibility.Visible)
            return;

        Rect frame = GetViewFrame(view);
        if (frame.Width <= 0 && frame.Height <= 0 && view is not Microsoft.Maui.ILayout && view is not IContentView)
            return;

        int saveCount = canvas.Save();
        try
        {
            canvas.Translate((float)frame.X, (float)frame.Y);

            var bounds = new SKRect(0, 0, (float)frame.Width, (float)frame.Height);

            if (view is VisualElement tve)
            {
                if (tve.TranslationX != 0 || tve.TranslationY != 0)
                    canvas.Translate((float)tve.TranslationX, (float)tve.TranslationY);

                if (tve.Rotation != 0 || tve.Scale != 1.0 || tve.ScaleX != 1.0 || tve.ScaleY != 1.0)
                {
                    float px = (float)(frame.Width * tve.AnchorX);
                    float py = (float)(frame.Height * tve.AnchorY);
                    canvas.Translate(px, py);
                    if (tve.Rotation != 0) canvas.RotateDegrees((float)tve.Rotation);
                    float sx = (float)(tve.Scale * tve.ScaleX);
                    float sy = (float)(tve.Scale * tve.ScaleY);
                    if (sx != 1f || sy != 1f) canvas.Scale(sx, sy);
                    canvas.Translate(-px, -py);
                }

                // Honor VisualElement.Clip geometry on any view
                if (tve.Clip is not null)
                {
                    using var clipPath = GeometryToSKPath(tve.Clip);
                    if (clipPath is not null && !clipPath.IsEmpty)
                        canvas.ClipPath(clipPath, SKClipOperation.Intersect, true);
                }

                double opacity = tve.Opacity * (tve.IsEnabled ? 1.0 : 0.45);
                if (opacity <= 0.001)
                    return;
                if (opacity < 0.999)
                {
                    _layerPaint.Color = SKColors.White.WithAlpha((byte)Math.Clamp(opacity * 255, 0, 255));
                    canvas.SaveLayer(_layerPaint);
                }
            }

            switch (view)
            {
                case Border border:
                    PaintBorder(canvas, border, bounds);
                    break;

#pragma warning disable CS0618
                case Frame legacyFrame:
                    PaintLegacyFrame(canvas, legacyFrame, bounds);
                    break;
#pragma warning restore CS0618

                case CollectionView collectionView:
                    PaintCollectionView(canvas, collectionView, bounds);
                    break;

                case GraphicsView gv:
                    PaintBackground(canvas, gv, bounds);
                    PaintGraphicsView(canvas, gv, bounds);
                    break;

                case Button button:
                    PaintButton(canvas, button, bounds);
                    break;

                case Label label:
                    PaintBackground(canvas, label, bounds);
                    PaintLabel(canvas, label, bounds);
                    break;

                case Entry entry:
                    PaintEntry(canvas, entry, bounds);
                    break;

                case SearchBar searchBar:
                    PaintSearchBar(canvas, searchBar, bounds);
                    break;

                case Picker picker:
                    PaintDropdownControl(canvas, picker, bounds,
                        picker.SelectedItem?.ToString() ?? picker.Title ?? "Select…",
                        picker.TextColor, picker.TitleColor, picker.FontFamily, picker.FontSize, picker.FontAttributes, isPlaceholder: picker.SelectedItem is null);
                    break;

                case DatePicker datePicker:
                    PaintDropdownControl(canvas, datePicker, bounds,
                        (datePicker.Date ?? DateTime.Today).ToString(string.IsNullOrEmpty(datePicker.Format) ? "d" : datePicker.Format),
                        datePicker.TextColor, null, datePicker.FontFamily, datePicker.FontSize, datePicker.FontAttributes, isPlaceholder: false);
                    break;

                case TimePicker timePicker:
                    PaintDropdownControl(canvas, timePicker, bounds,
                        DateTime.Today.Add(timePicker.Time ?? TimeSpan.Zero).ToString("t"),
                        timePicker.TextColor, null, timePicker.FontFamily, timePicker.FontSize, timePicker.FontAttributes, isPlaceholder: false);
                    break;

                case Editor editor:
                    PaintEditor(canvas, editor, bounds);
                    break;

                case Stepper stepper:
                    PaintStepper(canvas, stepper, bounds);
                    break;

                case IndicatorView indicator:
                    PaintIndicatorView(canvas, indicator, bounds);
                    break;

                case Switch sw:
                    PaintSwitch(canvas, sw, bounds);
                    break;

                case CheckBox cb:
                    PaintCheckBox(canvas, cb, bounds);
                    break;

                case RadioButton rb when rb.ControlTemplate is null && ((IContentView)rb).PresentedContent is not IView:
                    PaintRadioButton(canvas, rb, bounds);
                    break;

                case Slider slider:
                    PaintSlider(canvas, slider, bounds);
                    break;

                case ProgressBar pb:
                    PaintProgressBar(canvas, pb, bounds);
                    break;

                case ActivityIndicator ai:
                    PaintActivityIndicator(canvas, ai, bounds);
                    break;

                case BoxView box:
                    PaintBoxView(canvas, box, bounds);
                    break;

                case Image img:
                    PaintBackground(canvas, img, bounds);
                    PaintImage(canvas, img, bounds);
                    break;

                case SKCanvasView skView:
                    PaintBackground(canvas, skView, bounds);
                    PaintSKCanvasView(canvas, skView, bounds);
                    break;

                case Shape shape:
                    PaintShape(canvas, shape, bounds);
                    break;

                default:
                    PaintContainer(canvas, view, bounds);
                    break;
            }
        }
        finally
        {
            canvas.RestoreToCount(saveCount);
        }
    }

    private void PaintSKCanvasView(SKCanvas canvas, SKCanvasView skView, SKRect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        float scale = canvas.TotalMatrix.ScaleX > 0 ? canvas.TotalMatrix.ScaleX : 1f;
        int w = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        int h = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var subSurface = SKSurface.Create(info);
        if (subSurface is null) return;
        subSurface.Canvas.Clear(SKColors.Transparent);
        if (skView.IgnorePixelScaling && scale != 1f)
            subSurface.Canvas.Scale(scale, scale);
        else if (scale != 1f)
            subSurface.Canvas.Scale(scale, scale);

        var logicalInfo = new SKImageInfo((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height), SKColorType.Rgba8888, SKAlphaType.Premul);
        ((ISKCanvasView)skView).OnPaintSurface(new SKPaintSurfaceEventArgs(subSurface, logicalInfo));
        subSurface.Canvas.Flush();

        using var img = subSurface.Snapshot();
        canvas.DrawImage(img, bounds, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    }

    private void PaintContainer(SKCanvas canvas, IView view, SKRect bounds)
    {
        if (view is VisualElement ve)
        {
            bool hasClip = (view is Layout l && l.IsClippedToBounds) || view is ScrollView;
            if (ve.Shadow is not null)
                DrawDropShadow(canvas, bounds, 0, ve.Shadow);

            PaintBackground(canvas, ve, bounds);

            if (hasClip)
            {
                canvas.Save();
                canvas.ClipRect(bounds);
            }

            if (view is ScrollView sv && (sv.ScrollX != 0 || sv.ScrollY != 0))
                canvas.Translate(-(float)sv.ScrollX, -(float)sv.ScrollY);

            // Support any view implementing IDrawable directly (e.g. Syncfusion.Maui.Toolkit SfView / SfDrawableView)
            IDrawable? directDrawable = view is IDrawable d ? d : null;
            string? drawOrder = directDrawable is not null ? GetDrawingOrderName(view) : null;
            bool drawBelow = directDrawable is not null && !string.Equals(drawOrder, "NoDraw", StringComparison.Ordinal) && !string.Equals(drawOrder, "AboveContent", StringComparison.Ordinal);
            bool drawAbove = directDrawable is not null && string.Equals(drawOrder, "AboveContent", StringComparison.Ordinal);

            if (drawBelow && bounds.Width > 0 && bounds.Height > 0)
            {
                InvokeDirectDrawableSafely(canvas, view, directDrawable!, bounds);
            }

            PaintChildren(canvas, view);

            if (drawAbove && bounds.Width > 0 && bounds.Height > 0)
            {
                InvokeDirectDrawableSafely(canvas, view, directDrawable!, bounds);
            }

            if (hasClip)
                canvas.Restore();
        }
        else
        {
            PaintChildren(canvas, view);
        }
    }

    private void InvokeDirectDrawableSafely(SKCanvas canvas, IView view, IDrawable drawable, SKRect bounds)
    {
        canvas.Save();
        canvas.ClipRect(bounds);
        try
        {
            var skiaCanvas = new SkiaCanvas { Canvas = canvas };
            drawable.Draw(skiaCanvas, new RectF(0, 0, bounds.Width, bounds.Height));
        }
        catch (NotImplementedException)
        {
            // Some multi-targeted MAUI toolkits (e.g. Syncfusion.Maui.Toolkit net9.0 bait DLL) draw shapes/borders
            // cleanly on SkiaCanvas, then throw NotImplementedException inside platform-specific CanvasExtensions.DrawText.
            // Preserve all already-drawn canvas geometry and render the control's Text/Hint cleanly with SkiaSharp.
            PaintDrawableTextFallback(canvas, view, bounds);
        }
        finally
        {
            canvas.Restore();
        }
    }

    private void PaintDrawableTextFallback(SKCanvas canvas, IView view, SKRect bounds)
    {
        var t = view.GetType();
        if (t.Name.Contains("TextInputLayout", StringComparison.Ordinal))
        {
            string? hint = t.GetProperty("Hint")?.GetValue(view) as string;
            if (!string.IsNullOrWhiteSpace(hint))
            {
                var hintRect = new SKRect(bounds.Left + 14, bounds.Top, bounds.Right - 14, bounds.Top + 18);
                DrawTextInRect(canvas, hint, hintRect, null, 11.5, FontAttributes.None,
                    _isDark ? new SKColor(0xA1, 0xA1, 0xAA) : new SKColor(0x47, 0x55, 0x69),
                    TextAlignment.Start, TextAlignment.Center, 1.1, 0, 1, TextDecorations.None);
            }
            return;
        }

        string? text = t.GetProperty("Text")?.GetValue(view) as string;
        if (string.IsNullOrWhiteSpace(text)) return;

        Color? textColor = t.GetProperty("TextColor")?.GetValue(view) as Color;
        string? fontFamily = t.GetProperty("FontFamily")?.GetValue(view) as string;
        double fontSize = t.GetProperty("FontSize")?.GetValue(view) is double fs && double.IsFinite(fs) && fs > 0 ? fs : 14.0;
        FontAttributes attrs = t.GetProperty("FontAttributes")?.GetValue(view) is FontAttributes fa ? fa : FontAttributes.None;
        SKColor fg = textColor is not null ? ToSKColor(textColor) : (_isDark ? SKColors.White : new SKColor(0x18, 0x18, 0x1B));

        DrawTextInRect(canvas, text, bounds, fontFamily, fontSize, attrs, fg,
            TextAlignment.Center, TextAlignment.Center, 1.2, 0, 1, TextDecorations.None);
    }

    private static string? GetDrawingOrderName(object view)
    {
        var prop = view.GetType().GetProperty("DrawingOrder");
        return prop?.GetValue(view)?.ToString();
    }

    private void PaintCollectionView(SKCanvas canvas, CollectionView cv, SKRect bounds)
    {
        PaintBackground(canvas, cv, bounds);
        if (cv.Handler?.PlatformView is HeadlessPlatformNode { MaterializedItems: { Count: > 0 } items })
        {
            canvas.Save();
            canvas.ClipRect(bounds);
            foreach (var item in items)
                PaintView(canvas, item);
            canvas.Restore();
        }
    }

    private void PaintChildren(SKCanvas canvas, IView view)
    {
        if (view is Microsoft.Maui.ILayout layout)
        {
            // Fast path: avoid allocation unless at least one child uses a non-zero ZIndex
            bool hasZIndex = false;
            for (int i = 0; i < layout.Count; i++)
            {
                if (layout[i].ZIndex != 0) { hasZIndex = true; break; }
            }
            if (!hasZIndex)
            {
                for (int i = 0; i < layout.Count; i++)
                    PaintView(canvas, layout[i]);
            }
            else
            {
                var ordered = new List<(IView Child, int Z, int Index)>(layout.Count);
                for (int i = 0; i < layout.Count; i++)
                    ordered.Add((layout[i], layout[i].ZIndex, i));
                ordered.Sort((a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Index.CompareTo(b.Index));
                foreach (var entry in ordered)
                    PaintView(canvas, entry.Child);
            }
        }
        else if (view is SwipeView swipe && swipe.Content is IView swipeContent)
        {
            PaintView(canvas, swipeContent);
        }
        else if (view is RefreshView refresh && refresh.Content is IView refreshContent)
        {
            PaintView(canvas, refreshContent);
        }
        else if (view is IContentView cv && cv.PresentedContent is IView content)
        {
            PaintView(canvas, content);
        }
        else if (view is IBorderView bv && bv.PresentedContent is IView bContent)
        {
            PaintView(canvas, bContent);
        }
        else if (view is IScrollView sv && sv.PresentedContent is IView sContent)
        {
            PaintView(canvas, sContent);
        }
        else if (view is IVisualTreeElement vte)
        {
            foreach (var child in vte.GetVisualChildren())
            {
                if (child is IView childView)
                    PaintView(canvas, childView);
            }
        }
    }

    private void PaintBorder(SKCanvas canvas, Border border, SKRect bounds)
    {
        using var shapePath = BuildBorderShapePath(border.StrokeShape, bounds);

        if (border.Shadow is not null && (!_profile.ClipsShadowWhenRoundedWithoutWrapper || border.StrokeShape is null))
            DrawPathShadow(canvas, shapePath, border.Shadow);

        using var fillPaint = CreateBrushPaint(border.Background, border.BackgroundColor, bounds);
        if (fillPaint is not null)
            canvas.DrawPath(shapePath, fillPaint);

        if (border.Content is not null)
        {
            canvas.Save();
            canvas.ClipPath(shapePath, SKClipOperation.Intersect, true);
            PaintView(canvas, border.Content);
            canvas.Restore();
        }

        if (HasVisibleBrush(border.Stroke, null) && border.StrokeThickness > 0)
        {
            using var strokePaint = CreateBrushPaint(border.Stroke, null, bounds);
            if (strokePaint is not null)
            {
                float sw = (float)border.StrokeThickness;
                strokePaint.Style = SKPaintStyle.Stroke;
                strokePaint.StrokeWidth = sw;
                strokePaint.IsAntialias = true;

                // Support StrokeDashArray & StrokeDashOffset (critical for UraniumUI Material 3 notched borders!)
                if (border.StrokeDashArray is { Count: > 0 } dashes)
                {
                    var intervals = new float[dashes.Count % 2 == 0 ? dashes.Count : dashes.Count * 2];
                    for (int i = 0; i < intervals.Length; i++)
                        intervals[i] = Math.Max(0.01f, (float)dashes[i % dashes.Count] * sw);
                    float phase = (float)(border.StrokeDashOffset * sw);
                    strokePaint.PathEffect = SKPathEffect.CreateDash(intervals, phase);
                }

                canvas.DrawPath(shapePath, strokePaint);
            }
        }
    }

#pragma warning disable CS0618
    private void PaintLegacyFrame(SKCanvas canvas, Frame frame, SKRect bounds)
    {
        float radius = frame.CornerRadius >= 0 ? frame.CornerRadius : 5f;
        using var rrect = new SKRoundRect(bounds, radius, radius);

        if (frame.Shadow is not null)
            DrawDropShadow(canvas, bounds, radius, frame.Shadow);
        else if (frame.HasShadow)
            DrawElevationShadow(canvas, bounds, radius, 4f);

        using var fill = CreateBrushPaint(frame.Background, frame.BackgroundColor, bounds);
        if (fill is not null)
            canvas.DrawRoundRect(rrect, fill);

        if (frame.Content is not null)
        {
            canvas.Save();
            if (frame.IsClippedToBounds)
                canvas.ClipRoundRect(rrect, SKClipOperation.Intersect, true);
            PaintView(canvas, frame.Content);
            canvas.Restore();
        }

        if (frame.BorderColor is not null && frame.BorderColor != Colors.Transparent)
        {
            using var stroke = new SKPaint
            {
                Color = ToSKColor(frame.BorderColor),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1f,
                IsAntialias = true
            };
            canvas.DrawRoundRect(rrect, stroke);
        }
    }
#pragma warning restore CS0618

    private void PaintGraphicsView(SKCanvas canvas, GraphicsView gv, SKRect bounds)
    {
        if (gv.Drawable is null || bounds.Width <= 0 || bounds.Height <= 0)
            return;

        canvas.Save();
        canvas.ClipRect(bounds);
        var skiaCanvas = new SkiaCanvas { Canvas = canvas };
        gv.Drawable.Draw(skiaCanvas, new RectF(0, 0, bounds.Width, bounds.Height));
        canvas.Restore();
    }

    private void PaintButton(SKCanvas canvas, Button button, SKRect bounds)
    {
        float insetY = (float)_profile.ButtonVerticalInset;
        var drawRect = insetY > 0 && bounds.Height > insetY * 2 + 12
            ? new SKRect(bounds.Left, bounds.Top + insetY, bounds.Right, bounds.Bottom - insetY)
            : bounds;

        float radius = button.CornerRadius >= 0
            ? button.CornerRadius
            : (float)_profile.ButtonDefaultCornerRadius;

        // Distinguish explicitly transparent buttons (including Color.WithAlpha(0) such as UraniumUI DynamicTint)
        // from unset default buttons (note: Brush.Default is SolidColorBrush with Color == null -> IsEmpty == true!).
        bool explicitlyTransparent =
            (button.Background is SolidColorBrush scb && !Brush.IsNullOrEmpty(button.Background) && scb.Color is not null && scb.Color.Alpha <= 0f) ||
            (button.BackgroundColor is not null && button.BackgroundColor.Alpha <= 0f);
        bool hasVisibleBg = HasVisibleBrush(button.Background, button.BackgroundColor);

        if (button.Shadow is not null)
            DrawDropShadow(canvas, drawRect, radius, button.Shadow);
        else if (_profile.ButtonDrawsShadowByDefault && !explicitlyTransparent && (hasVisibleBg || button.BorderWidth <= 0))
            DrawElevationShadow(canvas, drawRect, radius, 2.5f);

        if (hasVisibleBg)
        {
            using var bgPaint = CreateBrushPaint(button.Background, button.BackgroundColor, drawRect);
            if (bgPaint is not null)
                canvas.DrawRoundRect(drawRect, radius, radius, bgPaint);
        }
        else if (!explicitlyTransparent && button.BorderWidth <= 0)
        {
            using var defaultFill = new SKPaint
            {
                Color = ParseHex(_profile.DefaultAccentHex),
                IsAntialias = true
            };
            canvas.DrawRoundRect(drawRect, radius, radius, defaultFill);
        }

        if (button.BorderColor is not null && button.BorderColor != Colors.Transparent && button.BorderWidth > 0)
        {
            using var stroke = new SKPaint
            {
                Color = ToSKColor(button.BorderColor),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (float)button.BorderWidth,
                IsAntialias = true
            };
            canvas.DrawRoundRect(drawRect, radius, radius, stroke);
        }
        else if (_profile.Kind == PlatformProfileKind.MauiWindows && !explicitlyTransparent)
        {
            using var winBorder = new SKPaint
            {
                Color = _isDark ? new SKColor(255, 255, 255, 28) : new SKColor(0, 0, 0, 24),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1f,
                IsAntialias = true
            };
            canvas.DrawRoundRect(drawRect, radius, radius, winBorder);
        }

        string text = button.Text ?? string.Empty;
        if (!string.IsNullOrEmpty(text))
        {
            var pad = HeadlessViewHandler.SafeThickness(button.Padding, _profile.ButtonDefaultPadding);
            if (pad == Thickness.Zero) pad = _profile.ButtonDefaultPadding;
            var textRect = new SKRect(
                drawRect.Left + (float)pad.Left,
                drawRect.Top + (float)pad.Top,
                drawRect.Right - (float)pad.Right,
                drawRect.Bottom - (float)pad.Bottom);

            var textColor = button.TextColor is not null
                ? ToSKColor(button.TextColor)
                : (explicitlyTransparent ? ParseHex(_profile.DefaultAccentHex) : SKColors.White);

            DrawTextInRect(
                canvas,
                text,
                textRect,
                button.FontFamily,
                HeadlessViewHandler.SafeFontSize(button.FontSize),
                button.FontAttributes,
                textColor,
                TextAlignment.Center,
                TextAlignment.Center,
                1.2,
                double.IsFinite(button.CharacterSpacing) ? button.CharacterSpacing : 0,
                1,
                TextDecorations.None);
        }
    }

    private void PaintLabel(SKCanvas canvas, Label label, SKRect bounds)
    {
        var pad = HeadlessViewHandler.SafeThickness(label.Padding, Thickness.Zero);
        var textRect = new SKRect(
            bounds.Left + (float)pad.Left,
            bounds.Top + (float)pad.Top,
            bounds.Right - (float)pad.Right,
            bounds.Bottom - (float)pad.Bottom);

        var defaultFg = _isDark ? new SKColor(0xF4, 0xF4, 0xF5) : new SKColor(0x18, 0x18, 0x1B);

        // Rich multi-span FormattedText support
        if (label.FormattedText is { Spans.Count: > 0 } formatted)
        {
            DrawFormattedSpans(canvas, label, formatted, textRect, defaultFg);
            return;
        }

        string text = HeadlessViewHandler.GetLabelText(label);
        if (string.IsNullOrEmpty(text)) return;

        var fg = label.TextColor is not null ? ToSKColor(label.TextColor) : defaultFg;
        double fontSize = HeadlessViewHandler.SafeFontSize(label.FontSize);
        int maxLines = label.MaxLines;
        if (label.LineBreakMode is LineBreakMode.TailTruncation or LineBreakMode.HeadTruncation or LineBreakMode.MiddleTruncation)
        {
            var font = _fonts.ResolveFont(label.FontFamily, label.FontAttributes, fontSize, _profile);
            text = TruncateText(text, font, textRect.Width, label.LineBreakMode);
            if (maxLines <= 0) maxLines = 1;
        }

        DrawTextInRect(
            canvas,
            text,
            textRect,
            label.FontFamily,
            fontSize,
            label.FontAttributes,
            fg,
            label.HorizontalTextAlignment,
            label.VerticalTextAlignment,
            double.IsFinite(label.LineHeight) && label.LineHeight > 0 ? label.LineHeight : 1.25,
            double.IsFinite(label.CharacterSpacing) ? label.CharacterSpacing : 0,
            maxLines,
            label.TextDecorations);
    }

    private static string TruncateText(string text, SKFont font, float maxWidth, LineBreakMode mode)
    {
        if (maxWidth <= 0 || font.MeasureText(text) <= maxWidth)
            return text;
        const string ellipsis = "…";
        float ellW = font.MeasureText(ellipsis);
        if (ellW >= maxWidth) return ellipsis;
        float avail = maxWidth - ellW;

        if (mode == LineBreakMode.HeadTruncation)
        {
            int start = text.Length;
            while (start > 0 && font.MeasureText(text[(start - 1)..]) <= avail)
                start--;
            return ellipsis + text[start..];
        }
        if (mode == LineBreakMode.MiddleTruncation)
        {
            int left = 0, right = 0;
            while (left + right < text.Length)
            {
                string cand = text[..(left + 1)] + ellipsis + text[(text.Length - right)..];
                if (font.MeasureText(cand) > maxWidth) break;
                left++;
                if (left + right >= text.Length) break;
                cand = text[..left] + ellipsis + text[(text.Length - right - 1)..];
                if (font.MeasureText(cand) > maxWidth) break;
                right++;
            }
            return text[..left] + ellipsis + text[(text.Length - right)..];
        }
        // TailTruncation
        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (font.MeasureText(text[..mid]) <= avail) lo = mid;
            else hi = mid - 1;
        }
        return text[..lo].TrimEnd() + ellipsis;
    }

    private void DrawFormattedSpans(SKCanvas canvas, Label label, FormattedString formatted, SKRect rect, SKColor defaultFg)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        double baseSize = HeadlessViewHandler.SafeFontSize(label.FontSize);
        float maxLineH = (float)(baseSize * 1.35);

        // Compute total single-line width for horizontal alignment
        float totalW = 0;
        var measuredSpans = new List<(Span Span, SKFont Font, SKColor Color, float Width)>();
        foreach (var span in formatted.Spans)
        {
            if (string.IsNullOrEmpty(span.Text)) continue;
            double sz = HeadlessViewHandler.SafeFontSize(span.FontSize, baseSize);
            var tf = _fonts.Resolve(span.FontFamily ?? label.FontFamily, span.FontAttributes != FontAttributes.None ? span.FontAttributes : label.FontAttributes, _profile);
            var font = new SKFont(tf, (float)sz) { Subpixel = true, Edging = SKFontEdging.Antialias };
            var color = span.TextColor is not null ? ToSKColor(span.TextColor) : (label.TextColor is not null ? ToSKColor(label.TextColor) : defaultFg);
            float w = font.MeasureText(span.Text);
            var m = font.Metrics;
            maxLineH = Math.Max(maxLineH, -m.Ascent + m.Descent + m.Leading);
            measuredSpans.Add((span, font, color, w));
            totalW += w;
        }

        try
        {
            float startX = label.HorizontalTextAlignment switch
            {
                TextAlignment.Center => rect.Left + Math.Max(0, (rect.Width - totalW) / 2f),
                TextAlignment.End => rect.Right - totalW,
                _ => rect.Left
            };
            float startY = label.VerticalTextAlignment switch
            {
                TextAlignment.Center => rect.Top + (rect.Height - maxLineH) / 2f,
                TextAlignment.End => rect.Bottom - maxLineH,
                _ => rect.Top
            };

            canvas.Save();
            canvas.ClipRect(rect);
            float curX = startX;
            float curY = startY;

            foreach (var (span, font, color, w) in measuredSpans)
            {
                if (curX + w > rect.Right && curX > rect.Left)
                {
                    curX = rect.Left;
                    curY += maxLineH;
                }
                var m = font.Metrics;
                float baselineY = curY - m.Ascent;

                if (span.BackgroundColor is not null && span.BackgroundColor != Colors.Transparent)
                {
                    _fillPaint.Color = ToSKColor(span.BackgroundColor);
                    canvas.DrawRect(new SKRect(curX, curY, curX + w, curY + maxLineH), _fillPaint);
                }

                _textPaint.Color = color;
                canvas.DrawText(span.Text, curX, baselineY, SKTextAlign.Left, font, _textPaint);

                var dec = span.TextDecorations != TextDecorations.None ? span.TextDecorations : label.TextDecorations;
                if ((dec & TextDecorations.Underline) != 0)
                    canvas.DrawLine(curX, baselineY + 2, curX + w, baselineY + 2, _textPaint);
                if ((dec & TextDecorations.Strikethrough) != 0)
                    canvas.DrawLine(curX, baselineY + m.Ascent * 0.35f, curX + w, baselineY + m.Ascent * 0.35f, _textPaint);

                curX += w;
            }
            canvas.Restore();
        }
        finally
        {
            foreach (var item in measuredSpans)
                item.Font.Dispose();
        }
    }

    private void PaintEntry(SKCanvas canvas, Entry entry, SKRect bounds)
    {
        float radius = (float)_profile.EntryDefaultCornerRadius;
        bool hasExplicitBg = HasVisibleBrush(entry.Background, entry.BackgroundColor);
        bool isBorderlessSubControl = entry.GetType().Name.Contains("EntryView", StringComparison.OrdinalIgnoreCase);

        if (hasExplicitBg)
        {
            using var bg = CreateBrushPaint(entry.Background, entry.BackgroundColor, bounds);
            if (bg is not null)
                canvas.DrawRoundRect(bounds, radius, radius, bg);
        }
        else if (!isBorderlessSubControl && !_profile.EntryUsesBottomUnderlineOnly)
        {
            using var fill = new SKPaint
            {
                Color = _isDark ? new SKColor(0x27, 0x27, 0x2A) : SKColors.White,
                IsAntialias = true
            };
            canvas.DrawRoundRect(bounds, radius, radius, fill);

            using var stroke = new SKPaint
            {
                Color = _isDark ? new SKColor(0x52, 0x52, 0x5B) : new SKColor(0xD4, 0xD4, 0xD8),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1f,
                IsAntialias = true
            };
            canvas.DrawRoundRect(bounds, radius, radius, stroke);
        }

        if (!isBorderlessSubControl && _profile.EntryUsesBottomUnderlineOnly && !hasExplicitBg)
        {
            using var line = new SKPaint
            {
                Color = _isDark ? new SKColor(0xA1, 0xA1, 0xAA) : new SKColor(0x71, 0x71, 0x7A),
                StrokeWidth = 1.5f,
                IsAntialias = true
            };
            canvas.DrawLine(bounds.Left + 2, bounds.Bottom - 2, bounds.Right - 2, bounds.Bottom - 2, line);
        }
        else if (!isBorderlessSubControl && _profile.Kind == PlatformProfileKind.MauiWindows && !hasExplicitBg)
        {
            using var bottomAccent = new SKPaint
            {
                Color = _isDark ? new SKColor(0x9A, 0x9A, 0x9A) : new SKColor(0x86, 0x86, 0x86),
                StrokeWidth = 1.5f,
                IsAntialias = true
            };
            canvas.DrawLine(bounds.Left + radius, bounds.Bottom - 0.75f, bounds.Right - radius, bounds.Bottom - 0.75f, bottomAccent);
        }

        bool showingPlaceholder = string.IsNullOrEmpty(entry.Text);
        string display = showingPlaceholder
            ? (entry.Placeholder ?? string.Empty)
            : (entry.IsPassword ? new string('•', entry.Text.Length) : entry.Text);

        if (!string.IsNullOrEmpty(display))
        {
            var fg = showingPlaceholder
                ? (entry.PlaceholderColor is not null ? ToSKColor(entry.PlaceholderColor) : new SKColor(0x9C, 0xA3, 0xAF))
                : (entry.TextColor is not null ? ToSKColor(entry.TextColor) : (_isDark ? SKColors.White : new SKColor(0x18, 0x18, 0x1B)));

            var textRect = new SKRect(bounds.Left + 10, bounds.Top + 4, bounds.Right - 10, bounds.Bottom - 4);
            DrawTextInRect(
                canvas,
                display,
                textRect,
                entry.FontFamily,
                HeadlessViewHandler.SafeFontSize(entry.FontSize),
                entry.FontAttributes,
                fg,
                entry.HorizontalTextAlignment,
                entry.VerticalTextAlignment,
                1.2,
                double.IsFinite(entry.CharacterSpacing) ? entry.CharacterSpacing : 0,
                1,
                TextDecorations.None);
        }
    }

    private void PaintSearchBar(SKCanvas canvas, SearchBar sb, SKRect bounds)
    {
        float radius = _profile.Kind == PlatformProfileKind.MauiAndroid ? bounds.Height / 2f : (float)_profile.EntryDefaultCornerRadius + 2f;
        using var fill = CreateBrushPaint(sb.Background, sb.BackgroundColor, bounds) ?? new SKPaint
        {
            Color = _isDark ? new SKColor(0x27, 0x27, 0x2A) : new SKColor(0xF1, 0xF5, 0xF9),
            IsAntialias = true
        };
        canvas.DrawRoundRect(bounds, radius, radius, fill);

        using var border = new SKPaint
        {
            Color = _isDark ? new SKColor(0x3F, 0x3F, 0x46) : new SKColor(0xCB, 0xD5, 0xE1),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(bounds, radius, radius, border);

        // Magnifying glass icon
        float cx = bounds.Left + 17f;
        float cy = bounds.MidY - 1f;
        using var iconPaint = new SKPaint
        {
            Color = _isDark ? new SKColor(0xA1, 0xA1, 0xAA) : new SKColor(0x64, 0x74, 0x8B),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.6f,
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };
        canvas.DrawCircle(cx, cy, 5.5f, iconPaint);
        canvas.DrawLine(cx + 4f, cy + 4f, cx + 8f, cy + 8f, iconPaint);

        bool placeholder = string.IsNullOrEmpty(sb.Text);
        string display = placeholder ? (sb.Placeholder ?? "Search") : sb.Text;
        var fg = placeholder
            ? (sb.PlaceholderColor is not null ? ToSKColor(sb.PlaceholderColor) : new SKColor(0x94, 0xA3, 0xB8))
            : (sb.TextColor is not null ? ToSKColor(sb.TextColor) : (_isDark ? SKColors.White : new SKColor(0x0F, 0x17, 0x2A)));

        var textRect = new SKRect(bounds.Left + 32, bounds.Top + 4, bounds.Right - 10, bounds.Bottom - 4);
        DrawTextInRect(canvas, display, textRect, sb.FontFamily, HeadlessViewHandler.SafeFontSize(sb.FontSize), sb.FontAttributes, fg, TextAlignment.Start, TextAlignment.Center, 1.2, 0, 1, TextDecorations.None);
    }

    private void PaintDropdownControl(
        SKCanvas canvas, VisualElement ve, SKRect bounds, string text,
        Color? textColor, Color? placeholderColor, string? fontFamily, double fontSize, FontAttributes attrs, bool isPlaceholder)
    {
        float radius = (float)_profile.EntryDefaultCornerRadius;
        using var fill = CreateBrushPaint(ve.Background, ve.BackgroundColor, bounds) ?? new SKPaint
        {
            Color = _isDark ? new SKColor(0x27, 0x27, 0x2A) : SKColors.White,
            IsAntialias = true
        };
        canvas.DrawRoundRect(bounds, radius, radius, fill);

        using var stroke = new SKPaint
        {
            Color = _isDark ? new SKColor(0x52, 0x52, 0x5B) : new SKColor(0xD4, 0xD4, 0xD8),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(bounds, radius, radius, stroke);

        var fg = isPlaceholder
            ? (placeholderColor is not null ? ToSKColor(placeholderColor) : new SKColor(0x9C, 0xA3, 0xAF))
            : (textColor is not null ? ToSKColor(textColor) : (_isDark ? SKColors.White : new SKColor(0x18, 0x18, 0x1B)));

        var textRect = new SKRect(bounds.Left + 10, bounds.Top + 4, bounds.Right - 28, bounds.Bottom - 4);
        DrawTextInRect(canvas, text, textRect, fontFamily, HeadlessViewHandler.SafeFontSize(fontSize), attrs, fg, TextAlignment.Start, TextAlignment.Center, 1.2, 0, 1, TextDecorations.None);

        // Dropdown chevron
        float rx = bounds.Right - 16f;
        float ry = bounds.MidY;
        using var chev = new SKPaint
        {
            Color = _isDark ? new SKColor(0xA1, 0xA1, 0xAA) : new SKColor(0x71, 0x71, 0x7A),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.6f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };
        var pb = new SKPathBuilder();
        pb.MoveTo(rx - 4f, ry - 2f);
        pb.LineTo(rx, ry + 2.5f);
        pb.LineTo(rx + 4f, ry - 2f);
        using var path = pb.Detach();
        canvas.DrawPath(path, chev);
    }

    private void PaintStepper(SKCanvas canvas, Stepper stepper, SKRect bounds)
    {
        float r = _profile.Kind == PlatformProfileKind.MauiIos ? 8f : 4f;
        using var fill = new SKPaint { Color = _isDark ? new SKColor(0x27, 0x27, 0x2A) : new SKColor(0xF4, 0xF4, 0xF5), IsAntialias = true };
        canvas.DrawRoundRect(bounds, r, r, fill);
        using var stroke = new SKPaint { Color = _isDark ? new SKColor(0x52, 0x52, 0x5B) : new SKColor(0xD4, 0xD4, 0xD8), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true };
        canvas.DrawRoundRect(bounds, r, r, stroke);
        canvas.DrawLine(bounds.MidX, bounds.Top + 4, bounds.MidX, bounds.Bottom - 4, stroke);

        var fg = _isDark ? SKColors.White : new SKColor(0x18, 0x18, 0x1B);
        var leftRect = new SKRect(bounds.Left, bounds.Top, bounds.MidX, bounds.Bottom);
        var rightRect = new SKRect(bounds.MidX, bounds.Top, bounds.Right, bounds.Bottom);
        DrawTextInRect(canvas, "−", leftRect, null, 16, FontAttributes.Bold, fg, TextAlignment.Center, TextAlignment.Center, 1.0, 0, 1, TextDecorations.None);
        DrawTextInRect(canvas, "+", rightRect, null, 16, FontAttributes.Bold, fg, TextAlignment.Center, TextAlignment.Center, 1.0, 0, 1, TextDecorations.None);
    }

    private void PaintIndicatorView(SKCanvas canvas, IndicatorView iv, SKRect bounds)
    {
        int count = Math.Max(1, iv.Count);
        float size = (float)(iv.IndicatorSize > 0 ? iv.IndicatorSize : 8);
        float gap = 6f;
        float totalW = count * size + (count - 1) * gap;
        float startX = bounds.Left + (bounds.Width - totalW) / 2f;
        float cy = bounds.MidY;

        SKColor active = iv.SelectedIndicatorColor is not null ? ToSKColor(iv.SelectedIndicatorColor) : ParseHex(_profile.DefaultAccentHex);
        SKColor inactive = iv.IndicatorColor is not null ? ToSKColor(iv.IndicatorColor) : (_isDark ? new SKColor(0x52, 0x52, 0x5B) : new SKColor(0xD4, 0xD4, 0xD8));

        for (int i = 0; i < count; i++)
        {
            float cx = startX + i * (size + gap) + size / 2f;
            using var p = new SKPaint { Color = i == iv.Position ? active : inactive, IsAntialias = true };
            canvas.DrawCircle(cx, cy, size / 2f, p);
        }
    }

    private void PaintImage(SKCanvas canvas, Image img, SKRect bounds)
    {
        if (img.Source is FontImageSource fontSrc && !string.IsNullOrEmpty(fontSrc.Glyph))
        {
            double sz = HeadlessViewHandler.SafeFontSize(fontSrc.Size, Math.Min(bounds.Width, bounds.Height) * 0.85);
            if (bounds.Width > 0 && bounds.Height > 0)
                sz = Math.Min(sz, Math.Min(bounds.Width, bounds.Height));
            var fg = fontSrc.Color is not null
                ? ToSKColor(fontSrc.Color)
                : (_isDark ? SKColors.White : new SKColor(0x18, 0x18, 0x1B));
            DrawTextInRect(canvas, fontSrc.Glyph, bounds, fontSrc.FontFamily, sz, FontAttributes.None, fg,
                TextAlignment.Center, TextAlignment.Center, 1.0, 0, 1, TextDecorations.None);
            return;
        }

        SKBitmap? bmp = null;
        bool shouldDispose = false;

        if (img.Source is FileImageSource fis)
        {
            bmp = _fonts.ResolveImageFile(fis.File);
        }
        else if (img.Source is StreamImageSource sis && sis.Stream is not null)
        {
            using var stream = sis.Stream(CancellationToken.None).GetAwaiter().GetResult();
            if (stream is not null)
            {
                bmp = SKBitmap.Decode(stream);
                shouldDispose = true;
            }
        }

        if (bmp is null) return;
        try
        {
            SKRect dest = bounds;
            if (img.Aspect == Aspect.AspectFit && bmp.Width > 0 && bmp.Height > 0)
            {
                float scale = Math.Min(bounds.Width / bmp.Width, bounds.Height / bmp.Height);
                float dw = bmp.Width * scale;
                float dh = bmp.Height * scale;
                dest = new SKRect(bounds.Left + (bounds.Width - dw) / 2f, bounds.Top + (bounds.Height - dh) / 2f,
                                  bounds.Left + (bounds.Width + dw) / 2f, bounds.Top + (bounds.Height + dh) / 2f);
            }
            using var skImg = SKImage.FromBitmap(bmp);
            canvas.DrawImage(skImg, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        finally
        {
            if (shouldDispose) bmp.Dispose();
        }
    }

    private void PaintEditor(SKCanvas canvas, Editor editor, SKRect bounds)
    {
        float radius = (float)_profile.EntryDefaultCornerRadius;
        using var fill = CreateBrushPaint(editor.Background, editor.BackgroundColor, bounds) ?? new SKPaint
        {
            Color = _isDark ? new SKColor(0x27, 0x27, 0x2A) : SKColors.White,
            IsAntialias = true
        };
        canvas.DrawRoundRect(bounds, radius, radius, fill);

        using var stroke = new SKPaint
        {
            Color = _isDark ? new SKColor(0x52, 0x52, 0x5B) : new SKColor(0xD4, 0xD4, 0xD8),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(bounds, radius, radius, stroke);

        bool showingPlaceholder = string.IsNullOrEmpty(editor.Text);
        string display = showingPlaceholder ? (editor.Placeholder ?? string.Empty) : editor.Text;
        if (!string.IsNullOrEmpty(display))
        {
            var fg = showingPlaceholder
                ? (editor.PlaceholderColor is not null ? ToSKColor(editor.PlaceholderColor) : new SKColor(0x9C, 0xA3, 0xAF))
                : (editor.TextColor is not null ? ToSKColor(editor.TextColor) : (_isDark ? SKColors.White : new SKColor(0x18, 0x18, 0x1B)));

            var textRect = new SKRect(bounds.Left + 10, bounds.Top + 8, bounds.Right - 10, bounds.Bottom - 8);
            DrawTextInRect(
                canvas, display, textRect, editor.FontFamily,
                HeadlessViewHandler.SafeFontSize(editor.FontSize), editor.FontAttributes, fg,
                TextAlignment.Start, TextAlignment.Start, 1.25,
                double.IsFinite(editor.CharacterSpacing) ? editor.CharacterSpacing : 0, -1, TextDecorations.None);
        }
    }

    private void PaintSwitch(SKCanvas canvas, Switch sw, SKRect bounds)
    {
        float w = (float)_profile.SwitchWidth;
        float h = (float)_profile.SwitchHeight;
        float x = bounds.Left + (bounds.Width - w) / 2f;
        float y = bounds.Top + (bounds.Height - h) / 2f;
        var trackRect = new SKRect(x, y, x + w, y + h);
        float radius = h / 2f;

        SKColor onColor = sw.OnColor is not null
            ? ToSKColor(sw.OnColor)
            : (_profile.Kind == PlatformProfileKind.MauiIos ? new SKColor(0x34, 0xC7, 0x59) : ParseHex(_profile.DefaultAccentHex));

        SKColor offColor = _isDark ? new SKColor(0x3F, 0x3F, 0x46) : new SKColor(0xD4, 0xD4, 0xD8);

        using var trackPaint = new SKPaint { Color = sw.IsToggled ? onColor : offColor, IsAntialias = true };
        canvas.DrawRoundRect(trackRect, radius, radius, trackPaint);

        if (_profile.Kind == PlatformProfileKind.MauiWindows && !sw.IsToggled)
        {
            using var outline = new SKPaint
            {
                Color = _isDark ? new SKColor(0xA1, 0xA1, 0xAA) : new SKColor(0x71, 0x71, 0x7A),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.2f,
                IsAntialias = true
            };
            canvas.DrawRoundRect(trackRect, radius, radius, outline);
        }

        float thumbPad = _profile.Kind == PlatformProfileKind.MauiWindows ? 4f : 2.5f;
        float thumbDiameter = h - thumbPad * 2;
        float thumbX = sw.IsToggled ? (trackRect.Right - thumbPad - thumbDiameter / 2f) : (trackRect.Left + thumbPad + thumbDiameter / 2f);
        float thumbY = trackRect.MidY;

        using var thumbPaint = new SKPaint
        {
            Color = sw.ThumbColor is not null ? ToSKColor(sw.ThumbColor) : SKColors.White,
            IsAntialias = true
        };
        if (_profile.Kind == PlatformProfileKind.MauiIos)
            thumbPaint.ImageFilter = SKImageFilter.CreateDropShadow(0, 1.5f, 2f, 2f, new SKColor(0, 0, 0, 55));

        canvas.DrawCircle(thumbX, thumbY, thumbDiameter / 2f, thumbPaint);
    }

    private void PaintCheckBox(SKCanvas canvas, CheckBox cb, SKRect bounds)
    {
        float size = (float)_profile.CheckBoxSize;
        float x = bounds.Left + (bounds.Width - size) / 2f;
        float y = bounds.Top + (bounds.Height - size) / 2f;
        var rect = new SKRect(x, y, x + size, y + size);
        float radius = (float)_profile.CheckBoxCornerRadius;

        SKColor accent = cb.Color is not null ? ToSKColor(cb.Color) : ParseHex(_profile.DefaultAccentHex);

        if (cb.IsChecked)
        {
            using var fill = new SKPaint { Color = accent, IsAntialias = true };
            canvas.DrawRoundRect(rect, radius, radius, fill);

            using var check = new SKPaint
            {
                Color = SKColors.White,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2.2f,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true
            };
            var pb = new SKPathBuilder();
            pb.MoveTo(rect.Left + size * 0.24f, rect.Top + size * 0.52f);
            pb.LineTo(rect.Left + size * 0.43f, rect.Top + size * 0.72f);
            pb.LineTo(rect.Left + size * 0.77f, rect.Top + size * 0.30f);
            using var path = pb.Detach();
            canvas.DrawPath(path, check);
        }
        else
        {
            using var stroke = new SKPaint
            {
                Color = cb.Color is not null ? accent : (_isDark ? new SKColor(0xA1, 0xA1, 0xAA) : new SKColor(0x71, 0x71, 0x7A)),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.8f,
                IsAntialias = true
            };
            canvas.DrawRoundRect(rect, radius, radius, stroke);
        }
    }

    private void PaintRadioButton(SKCanvas canvas, RadioButton rb, SKRect bounds)
    {
        float size = (float)_profile.CheckBoxSize;
        float cx = bounds.Left + size / 2f;
        float cy = bounds.MidY;
        SKColor accent = rb.BorderColor is not null && rb.BorderColor != Colors.Transparent
            ? ToSKColor(rb.BorderColor)
            : ParseHex(_profile.DefaultAccentHex);

        using var ring = new SKPaint
        {
            Color = rb.IsChecked ? accent : (_isDark ? new SKColor(0xA1, 0xA1, 0xAA) : new SKColor(0x71, 0x71, 0x7A)),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            IsAntialias = true
        };
        canvas.DrawCircle(cx, cy, size / 2f - 1f, ring);

        if (rb.IsChecked)
        {
            using var dot = new SKPaint { Color = accent, IsAntialias = true };
            canvas.DrawCircle(cx, cy, size * 0.27f, dot);
        }

        string text = rb.Content?.ToString() ?? string.Empty;
        if (!string.IsNullOrEmpty(text))
        {
            var fg = rb.TextColor is not null ? ToSKColor(rb.TextColor) : (_isDark ? SKColors.White : new SKColor(0x18, 0x18, 0x1B));
            var textRect = new SKRect(bounds.Left + size + 8, bounds.Top, bounds.Right, bounds.Bottom);
            DrawTextInRect(canvas, text, textRect, rb.FontFamily, HeadlessViewHandler.SafeFontSize(rb.FontSize), rb.FontAttributes, fg, TextAlignment.Start, TextAlignment.Center, 1.2, 0, 1, TextDecorations.None);
        }
    }

    private void PaintSlider(SKCanvas canvas, Slider slider, SKRect bounds)
    {
        double range = Math.Max(0.0001, slider.Maximum - slider.Minimum);
        float t = (float)Math.Clamp((slider.Value - slider.Minimum) / range, 0, 1);

        float trackH = 4f;
        float cy = bounds.MidY;
        float thumbR = 9f;
        float left = bounds.Left + thumbR;
        float right = bounds.Right - thumbR;
        float thumbX = left + (right - left) * t;

        SKColor minColor = slider.MinimumTrackColor is not null ? ToSKColor(slider.MinimumTrackColor) : ParseHex(_profile.DefaultAccentHex);
        SKColor maxColor = slider.MaximumTrackColor is not null ? ToSKColor(slider.MaximumTrackColor) : (_isDark ? new SKColor(0x3F, 0x3F, 0x46) : new SKColor(0xD4, 0xD4, 0xD8));
        SKColor thumbColor = slider.ThumbColor is not null ? ToSKColor(slider.ThumbColor) : (_profile.Kind == PlatformProfileKind.MauiIos ? SKColors.White : minColor);

        using var maxPaint = new SKPaint { Color = maxColor, IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(left, cy - trackH / 2, right, cy + trackH / 2), trackH / 2, trackH / 2, maxPaint);

        using var minPaint = new SKPaint { Color = minColor, IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(left, cy - trackH / 2, thumbX, cy + trackH / 2), trackH / 2, trackH / 2, minPaint);

        using var thumbPaint = new SKPaint
        {
            Color = thumbColor,
            IsAntialias = true,
            ImageFilter = SKImageFilter.CreateDropShadow(0, 1.5f, 2.5f, 2.5f, new SKColor(0, 0, 0, 65))
        };
        canvas.DrawCircle(thumbX, cy, thumbR, thumbPaint);
    }

    private void PaintProgressBar(SKCanvas canvas, ProgressBar pb, SKRect bounds)
    {
        float h = Math.Max(4f, Math.Min(bounds.Height, 8f));
        float y = bounds.MidY - h / 2f;
        var trackRect = new SKRect(bounds.Left, y, bounds.Right, y + h);
        float r = h / 2f;

        using var track = new SKPaint { Color = _isDark ? new SKColor(0x3F, 0x3F, 0x46) : new SKColor(0xE4, 0xE4, 0xE7), IsAntialias = true };
        canvas.DrawRoundRect(trackRect, r, r, track);

        float p = (float)Math.Clamp(pb.Progress, 0, 1);
        if (p > 0)
        {
            var fillRect = new SKRect(bounds.Left, y, bounds.Left + bounds.Width * p, y + h);
            using var fill = new SKPaint
            {
                Color = pb.ProgressColor is not null ? ToSKColor(pb.ProgressColor) : ParseHex(_profile.DefaultAccentHex),
                IsAntialias = true
            };
            canvas.DrawRoundRect(fillRect, r, r, fill);
        }
    }

    private void PaintActivityIndicator(SKCanvas canvas, ActivityIndicator ai, SKRect bounds)
    {
        if (!ai.IsRunning) return;
        float r = Math.Min(bounds.Width, bounds.Height) * 0.4f;
        var rect = new SKRect(bounds.MidX - r, bounds.MidY - r, bounds.MidX + r, bounds.MidY + r);
        using var paint = new SKPaint
        {
            Color = ai.Color is not null ? ToSKColor(ai.Color) : ParseHex(_profile.DefaultAccentHex),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3f,
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };
        canvas.DrawArc(rect, -90, 260, false, paint);
    }

    private void PaintBoxView(SKCanvas canvas, BoxView box, SKRect bounds)
    {
        var cr = box.CornerRadius;
        using var path = BuildRoundRectPath(bounds, (float)cr.TopLeft, (float)cr.TopRight, (float)cr.BottomRight, (float)cr.BottomLeft);
        using var fill = CreateBrushPaint(box.Background, box.Color ?? box.BackgroundColor, bounds);
        if (fill is not null)
            canvas.DrawPath(path, fill);
    }

    private void PaintShape(SKCanvas canvas, Shape shape, SKRect bounds)
    {
        using var path = BuildShapePath(shape, bounds);
        if (path is null || path.IsEmpty) return;

        using var fill = CreateBrushPaint(shape.Fill, null, bounds);
        if (fill is not null)
            canvas.DrawPath(path, fill);

        if (HasVisibleBrush(shape.Stroke, null) && shape.StrokeThickness > 0)
        {
            using var stroke = CreateBrushPaint(shape.Stroke, null, bounds);
            if (stroke is not null)
            {
                float sw = (float)shape.StrokeThickness;
                stroke.Style = SKPaintStyle.Stroke;
                stroke.StrokeWidth = sw;
                stroke.StrokeCap = shape.StrokeLineCap switch
                {
                    PenLineCap.Round => SKStrokeCap.Round,
                    PenLineCap.Square => SKStrokeCap.Square,
                    _ => SKStrokeCap.Butt
                };
                stroke.StrokeJoin = shape.StrokeLineJoin switch
                {
                    PenLineJoin.Round => SKStrokeJoin.Round,
                    PenLineJoin.Bevel => SKStrokeJoin.Bevel,
                    _ => SKStrokeJoin.Miter
                };
                if (shape.StrokeDashArray is { Count: > 0 } dashes)
                {
                    var intervals = new float[dashes.Count % 2 == 0 ? dashes.Count : dashes.Count * 2];
                    for (int i = 0; i < intervals.Length; i++)
                        intervals[i] = Math.Max(0.01f, (float)dashes[i % dashes.Count] * sw);
                    stroke.PathEffect = SKPathEffect.CreateDash(intervals, (float)(shape.StrokeDashOffset * sw));
                }
                stroke.IsAntialias = true;
                canvas.DrawPath(path, stroke);
            }
        }
    }

    private SKPath? BuildShapePath(Shape shape, SKRect bounds)
    {
        switch (shape)
        {
            case RoundRectangle rr:
                return BuildRoundRectPath(bounds, (float)rr.CornerRadius.TopLeft, (float)rr.CornerRadius.TopRight, (float)rr.CornerRadius.BottomRight, (float)rr.CornerRadius.BottomLeft);
            case Microsoft.Maui.Controls.Shapes.Rectangle r:
                return BuildRoundRectPath(bounds, (float)r.RadiusX, (float)r.RadiusX, (float)r.RadiusX, (float)r.RadiusX);
            case Ellipse:
            {
                var pb = new SKPathBuilder();
                pb.AddOval(bounds);
                return pb.Detach();
            }
            case Line line:
            {
                var pb = new SKPathBuilder();
                pb.MoveTo((float)line.X1, (float)line.Y1);
                pb.LineTo((float)line.X2, (float)line.Y2);
                return pb.Detach();
            }
            case Polygon poly when poly.Points is { Count: > 0 }:
            {
                var pb = new SKPathBuilder();
                pb.MoveTo((float)poly.Points[0].X, (float)poly.Points[0].Y);
                for (int i = 1; i < poly.Points.Count; i++)
                    pb.LineTo((float)poly.Points[i].X, (float)poly.Points[i].Y);
                pb.Close();
                return pb.Detach();
            }
            case Polyline pl when pl.Points is { Count: > 0 }:
            {
                var pb = new SKPathBuilder();
                pb.MoveTo((float)pl.Points[0].X, (float)pl.Points[0].Y);
                for (int i = 1; i < pl.Points.Count; i++)
                    pb.LineTo((float)pl.Points[i].X, (float)pl.Points[i].Y);
                return pb.Detach();
            }
            case Microsoft.Maui.Controls.Shapes.Path mauiPath:
            {
                var p = GeometryToSKPath(mauiPath.Data);
                if (p is null || p.IsEmpty) return p;
                if (mauiPath.Aspect != Stretch.None && bounds.Width > 0 && bounds.Height > 0)
                {
                    var pb = p.TightBounds;
                    if (pb.Width > 0 && pb.Height > 0)
                    {
                        float sx = bounds.Width / pb.Width;
                        float sy = bounds.Height / pb.Height;
                        if (mauiPath.Aspect == Stretch.Uniform) { float s = Math.Min(sx, sy); sx = sy = s; }
                        else if (mauiPath.Aspect == Stretch.UniformToFill) { float s = Math.Max(sx, sy); sx = sy = s; }
                        float dx = bounds.Left + (bounds.Width - pb.Width * sx) / 2f - pb.Left * sx;
                        float dy = bounds.Top + (bounds.Height - pb.Height * sy) / 2f - pb.Top * sy;
                        var matrix = SKMatrix.CreateScaleTranslation(sx, sy, dx, dy);
                        var transformed = new SKPathBuilder();
                        transformed.AddPath(p, in matrix);
                        p.Dispose();
                        return transformed.Detach();
                    }
                }
                return p;
            }
            default:
                return BuildRoundRectPath(bounds, 0, 0, 0, 0);
        }
    }

    private SKPath BuildBorderShapePath(IShape? strokeShape, SKRect bounds)
    {
        if (strokeShape is RoundRectangle rr)
            return BuildRoundRectPath(bounds, (float)rr.CornerRadius.TopLeft, (float)rr.CornerRadius.TopRight, (float)rr.CornerRadius.BottomRight, (float)rr.CornerRadius.BottomLeft);
        if (strokeShape is Ellipse)
        {
            var pb = new SKPathBuilder();
            pb.AddOval(bounds);
            return pb.Detach();
        }
        if (strokeShape is Shape s)
            return BuildShapePath(s, bounds) ?? BuildRoundRectPath(bounds, 0, 0, 0, 0);
        return BuildRoundRectPath(bounds, 0, 0, 0, 0);
    }

    private static SKPath BuildRoundRectPath(SKRect bounds, float tl, float tr, float br, float bl)
    {
        float maxR = Math.Min(bounds.Width, bounds.Height) / 2f;
        tl = Math.Clamp(tl, 0f, maxR);
        tr = Math.Clamp(tr, 0f, maxR);
        br = Math.Clamp(br, 0f, maxR);
        bl = Math.Clamp(bl, 0f, maxR);

        // Start at top-left (left + tl, top) going clockwise to match MAUI's RoundRectangle path origin
        // on WinUI/Android/iOS, so StrokeDashArray & StrokeDashOffset (e.g. Material 3 notched borders)
        // align along the top edge instead of Skia's default bottom-left RRect start index.
        var pb = new SKPathBuilder();
        pb.MoveTo(bounds.Left + tl, bounds.Top);
        pb.LineTo(bounds.Right - tr, bounds.Top);
        if (tr > 0f)
            pb.ArcTo(new SKRect(bounds.Right - 2f * tr, bounds.Top, bounds.Right, bounds.Top + 2f * tr), 270f, 90f, false);
        pb.LineTo(bounds.Right, bounds.Bottom - br);
        if (br > 0f)
            pb.ArcTo(new SKRect(bounds.Right - 2f * br, bounds.Bottom - 2f * br, bounds.Right, bounds.Bottom), 0f, 90f, false);
        pb.LineTo(bounds.Left + bl, bounds.Bottom);
        if (bl > 0f)
            pb.ArcTo(new SKRect(bounds.Left, bounds.Bottom - 2f * bl, bounds.Left + 2f * bl, bounds.Bottom), 90f, 90f, false);
        pb.LineTo(bounds.Left, bounds.Top + tl);
        if (tl > 0f)
            pb.ArcTo(new SKRect(bounds.Left, bounds.Top, bounds.Left + 2f * tl, bounds.Top + 2f * tl), 180f, 90f, false);
        pb.Close();
        return pb.Detach();
    }

    internal static SKRect MeasureGeometryBounds(Geometry? geometry)
    {
        using var p = GeometryToSKPath(geometry);
        return p is null || p.IsEmpty ? SKRect.Empty : p.TightBounds;
    }

    internal static SKPath? GeometryToSKPath(Geometry? geometry)
    {
        if (geometry is null) return null;

        switch (geometry)
        {
            case PathGeometry pg:
            {
                var pb = new SKPathBuilder
                {
                    FillType = pg.FillRule == FillRule.Nonzero ? SKPathFillType.Winding : SKPathFillType.EvenOdd
                };
                if (pg.Figures is not null)
                {
                    foreach (var fig in pg.Figures)
                    {
                        pb.MoveTo((float)fig.StartPoint.X, (float)fig.StartPoint.Y);
                        if (fig.Segments is not null)
                        {
                            foreach (var seg in fig.Segments)
                            {
                                switch (seg)
                                {
                                    case LineSegment ls:
                                        pb.LineTo((float)ls.Point.X, (float)ls.Point.Y);
                                        break;
                                    case PolyLineSegment pls:
                                        foreach (var pt in pls.Points) pb.LineTo((float)pt.X, (float)pt.Y);
                                        break;
                                    case BezierSegment bs:
                                        pb.CubicTo((float)bs.Point1.X, (float)bs.Point1.Y, (float)bs.Point2.X, (float)bs.Point2.Y, (float)bs.Point3.X, (float)bs.Point3.Y);
                                        break;
                                    case PolyBezierSegment pbs:
                                        for (int i = 0; i + 2 < pbs.Points.Count; i += 3)
                                            pb.CubicTo((float)pbs.Points[i].X, (float)pbs.Points[i].Y, (float)pbs.Points[i + 1].X, (float)pbs.Points[i + 1].Y, (float)pbs.Points[i + 2].X, (float)pbs.Points[i + 2].Y);
                                        break;
                                    case QuadraticBezierSegment qbs:
                                        pb.QuadTo((float)qbs.Point1.X, (float)qbs.Point1.Y, (float)qbs.Point2.X, (float)qbs.Point2.Y);
                                        break;
                                    case ArcSegment arc:
                                        pb.ArcTo(new SKPoint((float)arc.Size.Width, (float)arc.Size.Height), (float)arc.RotationAngle,
                                            arc.IsLargeArc ? SKPathArcSize.Large : SKPathArcSize.Small,
                                            arc.SweepDirection == SweepDirection.Clockwise ? SKPathDirection.Clockwise : SKPathDirection.CounterClockwise,
                                            new SKPoint((float)arc.Point.X, (float)arc.Point.Y));
                                        break;
                                }
                            }
                        }
                        if (fig.IsClosed) pb.Close();
                    }
                }
                return pb.Detach();
            }
            case EllipseGeometry eg:
            {
                var pb = new SKPathBuilder();
                pb.AddOval(new SKRect((float)(eg.Center.X - eg.RadiusX), (float)(eg.Center.Y - eg.RadiusY), (float)(eg.Center.X + eg.RadiusX), (float)(eg.Center.Y + eg.RadiusY)));
                return pb.Detach();
            }
            case RectangleGeometry rg:
            {
                var pb = new SKPathBuilder();
                pb.AddRect(new SKRect((float)rg.Rect.Left, (float)rg.Rect.Top, (float)rg.Rect.Right, (float)rg.Rect.Bottom));
                return pb.Detach();
            }
            case LineGeometry lg:
            {
                var pb = new SKPathBuilder();
                pb.MoveTo((float)lg.StartPoint.X, (float)lg.StartPoint.Y);
                pb.LineTo((float)lg.EndPoint.X, (float)lg.EndPoint.Y);
                return pb.Detach();
            }
            case GeometryGroup gg:
            {
                var pb = new SKPathBuilder();
                foreach (var child in gg.Children)
                {
                    using var cp = GeometryToSKPath(child);
                    if (cp is not null) pb.AddPath(cp);
                }
                return pb.Detach();
            }
            default:
                return null;
        }
    }

    private void PaintBackground(SKCanvas canvas, VisualElement ve, SKRect bounds)
    {
        var brush = ve.Background;
        if (brush is null || Brush.IsNullOrEmpty(brush))
        {
            var fallback = ve.BackgroundColor;
            if (fallback is not null && fallback != Colors.Transparent && fallback.Alpha > 0f)
            {
                _fillPaint.Color = ToSKColor(fallback);
                canvas.DrawRect(bounds, _fillPaint);
            }
            return;
        }
        if (brush is SolidColorBrush scb && scb.Color is not null && scb.Color != Colors.Transparent && scb.Color.Alpha > 0f)
        {
            _fillPaint.Color = ToSKColor(scb.Color);
            canvas.DrawRect(bounds, _fillPaint);
            return;
        }
        using var paint = CreateBrushPaint(brush, ve.BackgroundColor, bounds);
        if (paint is not null)
        {
            canvas.DrawRect(bounds, paint);
            paint.Shader?.Dispose();
        }
    }

    private static void ExtractSortedStops(GradientStopCollection collection, out SKColor[] colors, out float[] positions)
    {
        int n = collection.Count;
        colors = new SKColor[n];
        positions = new float[n];
        for (int i = 0; i < n; i++)
        {
            var stop = collection[i];
            positions[i] = stop.Offset;
            colors[i] = ToSKColor(stop.Color);
        }
        // Small N (typically 2-5 stops): insertion sort avoids LINQ and Array.Sort delegate allocations
        for (int i = 1; i < n; i++)
        {
            float kp = positions[i];
            SKColor kc = colors[i];
            int j = i - 1;
            while (j >= 0 && positions[j] > kp)
            {
                positions[j + 1] = positions[j];
                colors[j + 1] = colors[j];
                j--;
            }
            positions[j + 1] = kp;
            colors[j + 1] = kc;
        }
    }

    private static SKPaint? CreateBrushPaint(Brush? brush, Color? fallbackColor, SKRect bounds)
    {
        if (brush is not null && !Brush.IsNullOrEmpty(brush))
        {
            if (brush is SolidColorBrush scb && scb.Color is not null && scb.Color != Colors.Transparent && scb.Color.Alpha > 0f)
                return new SKPaint { Color = ToSKColor(scb.Color), IsAntialias = true };

            if (brush is LinearGradientBrush lgb && lgb.GradientStops.Count > 0)
            {
                ExtractSortedStops(lgb.GradientStops, out var colors, out var positions);
                var start = new SKPoint(bounds.Left + (float)lgb.StartPoint.X * bounds.Width, bounds.Top + (float)lgb.StartPoint.Y * bounds.Height);
                var end = new SKPoint(bounds.Left + (float)lgb.EndPoint.X * bounds.Width, bounds.Top + (float)lgb.EndPoint.Y * bounds.Height);
                return new SKPaint
                {
                    Shader = SKShader.CreateLinearGradient(start, end, colors, positions, SKShaderTileMode.Clamp),
                    IsAntialias = true
                };
            }
            if (brush is RadialGradientBrush rgb && rgb.GradientStops.Count > 0)
            {
                ExtractSortedStops(rgb.GradientStops, out var colors, out var positions);
                var center = new SKPoint(bounds.Left + (float)rgb.Center.X * bounds.Width, bounds.Top + (float)rgb.Center.Y * bounds.Height);
                float radius = (float)(rgb.Radius * Math.Max(bounds.Width, bounds.Height));
                return new SKPaint
                {
                    Shader = SKShader.CreateRadialGradient(center, Math.Max(1f, radius), colors, positions, SKShaderTileMode.Clamp),
                    IsAntialias = true
                };
            }
        }

        if (fallbackColor is not null && fallbackColor != Colors.Transparent && fallbackColor.Alpha > 0f)
            return new SKPaint { Color = ToSKColor(fallbackColor), IsAntialias = true };

        return null;
    }

    private static void DrawDropShadow(SKCanvas canvas, SKRect bounds, float radius, Shadow shadow)
    {
        SKColor color = shadow.Brush is SolidColorBrush scb && scb.Color is not null
            ? ToSKColor(scb.Color)
            : SKColors.Black;
        byte alpha = (byte)Math.Clamp(shadow.Opacity * color.Alpha, 0, 255);
        float blur = Math.Max(1f, shadow.Radius / 2f);
        var shadowColor = color.WithAlpha(alpha);
        using var filter = SKImageFilter.CreateDropShadowOnly((float)shadow.Offset.X, (float)shadow.Offset.Y, blur, blur, shadowColor);
        using var paint = new SKPaint { Color = shadowColor, IsAntialias = true, ImageFilter = filter };
        canvas.DrawRoundRect(bounds, radius, radius, paint);
    }

    private static void DrawPathShadow(SKCanvas canvas, SKPath path, Shadow shadow)
    {
        SKColor color = shadow.Brush is SolidColorBrush scb && scb.Color is not null
            ? ToSKColor(scb.Color)
            : SKColors.Black;
        byte alpha = (byte)Math.Clamp(shadow.Opacity * color.Alpha, 0, 255);
        float blur = Math.Max(1f, shadow.Radius / 2f);
        var shadowColor = color.WithAlpha(alpha);
        using var filter = SKImageFilter.CreateDropShadowOnly((float)shadow.Offset.X, (float)shadow.Offset.Y, blur, blur, shadowColor);
        using var paint = new SKPaint { Color = shadowColor, IsAntialias = true, ImageFilter = filter };
        canvas.DrawPath(path, paint);
    }

    private static void DrawElevationShadow(SKCanvas canvas, SKRect bounds, float radius, float elevation)
    {
        using var filter = SKImageFilter.CreateDropShadowOnly(0, elevation * 0.6f, elevation, elevation, new SKColor(0, 0, 0, 52));
        using var paint = new SKPaint { Color = new SKColor(0, 0, 0, 46), IsAntialias = true, ImageFilter = filter };
        canvas.DrawRoundRect(bounds, radius, radius, paint);
    }

    private void DrawTextInRect(
        SKCanvas canvas,
        string text,
        SKRect rect,
        string? fontFamily,
        double fontSize,
        FontAttributes attrs,
        SKColor color,
        TextAlignment hAlign,
        TextAlignment vAlign,
        double lineHeightMultiplier,
        double charSpacing,
        int maxLines,
        TextDecorations decorations)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;

        var font = _fonts.ResolveFont(fontFamily, attrs, fontSize, _profile);
        _textPaint.Color = color;
        bool hasUnderline = (decorations & TextDecorations.Underline) != 0;
        bool hasStrike = (decorations & TextDecorations.Strikethrough) != 0;

        var metrics = font.Metrics;
        float baseLineH = Math.Max((float)(fontSize * 1.15), -metrics.Ascent + metrics.Descent + metrics.Leading);
        float lineH = (float)(baseLineH * (lineHeightMultiplier > 0 ? lineHeightMultiplier : 1.0));

        // Fast single-line path: skip WrapText allocations when text fits on 1 line
        if (text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0)
        {
            float singleW = MeasureLineWidth(text, font, (float)charSpacing);
            if (singleW <= rect.Width + 0.5f || maxLines == 1)
            {
                float sy = vAlign switch
                {
                    TextAlignment.Center => rect.Top + (rect.Height - lineH) / 2f,
                    TextAlignment.End => rect.Bottom - lineH,
                    _ => rect.Top
                };
                float sx = hAlign switch
                {
                    TextAlignment.Center => rect.Left + (rect.Width - singleW) / 2f,
                    TextAlignment.End => rect.Right - singleW,
                    _ => rect.Left
                };
                float by = sy - metrics.Ascent + (lineH - baseLineH) / 2f;
                canvas.Save();
                canvas.ClipRect(rect);
                if (Math.Abs(charSpacing) < 0.01)
                {
                    canvas.DrawText(text, sx, by, SKTextAlign.Left, font, _textPaint);
                }
                else
                {
                    float cx = sx;
                    foreach (char ch in text)
                    {
                        string s = ch.ToString();
                        canvas.DrawText(s, cx, by, SKTextAlign.Left, font, _textPaint);
                        cx += font.MeasureText(s) + (float)charSpacing;
                    }
                }
                if (hasUnderline)
                    canvas.DrawLine(sx, by + 2, sx + singleW, by + 2, _textPaint);
                if (hasStrike)
                    canvas.DrawLine(sx, by + metrics.Ascent * 0.35f, sx + singleW, by + metrics.Ascent * 0.35f, _textPaint);
                canvas.Restore();
                return;
            }
        }

        var lines = WrapText(text, font, rect.Width, (float)charSpacing, maxLines);
        float totalH = lines.Count * lineH;

        float startY = vAlign switch
        {
            TextAlignment.Center => rect.Top + (rect.Height - totalH) / 2f,
            TextAlignment.End => rect.Bottom - totalH,
            _ => rect.Top
        };

        canvas.Save();
        canvas.ClipRect(rect);

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            float lineW = MeasureLineWidth(line, font, (float)charSpacing);
            float x = hAlign switch
            {
                TextAlignment.Center => rect.Left + (rect.Width - lineW) / 2f,
                TextAlignment.End => rect.Right - lineW,
                _ => rect.Left
            };
            float baselineY = startY + i * lineH - metrics.Ascent + (lineH - baseLineH) / 2f;

            if (Math.Abs(charSpacing) < 0.01)
            {
                canvas.DrawText(line, x, baselineY, SKTextAlign.Left, font, _textPaint);
            }
            else
            {
                float cx = x;
                foreach (char ch in line)
                {
                    string s = ch.ToString();
                    canvas.DrawText(s, cx, baselineY, SKTextAlign.Left, font, _textPaint);
                    cx += font.MeasureText(s) + (float)charSpacing;
                }
            }

            if (hasUnderline)
                canvas.DrawLine(x, baselineY + 2, x + lineW, baselineY + 2, _textPaint);
            if (hasStrike)
                canvas.DrawLine(x, baselineY + metrics.Ascent * 0.35f, x + lineW, baselineY + metrics.Ascent * 0.35f, _textPaint);
        }

        canvas.Restore();
    }

    internal static float MeasureLineWidth(string line, SKFont font, float charSpacing)
    {
        if (string.IsNullOrEmpty(line)) return 0;
        float w = font.MeasureText(line);
        if (Math.Abs(charSpacing) > 0.01f && line.Length > 1)
            w += charSpacing * (line.Length - 1);
        return w;
    }

    internal static List<string> WrapText(string text, SKFont font, float maxWidth, float charSpacing, int maxLines)
    {
        var result = new List<string>(4);
        var paragraphs = text.Replace("\r\n", "\n").Split('\n');

        foreach (var para in paragraphs)
        {
            if (float.IsInfinity(maxWidth) || maxWidth <= 0 || MeasureLineWidth(para, font, charSpacing) <= maxWidth)
            {
                result.Add(para);
            }
            else
            {
                var words = para.Split(' ');
                var current = "";
                foreach (var word in words)
                {
                    string candidate = string.IsNullOrEmpty(current) ? word : $"{current} {word}";
                    if (MeasureLineWidth(candidate, font, charSpacing) <= maxWidth || string.IsNullOrEmpty(current))
                    {
                        current = candidate;
                    }
                    else
                    {
                        result.Add(current);
                        current = word;
                    }
                }
                if (!string.IsNullOrEmpty(current))
                    result.Add(current);
            }

            if (maxLines > 0 && result.Count >= maxLines)
            {
                if (result.Count > maxLines)
                    result.RemoveRange(maxLines, result.Count - maxLines);
                return result;
            }
        }

        if (result.Count == 0) result.Add(string.Empty);
        return result;
    }

    internal static Rect GetViewFrame(IView view)
    {
        if (view.Handler?.PlatformView is HeadlessPlatformNode node && (node.Frame.Width > 0 || node.Frame.Height > 0))
            return node.Frame;
        return view.Frame;
    }

    internal static SKColor ToSKColor(Color color)
    {
        color.ToRgba(out byte r, out byte g, out byte b, out byte a);
        return new SKColor(r, g, b, a);
    }

    internal static SKColor ParseHex(string hex) => SKColor.Parse(hex);
}
