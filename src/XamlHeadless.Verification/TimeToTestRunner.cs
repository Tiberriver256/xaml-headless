using System.IO;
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
        Action<LibraryTimeToTestReport>? onLibraryCompleted = null,
        bool parallelWpf = false,
        int maxWpfWorkers = 0)
    {
        var reports = new List<LibraryTimeToTestReport>(9);
        if (!parallelWpf)
        {
            reports.AddRange(RunAllMauiLibraries(tempDir, maxStatesPerComponent, onLibraryCompleted));
            reports.AddRange(RunAllWpfLibraries(tempDir, maxStatesPerComponent, onLibraryCompleted));
            return reports;
        }

        // Reserve one core for in-process MAUI so total active workers stay within vCPU count
        int effectiveWpfDop = maxWpfWorkers > 0
            ? maxWpfWorkers
            : Math.Max(1, Math.Min(Math.Max(2, Environment.ProcessorCount - 1), WpfLibraries.Length));

        // Run MAUI in-process concurrently while isolated WPF worker processes run across CPU cores
        var mauiTask = Task.Run(() => RunAllMauiLibraries(tempDir, maxStatesPerComponent, onLibraryCompleted));
        var wpfReports = RunAllWpfLibrariesParallel(tempDir, maxStatesPerComponent, maxDegreeOfParallelism: effectiveWpfDop, onLibraryCompleted: onLibraryCompleted);
        var mauiReports = mauiTask.GetAwaiter().GetResult();

        reports.AddRange(mauiReports);
        reports.AddRange(wpfReports);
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
                testOptions: modelOptions,
                applyInteraction: (instance, kind) =>
                {
                    if (instance is VisualElement ve)
                        MauiSyntheticInput.Apply(ve, kind);
                });

            reports.Add(report);
            onLibraryCompleted?.Invoke(report);
        }

        return reports;
    }

    // Ordered largest-first (Longest Processing Time) to minimize parallel makespan
    private static readonly (string Name, Assembly Asm, Action<HeadlessWpfEngine> LoadResources)[] WpfLibraries =
    [
        ("HandyControl", typeof(HandyControl.Controls.Tag).Assembly, LoadHandyLight),
        ("MahApps.Metro", typeof(MahApps.Metro.Controls.ToggleSwitch).Assembly, LoadMahAppsLight),
        ("MaterialDesignInXAML", typeof(MaterialDesignThemes.Wpf.Card).Assembly, LoadMaterialLight),
        ("WPF-UI", typeof(global::Wpf.Ui.Controls.Button).Assembly, LoadWpfUiLight),
        ("ModernWpfUI", typeof(ModernWpf.Controls.ToggleSwitch).Assembly, LoadModernWpfLight),
    ];

    public static LibraryTimeToTestReport RunSingleWpfLibrary(
        string libraryName,
        string tempDir,
        int maxStatesPerComponent = 12)
        => RunWpfLibraryBatch([libraryName], tempDir, maxStatesPerComponent)[0];

    public static List<LibraryTimeToTestReport> RunWpfLibraryBatch(
        IReadOnlyList<string> libraryNames,
        string tempDir,
        int maxStatesPerComponent = 12)
    {
        Directory.CreateDirectory(tempDir);
        var options = HeadlessRenderOptions.ForWpf(360, 180, 1.0, TargetTheme.Light).InCiHashMode();
        var modelOptions = CreateModelTestOptions(maxStatesPerComponent);
        var results = new List<LibraryTimeToTestReport>(libraryNames.Count);

        using var engine = new HeadlessWpfEngine();
        _ = engine.RenderElement("Warmup", "Warmup", new System.Windows.Controls.Button { Content = "Warmup" }, options, tempDir);

        foreach (var libraryName in libraryNames)
        {
            var entry = WpfLibraries.FirstOrDefault(l => string.Equals(l.Name, libraryName, StringComparison.OrdinalIgnoreCase));
            if (entry.Asm is null)
                throw new ArgumentException($"Unknown WPF library '{libraryName}'.", nameof(libraryNames));

            results.Add(RunWpfLibraryCore(engine, entry.Name, entry.Asm, entry.LoadResources, options, modelOptions, maxStatesPerComponent, tempDir));
        }

        return results;
    }

    public static List<LibraryTimeToTestReport> RunAllWpfLibrariesParallel(
        string tempDir,
        int maxStatesPerComponent = 12,
        int maxDegreeOfParallelism = 0,
        Action<LibraryTimeToTestReport>? onLibraryCompleted = null)
    {
        string? entryDll = Assembly.GetEntryAssembly()?.Location;
        if (entryDll is not { Length: > 0 } validEntryDll || !File.Exists(validEntryDll) || !validEntryDll.EndsWith("XamlHeadless.Verification.dll", StringComparison.OrdinalIgnoreCase))
            return RunAllWpfLibraries(tempDir, maxStatesPerComponent, onLibraryCompleted);

        int workerCount = maxDegreeOfParallelism > 0
            ? Math.Min(maxDegreeOfParallelism, WpfLibraries.Length)
            : Math.Max(1, Math.Min(Environment.ProcessorCount, WpfLibraries.Length));

        // Snake-draft LPT-ordered libraries across workerCount persistent worker processes
        // so each worker pays .NET JIT + WPF warm-host startup only once.
        var buckets = new List<int>[workerCount];
        for (int b = 0; b < workerCount; b++)
            buckets[b] = [];
        for (int i = 0; i < WpfLibraries.Length; i++)
        {
            int round = i / workerCount;
            int slot = (round % 2 == 0) ? (i % workerCount) : (workerCount - 1 - (i % workerCount));
            buckets[slot].Add(i);
        }

        var ordered = new LibraryTimeToTestReport?[WpfLibraries.Length];
        string workerRoot = Path.Combine(tempDir, "wpf_workers_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workerRoot);

        try
        {
            Parallel.For(0, workerCount, new ParallelOptions { MaxDegreeOfParallelism = workerCount }, bucketIdx =>
            {
                var indices = buckets[bucketIdx];
                if (indices.Count == 0)
                    return;

                string csvLibs = string.Join(",", indices.Select(i => WpfLibraries[i].Name));
                string outJson = Path.Combine(workerRoot, $"worker_{bucketIdx}.json");
                string workerTmp = Path.Combine(workerRoot, $"tmp_{bucketIdx}");
                Directory.CreateDirectory(workerTmp);

                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "dotnet",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add(validEntryDll);
                psi.ArgumentList.Add("--wpf-worker");
                psi.ArgumentList.Add(csvLibs);
                psi.ArgumentList.Add(maxStatesPerComponent.ToString());
                psi.ArgumentList.Add(outJson);
                psi.ArgumentList.Add(workerTmp);

                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc is not null)
                {
                    _ = proc.StandardOutput.ReadToEndAsync();
                    _ = proc.StandardError.ReadToEndAsync();
                    proc.WaitForExit(180_000);
                    if (proc.ExitCode == 0 && File.Exists(outJson))
                    {
                        var deserialized = System.Text.Json.JsonSerializer.Deserialize<List<LibraryTimeToTestReport>>(File.ReadAllText(outJson));
                        if (deserialized is not null)
                        {
                            for (int j = 0; j < Math.Min(indices.Count, deserialized.Count); j++)
                            {
                                ordered[indices[j]] = deserialized[j];
                                onLibraryCompleted?.Invoke(deserialized[j]);
                            }
                        }
                    }
                }
            });
        }
        finally
        {
            try { Directory.Delete(workerRoot, recursive: true); } catch { }
        }

        // Fall back in-process for any worker that did not produce output
        var results = new List<LibraryTimeToTestReport>(WpfLibraries.Length);
        for (int i = 0; i < WpfLibraries.Length; i++)
        {
            if (ordered[i] is { } rep)
            {
                results.Add(rep);
            }
            else
            {
                var fallback = RunSingleWpfLibrary(WpfLibraries[i].Name, tempDir, maxStatesPerComponent);
                results.Add(fallback);
                onLibraryCompleted?.Invoke(fallback);
            }
        }
        return results;
    }

    public static List<LibraryTimeToTestReport> RunAllWpfLibraries(
        string tempDir,
        int maxStatesPerComponent = 12,
        Action<LibraryTimeToTestReport>? onLibraryCompleted = null)
    {
        var reports = new List<LibraryTimeToTestReport>(WpfLibraries.Length);
        var options = HeadlessRenderOptions.ForWpf(360, 180, 1.0, TargetTheme.Light).InCiHashMode();
        var modelOptions = CreateModelTestOptions(maxStatesPerComponent);

        using var engine = new HeadlessWpfEngine();
        // Warm up JIT and warm Window once before measuring libraries
        _ = engine.RenderElement("Warmup", "Warmup", new System.Windows.Controls.Button { Content = "Warmup" }, options, tempDir);

        foreach (var (name, asm, loadResources) in WpfLibraries)
        {
            var report = RunWpfLibraryCore(engine, name, asm, loadResources, options, modelOptions, maxStatesPerComponent, tempDir);
            reports.Add(report);
            onLibraryCompleted?.Invoke(report);
        }

        return reports;
    }

    private static LibraryTimeToTestReport RunWpfLibraryCore(
        HeadlessWpfEngine engine,
        string name,
        Assembly asm,
        Action<HeadlessWpfEngine> loadResources,
        HeadlessRenderOptions options,
        ModelTestOptions modelOptions,
        int maxStatesPerComponent,
        string tempDir)
    {
        loadResources(engine);

        return LibraryModelTestRunner.RunForAssembly(
            libraryName: name,
            assembly: asm,
            framework: "WPF",
            baseControlType: typeof(FrameworkElement),
            excludePredicate: t => typeof(System.Windows.Window).IsAssignableFrom(t)
                                   || typeof(System.Windows.Controls.Page).IsAssignableFrom(t)
                                   || typeof(System.Windows.Controls.Primitives.Popup).IsAssignableFrom(t)
                                   || typeof(System.Windows.Controls.ToolTip).IsAssignableFrom(t)
                                   || typeof(System.Windows.Controls.ContextMenu).IsAssignableFrom(t)
                                   || typeof(System.Windows.Controls.VirtualizingPanel).IsAssignableFrom(t)
                                   || typeof(System.Windows.Documents.Adorner).IsAssignableFrom(t),
            renderState: (instance, state, sceneId) =>
            {
                var fe = (FrameworkElement)instance;
                if (WpfContainerHostHelper.TryGetCachedHost(fe, out var cachedHost) && cachedHost is not null)
                    return engine.RenderElement(name, sceneId, cachedHost, options, tempDir);
                try
                {
                    return engine.RenderElement(name, sceneId, fe, options, tempDir);
                }
                catch
                {
                    var wrapped = WpfContainerHostHelper.GetOrWrapHost(fe);
                    if (!ReferenceEquals(wrapped, fe))
                        return engine.RenderElement(name, sceneId, wrapped, options, tempDir);
                    throw;
                }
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
            testOptions: modelOptions,
            applyInteraction: (instance, kind) =>
            {
                if (instance is FrameworkElement fe)
                    WpfSyntheticInput.Apply(fe, kind);
            });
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
