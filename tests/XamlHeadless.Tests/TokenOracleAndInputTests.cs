using System.Windows;
using SkiaSharp;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;
using XamlHeadless.Wpf;
using Xunit;

namespace XamlHeadless.Tests;

[Collection("HeadlessSerial")]
public sealed class TokenOracleAndInputTests : IDisposable
{
    private readonly string _tempDir;

    public TokenOracleAndInputTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "xaml-headless-tokens-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void WcagContrast_CalculatesExactStandardsRatios()
    {
        // Black on white = 21.0:1, white on white = 1.0:1, #767676 on white ~= 4.54:1 (AA boundary)
        Assert.Equal(21.0, WcagContrast.ContrastRatio(SKColors.Black, SKColors.White), precision: 2);
        Assert.Equal(1.0, WcagContrast.ContrastRatio(SKColors.White, SKColors.White), precision: 2);
        double aaBoundary = WcagContrast.ContrastRatio(new SKColor(0x76, 0x76, 0x76), SKColors.White);
        Assert.InRange(aaBoundary, 4.5, 4.6);
    }

    [Fact]
    public void DesignTokenContract_ParsesW3cTokensWithAliases_AndDetectsColorRadiusAndContrastViolations()
    {
        const string tokensJson = """
        {
          "color": {
            "brand": {
              "primary": { "$value": "#005A9E", "$type": "color" },
              "onPrimary": { "$value": "#FFFFFF", "$type": "color" }
            }
          },
          "radius": {
            "md": { "$value": "8px", "$type": "dimension" }
          },
          "typography": {
            "body": { "$value": "14px", "$type": "dimension" }
          },
          "components": {
            "Button": {
              "minWidth": 80,
              "minHeight": 36,
              "background": "{color.brand.primary}",
              "foreground": "{color.brand.onPrimary}",
              "cornerRadius": "{radius.md}",
              "fontSize": "{typography.body}",
              "minContrastRatio": 4.5
            }
          }
        }
        """;

        var contract = DesignTokenContract.ParseJson(tokensJson);
        Assert.Equal("#005A9E", contract.ResolveToken("color.brand.primary"));
        Assert.Equal("8px", contract.ResolveToken("radius.md"));

        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 300, 120, 1.0, TargetTheme.Light);
        engine.ConfigureEnvironment(options);

        // 1. Passing button matching all Figma/W3C tokens + WCAG AA contrast (> 7:1)
        var goodButton = new Microsoft.Maui.Controls.Button
        {
            Text = "Submit",
            WidthRequest = 140,
            HeightRequest = 44,
            BackgroundColor = Microsoft.Maui.Graphics.Color.FromArgb("#005A9E"),
            TextColor = Microsoft.Maui.Graphics.Colors.White,
            CornerRadius = 8,
            FontSize = 14
        };
        var (goodArt, goodTree) = engine.RenderViewWithTree("Tok", "GoodBtn", goodButton, options, _tempDir);
        var goodViolations = DesignTokenSpecOracle.Evaluate(goodTree, contract, goodArt.PngPath, options.DpiScale);
        Assert.Empty(goodViolations);

        // 2. Failing button: wrong background (#DDDDDD) + low contrast (#CCCCCC on #DDDDDD) + wrong radius (2) + tiny height (20)
        var badButton = new Microsoft.Maui.Controls.Button
        {
            Text = "Unreadable",
            WidthRequest = 140,
            HeightRequest = 20,
            BackgroundColor = Microsoft.Maui.Graphics.Color.FromArgb("#DDDDDD"),
            TextColor = Microsoft.Maui.Graphics.Color.FromArgb("#CCCCCC"),
            CornerRadius = 2,
            FontSize = 10
        };
        var (badArt, badTree) = engine.RenderViewWithTree("Tok", "BadBtn", badButton, options, _tempDir);
        var badViolations = DesignTokenSpecOracle.Evaluate(badTree, contract, badArt.PngPath, options.DpiScale);

        Assert.Contains(badViolations, v => v.Contains("minHeight", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(badViolations, v => v.Contains("background", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(badViolations, v => v.Contains("cornerRadius", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(badViolations, v => v.Contains("fontSize", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(badViolations, v => v.Contains("WCAG", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MauiSyntheticInput_DrivesPointerHoverPressClickAndFocusTransitions()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 100, 1.0, TargetTheme.Light).InCiHashMode();
        engine.ConfigureEnvironment(options);

        int clicked = 0;
        bool entered = false;
        var button = new Microsoft.Maui.Controls.Button
        {
            Text = "Action",
            WidthRequest = 140,
            HeightRequest = 44,
            BackgroundColor = Microsoft.Maui.Graphics.Colors.DodgerBlue,
            TextColor = Microsoft.Maui.Graphics.Colors.White
        };
        button.Clicked += (_, _) => clicked++;
        var pointerGesture = new Microsoft.Maui.Controls.PointerGestureRecognizer();
        pointerGesture.PointerEntered += (_, _) => entered = true;
        button.GestureRecognizers.Add(pointerGesture);

        _ = engine.RenderView("Input", "MauiInit", button, options, _tempDir);

        MauiSyntheticInput.Apply(button, SyntheticInteractionKind.PointerOver);
        MauiSyntheticInput.Apply(button, SyntheticInteractionKind.Pressed);
        MauiSyntheticInput.Apply(button, SyntheticInteractionKind.KeyActivate);
        MauiSyntheticInput.Apply(button, SyntheticInteractionKind.Focused);
        MauiSyntheticInput.Apply(button, SyntheticInteractionKind.Normal);

        Assert.True(entered);
        Assert.Equal(1, clicked);
    }

    [Fact]
    public void WpfSyntheticInput_DrivesMouseEnterClickAndFocusInMbtWalk()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var (clicked, entered, report) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            int clickCount = 0;
            bool mouseEntered = false;
            var btn = new System.Windows.Controls.Button { Content = "Go", Width = 100, Height = 36 };
            btn.Click += (_, _) => clickCount++;
            btn.MouseEnter += (_, _) => mouseEntered = true;

            _ = engine.RenderElement("Input", "WpfInit", btn, options, _tempDir);
            WpfSyntheticInput.Apply(btn, SyntheticInteractionKind.PointerOver);
            WpfSyntheticInput.Apply(btn, SyntheticInteractionKind.Pressed);
            WpfSyntheticInput.Apply(btn, SyntheticInteractionKind.KeyActivate);
            WpfSyntheticInput.Apply(btn, SyntheticInteractionKind.Focused);
            WpfSyntheticInput.Apply(btn, SyntheticInteractionKind.Normal);

            var rep = LibraryModelTestRunner.RunForTypes(
                libraryName: "WpfInputMbt",
                assemblyName: typeof(System.Windows.Controls.Button).Assembly.GetName().Name!,
                framework: "WPF",
                candidateTypes: [typeof(System.Windows.Controls.Button)],
                baseControlType: typeof(FrameworkElement),
                renderState: (inst, _, sid) => engine.RenderElement("Input", sid, (FrameworkElement)inst, options, _tempDir),
                applyVisualState: (inst, vs) => System.Windows.VisualStateManager.GoToState((FrameworkElement)inst, vs, false),
                applyInteraction: (inst, kind) =>
                {
                    if (inst is FrameworkElement fe)
                        WpfSyntheticInput.Apply(fe, kind);
                },
                testOptions: new ModelTestOptions(
                    MaxStatesPerComponent: 8,
                    IncludeSyntheticInteractions: true,
                    CheckRoundTripVisualInvariance: true,
                    CheckCommutativity: false));

            return (clickCount, mouseEntered, rep);
        });

        Assert.True(entered);
        Assert.Equal(1, clicked);
        Assert.Equal(0, report.OracleViolationCount);
        Assert.True(report.LiveInstanceTransitions >= 4);
    }
}
