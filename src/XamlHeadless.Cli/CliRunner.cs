using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Xaml;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;
using XamlHeadless.Wpf;

namespace XamlHeadless.Cli;

/// <summary>
/// Command-line runner for the xaml-headless dotnet tool:
/// render, diff, test (model-based testing + lockfiles + token oracles + HTML triage), and calibrate.
/// </summary>
public static class CliRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static int Run(string[] args, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;

        if (args.Length == 0 || IsHelpFlag(args[0]))
        {
            PrintHelp(stdout);
            return 0;
        }

        if (string.Equals(args[0], "--version", StringComparison.OrdinalIgnoreCase)
            || string.Equals(args[0], "-v", StringComparison.OrdinalIgnoreCase))
        {
            var version = typeof(CliRunner).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            stdout.WriteLine($"xaml-headless {version}");
            return 0;
        }

        string command = args[0].ToLowerInvariant();
        string[] subArgs = args[1..];

        try
        {
            return command switch
            {
                "help" => PrintHelpAndReturn(stdout, 0),
                "render" => RunRender(subArgs, stdout, stderr),
                "diff" => RunDiff(subArgs, stdout, stderr),
                "test" => RunTest(subArgs, stdout, stderr),
                "calibrate" => RunCalibrate(subArgs, stdout, stderr),
                _ => PrintUnknownCommand(command, stderr)
            };
        }
        catch (Exception ex)
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static int RunRender(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length == 0 || IsHelpFlag(args[0]))
        {
            stdout.WriteLine("Usage: xaml-headless render <file.xaml> --framework <wpf|maui> [options]");
            stdout.WriteLine("  --framework, -f   wpf or maui (required)");
            stdout.WriteLine("  --profile         windows | android | ios (MAUI only, default: windows)");
            stdout.WriteLine("  --theme           light | dark (default: light)");
            stdout.WriteLine("  --width           Viewport width in DIPs (default: 800)");
            stdout.WriteLine("  --height          Viewport height in DIPs (default: 480)");
            stdout.WriteLine("  --dpi             DPI scale factor (default: 1.0)");
            stdout.WriteLine("  --scene           Scene name override (default: file name)");
            stdout.WriteLine("  --out, -o         Output directory (default: ./xaml-headless-out)");
            return 0;
        }

        string xamlPath = Path.GetFullPath(args[0]);
        if (!File.Exists(xamlPath))
        {
            stderr.WriteLine($"XAML file not found: {xamlPath}");
            return 1;
        }

        var opts = ParseOptions(args[1..]);
        string framework = GetOption(opts, "framework", "f") ?? InferFrameworkFromXaml(File.ReadAllText(xamlPath));
        string themeStr = GetOption(opts, "theme") ?? "light";
        string profileStr = GetOption(opts, "profile") ?? "windows";
        int width = ParseInt(GetOption(opts, "width"), 800);
        int height = ParseInt(GetOption(opts, "height"), 480);
        double dpi = ParseDouble(GetOption(opts, "dpi"), 1.0);
        string sceneName = GetOption(opts, "scene") ?? Path.GetFileNameWithoutExtension(xamlPath);
        string outDir = Path.GetFullPath(GetOption(opts, "out", "o") ?? "xaml-headless-out");
        TargetTheme theme = ParseTheme(themeStr);

        Directory.CreateDirectory(outDir);
        string xamlText = File.ReadAllText(xamlPath);

        RenderArtifact artifact;
        LayoutNode layoutTree;

        if (string.Equals(framework, "wpf", StringComparison.OrdinalIgnoreCase))
        {
            var renderOpts = HeadlessRenderOptions.ForWpf(width, height, dpi, theme);
            using var engine = new HeadlessWpfEngine();
            var parsed = XamlReader.Parse(xamlText);
            if (parsed is System.Windows.Window win)
                (artifact, layoutTree) = engine.RenderWindowWithTree("Cli", sceneName, win, renderOpts, outDir);
            else if (parsed is FrameworkElement fe)
                (artifact, layoutTree) = engine.RenderElementWithTree("Cli", sceneName, fe, renderOpts, outDir);
            else
                throw new InvalidOperationException($"Root XAML element '{parsed?.GetType().Name}' is not a WPF FrameworkElement or Window.");
        }
        else if (string.Equals(framework, "maui", StringComparison.OrdinalIgnoreCase))
        {
            var profile = ParseMauiProfile(profileStr);
            var renderOpts = HeadlessRenderOptions.ForMaui(profile, width, height, dpi, theme);
            using var engine = new HeadlessMauiEngine();
            engine.ConfigureEnvironment(renderOpts);

            var host = new ContentView();
            string wrapped = $"<ContentView xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\">{xamlText}</ContentView>";
            host.LoadFromXaml(wrapped);
            var rootView = host.Content ?? host;
            (artifact, layoutTree) = engine.RenderViewWithTree("Cli", sceneName, rootView, renderOpts, outDir);
        }
        else
        {
            stderr.WriteLine($"Unsupported framework '{framework}'. Use 'wpf' or 'maui'.");
            return 1;
        }

        var diag = XamlHeadless.Verification.VisualDiagnosticsAnalyzer.Analyze(
            artifact.SceneName, artifact.Framework, artifact.Profile, layoutTree, artifact.PngPath, artifact.DpiScale);
        stdout.WriteLine($"Rendered {artifact.SceneName} ({artifact.Framework}, {artifact.Profile}, {artifact.Theme})");
        stdout.WriteLine($"  PNG:      {artifact.PngPath}");
        stdout.WriteLine($"  Layout:   {artifact.LayoutJsonPath}");
        stdout.WriteLine($"  SHA-256:  {artifact.PixelSha256}");
        stdout.WriteLine($"  Nodes:    {artifact.NodeCount} (Coverage {diag.EngineCoveragePercent:F1}%, Errors={diag.ErrorCount}, Warnings={diag.WarningCount})");
        foreach (var f in diag.Findings)
            stdout.WriteLine($"  [{f.Severity}] {f.Code} ({f.Attribution}) {f.NodePath}: {f.Message}");

        return diag.Passed ? 0 : 1;
    }

    private static int RunDiff(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length < 2 || IsHelpFlag(args[0]))
        {
            stdout.WriteLine("Usage: xaml-headless diff <expected.png> <actual.png> [options]");
            stdout.WriteLine("  --out, -o             Write 3-panel Expected | Actual | Heatmap PNG");
            stdout.WriteLine("  --report              Write self-contained HTML triage report");
            stdout.WriteLine("  --tolerance           Per-channel tolerance 0..255 (default: 0)");
            stdout.WriteLine("  --min-ssim            Minimum color-aware SSIM threshold 0..1 (default: 1.0)");
            stdout.WriteLine("  --max-diff-ratio      Max allowed changed pixel ratio 0..1 (default: 0.0)");
            stdout.WriteLine("  --max-mean-delta-e    Optional max mean CIEDE2000 ΔE00");
            stdout.WriteLine("  --max-chroma-delta-e  Optional max 8x8 block chromaticity ΔE00");
            return args.Length == 0 || IsHelpFlag(args[0]) ? 0 : 1;
        }

        string expectedPng = Path.GetFullPath(args[0]);
        string actualPng = Path.GetFullPath(args[1]);
        if (!File.Exists(expectedPng))
        {
            stderr.WriteLine($"Expected PNG not found: {expectedPng}");
            return 1;
        }
        if (!File.Exists(actualPng))
        {
            stderr.WriteLine($"Actual PNG not found: {actualPng}");
            return 1;
        }

        var opts = ParseOptions(args[2..]);
        int tolerance = ParseInt(GetOption(opts, "tolerance"), 0);
        double minSsim = ParseDouble(GetOption(opts, "min-ssim"), 1.0);
        double maxDiffRatio = ParseDouble(GetOption(opts, "max-diff-ratio"), 0.0);
        double? maxMeanDe = GetOption(opts, "max-mean-delta-e") is { } mdeStr && double.TryParse(mdeStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double mde) ? mde : null;
        double? maxChromaDe = GetOption(opts, "max-chroma-delta-e") is { } cdeStr && double.TryParse(cdeStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double cde) ? cde : null;
        string? diffPngOut = GetOption(opts, "out", "o");
        string? reportHtml = GetOption(opts, "report");

        var diffOpts = new VisualDiffOptions(tolerance, maxDiffRatio, minSsim, maxMeanDe, maxChromaDe);
        var result = VisualDiffEngine.Compare(expectedPng, actualPng, diffOpts, diffPngOut);

        stdout.WriteLine($"Visual Diff: {(result.Passed ? "PASS" : "FAIL")}");
        stdout.WriteLine($"  Dimensions:   {result.Width}x{result.Height} (match={result.DimensionsMatch})");
        stdout.WriteLine($"  ColorSSIM:    {result.Ssim:F6} (min {minSsim:F4}) | LumSSIM: {result.LuminanceSsim:F6}");
        stdout.WriteLine($"  CIEDE2000:    Mean={result.MeanDeltaE:F2} | MaxBlock={result.MaxBlockDeltaE:F2} | MaxBlockChroma={result.MaxBlockChromaDeltaE:F2}");
        stdout.WriteLine($"  DiffPixels:   {result.DiffPixels}/{result.TotalPixels} ({result.DiffPixelRatio * 100.0:F3}%, max {maxDiffRatio * 100.0:F3}%)");
        stdout.WriteLine($"  MaxDelta:     {result.MaxChannelDelta} (MAE={result.MeanAbsoluteError:F4})");
        if (result.ChangedBounds is { } b)
            stdout.WriteLine($"  ChangedBox:  ({b.MinX},{b.MinY})..({b.MaxX},{b.MaxY}) [{b.Width}x{b.Height}]");
        if (!string.IsNullOrEmpty(result.SideBySidePngPath))
            stdout.WriteLine($"  HeatmapPNG:  {result.SideBySidePngPath}");

        if (!string.IsNullOrWhiteSpace(reportHtml))
        {
            string fullReport = Path.GetFullPath(reportHtml);
            var entry = new TriageReportEntry(
                Key: $"{Path.GetFileName(expectedPng)} vs {Path.GetFileName(actualPng)}",
                Framework: "VisualDiff",
                Status: result.Passed ? "Passed" : "Changed",
                ExpectedSha: "png",
                ActualSha: "png",
                ExpectedPngPath: expectedPng,
                ActualPngPath: actualPng,
                Diff: result);
            VisualTriageReportGenerator.WriteHtmlReport(fullReport, "xaml-headless Visual Diff Report", [entry]);
            stdout.WriteLine($"  HTMLReport:  {fullReport}");
        }

        return result.Passed ? 0 : 1;
    }

    private static int RunTest(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length == 0 || IsHelpFlag(args[0]))
        {
            stdout.WriteLine("Usage: xaml-headless test <assembly.dll> --framework <wpf|maui> [options]");
            stdout.WriteLine("  --framework, -f      wpf or maui (required)");
            stdout.WriteLine("  --profile            windows | android | ios (MAUI only, default: android)");
            stdout.WriteLine("  --theme              light | dark (default: light)");
            stdout.WriteLine("  --width              Viewport width (default: 360)");
            stdout.WriteLine("  --height             Viewport height (default: 180)");
            stdout.WriteLine("  --max-states         Max states per component (default: 12)");
            stdout.WriteLine("  --exhaustive         Remove state and transition caps");
            stdout.WriteLine("  --interactions       Run synthetic PointerOver/Pressed/Focused/KeyActivate inputs");
            stdout.WriteLine("  --tokens             W3C/Figma design-tokens JSON contract file");
            stdout.WriteLine("  --lockfile           SHA-256 snapshot lockfile JSON path");
            stdout.WriteLine("  --update-lockfile    Write/update the lockfile with current render hashes");
            stdout.WriteLine("  --report             Write self-contained HTML triage report");
            stdout.WriteLine("  --json               Write LibraryTimeToTestReport JSON");
            stdout.WriteLine("  --out, -o            Working/artifact directory (default: ./xaml-headless-out)");
            stdout.WriteLine("  --fail-on-violations Return exit code 1 if any MBT oracle violation occurs");
            return 0;
        }

        string assemblyPath = Path.GetFullPath(args[0]);
        if (!File.Exists(assemblyPath))
        {
            stderr.WriteLine($"Assembly not found: {assemblyPath}");
            return 1;
        }

        var opts = ParseOptions(args[1..]);
        string? framework = GetOption(opts, "framework", "f");
        if (string.IsNullOrWhiteSpace(framework))
        {
            stderr.WriteLine("Missing required --framework <wpf|maui> option.");
            return 1;
        }

        bool exhaustive = HasFlag(opts, "exhaustive");
        int maxStates = exhaustive ? int.MaxValue : ParseInt(GetOption(opts, "max-states"), 12);
        bool interactions = HasFlag(opts, "interactions");
        bool updateLockfile = HasFlag(opts, "update-lockfile");
        bool failOnViolations = HasFlag(opts, "fail-on-violations");
        int width = ParseInt(GetOption(opts, "width"), 360);
        int height = ParseInt(GetOption(opts, "height"), 180);
        TargetTheme theme = ParseTheme(GetOption(opts, "theme") ?? "light");
        string profileStr = GetOption(opts, "profile") ?? "android";
        string? tokensPath = GetOption(opts, "tokens");
        string? lockfilePath = GetOption(opts, "lockfile");
        string? reportHtml = GetOption(opts, "report");
        string? reportJson = GetOption(opts, "json");
        string outDir = Path.GetFullPath(GetOption(opts, "out", "o") ?? "xaml-headless-out");
        Directory.CreateDirectory(outDir);

        Func<object, ComponentState, RenderArtifact, IReadOnlyList<string>>? specOracle = null;
        bool writeArtifacts = !string.IsNullOrWhiteSpace(tokensPath) || !string.IsNullOrWhiteSpace(reportHtml);
        if (!string.IsNullOrWhiteSpace(tokensPath))
        {
            var contract = DesignTokenContract.Load(Path.GetFullPath(tokensPath));
            specOracle = DesignTokenSpecOracle.CreateMbtSpecOracle(contract);
        }

        var assembly = LoadTargetAssembly(assemblyPath);
        string libName = assembly.GetName().Name ?? Path.GetFileNameWithoutExtension(assemblyPath);

        var modelOpts = new ModelTestOptions(
            MaxStatesPerComponent: maxStates,
            TryEveryInputInEveryState: true,
            CheckPropertyConformance: true,
            CheckRoundTripVisualInvariance: true,
            MaxRoundTripChecksPerComponent: exhaustive ? int.MaxValue : 3,
            CheckCommutativity: true,
            MaxCommutativityPairsPerComponent: exhaustive ? int.MaxValue : 2,
            SpecOracle: specOracle,
            MaxTransitionsPerComponent: exhaustive ? int.MaxValue : 24,
            IncludeSyntheticInteractions: interactions);

        var renderedArtifacts = new Dictionary<string, RenderArtifact>(StringComparer.Ordinal);
        LibraryTimeToTestReport report;

        if (string.Equals(framework, "wpf", StringComparison.OrdinalIgnoreCase))
        {
            var renderOpts = HeadlessRenderOptions.ForWpf(width, height, 1.0, theme);
            if (!writeArtifacts)
                renderOpts = renderOpts.InCiHashMode();

            using var engine = new HeadlessWpfEngine();
            report = LibraryModelTestRunner.RunForAssembly(
                libraryName: libName,
                assembly: assembly,
                framework: "WPF",
                baseControlType: typeof(FrameworkElement),
                excludePredicate: t => typeof(System.Windows.Window).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.Page).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.Primitives.Popup).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.ToolTip).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.ContextMenu).IsAssignableFrom(t)
                                       || typeof(System.Windows.Controls.VirtualizingPanel).IsAssignableFrom(t)
                                       || typeof(System.Windows.Documents.Adorner).IsAssignableFrom(t),
                renderState: (instance, _, sceneId) =>
                {
                    var fe = (FrameworkElement)instance;
                    RenderArtifact art;
                    if (WpfContainerHostHelper.TryGetCachedHost(fe, out var cachedHost) && cachedHost is not null)
                    {
                        art = engine.RenderElement(libName, sceneId, cachedHost, renderOpts, outDir);
                    }
                    else
                    {
                        try
                        {
                            art = engine.RenderElement(libName, sceneId, fe, renderOpts, outDir);
                        }
                        catch
                        {
                            var wrapped = WpfContainerHostHelper.GetOrWrapHost(fe);
                            if (!ReferenceEquals(wrapped, fe))
                                art = engine.RenderElement(libName, sceneId, wrapped, renderOpts, outDir);
                            else
                                throw;
                        }
                    }
                    renderedArtifacts[SnapshotLockfile.KeyFor(art)] = art;
                    return art;
                },
                maxStatesPerComponent: maxStates,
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
                },
                testOptions: modelOpts,
                applyInteraction: (instance, kind) =>
                {
                    if (instance is FrameworkElement fe)
                        WpfSyntheticInput.Apply(fe, kind);
                });
        }
        else if (string.Equals(framework, "maui", StringComparison.OrdinalIgnoreCase))
        {
            var profile = ParseMauiProfile(profileStr);
            var renderOpts = HeadlessRenderOptions.ForMaui(profile, width, height, 1.0, theme) with
            {
                VirtualAnimationFrames = 16
            };
            if (!writeArtifacts)
                renderOpts = renderOpts.InCiHashMode();

            using var engine = new HeadlessMauiEngine();
            engine.ConfigureEnvironment(renderOpts);

            report = LibraryModelTestRunner.RunForAssembly(
                libraryName: libName,
                assembly: assembly,
                framework: ".NET MAUI",
                baseControlType: typeof(Microsoft.Maui.Controls.View),
                renderState: (instance, _, sceneId) =>
                {
                    var art = engine.RenderView(libName, sceneId, (Microsoft.Maui.Controls.View)instance, renderOpts, outDir);
                    renderedArtifacts[SnapshotLockfile.KeyFor(art)] = art;
                    return art;
                },
                maxStatesPerComponent: maxStates,
                applyVisualState: (instance, stateName) =>
                {
                    if (instance is VisualElement ve)
                        HeadlessMauiEngine.GoToVisualState(ve, stateName);
                },
                prepareInstance: instance =>
                {
                    if (instance is VisualElement ve)
                    {
                        if (double.IsNaN(ve.WidthRequest) || ve.WidthRequest <= 0) ve.WidthRequest = 240;
                        if (double.IsNaN(ve.HeightRequest) || ve.HeightRequest <= 0) ve.HeightRequest = 48;
                    }
                },
                testOptions: modelOpts,
                applyInteraction: (instance, kind) =>
                {
                    if (instance is VisualElement ve)
                        MauiSyntheticInput.Apply(ve, kind);
                });
        }
        else
        {
            stderr.WriteLine($"Unsupported framework '{framework}'. Use 'wpf' or 'maui'.");
            return 1;
        }

        stdout.WriteLine($"Model-Based Testing: {report.LibraryName} ({report.Framework})");
        stdout.WriteLine($"  Components:  {report.RenderedComponents}/{report.DiscoveredComponents} rendered ({report.ExhaustiveComponents} exhaustive, {report.BoundedComponents} bounded)");
        stdout.WriteLine($"  States:      {report.TotalStatesRendered} states, {report.LiveInstanceTransitions} live transitions");
        stdout.WriteLine($"  Oracles:     {report.OracleChecksPassed}/{report.OracleChecksTotal} passed ({report.OracleViolationCount} violations)");
        stdout.WriteLine($"  Time:        {report.TotalElapsedMs / 1000.0:F2}s");

        bool lockfilePassed = true;
        var triageEntries = new List<TriageReportEntry>();

        if (!string.IsNullOrWhiteSpace(lockfilePath))
        {
            string fullLock = Path.GetFullPath(lockfilePath);
            if (updateLockfile)
            {
                var updated = new SnapshotLockfile();
                updated.RecordAll(renderedArtifacts.Values);
                updated.Save(fullLock);
                stdout.WriteLine($"  Lockfile:    Updated {updated.Entries.Count} entries at {fullLock}");
                foreach (var art in renderedArtifacts.Values)
                {
                    triageEntries.Add(new TriageReportEntry(
                        Key: SnapshotLockfile.KeyFor(art),
                        Framework: art.Framework,
                        Status: "Passed",
                        ExpectedSha: art.PixelSha256 ?? "",
                        ActualSha: art.PixelSha256 ?? "",
                        ActualPngPath: File.Exists(art.PngPath) ? art.PngPath : null));
                }
            }
            else
            {
                var baseline = SnapshotLockfile.Load(fullLock);
                var cmp = baseline.Compare(renderedArtifacts.Values);
                lockfilePassed = cmp.Passed;
                stdout.WriteLine($"  Lockfile:    {(cmp.Passed ? "PASS" : "FAIL")} (matched={cmp.MatchedCount}, changed={cmp.Changed.Count}, added={cmp.Added.Count}, removed={cmp.Removed.Count})");
                foreach (var ch in cmp.Changed)
                {
                    renderedArtifacts.TryGetValue(ch.Key, out var art);
                    triageEntries.Add(new TriageReportEntry(
                        Key: ch.Key,
                        Framework: report.Framework,
                        Status: "Changed",
                        ExpectedSha: ch.ExpectedSha256,
                        ActualSha: ch.ActualSha256,
                        ActualPngPath: art is not null && File.Exists(art.PngPath) ? art.PngPath : null,
                        Notes: $"Nodes {ch.ExpectedNodes} -> {ch.ActualNodes}"));
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(reportHtml))
        {
            foreach (var art in renderedArtifacts.Values.Take(64))
            {
                triageEntries.Add(new TriageReportEntry(
                    Key: SnapshotLockfile.KeyFor(art),
                    Framework: art.Framework,
                    Status: "Passed",
                    ExpectedSha: art.PixelSha256 ?? "",
                    ActualSha: art.PixelSha256 ?? "",
                    ActualPngPath: File.Exists(art.PngPath) ? art.PngPath : null));
            }
        }

        if (!string.IsNullOrWhiteSpace(reportJson))
        {
            string fullJson = Path.GetFullPath(reportJson);
            Directory.CreateDirectory(Path.GetDirectoryName(fullJson)!);
            File.WriteAllText(fullJson, JsonSerializer.Serialize(report, JsonOptions));
            stdout.WriteLine($"  JSONReport:  {fullJson}");
        }

        if (!string.IsNullOrWhiteSpace(reportHtml))
        {
            string fullHtml = Path.GetFullPath(reportHtml);
            VisualTriageReportGenerator.WriteHtmlReport(
                fullHtml,
                $"xaml-headless Report: {report.LibraryName} ({report.Framework})",
                triageEntries,
                [report]);
            stdout.WriteLine($"  HTMLReport:  {fullHtml}");
        }

        bool violationsOk = !failOnViolations || report.OracleViolationCount == 0;
        return (lockfilePassed && violationsOk) ? 0 : 1;
    }

    private static int RunCalibrate(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length < 3 || !string.Equals(args[0], "compare", StringComparison.OrdinalIgnoreCase))
        {
            stdout.WriteLine("Usage: xaml-headless calibrate compare <referenceDir> <candidateDir> [--out DIR] [--min-ssim 0.85] [--min-iou 0.85] [--max-mean-delta-e 2.5] [--max-chroma-delta-e 4.0]");
            return args.Length == 0 || IsHelpFlag(args[0]) ? 0 : 1;
        }

        string refDir = Path.GetFullPath(args[1]);
        string candDir = Path.GetFullPath(args[2]);
        var opts = ParseOptions(args[3..]);
        string outDir = Path.GetFullPath(GetOption(opts, "out", "o") ?? "xaml-headless-calibration");
        double minSsim = ParseDouble(GetOption(opts, "min-ssim"), 0.85);
        double minIoU = ParseDouble(GetOption(opts, "min-iou"), 0.85);
        double maxMeanDe = ParseDouble(GetOption(opts, "max-mean-delta-e"), 2.5);
        double maxChromaDe = ParseDouble(GetOption(opts, "max-chroma-delta-e"), 4.0);

        var report = CalibrationEvaluator.CompareDirectories(refDir, candDir, outDir, minSsim, minIoU, maxMeanDe, maxChromaDe);
        stdout.WriteLine(CalibrationEvaluator.BuildMarkdownSummary(report));
        stdout.WriteLine($"HTML report: {Path.Combine(outDir, "calibration_report.html")}");
        return report.Passed ? 0 : 1;
    }

    private static Assembly LoadTargetAssembly(string assemblyPath)
    {
        string? dir = Path.GetDirectoryName(assemblyPath);
        if (!string.IsNullOrEmpty(dir))
        {
            AssemblyLoadContext.Default.Resolving += (ctx, asmName) =>
            {
                string candidate = Path.Combine(dir, asmName.Name + ".dll");
                return File.Exists(candidate) ? ctx.LoadFromAssemblyPath(candidate) : null;
            };
        }
        return AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
    }

    private static string InferFrameworkFromXaml(string xaml)
        => xaml.Contains("schemas.microsoft.com/dotnet/2021/maui", StringComparison.OrdinalIgnoreCase)
            ? "maui"
            : "wpf";

    private static TargetTheme ParseTheme(string value)
        => string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase)
            ? TargetTheme.Dark
            : TargetTheme.Light;

    private static PlatformProfileKind ParseMauiProfile(string value) => value.ToLowerInvariant() switch
    {
        "android" or "mauiandroid" => PlatformProfileKind.MauiAndroid,
        "ios" or "mauiios" => PlatformProfileKind.MauiIos,
        _ => PlatformProfileKind.MauiWindows
    };

    private static Dictionary<string, string?> ParseOptions(string[] args)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith('-'))
                continue;

            string key = arg.TrimStart('-');
            int eq = key.IndexOf('=');
            if (eq > 0)
            {
                map[key[..eq]] = key[(eq + 1)..];
            }
            else if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
            {
                map[key] = args[++i];
            }
            else
            {
                map[key] = "true";
            }
        }
        return map;
    }

    private static string? GetOption(Dictionary<string, string?> map, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (map.TryGetValue(k, out var val) && val is not null)
                return val;
        }
        return null;
    }

    private static bool HasFlag(Dictionary<string, string?> map, string key)
        => map.TryGetValue(key, out var val) && !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase);

    private static int ParseInt(string? val, int fallback)
        => int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;

    private static double ParseDouble(string? val, double fallback)
        => double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : fallback;

    private static bool IsHelpFlag(string arg)
        => arg is "-h" or "--help" or "/?";

    private static int PrintHelpAndReturn(TextWriter stdout, int code)
    {
        PrintHelp(stdout);
        return code;
    }

    private static int PrintUnknownCommand(string command, TextWriter stderr)
    {
        stderr.WriteLine($"Unknown command '{command}'. Run 'xaml-headless --help' for usage.");
        return 1;
    }

    private static void PrintHelp(TextWriter stdout)
    {
        stdout.WriteLine("xaml-headless - Headless WPF & .NET MAUI rendering, visual diffing, and MBT CLI");
        stdout.WriteLine();
        stdout.WriteLine("Commands:");
        stdout.WriteLine("  render <file.xaml> --framework <wpf|maui> [options]");
        stdout.WriteLine("      Render a standalone WPF or MAUI XAML file to PNG + layout JSON + fault diagnostics.");
        stdout.WriteLine("  diff <expected.png> <actual.png> [--out diff.png] [--report triage.html] [--min-ssim F]");
        stdout.WriteLine("      Compute perceptual SSIM, channel deltas, 3-panel heatmap PNG, and HTML triage report.");
        stdout.WriteLine("  test <assembly.dll> --framework <wpf|maui> [options]");
        stdout.WriteLine("      Run reflection-based stateful MBT with optional --tokens, --interactions, --lockfile, and --report.");
        stdout.WriteLine("  calibrate compare <referenceDir> <candidateDir> [--out DIR] [--min-ssim 0.85] [--min-iou 0.85]");
        stdout.WriteLine("      Compare real-OS golden captures against Linux headless renders (Layout IoU + SSIM).");
        stdout.WriteLine();
        stdout.WriteLine("Run 'xaml-headless <command> --help' for command-specific flags.");
    }
}
