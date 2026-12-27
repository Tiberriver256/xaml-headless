using System.Windows;
using System.Windows.Controls;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;
using XamlHeadless.Wpf;
using Xunit;

namespace XamlHeadless.Tests;

[Collection("HeadlessSerial")]
public sealed class MbtInstantiationAndHostTests : IDisposable
{
    private readonly string _tempDir;

    public MbtInstantiationAndHostTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "xaml-headless-inst-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void LibraryModelTestRunner_SynthesizesParameterizedConstructorArguments()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 100, 1.0, TargetTheme.Light)
            .InCiHashMode();
        engine.ConfigureEnvironment(options);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "ParamCtorTest",
            assemblyName: typeof(ParameterizedCtorMauiView).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(ParameterizedCtorMauiView), typeof(AbstractSkippedMauiView)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (inst, _, sid) => engine.RenderView("Inst", sid, (Microsoft.Maui.Controls.View)inst, options, _tempDir),
            testOptions: new ModelTestOptions(MaxStatesPerComponent: 8, TryEveryInputInEveryState: true));

        Assert.Equal(2, report.DiscoveredComponents);
        Assert.Equal(1, report.ConstructibleComponents);
        Assert.Equal(1, report.RenderedComponents);
        Assert.Equal(0, report.OracleViolationCount);

        var synthesized = Assert.Single(report.Components, c => c.ComponentName == nameof(ParameterizedCtorMauiView));
        Assert.Null(synthesized.SkipOrErrorReason);
        Assert.True(synthesized.StatesRendered >= 2);

        var skipped = Assert.Single(report.Components, c => c.ComponentName == nameof(AbstractSkippedMauiView));
        Assert.Equal("Abstract type", skipped.SkipOrErrorReason);
    }

    [Fact]
    public void WpfContainerHostHelper_WrapsChildItemsInMatchingOrStandardParentContainer_AndReusesHost()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var (sameHost, isCustomDeck, parentAttached, sha1, sha2) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            var tab = new DemoDeckTab { Header = "Tab 1", Content = "Body" };

            var host1 = WpfContainerHostHelper.GetOrWrapHost(tab);
            var host2 = WpfContainerHostHelper.GetOrWrapHost(tab);

            var r1 = engine.RenderElement("Host", "DeckTab1", host1, options, _tempDir);
            tab.IsSelected = true;
            var r2 = engine.RenderElement("Host", "DeckTab2", host2, options, _tempDir);

            return (ReferenceEquals(host1, host2), host1 is DemoDeck, tab.Parent is DemoDeck, r1.PixelSha256, r2.PixelSha256);
        });

        Assert.True(sameHost);
        Assert.True(isCustomDeck);
        Assert.True(parentAttached);
        Assert.False(string.IsNullOrEmpty(sha1));
        Assert.False(string.IsNullOrEmpty(sha2));
    }

    [Fact]
    public void WpfContainerHostHelper_LeavesStandaloneControlsUnwrapped()
    {
        bool unwrapped = StaThreadRunner.Run(() =>
        {
            var btn = new System.Windows.Controls.Button { Content = "Standalone" };
            return ReferenceEquals(btn, WpfContainerHostHelper.GetOrWrapHost(btn));
        });

        Assert.True(unwrapped);
    }

    [Fact]
    public void HeadlessWpfEngine_WarmHostHashMode_MatchesFullTreeAndEphemeralBitForBitAndFiresLoaded()
    {
        var ciOpts = HeadlessRenderOptions.ForWpf(300, 140, 1.0, TargetTheme.Light).InCiHashMode();
        var fullOpts = HeadlessRenderOptions.ForWpf(300, 140, 1.0, TargetTheme.Light) with { WritePng = false, WriteLayoutJson = false };

        var (loadedFired, ciHash, treeHash, ephHash, ciNodes, treeNodes, ephNodes) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            bool loaded = false;
            var btn = new System.Windows.Controls.Button { Content = "Parity", Width = 140, Height = 36 };
            btn.Loaded += (_, _) => loaded = true;

            var ciArt = engine.RenderElement("Parity", "Ci", btn, ciOpts, _tempDir);
            var (treeArt, _) = engine.RenderElementWithTree("Parity", "Tree", btn, fullOpts, _tempDir, reuseHostWindow: true);
            var (ephArt, _) = engine.RenderElementWithTree("Parity", "Eph", btn, fullOpts, _tempDir, reuseHostWindow: false);

            return (loaded, ciArt.PixelSha256, treeArt.PixelSha256, ephArt.PixelSha256, ciArt.NodeCount, treeArt.NodeCount, ephArt.NodeCount);
        });

        Assert.True(loadedFired, "Warm host must still deliver FrameworkElement.Loaded after detaching duplicate MediaContext window rasterization.");
        Assert.Equal(ephHash, ciHash);
        Assert.Equal(ephHash, treeHash);
        Assert.Equal(ephNodes, ciNodes);
        Assert.Equal(ephNodes, treeNodes);
    }
}

public sealed class SyntheticHostDependency
{
    public string Tag { get; set; } = "DefaultTag";
}

public sealed class ParameterizedCtorMauiView : Microsoft.Maui.Controls.Button
{
    public SyntheticHostDependency Dependency { get; }
    public bool IsCompact { get; set; }

    public ParameterizedCtorMauiView(SyntheticHostDependency dependency, string prefix = "Btn")
    {
        Dependency = dependency ?? throw new ArgumentNullException(nameof(dependency));
        Text = $"{prefix}:{dependency.Tag}";
        WidthRequest = 160;
        HeightRequest = 40;
    }
}

public abstract class AbstractSkippedMauiView : Microsoft.Maui.Controls.View
{
}

public sealed class DemoDeck : TabControl
{
    public DemoDeck()
    {
        Width = 220;
        Height = 90;
    }
}

public sealed class DemoDeckTab : HeaderedItemsControl
{
    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(DemoDeckTab), new FrameworkPropertyMetadata(false, OnIsSelectedChanged));

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    public object? Content { get; set; }

    private static void OnIsSelectedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var tab = (DemoDeckTab)d;
        // Mirrors HandyControl.RibbonTab: requires an ItemsControl/DemoDeck parent!
        if (tab.Parent is not DemoDeck)
            throw new NullReferenceException("DemoDeckTab requires a DemoDeck parent container.");
    }
}
