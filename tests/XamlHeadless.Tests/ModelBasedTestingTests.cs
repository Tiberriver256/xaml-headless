using System.Windows;
using Microsoft.Maui.Controls;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;
using XamlHeadless.Wpf;
using Xunit;

namespace XamlHeadless.Tests;

[Collection("HeadlessSerial")]
public sealed class ModelBasedTestingTests : IDisposable
{
    private readonly string _tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xaml_headless_mbt_" + Guid.NewGuid().ToString("N")[..8]);

    public ModelBasedTestingTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    public enum DemoSeverity { Info, Warning, Critical }
    public enum DemoSize { Small, Medium, Large }

    public sealed class FakeStatefulMauiControl : Microsoft.Maui.Controls.Button
    {
        public DemoSeverity Severity { get; set; } = DemoSeverity.Info;
        public DemoSize ControlSize { get; set; } = DemoSize.Medium;
        public bool IsCompact { get; set; }
    }

    public sealed class HighDimensionalMauiControl : Microsoft.Maui.Controls.View
    {
        public bool Flag0 { get; set; }
        public bool Flag1 { get; set; }
        public bool Flag2 { get; set; }
        public bool Flag3 { get; set; }
        public bool Flag4 { get; set; }
        public bool Flag5 { get; set; }
        public bool Flag6 { get; set; }
        public bool Flag7 { get; set; }
        public bool Flag8 { get; set; }
        public bool Flag9 { get; set; }
    }

    public abstract class AbstractUnconstructibleControl : Microsoft.Maui.Controls.View { }

    [Fact]
    public void ReverseEngineerStateMachine_DiscoversBoolEnumAndVisualStateAxes_AndBuildsConnectedTransitionGraph()
    {
        var machine = ComponentStateMachineBuilder.Build(typeof(FakeStatefulMauiControl), maxStatesPerComponent: 64);

        Assert.Equal(nameof(FakeStatefulMauiControl), machine.ComponentName);
        Assert.Contains(machine.Axes, a => a.Name == nameof(FakeStatefulMauiControl.Severity) && a.Kind == StateAxisKind.Enum && a.Values.Count == 3);
        Assert.Contains(machine.Axes, a => a.Name == nameof(FakeStatefulMauiControl.ControlSize) && a.Kind == StateAxisKind.Enum && a.Values.Count == 3);
        Assert.Contains(machine.Axes, a => a.Name == nameof(FakeStatefulMauiControl.IsCompact) && a.Kind == StateAxisKind.Boolean && a.Values.Count == 2);
        Assert.Contains(machine.Axes, a => a.Name == "IsEnabled" && a.Kind == StateAxisKind.Boolean && a.Values.Count == 2);

        // Exhaustive states or full-axis-covering states must visit EVERY value of EVERY discovered axis
        Assert.True(machine.States.Count >= 6);
        Assert.True(machine.Transitions.Count >= machine.States.Count - 1);

        foreach (var axis in machine.Axes)
        {
            foreach (var expectedValue in axis.Values)
            {
                bool visited = machine.States.Any(s =>
                    s.Assignments.TryGetValue(axis.Name, out var actual) && Equals(actual, expectedValue));
                Assert.True(visited, $"Axis '{axis.Name}' value '{expectedValue}' was not covered by generated states.");
            }
        }
    }

    [Fact]
    public void ReverseEngineerStateMachine_BoundsCombinatorialExplosion_WhileGuaranteeingFullAxisValueCoverage()
    {
        var machine = ComponentStateMachineBuilder.Build(typeof(HighDimensionalMauiControl), maxStatesPerComponent: 24);

        Assert.True(machine.RawStateSpaceSize >= 1024);
        Assert.InRange(machine.States.Count, 2, 24);

        foreach (var axis in machine.Axes)
        {
            foreach (var val in axis.Values)
            {
                bool covered = machine.States.Any(s =>
                    s.Assignments.TryGetValue(axis.Name, out var actual) && Equals(actual, val));
                Assert.True(covered, $"Axis '{axis.Name}' value '{val}' missed under state cap.");
            }
        }
    }

    [Fact]
    public void ModelBasedRunner_MauiControls_RendersEveryDiscoveredState_AndMeasuresTimeToTest()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiWindows, 360, 180, 1.0, TargetTheme.Light).InCiHashMode();
        engine.ConfigureEnvironment(options);

        Type[] candidates =
        [
            typeof(FakeStatefulMauiControl),
            typeof(Microsoft.Maui.Controls.Switch),
            typeof(Microsoft.Maui.Controls.CheckBox),
            typeof(AbstractUnconstructibleControl)
        ];

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "TestMauiKit",
            assemblyName: typeof(FakeStatefulMauiControl).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: candidates,
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, state, sceneId) =>
            {
                var view = (Microsoft.Maui.Controls.View)instance;
                if (view is Microsoft.Maui.Controls.Button b && string.IsNullOrEmpty(b.Text))
                    b.Text = "Sample";
                return engine.RenderView("MBT", sceneId, view, options, _tempDir);
            },
            maxStatesPerComponent: 16);

        Assert.Equal("TestMauiKit", report.LibraryName);
        Assert.Equal(4, report.DiscoveredComponents);
        Assert.Equal(3, report.ConstructibleComponents);
        Assert.Equal(3, report.RenderedComponents);
        Assert.True(report.TotalStatesRendered >= 10);
        Assert.True(report.TotalTransitionsExecuted >= report.TotalStatesRendered - report.RenderedComponents);
        Assert.True(report.DistinctVisualDigests >= 4);
        Assert.True(report.TotalElapsedMs > 0);
        Assert.Equal(0, report.FailedRenders);
    }

    [Fact]
    public void ModelBasedRunner_WpfControls_RendersEveryDiscoveredState_AndMeasuresTimeToTest()
    {
        var options = HeadlessRenderOptions.ForWpf(360, 180, 1.0, TargetTheme.Light).InCiHashMode();

        var report = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            Type[] candidates =
            [
                typeof(System.Windows.Controls.Button),
                typeof(System.Windows.Controls.CheckBox),
                typeof(System.Windows.Controls.ProgressBar)
            ];

            return LibraryModelTestRunner.RunForTypes(
                libraryName: "TestWpfKit",
                assemblyName: typeof(System.Windows.Controls.Button).Assembly.GetName().Name!,
                framework: "WPF",
                candidateTypes: candidates,
                baseControlType: typeof(FrameworkElement),
                renderState: (instance, state, sceneId) =>
                {
                    var fe = (FrameworkElement)instance;
                    if (fe is System.Windows.Controls.ContentControl cc && cc.Content is null)
                        cc.Content = fe.GetType().Name;
                    if (fe is System.Windows.Controls.ProgressBar pb)
                        pb.Value = 60;
                    return engine.RenderElement("MBT", sceneId, fe, options, _tempDir);
                },
                maxStatesPerComponent: 12);
        });

        Assert.Equal(3, report.ConstructibleComponents);
        Assert.Equal(3, report.RenderedComponents);
        Assert.True(report.TotalStatesRendered >= 8);
        Assert.True(report.DistinctVisualDigests >= 3);
        Assert.True(report.TotalElapsedMs > 0);
        Assert.Equal(0, report.FailedRenders);
    }

    public sealed class AsyncVoidThrowingMauiControl : Microsoft.Maui.Controls.Button
    {
        private bool _triggersAsyncFault;
        public bool TriggersAsyncFault
        {
            get => _triggersAsyncFault;
            set
            {
                _triggersAsyncFault = value;
                if (value)
                    FireAndForgetFault();
            }
        }

        private static async void FireAndForgetFault()
        {
            await Task.Yield();
            throw new NullReferenceException("Simulated control async void fault");
        }
    }

    [Fact]
    public void ModelBasedRunner_ContainsAsyncVoidPropertyFaults_WithoutCrashingProcess()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiWindows, 300, 140, 1.0, TargetTheme.Light).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "AsyncFaultKit",
            assemblyName: typeof(AsyncVoidThrowingMauiControl).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(AsyncVoidThrowingMauiControl)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, _, sceneId) => engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir),
            maxStatesPerComponent: 8);

        Assert.Equal(1, report.RenderedComponents);
        Assert.True(report.TotalStatesRendered >= 2);
        Assert.Equal(0, report.FailedRenders);
    }

    [Fact]
    public void MauiEngine_InfiniteRepeatingAnimation_TerminatesWithinVirtualTickBudget()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var box = new Microsoft.Maui.Controls.BoxView { WidthRequest = 60, HeightRequest = 30, Color = Microsoft.Maui.Graphics.Colors.CornflowerBlue };
        box.Loaded += (_, _) =>
        {
            var anim = new Microsoft.Maui.Controls.Animation(v => box.Opacity = 0.5 + 0.5 * v, 0, 1);
            anim.Commit(box, "InfiniteShimmer", length: 200, repeat: () => true);
        };

        var art = engine.RenderView("MBT", "InfiniteAnim", box, options, _tempDir);
        Assert.False(string.IsNullOrEmpty(art.PixelSha256));
        Assert.True(art.RenderTimeMs < 2000);
    }

    [Fact]
    public void ReverseEngineerStateMachine_BucketsHighDimensionalAxes_AndAvoidsMinMaxRangeConflicts()
    {
        var probe = new RangeAnchoredControl();
        var machine = ComponentStateMachineBuilder.Build(typeof(RangeAnchoredControl), maxStatesPerComponent: 5, defaultInstance: probe);

        Assert.Throws<ArgumentOutOfRangeException>(() => ComponentStateMachineBuilder.Build(typeof(RangeAnchoredControl), maxStatesPerComponent: 0));
        Assert.Equal(typeof(RangeAnchoredControl), machine.ComponentType);
        Assert.Contains(machine.Axes, a => a.Kind == StateAxisKind.VisualState && a.Values.Contains("PointerOver") && a.VisualStateGroup == "CommonStates");
        Assert.Equal(DemoRangeMode.Century, machine.States[0].Assignments[nameof(RangeAnchoredControl.MaximumDisplayMode)]);
        Assert.Equal(DemoRangeMode.Month, machine.States[0].Assignments[nameof(RangeAnchoredControl.MinimumDisplayMode)]);
        Assert.Equal(5, machine.States.Count);
        Assert.All(machine.Transitions, t =>
        {
            Assert.True(t.FromStateId >= 0);
            Assert.True(t.ToStateId > 0);
            Assert.False(string.IsNullOrWhiteSpace(t.Trigger));
        });

        // No single bucket should simultaneously move both MinimumDisplayMode and MaximumDisplayMode off baseline
        foreach (var state in machine.States)
        {
            Assert.False(string.IsNullOrWhiteSpace(state.Label));
            bool minChanged = !Equals(state.Assignments[nameof(RangeAnchoredControl.MinimumDisplayMode)], DemoRangeMode.Month);
            bool maxChanged = !Equals(state.Assignments[nameof(RangeAnchoredControl.MaximumDisplayMode)], DemoRangeMode.Century);
            Assert.False(minChanged && maxChanged, $"State '{state.Label}' mutated Minimum and Maximum range bounds simultaneously.");
        }
    }

    [Fact]
    public void ModelBasedRunner_RunForAssembly_DiscoversTypesAndRecordsCtorAndRenderFailures()
    {
        var discovered = LibraryModelTestRunner.DiscoverComponentTypes(
            typeof(RangeAnchoredControl).Assembly,
            typeof(Microsoft.Maui.Controls.View),
            excludePredicate: t => t != typeof(RangeAnchoredControl) && t != typeof(ThrowingCtorMauiControl));

        Assert.Equal(2, discovered.Count);

        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiWindows, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        int preparedCount = 0;
        var appliedVsmStates = new List<string>();

        var report = LibraryModelTestRunner.RunForAssembly(
            libraryName: "AssemblyDiscoveryTest",
            assembly: typeof(RangeAnchoredControl).Assembly,
            framework: ".NET MAUI",
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, state, sceneId) =>
            {
                if (state.Id == 1)
                    throw new InvalidOperationException("Simulated render fault on state 1");
                return engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir);
            },
            maxStatesPerComponent: 4,
            excludePredicate: t => t != typeof(RangeAnchoredControl) && t != typeof(ThrowingCtorMauiControl),
            applyVisualState: (_, stateName) => appliedVsmStates.Add(stateName),
            prepareInstance: _ => preparedCount++,
            testOptions: new ModelTestOptions(
                MaxStatesPerComponent: 4,
                CheckPropertyConformance: true,
                CheckRoundTripVisualInvariance: false,
                CheckCommutativity: false));

        Assert.Equal("AssemblyDiscoveryTest", report.LibraryName);
        Assert.Equal(typeof(RangeAnchoredControl).Assembly.GetName().Name, report.AssemblyName);
        Assert.Equal(".NET MAUI", report.Framework);
        Assert.Equal(2, report.DiscoveredComponents);
        Assert.Equal(1, report.ConstructibleComponents);
        Assert.Equal(1, report.RenderedComponents);
        Assert.Equal(1, report.FailedRenders);
        Assert.True(report.TotalAxes >= 8);
        Assert.True(report.TotalRawStateSpace > 0);
        Assert.True(report.AvgMsPerState >= 0);
        Assert.True(preparedCount >= 2);
        Assert.NotEmpty(appliedVsmStates);

        var ctorSkipped = Assert.Single(report.Components, c => c.ComponentName == nameof(ThrowingCtorMauiControl));
        Assert.Contains("Ctor threw", ctorSkipped.SkipOrErrorReason);
        Assert.Equal(0, ctorSkipped.StatesRendered);

        var rangeComp = Assert.Single(report.Components, c => c.ComponentName == nameof(RangeAnchoredControl));
        Assert.Equal(3, rangeComp.StatesRendered);
        Assert.Equal(1, rangeComp.FailedStates);
        Assert.Equal(2, rangeComp.TransitionsExecuted);
        Assert.True(rangeComp.AxisCount >= 8);
        Assert.True(rangeComp.RawStateSpaceSize > 0);
        Assert.True(rangeComp.DistinctDigests >= 1);
        Assert.True(rangeComp.ElapsedMs >= 0);
        Assert.Null(rangeComp.SkipOrErrorReason);
    }

    [Fact]
    public void StatefulWalker_ReusesSameLiveInstance_AndTriesEveryInputInEveryState()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var machine = ComponentStateMachineBuilder.Build(
            typeof(TwoFlagCleanButton),
            maxStatesPerComponent: int.MaxValue,
            tryEveryInputInEveryState: true);

        Assert.True(machine.IsExhaustive);
        Assert.Equal(4, machine.States.Count);
        // 4 states * 2 single-axis inputs per state = 8 directed transitions
        Assert.Equal(8, machine.Transitions.Count);
        Assert.Equal(8, machine.TotalPossibleEdges);

        var testOpts = ModelTestOptions.Exhaustive() with
        {
            CheckCommutativity = false,
            CheckRoundTripVisualInvariance = false
        };

        TwoFlagCleanButton.ResetCounters();
        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "StatefulWalkTest",
            assemblyName: typeof(TwoFlagCleanButton).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(TwoFlagCleanButton)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, _, sceneId) => engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir),
            testOptions: testOpts);

        // Must have constructed only 1 live instance for the entire stateful walk (not 1 per state!)
        Assert.Equal(1, TwoFlagCleanButton.InstancesCreated);
        Assert.Equal(1, report.ExhaustiveComponents);
        Assert.Equal(0, report.BoundedComponents);
        Assert.True(report.LiveInstanceTransitions >= 8);
        Assert.Equal(0, report.OracleViolationCount);
        var comp = Assert.Single(report.Components);
        Assert.True(comp.IsExhaustive);
        Assert.True(comp.LiveInstanceTransitions >= 8);
        Assert.True(comp.PropertyChecksTotal >= 8);
        Assert.Equal(comp.PropertyChecksTotal, comp.PropertyChecksPassed);
    }

    [Fact]
    public void PropertyConformanceOracle_DetectsSilentlyIgnoredSetter()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "PropConformanceTest",
            assemblyName: typeof(IgnoredSetterButton).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(IgnoredSetterButton)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, _, sceneId) => engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir),
            testOptions: new ModelTestOptions(
                MaxStatesPerComponent: 8,
                CheckPropertyConformance: true,
                CheckRoundTripVisualInvariance: false,
                CheckCommutativity: false));

        Assert.True(report.OracleViolationCount >= 1);
        Assert.Contains(report.Violations!, v =>
            v.Kind == ModelOracleKind.PropertyConformance
            && v.ComponentName == nameof(IgnoredSetterButton)
            && v.Message.Contains(nameof(IgnoredSetterButton.IsCompact), StringComparison.Ordinal));
    }

    [Fact]
    public void RoundTripVisualOracle_DetectsDirtyStateLeak_OnAtoBtoA()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "RoundTripTest",
            assemblyName: typeof(DirtyStateLeakButton).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(DirtyStateLeakButton)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, _, sceneId) => engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir),
            testOptions: new ModelTestOptions(
                MaxStatesPerComponent: 8,
                CheckPropertyConformance: true,
                CheckRoundTripVisualInvariance: true,
                MaxRoundTripChecksPerComponent: 4,
                CheckCommutativity: false));

        var comp = Assert.Single(report.Components);
        Assert.True(comp.RoundTripChecksTotal >= 1);
        Assert.True(comp.RoundTripChecksPassed < comp.RoundTripChecksTotal);
        Assert.Contains(report.Violations!, v =>
            v.Kind == ModelOracleKind.RoundTripVisualInvariance
            && v.ComponentName == nameof(DirtyStateLeakButton));
    }

    [Fact]
    public void CommutativityOracle_DetectsOrderDependentVisualMutation_ABvsBA()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "CommutativityTest",
            assemblyName: typeof(OrderDependentButton).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(OrderDependentButton)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, _, sceneId) => engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir),
            testOptions: new ModelTestOptions(
                MaxStatesPerComponent: 8,
                CheckPropertyConformance: false,
                CheckRoundTripVisualInvariance: false,
                CheckCommutativity: true,
                MaxCommutativityPairsPerComponent: 4));

        var comp = Assert.Single(report.Components);
        Assert.True(comp.CommutativityChecksTotal >= 1);
        Assert.True(comp.CommutativityChecksPassed < comp.CommutativityChecksTotal);
        Assert.Contains(report.Violations!, v =>
            v.Kind == ModelOracleKind.Commutativity
            && v.ComponentName == nameof(OrderDependentButton));
    }

    [Fact]
    public void SpecOracle_VerifiesCustomDesignSystemModel_AtEveryStep()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "SpecOracleTest",
            assemblyName: typeof(TwoFlagCleanButton).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(TwoFlagCleanButton)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, _, sceneId) => engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir),
            testOptions: new ModelTestOptions(
                MaxStatesPerComponent: 8,
                CheckPropertyConformance: true,
                CheckRoundTripVisualInvariance: false,
                CheckCommutativity: false,
                SpecOracle: (instance, state, artifact) =>
                {
                    if (state.Assignments.TryGetValue(nameof(TwoFlagCleanButton.IsDanger), out var v) && v is true)
                    {
                        var btn = (TwoFlagCleanButton)instance;
                        if (btn.BackgroundColor != Microsoft.Maui.Graphics.Colors.Purple)
                            return [$"Expected Purple background in IsDanger=true, got {btn.BackgroundColor}"];
                    }
                    return [];
                }));

        Assert.Contains(report.Violations!, v =>
            v.Kind == ModelOracleKind.SpecOracle
            && v.Message.Contains("Expected Purple background", StringComparison.Ordinal));
    }

    [Fact]
    public void CoverageReporting_DistinguishesExhaustiveVsBoundedComponents()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "ExhaustiveVsBoundedTest",
            assemblyName: typeof(TwoFlagCleanButton).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(TwoFlagCleanButton), typeof(HighDimensionalMauiControl)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, _, sceneId) => engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir),
            testOptions: new ModelTestOptions(
                MaxStatesPerComponent: 8,
                CheckPropertyConformance: true,
                CheckRoundTripVisualInvariance: false,
                CheckCommutativity: false));

        Assert.Equal(1, report.ExhaustiveComponents);
        Assert.Equal(1, report.BoundedComponents);
        Assert.True(report.Components.Single(c => c.ComponentName == nameof(TwoFlagCleanButton)).IsExhaustive);
        Assert.False(report.Components.Single(c => c.ComponentName == nameof(HighDimensionalMauiControl)).IsExhaustive);
    }

    [Fact]
    public void MauiEngine_ReRenderingSameLiveViewTwice_ProducesIdenticalPixels_AndFiresLoadedOnce()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        int loadedCount = 0;
        var btn = new Microsoft.Maui.Controls.Button
        {
            Text = "Live",
            WidthRequest = 160,
            HeightRequest = 44,
            BackgroundColor = Microsoft.Maui.Graphics.Colors.CornflowerBlue
        };
        btn.Loaded += (_, _) =>
        {
            loadedCount++;
            // Simulate a real library control (like PickerField/SfChip) whose Loaded handler mutates state if re-fired
            if (loadedCount > 1)
                btn.BackgroundColor = Microsoft.Maui.Graphics.Colors.Crimson;
        };

        var r1 = engine.RenderView("MBT", "Live1", btn, options, _tempDir);
        var pageAfter1 = btn.Parent;
        var r2 = engine.RenderView("MBT", "Live2", btn, options, _tempDir);
        var pageAfter2 = btn.Parent;

        Assert.Equal(1, loadedCount);
        Assert.Same(pageAfter1, pageAfter2);
        Assert.Equal(r1.PixelSha256, r2.PixelSha256);
    }

    [Fact]
    public void ModelBasedRunner_WpfStyledDefault_CapturesPostStyleBaselineForRoundTrip()
    {
        var options = HeadlessRenderOptions.ForWpf(300, 140, 1.0, TargetTheme.Light).InCiHashMode();

        var report = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            var style = new System.Windows.Style(typeof(StyledDefaultWpfButton));
            style.Setters.Add(new System.Windows.Setter(StyledDefaultWpfButton.ToneProperty, DemoTone.Secondary));
            var dict = new System.Windows.ResourceDictionary { { typeof(StyledDefaultWpfButton), style } };
            engine.LoadResourceDictionaries([dict]);

            return LibraryModelTestRunner.RunForTypes(
                libraryName: "WpfStyledDefaultTest",
                assemblyName: typeof(StyledDefaultWpfButton).Assembly.GetName().Name!,
                framework: "WPF",
                candidateTypes: [typeof(StyledDefaultWpfButton)],
                baseControlType: typeof(FrameworkElement),
                renderState: (instance, _, sceneId) => engine.RenderElement("MBT", sceneId, (FrameworkElement)instance, options, _tempDir),
                testOptions: new ModelTestOptions(
                    MaxStatesPerComponent: 8,
                    TryEveryInputInEveryState: false,
                    CheckPropertyConformance: true,
                    CheckRoundTripVisualInvariance: true,
                    MaxRoundTripChecksPerComponent: 3,
                    CheckCommutativity: false));
        });

        var comp = Assert.Single(report.Components);
        Assert.True(comp.RoundTripChecksTotal >= 1);
        Assert.Equal(comp.RoundTripChecksTotal, comp.RoundTripChecksPassed);
        Assert.Equal(0, report.OracleViolationCount);
    }

    [Fact]
    public void RuntimeFaultOracle_ReportsSetterAndAsyncVoidAndRenderExceptions_InsteadOfDroppingThem()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "RuntimeFaultTest",
            assemblyName: typeof(ThrowingSetterButton).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(ThrowingSetterButton), typeof(AsyncVoidThrowingMauiControl)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (instance, state, sceneId) =>
            {
                if (instance is ThrowingSetterButton && state.Id == 1)
                    throw new InvalidOperationException("Simulated render crash");
                return engine.RenderView("MBT", sceneId, (Microsoft.Maui.Controls.View)instance, options, _tempDir);
            },
            testOptions: new ModelTestOptions(
                MaxStatesPerComponent: 8,
                CheckPropertyConformance: true,
                CheckRoundTripVisualInvariance: false,
                CheckCommutativity: false));

        // 1. Throwing property setter must be reported as RuntimeFault (not silently dropped!)
        Assert.Contains(report.Violations!, v =>
            v.Kind == ModelOracleKind.RuntimeFault
            && v.ComponentName == nameof(ThrowingSetterButton)
            && v.Message.Contains("Setter", StringComparison.OrdinalIgnoreCase));

        // 2. Render exception must be reported as RuntimeFault
        Assert.Contains(report.Violations!, v =>
            v.Kind == ModelOracleKind.RuntimeFault
            && v.ComponentName == nameof(ThrowingSetterButton)
            && v.Message.Contains("Simulated render crash", StringComparison.Ordinal));

        // 3. Uncaught async void exception must be contained AND reported as RuntimeFault
        Assert.Contains(report.Violations!, v =>
            v.Kind == ModelOracleKind.RuntimeFault
            && v.ComponentName == nameof(AsyncVoidThrowingMauiControl)
            && v.Message.Contains("async void", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MauiEngine_LoadedMutatingLayoutWithoutAnimation_MatchesOnSecondRender()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 120, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var grid = new Microsoft.Maui.Controls.Grid { WidthRequest = 160, HeightRequest = 48 };
        var box = new Microsoft.Maui.Controls.BoxView
        {
            WidthRequest = 40,
            HeightRequest = 20,
            Color = Microsoft.Maui.Graphics.Colors.CornflowerBlue,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center
        };
        grid.Add(box);
        grid.Loaded += (_, _) =>
        {
            // Mutates layout inside Loaded WITHOUT scheduling any animation (exact SfChip pattern!)
            box.WidthRequest = 140;
            box.Color = Microsoft.Maui.Graphics.Colors.ForestGreen;
        };

        var r1 = engine.RenderView("MBT", "LoadedLayout1", grid, options, _tempDir);
        var r2 = engine.RenderView("MBT", "LoadedLayout2", grid, options, _tempDir);

        Assert.Equal(r1.PixelSha256, r2.PixelSha256);
    }

    [Fact]
    public void ComponentStateMachineBuilder_SkipsWpfReadOnlyDp_AndPreservesNullableEnumNullBaseline()
    {
        var options = HeadlessRenderOptions.ForWpf(300, 140, 1.0, TargetTheme.Light).InCiHashMode();

        var report = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            var machine = ComponentStateMachineBuilder.Build(typeof(ReadOnlyDpAndNullableEnumWpfControl), maxStatesPerComponent: 16);

            Assert.DoesNotContain(machine.Axes, a => a.Name == nameof(ReadOnlyDpAndNullableEnumWpfControl.HasValue));
            var toneAxis = Assert.Single(machine.Axes, a => a.Name == nameof(ReadOnlyDpAndNullableEnumWpfControl.OptionalTone));
            Assert.Null(toneAxis.Values[0]);
            Assert.Null(machine.States[0].Assignments[nameof(ReadOnlyDpAndNullableEnumWpfControl.OptionalTone)]);

            return LibraryModelTestRunner.RunForTypes(
                libraryName: "WpfReadOnlyAndNullableTest",
                assemblyName: typeof(ReadOnlyDpAndNullableEnumWpfControl).Assembly.GetName().Name!,
                framework: "WPF",
                candidateTypes: [typeof(ReadOnlyDpAndNullableEnumWpfControl)],
                baseControlType: typeof(FrameworkElement),
                renderState: (instance, _, sceneId) => engine.RenderElement("MBT", sceneId, (FrameworkElement)instance, options, _tempDir),
                testOptions: new ModelTestOptions(
                    MaxStatesPerComponent: 8,
                    CheckPropertyConformance: true,
                    CheckRoundTripVisualInvariance: true,
                    MaxRoundTripChecksPerComponent: 3,
                    CheckCommutativity: false));
        });

        Assert.Equal(0, report.OracleViolationCount);
        var comp = Assert.Single(report.Components);
        Assert.Equal(comp.RoundTripChecksTotal, comp.RoundTripChecksPassed);
        Assert.True(comp.RoundTripChecksTotal >= 2);
    }

    [Fact]
    public void WpfEngine_BrokenDecoratorReturningNullVisualChild_DoesNotCrashRenderElement()
    {
        var options = HeadlessRenderOptions.ForWpf(240, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var art = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            var broken = new BrokenNullChildDecorator { Width = 100, Height = 40 };
            return engine.RenderElement("MBT", "BrokenNullChild", broken, options, _tempDir);
        });

        Assert.False(string.IsNullOrEmpty(art.PixelSha256));
        Assert.True(art.NodeCount > 0);
    }

    [Fact]
    public void TransitionOrdering_MinimizesRedundantSeeks_AndRespectsMaxTransitionsCap()
    {
        var machine = ComponentStateMachineBuilder.Build(
            typeof(TwoFlagCleanButton),
            maxStatesPerComponent: int.MaxValue,
            tryEveryInputInEveryState: true);

        // Greedy Euler/connected ordering: every consecutive edge starts where the previous ended!
        int jumps = 0;
        for (int i = 1; i < machine.Transitions.Count; i++)
        {
            if (machine.Transitions[i].FromStateId != machine.Transitions[i - 1].ToStateId)
                jumps++;
        }
        Assert.Equal(0, jumps);

        var opts = new ModelTestOptions(MaxStatesPerComponent: 12, MaxTransitionsPerComponent: 4);
        Assert.Equal(4, opts.MaxTransitionsPerComponent);
    }

    [Fact]
    public void MauiEngine_FocusAndDisplayDensityRequests_CompleteWithoutThrowing()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 100, 1.0, TargetTheme.Light)
            .InCiHashMode();
        engine.ConfigureEnvironment(options);

        var entry = new Microsoft.Maui.Controls.Entry { Text = "Hello", WidthRequest = 200, HeightRequest = 40 };
        _ = engine.RenderView("MBT", "FocusInit", entry, options, _tempDir);

        // VisualElement.Focus() invokes Handler.Invoke("Focus", FocusRequest) and reads FocusRequest.Result
        bool focused = entry.Focus();
        Assert.True(focused);

        var densityReq = new Microsoft.Maui.DisplayDensityRequest();
        entry.Handler!.Invoke("DisplayDensity", densityReq);
        Assert.True(densityReq.Result > 0f);
    }

    [Fact]
    public void MauiEngine_DrawableMutatingClipDuringDraw_ConvergesOnFirstRender()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 260, 120, 1.0, TargetTheme.Light)
            .InCiHashMode();
        engine.ConfigureEnvironment(options);

        var view = new SelfClippingDrawableView { WidthRequest = 200, HeightRequest = 60 };
        var r1 = engine.RenderView("MBT", "ClipDraw1", view, options, _tempDir);
        var r2 = engine.RenderView("MBT", "ClipDraw2", view, options, _tempDir);

        Assert.Equal(r1.PixelSha256, r2.PixelSha256);
    }

    [Fact]
    public void MauiEngine_AnimationManager_DoesNotStarveAfterManyLiveTransitions()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 100, 1.0, TargetTheme.Light)
            .InCiHashMode() with { VirtualAnimationFrames = 16 };
        engine.ConfigureEnvironment(options);

        var box = new Microsoft.Maui.Controls.BoxView
        {
            Color = Microsoft.Maui.Graphics.Colors.DodgerBlue,
            WidthRequest = 120,
            HeightRequest = 40,
            Opacity = 1.0
        };
        var baseline = engine.RenderView("MBT", "AnimInit", box, options, _tempDir);

        // Run 20 sequential 500ms animations (>600 cumulative ticks at 60fps) on the SAME live mounted instance
        for (int i = 0; i < 20; i++)
        {
            double target = (i % 2 == 0) ? 0.25 : 1.0;
            var anim = new Microsoft.Maui.Controls.Animation(v => box.Opacity = v, box.Opacity, target);
            anim.Commit(box, "Fade", length: 500);
            _ = engine.RenderView("MBT", $"AnimStep{i}", box, options, _tempDir);
            Assert.Equal(target, box.Opacity, precision: 2);
        }

        var finalRender = engine.RenderView("MBT", "AnimFinal", box, options, _tempDir);
        Assert.Equal(baseline.PixelSha256, finalRender.PixelSha256);
    }

    [Fact]
    public void WpfEngine_WarmReusedWindow_PreservesMountedElementAcrossConsecutiveRenders()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var (loadedCount, unloadedCount, stayedLoaded) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            int loaded = 0;
            int unloaded = 0;
            var border = new System.Windows.Controls.Border
            {
                Width = 120,
                Height = 40,
                Background = System.Windows.Media.Brushes.SteelBlue
            };
            border.Loaded += (_, _) => loaded++;
            border.Unloaded += (_, _) => unloaded++;

            _ = engine.RenderElement("MBT", "WpfMount1", border, options, _tempDir);
            bool stayedAttached = border.Parent is not null;
            border.Background = System.Windows.Media.Brushes.Crimson;
            _ = engine.RenderElement("MBT", "WpfMount2", border, options, _tempDir);
            stayedAttached &= border.Parent is not null;
            border.Background = System.Windows.Media.Brushes.SteelBlue;
            _ = engine.RenderElement("MBT", "WpfMount3", border, options, _tempDir);
            return (loaded, unloaded, stayedAttached);
        });

        Assert.Equal(1, loadedCount);
        Assert.Equal(0, unloadedCount);
        Assert.True(stayedLoaded);
    }

    [Fact]
    public void WpfEngine_StoryboardAnimation_SettlesDeterministicallyViaVirtualClock()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var (sha0, opMid, opBack, shaBack) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            var border = new System.Windows.Controls.Border
            {
                Width = 120,
                Height = 40,
                Background = System.Windows.Media.Brushes.DodgerBlue,
                Opacity = 1.0
            };

            var r0 = engine.RenderElement("MBT", "WpfAnim0", border, options, _tempDir);

            border.BeginAnimation(
                System.Windows.UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0.2, TimeSpan.FromMilliseconds(500)));
            _ = engine.RenderElement("MBT", "WpfAnimMid", border, options, _tempDir);
            double midOpacity = border.Opacity;

            border.BeginAnimation(
                System.Windows.UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(1.0, TimeSpan.FromMilliseconds(500)));
            var rBack = engine.RenderElement("MBT", "WpfAnimBack", border, options, _tempDir);
            double backOpacity = border.Opacity;

            return (r0.PixelSha256, midOpacity, backOpacity, rBack.PixelSha256);
        });

        Assert.Equal(0.2, opMid, precision: 2);
        Assert.Equal(1.0, opBack, precision: 2);
        Assert.Equal(sha0, shaBack);
    }

    [Fact]
    public void RoundTripAndCommutativityOracles_IgnoreNonAxisSideEffectsAndNonDeterministicControls_StillCatchTrueLeaks()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 240, 100, 1.0, TargetTheme.Light)
            .InCiHashMode();
        engine.ConfigureEnvironment(options);

        var modelOpts = new ModelTestOptions(
            MaxStatesPerComponent: 12,
            TryEveryInputInEveryState: true,
            CheckPropertyConformance: true,
            CheckRoundTripVisualInvariance: true,
            MaxRoundTripChecksPerComponent: 3,
            CheckCommutativity: true,
            MaxCommutativityPairsPerComponent: 2);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "OracleSoundnessTest",
            assemblyName: typeof(AllowNullSideEffectEntry).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes:
            [
                typeof(AllowNullSideEffectEntry),
                typeof(NonDeterministicTickView),
                typeof(DirtyStateLeakButton)
            ],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (inst, _, sid) => engine.RenderView("MBT", sid, (Microsoft.Maui.Controls.View)inst, options, _tempDir),
            testOptions: modelOpts);

        var sideEffectRes = Assert.Single(report.Components, c => c.ComponentName == nameof(AllowNullSideEffectEntry));
        Assert.Empty(sideEffectRes.Violations ?? []);

        var nonDetRes = Assert.Single(report.Components, c => c.ComponentName == nameof(NonDeterministicTickView));
        Assert.Empty(nonDetRes.Violations ?? []);

        // True visual state leak must STILL be caught!
        var leakRes = Assert.Single(report.Components, c => c.ComponentName == nameof(DirtyStateLeakButton));
        Assert.Contains(leakRes.Violations ?? [], v => v.Kind == ModelOracleKind.RoundTripVisualInvariance);
    }

    [Fact]
    public void PropertyConformanceOracle_RespectsExplicitWpfCoerceValueCallback()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var report = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            return LibraryModelTestRunner.RunForTypes(
                libraryName: "WpfCoerceTest",
                assemblyName: typeof(CoercedEnumWpfControl).Assembly.GetName().Name!,
                framework: "WPF",
                candidateTypes: [typeof(CoercedEnumWpfControl)],
                baseControlType: typeof(FrameworkElement),
                renderState: (inst, _, sid) => engine.RenderElement("MBT", sid, (FrameworkElement)inst, options, _tempDir),
                testOptions: new ModelTestOptions(
                    MaxStatesPerComponent: 8,
                    TryEveryInputInEveryState: true,
                    CheckPropertyConformance: true,
                    CheckRoundTripVisualInvariance: true,
                    CheckCommutativity: false));
        });

        Assert.Equal(0, report.OracleViolationCount);
    }

    [Fact]
    public void LibraryModelTestRunner_SkipsSelfHostedControlWithInitialParent()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var report = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            return LibraryModelTestRunner.RunForTypes(
                libraryName: "SelfHostedTest",
                assemblyName: typeof(SelfHostedPopupWpfControl).Assembly.GetName().Name!,
                framework: "WPF",
                candidateTypes: [typeof(SelfHostedPopupWpfControl)],
                baseControlType: typeof(FrameworkElement),
                renderState: (inst, _, sid) => engine.RenderElement("MBT", sid, (FrameworkElement)inst, options, _tempDir),
                testOptions: new ModelTestOptions(MaxStatesPerComponent: 8));
        });

        Assert.Equal(0, report.OracleViolationCount);
        var comp = Assert.Single(report.Components);
        Assert.NotNull(comp.SkipOrErrorReason);
    }

    [Fact]
    public void WpfEngine_SwappingElementsInWarmHost_FlushesPreviousControlBeforeMountingNext()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var (firstUnloadedBeforeSecondLoaded, secondLoaded) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            bool firstUnloaded = false;
            bool firstWasUnloadedWhenSecondLoaded = false;
            bool sawSecondLoaded = false;

            var first = new System.Windows.Controls.Border { Width = 100, Height = 40, Background = System.Windows.Media.Brushes.Red };
            first.Unloaded += (_, _) => firstUnloaded = true;

            var second = new System.Windows.Controls.Border { Width = 100, Height = 40, Background = System.Windows.Media.Brushes.Blue };
            second.Loaded += (_, _) =>
            {
                sawSecondLoaded = true;
                firstWasUnloadedWhenSecondLoaded = firstUnloaded;
            };

            _ = engine.RenderElement("MBT", "SwapFirst", first, options, _tempDir);
            _ = engine.RenderElement("MBT", "SwapSecond", second, options, _tempDir);
            return (firstWasUnloadedWhenSecondLoaded, sawSecondLoaded);
        });

        Assert.True(secondLoaded);
        Assert.True(firstUnloadedBeforeSecondLoaded);
    }

    [Fact]
    public void VisualStateAxis_AnchorsToCanonicalDefaultStateBeforeNonDefaultStates()
    {
        var machine = ComponentStateMachineBuilder.Build(typeof(ActiveFirstVisualStateControl), maxStatesPerComponent: 8);
        var vsmAxis = Assert.Single(machine.Axes, a => a.Kind == StateAxisKind.VisualState);
        Assert.Equal("Inactive", vsmAxis.Values[0]);
        Assert.Equal("Inactive", machine.States[0].Assignments[vsmAxis.Name]);
    }

    [Fact]
    public void WpfEngine_ExceptionDuringMeasure_DoesNotCorruptNextWarmRender()
    {
        var options = HeadlessRenderOptions.ForWpf(360, 180, 1.0, TargetTheme.Light).InCiHashMode();

        var (sha1, sha2) = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            var baselineBorder = new System.Windows.Controls.Border
            {
                Width = 100,
                Height = 40,
                Background = System.Windows.Media.Brushes.SteelBlue
            };
            _ = engine.RenderElement("MBT", "PreFault", baselineBorder, options, _tempDir);

            // Force an exception mid-Measure inside the warm host window
            Assert.Throws<InvalidOperationException>(() =>
                engine.RenderElement("MBT", "FaultMeasure", new ThrowingMeasureWpfControl(), options, _tempDir));

            // The very next control must render identically on frame 1 and frame 2 (no half-transparent layout corruption)
            var nextBorder = new System.Windows.Controls.Border
            {
                Width = 100,
                Height = 40,
                Background = System.Windows.Media.Brushes.ForestGreen
            };
            var r1 = engine.RenderElement("MBT", "PostFault1", nextBorder, options, _tempDir);
            var r2 = engine.RenderElement("MBT", "PostFault2", nextBorder, options, _tempDir);
            return (r1.PixelSha256, r2.PixelSha256);
        });

        Assert.Equal(sha1, sha2);
    }

    [Fact]
    public void CommutativityOracle_Stage3Fallback_DoesNotFalseFail_WhenUnmountResetsPopupProperty()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var report = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            // Warm up host window just like a real library test run
            _ = engine.RenderElement("MBT", "Warmup", new System.Windows.Controls.Border { Width = 20, Height = 20 }, options, _tempDir);

            return LibraryModelTestRunner.RunForTypes(
                libraryName: "UnmountPopupCommTest",
                assemblyName: typeof(UnmountClosingPopupWpfControl).Assembly.GetName().Name!,
                framework: "WPF",
                candidateTypes: [typeof(UnmountClosingPopupWpfControl)],
                baseControlType: typeof(System.Windows.FrameworkElement),
                renderState: (inst, _, sid) => engine.RenderElement("MBT", sid, (System.Windows.FrameworkElement)inst, options, _tempDir),
                testOptions: new ModelTestOptions(
                    MaxStatesPerComponent: 8,
                    CheckPropertyConformance: false,
                    CheckRoundTripVisualInvariance: false,
                    CheckCommutativity: true,
                    MaxCommutativityPairsPerComponent: 2));
        });

        var comp = Assert.Single(report.Components);
        Assert.True(comp.CommutativityChecksTotal >= 1);
        Assert.Equal(comp.CommutativityChecksTotal, comp.CommutativityChecksPassed);
        Assert.DoesNotContain(report.Violations ?? [], v => v.Kind == ModelOracleKind.Commutativity);
    }

    [Fact]
    public void CommutativityOracle_DetectsPostRenderPropertyDivergence_WithIdenticalPixels()
    {
        var options = HeadlessRenderOptions.ForWpf(260, 120, 1.0, TargetTheme.Light).InCiHashMode();

        var report = StaThreadRunner.Run(() =>
        {
            using var engine = new HeadlessWpfEngine();
            return LibraryModelTestRunner.RunForTypes(
                libraryName: "PostRenderCommTest",
                assemblyName: typeof(PostRenderOrderDependentWpfControl).Assembly.GetName().Name!,
                framework: "WPF",
                candidateTypes: [typeof(PostRenderOrderDependentWpfControl)],
                baseControlType: typeof(System.Windows.FrameworkElement),
                renderState: (inst, _, sid) => engine.RenderElement("MBT", sid, (System.Windows.FrameworkElement)inst, options, _tempDir),
                testOptions: new ModelTestOptions(
                    MaxStatesPerComponent: 8,
                    CheckPropertyConformance: false,
                    CheckRoundTripVisualInvariance: false,
                    CheckCommutativity: true,
                    MaxCommutativityPairsPerComponent: 2));
        });

        var comp = Assert.Single(report.Components);
        Assert.True(comp.CommutativityChecksTotal >= 1);
        Assert.True(comp.CommutativityChecksPassed < comp.CommutativityChecksTotal);
        Assert.Contains(report.Violations ?? [], v =>
            v.Kind == ModelOracleKind.Commutativity
            && v.ComponentName == nameof(PostRenderOrderDependentWpfControl));
    }

    [Fact]
    public void Step2RoundTrip_DoesNotShrinkStep3PlannedTransitionBudget()
    {
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 200, 80, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        var machine = ComponentStateMachineBuilder.Build(typeof(LatePlannedTransitionFaultView), maxStatesPerComponent: 8, tryEveryInputInEveryState: true);
        Assert.True(machine.Transitions.Count >= 6);

        var report = LibraryModelTestRunner.RunForTypes(
            libraryName: "Step3BudgetTest",
            assemblyName: typeof(LatePlannedTransitionFaultView).Assembly.GetName().Name!,
            framework: ".NET MAUI",
            candidateTypes: [typeof(LatePlannedTransitionFaultView)],
            baseControlType: typeof(Microsoft.Maui.Controls.View),
            renderState: (inst, _, sid) => engine.RenderView("MBT", sid, (Microsoft.Maui.Controls.View)inst, options, _tempDir),
            testOptions: new ModelTestOptions(
                MaxStatesPerComponent: 8,
                MaxTransitionsPerComponent: 6,
                TryEveryInputInEveryState: true,
                CheckPropertyConformance: true,
                CheckRoundTripVisualInvariance: true,
                MaxRoundTripChecksPerComponent: 3,
                CheckCommutativity: false));

        // Even with 3 round-trip checks (6 round-trip renders) in Step 2, Step 3 must still walk
        // all 6 planned transitions (skipping only duplicate edges already verified in Step 2).
        var comp = Assert.Single(report.Components);
        Assert.True(comp.StatesRendered >= 5, $"Expected Step 3 to still cover planned transitions beyond Step 2 round trips, only rendered {comp.StatesRendered} states");
    }
}

public sealed class ReadOnlyDpAndNullableEnumWpfControl : System.Windows.Controls.Border
{
    private static readonly DependencyPropertyKey HasValuePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasValue), typeof(bool), typeof(ReadOnlyDpAndNullableEnumWpfControl), new PropertyMetadata(false));

    public static readonly DependencyProperty HasValueProperty = HasValuePropertyKey.DependencyProperty;

    // Matches HandyControl.ImageSelector pattern: public setter attempting SetValue on read-only DP!
    public bool HasValue
    {
        get => (bool)GetValue(HasValueProperty);
        set => SetValue(HasValueProperty, value);
    }

    public static readonly DependencyProperty OptionalToneProperty = DependencyProperty.Register(
        nameof(OptionalTone), typeof(DemoTone?), typeof(ReadOnlyDpAndNullableEnumWpfControl),
        new FrameworkPropertyMetadata(null, OnOptionalToneChanged));

    public DemoTone? OptionalTone
    {
        get => (DemoTone?)GetValue(OptionalToneProperty);
        set => SetValue(OptionalToneProperty, value);
    }

    public ReadOnlyDpAndNullableEnumWpfControl()
    {
        Width = 120;
        Height = 40;
        Background = System.Windows.Media.Brushes.Black;
    }

    private static void OnOptionalToneChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ReadOnlyDpAndNullableEnumWpfControl ctrl)
        {
            ctrl.Background = (DemoTone?)e.NewValue switch
            {
                null => System.Windows.Media.Brushes.Black,
                DemoTone.Primary => System.Windows.Media.Brushes.DodgerBlue,
                DemoTone.Secondary => System.Windows.Media.Brushes.LightGray,
                _ => System.Windows.Media.Brushes.Crimson
            };
        }
    }
}

public sealed class BrokenNullChildDecorator : System.Windows.Controls.Decorator
{
    protected override int VisualChildrenCount => 1;
    protected override System.Windows.Media.Visual GetVisualChild(int index) => Child!;
}

public sealed class ThrowingSetterButton : Microsoft.Maui.Controls.Button
{
    private bool _explodesOnSet;
    public bool ExplodesOnSet
    {
        get => _explodesOnSet;
        set
        {
            if (value)
                throw new NullReferenceException("Simulated unhandled setter NRE");
            _explodesOnSet = value;
        }
    }

    public ThrowingSetterButton() => Text = "Boom";
}

public enum DemoTone { Primary, Secondary, Danger }

public sealed class StyledDefaultWpfButton : System.Windows.Controls.Border
{
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone),
        typeof(DemoTone),
        typeof(StyledDefaultWpfButton),
        new FrameworkPropertyMetadata(DemoTone.Primary, OnToneChanged));

    public DemoTone Tone
    {
        get => (DemoTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public StyledDefaultWpfButton()
    {
        Width = 120;
        Height = 40;
        ApplyToneVisual(Tone);
    }

    private static void OnToneChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StyledDefaultWpfButton btn)
            btn.ApplyToneVisual((DemoTone)e.NewValue);
    }

    private void ApplyToneVisual(DemoTone tone)
    {
        Background = tone switch
        {
            DemoTone.Primary => System.Windows.Media.Brushes.DodgerBlue,
            DemoTone.Secondary => System.Windows.Media.Brushes.LightGray,
            _ => System.Windows.Media.Brushes.Crimson
        };
    }
}

public sealed class TwoFlagCleanButton : Microsoft.Maui.Controls.Button
{
    public static int InstancesCreated;
    public static void ResetCounters() => InstancesCreated = 0;

    private bool _isDanger;
    public bool IsDanger
    {
        get => _isDanger;
        set
        {
            _isDanger = value;
            BackgroundColor = value ? Microsoft.Maui.Graphics.Colors.Crimson : Microsoft.Maui.Graphics.Colors.DodgerBlue;
        }
    }

    public TwoFlagCleanButton()
    {
        Interlocked.Increment(ref InstancesCreated);
        Text = "Action";
        BackgroundColor = Microsoft.Maui.Graphics.Colors.DodgerBlue;
    }
}

public sealed class IgnoredSetterButton : Microsoft.Maui.Controls.Button
{
    public bool IsCompact
    {
        get => false;
        set { /* Intentional bug: silently ignores setter */ }
    }

    public IgnoredSetterButton() => Text = "Ignored";
}

public sealed class DirtyStateLeakButton : Microsoft.Maui.Controls.Button
{
    private bool _isHighlighted;
    public bool IsHighlighted
    {
        get => _isHighlighted;
        set
        {
            _isHighlighted = value;
            if (value)
                BackgroundColor = Microsoft.Maui.Graphics.Colors.Crimson;
            // Intentional bug: forgets to restore BackgroundColor when set back to false!
        }
    }

    public DirtyStateLeakButton()
    {
        Text = "Leak";
        BackgroundColor = Microsoft.Maui.Graphics.Colors.DodgerBlue;
    }
}

public sealed class OrderDependentButton : Microsoft.Maui.Controls.Button
{
    private bool _flagA;
    private bool _flagB;

    public bool FlagA
    {
        get => _flagA;
        set
        {
            _flagA = value;
            if (value) BackgroundColor = Microsoft.Maui.Graphics.Colors.RoyalBlue;
        }
    }

    public bool FlagB
    {
        get => _flagB;
        set
        {
            _flagB = value;
            if (value) BackgroundColor = Microsoft.Maui.Graphics.Colors.ForestGreen;
        }
    }

    public OrderDependentButton()
    {
        Text = "Order";
        BackgroundColor = Microsoft.Maui.Graphics.Colors.Gray;
    }
}

public enum DemoRangeMode { Month, Year, Decade, Century }

[System.Windows.TemplateVisualState(GroupName = "CommonStates", Name = "Normal")]
[System.Windows.TemplateVisualState(GroupName = "CommonStates", Name = "PointerOver")]
[System.Windows.TemplateVisualState(GroupName = "CommonStates", Name = "Disabled")]
public sealed class RangeAnchoredControl : Microsoft.Maui.Controls.View
{
    public DemoRangeMode MinimumDisplayMode { get; set; } = DemoRangeMode.Month;
    public DemoRangeMode MaximumDisplayMode { get; set; } = DemoRangeMode.Century;
    public bool OptA { get; set; }
    public bool OptB { get; set; }
    public bool OptC { get; set; }
    public bool OptD { get; set; }
    public bool OptE { get; set; }
    public bool OptF { get; set; }
}

public sealed class ThrowingCtorMauiControl : Microsoft.Maui.Controls.View
{
    public ThrowingCtorMauiControl() => throw new InvalidOperationException("Simulated ctor failure");
}

public sealed class SelfClippingDrawableView : Microsoft.Maui.Controls.ContentView, Microsoft.Maui.Graphics.IDrawable
{
    public void Draw(Microsoft.Maui.Graphics.ICanvas canvas, Microsoft.Maui.Graphics.RectF dirtyRect)
    {
        if (Clip is null && dirtyRect.Width > 0 && dirtyRect.Height > 0)
        {
            Clip = new Microsoft.Maui.Controls.Shapes.RoundRectangleGeometry(
                new Microsoft.Maui.CornerRadius(16),
                new Microsoft.Maui.Graphics.Rect(0, 0, dirtyRect.Width, dirtyRect.Height));
        }
        canvas.FillColor = Microsoft.Maui.Graphics.Colors.MediumPurple;
        canvas.FillRectangle(dirtyRect);
    }
}

public sealed class AllowNullSideEffectEntry : Microsoft.Maui.Controls.Label
{
    private bool _allowNull = true;
    public int? Value { get; set; }

    public bool AllowNull
    {
        get => _allowNull;
        set
        {
            _allowNull = value;
            if (!value && Value is null)
            {
                Value = 0;
                Text = "0";
            }
        }
    }

    public AllowNullSideEffectEntry()
    {
        WidthRequest = 160;
        HeightRequest = 40;
        Text = string.Empty;
    }
}

public sealed class NonDeterministicTickView : Microsoft.Maui.Controls.ContentView, Microsoft.Maui.Graphics.IDrawable
{
    private int _drawCounter;
    public bool ModeA { get; set; }
    public bool ModeB { get; set; }

    public NonDeterministicTickView()
    {
        WidthRequest = 160;
        HeightRequest = 40;
    }

    public void Draw(Microsoft.Maui.Graphics.ICanvas canvas, Microsoft.Maui.Graphics.RectF dirtyRect)
    {
        _drawCounter++;
        canvas.FillColor = Microsoft.Maui.Graphics.Color.FromRgb((byte)((_drawCounter * 37) % 255), (byte)80, (byte)160);
        canvas.FillRectangle(dirtyRect);
    }
}

public sealed class CoercedEnumWpfControl : System.Windows.Controls.Border
{
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone),
        typeof(DemoTone),
        typeof(CoercedEnumWpfControl),
        new FrameworkPropertyMetadata(DemoTone.Primary, propertyChangedCallback: null, coerceValueCallback: CoerceTone));

    public DemoTone Tone
    {
        get => (DemoTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public CoercedEnumWpfControl()
    {
        Width = 120;
        Height = 40;
        Background = System.Windows.Media.Brushes.SteelBlue;
    }

    private static object CoerceTone(DependencyObject d, object baseValue)
        => baseValue is DemoTone.Danger ? DemoTone.Primary : baseValue;
}

public sealed class SelfHostedPopupWpfControl : System.Windows.Controls.Border
{
    private readonly System.Windows.Controls.Primitives.Popup _hostPopup;

    public SelfHostedPopupWpfControl()
    {
        Width = 100;
        Height = 32;
        Background = System.Windows.Media.Brushes.Gold;
        _hostPopup = new System.Windows.Controls.Primitives.Popup { Child = this };
    }
}

[System.Windows.TemplateVisualState(GroupName = "ActivationStates", Name = "Active")]
[System.Windows.TemplateVisualState(GroupName = "ActivationStates", Name = "Inactive")]
public sealed class ActiveFirstVisualStateControl : Microsoft.Maui.Controls.View
{
    public bool IsActive { get; set; }
}

public sealed class ThrowingMeasureWpfControl : System.Windows.FrameworkElement
{
    protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize)
        => throw new InvalidOperationException("Simulated mid-Measure layout abort");
}

public sealed class UnmountClosingPopupWpfControl : System.Windows.Controls.Border
{
    private bool _isPopupOpen;
    private bool _useAltPlacement;
    private int _openCount;

    public bool IsPopupOpen
    {
        get => _isPopupOpen;
        set
        {
            if (_isPopupOpen != value)
            {
                _isPopupOpen = value;
                if (value) _openCount++;
                UpdateVisual();
            }
        }
    }

    public bool UseAltPlacement
    {
        get => _useAltPlacement;
        set
        {
            _useAltPlacement = value;
            UpdateVisual();
        }
    }

    public UnmountClosingPopupWpfControl()
    {
        Width = 120;
        Height = 40;
        Background = System.Windows.Media.Brushes.Gray;
        Unloaded += (_, _) => _isPopupOpen = false;
    }

    private void UpdateVisual()
    {
        if (!_isPopupOpen)
        {
            Background = System.Windows.Media.Brushes.Gray;
            return;
        }

        // Fresh instances (_openCount == 1) always paint MediumSeaGreen regardless of setter order.
        // Residual state on a heavily-mutated liveInstance (_openCount > 2) alternates color to force Stage 3 fallback.
        Background = _openCount <= 2
            ? System.Windows.Media.Brushes.MediumSeaGreen
            : (_openCount % 2 == 0 ? System.Windows.Media.Brushes.Coral : System.Windows.Media.Brushes.SteelBlue);
    }
}

public sealed class PostRenderOrderDependentWpfControl : System.Windows.Controls.Border
{
    private bool _flagA;
    private bool _flagB;
    private bool _aSetBeforeB;

    public bool FlagA
    {
        get => _flagA;
        set
        {
            _flagA = value;
            if (!value) _aSetBeforeB = false;
        }
    }

    public bool FlagB
    {
        get => _flagB;
        set
        {
            _flagB = value;
            if (value && _flagA)
            {
                _aSetBeforeB = true;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
                {
                    if (_aSetBeforeB)
                        _flagB = false;
                }));
            }
            else if (!value)
            {
                _aSetBeforeB = false;
            }
        }
    }

    public PostRenderOrderDependentWpfControl()
    {
        Width = 120;
        Height = 40;
        Background = System.Windows.Media.Brushes.SlateBlue;
    }
}

public sealed class LatePlannedTransitionFaultView : Microsoft.Maui.Controls.Button
{
    public bool Alpha { get; set; }
    public bool Beta { get; set; }
    public bool Gamma { get; set; }

    public LatePlannedTransitionFaultView()
    {
        Text = "BudgetTest";
        WidthRequest = 140;
        HeightRequest = 40;
    }
}
