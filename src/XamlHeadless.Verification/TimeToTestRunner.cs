using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Maui.Controls;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;
using XamlHeadless.Wpf;

namespace XamlHeadless.Verification;

/// <summary>
/// Runs reflection-based reverse-engineered state-machine model testing ("Time to Test")
/// across all 9 unmodified open-source WPF and .NET MAUI libraries in Release CI hash mode.
/// </summary>
public static class TimeToTestRunner
{
    public static List<LibraryTimeToTestReport> RunAllLibraries(
        string tempDir,
        int maxStatesPerComponent = 12,
        Action<LibraryTimeToTestReport>? onLibraryCompleted = null)
    {
        var reports = new List<LibraryTimeToTestReport>(9);
        reports.AddRange(RunAllMauiLibraries(tempDir, maxStatesPerComponent, onLibraryCompleted));
        reports.AddRange(RunAllWpfLibraries(tempDir, maxStatesPerComponent, onLibraryCompleted));
        return reports;
    }

    public static List<LibraryTimeToTestReport> RunAllMauiLibraries(
        string tempDir,
        int maxStatesPerComponent = 12,
        Action<LibraryTimeToTestReport>? onLibraryCompleted = null)
    {
        var reports = new List<LibraryTimeToTestReport>(4);
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiAndroid, 360, 180, 1.0, TargetTheme.Light)
            .InCiHashMode() with
            {
                VirtualAnimationFrames = 16
            };
        var modelOptions = CreateModelTestOptions(maxStatesPerComponent);

        var libraries = new (string Name, Assembly Asm, Func<IEnumerable<Microsoft.Maui.Controls.ResourceDictionary>>? Resources)[]
        {
            ("UraniumUI.Material", typeof(UraniumUI.Material.Controls.TextField).Assembly, () => [new UraniumUI.Material.Resources.ColorResource(), new UraniumUI.Material.Resources.StyleResource()]),
            ("AlohaKit", typeof(AlohaKit.Controls.Rating).Assembly, null),
            ("Syncfusion.Maui.Toolkit", typeof(Syncfusion.Maui.Toolkit.Buttons.SfButton).Assembly, null),
            ("CommunityToolkit.Maui", typeof(CommunityToolkit.Maui.Views.AvatarView).Assembly, null),
        };

        using var engine = new HeadlessMauiEngine();
        // Warm up JIT and font cache once before measuring libraries
        engine.ConfigureEnvironment(options);
        _ = engine.RenderView("Warmup", "Warmup", new Microsoft.Maui.Controls.Button { Text = "Warmup" }, options, tempDir);

        foreach (var (name, asm, resFactory) in libraries)
        {
            engine.ConfigureEnvironment(options, resFactory?.Invoke());

            var report = LibraryModelTestRunner.RunForAssembly(
                libraryName: name,
                assembly: asm,
                framework: ".NET MAUI",
                baseControlType: typeof(Microsoft.Maui.Controls.View),
                renderState: (instance, state, sceneId) =>
                {
                    var view = (Microsoft.Maui.Controls.View)instance;
                    return engine.RenderView(name, sceneId, view, options, tempDir);
                },
                maxStatesPerComponent: maxStatesPerComponent,
                applyVisualState: (instance, stateName) =>
                {
                    if (instance is VisualElement ve)
                        HeadlessMauiEngine.GoToVisualState(ve, stateName);
                },
                prepareInstance: instance =>
                {
                    if (instance is VisualElement ve)
                    {
                        if (double.IsNaN(ve.WidthRequest) || ve.WidthRequest <= 0)
                            ve.WidthRequest = 240;
                        if (double.IsNaN(ve.HeightRequest) || ve.HeightRequest <= 0)
                            ve.HeightRequest = 48;
                    }
                    TrySetStringProp(instance, "Text", "Sample");
                    TrySetStringProp(instance, "Title", "Title");
                    TrySetStringProp(instance, "Placeholder", "Input");
                },
                testOptions: modelOptions);

            reports.Add(report);
            onLibraryCompleted?.Invoke(report);
        }

        return reports;
    }

    public static List<LibraryTimeToTestReport> RunAllWpfLibraries(
        string tempDir,
        int maxStatesPerComponent = 12,
        Action<LibraryTimeToTestReport>? onLibraryCompleted = null)
    {
        var reports = new List<LibraryTimeToTestReport>(5);
        var options = HeadlessRenderOptions.ForWpf(360, 180, 1.0, TargetTheme.Light).InCiHashMode();
        var modelOptions = CreateModelTestOptions(maxStatesPerComponent);

        var libraries = new (string Name, Assembly Asm, Action<HeadlessWpfEngine> LoadResources)[]
        {
            ("WPF-UI", typeof(global::Wpf.Ui.Controls.Button).Assembly, LoadWpfUiLight),
            ("MaterialDesignInXAML", typeof(MaterialDesignThemes.Wpf.Card).Assembly, LoadMaterialLight),
            ("MahApps.Metro", typeof(MahApps.Metro.Controls.ToggleSwitch).Assembly, LoadMahAppsLight),
            ("HandyControl", typeof(HandyControl.Controls.Tag).Assembly, LoadHandyLight),
            ("ModernWpfUI", typeof(ModernWpf.Controls.ToggleSwitch).Assembly, LoadModernWpfLight),
        };

        using var engine = new HeadlessWpfEngine();
        // Warm up JIT and warm Window once before measuring libraries
        _ = engine.RenderElement("Warmup", "Warmup", new System.Windows.Controls.Button { Content = "Warmup" }, options, tempDir);

        foreach (var (name, asm, loadResources) in libraries)
        {
            loadResources(engine);

            var report = LibraryModelTestRunner.RunForAssembly(
                libraryName: name,
                assembly: asm,
                framework: "WPF",
                baseControlType: typeof(FrameworkElement),
                excludePredicate: t => typeof(System.Windows.Window).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.Page).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.Primitives.Popup).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.ToolTip).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.ContextMenu).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.VirtualizingPanel).IsAssignableFrom(t),
                renderState: (instance, state, sceneId) =>
                {
                    var fe = (FrameworkElement)instance;
                    return engine.RenderElement(name, sceneId, fe, options, tempDir);
                },
                maxStatesPerComponent: maxStatesPerComponent,
                applyVisualState: (instance, stateName) =>
                {
                    if (instance is FrameworkElement fe)
                        System.Windows.VisualStateManager.GoToState(fe, stateName, useTransitions: false);
                },
                prepareInstance: instance =>
                {
                    if (instance is FrameworkElement fe)
                    {
                        fe.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                        fe.VerticalAlignment = System.Windows.VerticalAlignment.Center;
                    }
                    if (instance is ContentControl cc && cc.Content is null)
                        cc.Content = instance.GetType().Name;
                    TrySetStringProp(instance, "Text", "Sample");
                    TrySetStringProp(instance, "Header", "Header");
                },
                testOptions: modelOptions);

            reports.Add(report);
            onLibraryCompleted?.Invoke(report);
        }

        return reports;
    }

    private static ModelTestOptions CreateModelTestOptions(int maxStatesPerComponent) => new(
        MaxStatesPerComponent: maxStatesPerComponent,
        TryEveryInputInEveryState: true,
        CheckPropertyConformance: true,
        CheckRoundTripVisualInvariance: true,
        MaxRoundTripChecksPerComponent: 3,
        CheckCommutativity: true,
        MaxCommutativityPairsPerComponent: 2,
        MaxTransitionsPerComponent: maxStatesPerComponent == int.MaxValue ? int.MaxValue : 24);

    private static void TrySetStringProp(object target, string propName, string value)
    {
        var p = target.GetType().GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
        if (p is { CanRead: true, CanWrite: true } && p.PropertyType == typeof(string) && p.GetIndexParameters().Length == 0)
        {
            try
            {
                if (string.IsNullOrEmpty(p.GetValue(target) as string))
                    p.SetValue(target, value);
            }
            catch { }
        }
    }

    private static void LoadWpfUiLight(HeadlessWpfEngine engine)
    {
        var theme = new global::Wpf.Ui.Markup.ThemesDictionary { Theme = global::Wpf.Ui.Appearance.ApplicationTheme.Light };
        var controls = new global::Wpf.Ui.Markup.ControlsDictionary();
        engine.LoadResourceDictionaries([theme, controls]);
    }

    private static void LoadMaterialLight(HeadlessWpfEngine engine)
    {
        var baseTheme = new MaterialDesignThemes.Wpf.BundledTheme
        {
            BaseTheme = MaterialDesignThemes.Wpf.BaseTheme.Light,
            PrimaryColor = MaterialDesignColors.PrimaryColor.DeepPurple,
            SecondaryColor = MaterialDesignColors.SecondaryColor.Lime
        };
        var defaults = new System.Windows.ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign2.Defaults.xaml")
        };
        engine.LoadResourceDictionaries([baseTheme, defaults]);
    }

    private static void LoadMahAppsLight(HeadlessWpfEngine engine)
    {
        engine.LoadResourceDictionaries([
            new System.Windows.ResourceDictionary { Source = new Uri("pack://application:,,,/MahApps.Metro;component/Styles/Controls.xaml") },
            new System.Windows.ResourceDictionary { Source = new Uri("pack://application:,,,/MahApps.Metro;component/Styles/Fonts.xaml") },
            new System.Windows.ResourceDictionary { Source = new Uri("pack://application:,,,/MahApps.Metro;component/Styles/Themes/Light.Blue.xaml") }
        ]);
    }

    private static void LoadHandyLight(HeadlessWpfEngine engine)
    {
        engine.LoadResourceDictionaries([
            new System.Windows.ResourceDictionary { Source = new Uri("pack://application:,,,/HandyControl;component/Themes/SkinDefault.xaml") },
            new System.Windows.ResourceDictionary { Source = new Uri("pack://application:,,,/HandyControl;component/Themes/Theme.xaml") }
        ]);
    }

    private static void LoadModernWpfLight(HeadlessWpfEngine engine)
    {
        engine.LoadResourceDictionaries([
            new ModernWpf.ThemeResources { RequestedTheme = ModernWpf.ApplicationTheme.Light },
            new ModernWpf.Controls.XamlControlsResources()
        ]);
    }
}
