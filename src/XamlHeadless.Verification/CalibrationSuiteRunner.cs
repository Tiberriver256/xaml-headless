using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Markup;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Xaml;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using XamlHeadless.Maui;
using XamlHeadless.Wpf;

namespace XamlHeadless.Verification;

/// <summary>
/// Exports canonical WPF and .NET MAUI calibration scenes on headless Linux into PNGs,
/// layout trees, and a calibration_manifest.json for cross-OS comparison against real OS goldens.
/// </summary>
public static class CalibrationSuiteRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static CalibrationManifest ExportLinuxHeadless(string outputDir, bool includeMaui = true)
    {
        Directory.CreateDirectory(outputDir);
        var entries = new List<CalibrationSceneManifestEntry>();

        using (var wpfEngine = new HeadlessWpfEngine())
        {
            foreach (var spec in CalibrationSceneDefinitions.WpfScenes)
            {
                var options = HeadlessRenderOptions.ForWpf(spec.Width, spec.Height, spec.DpiScale, spec.Theme);
                var element = (FrameworkElement)XamlReader.Parse(spec.Xaml);
                var (artifact, _) = wpfEngine.RenderElementWithTree("Calibration", spec.SceneId, element, options, outputDir);

                entries.Add(new CalibrationSceneManifestEntry(
                    SceneId: spec.SceneId,
                    Framework: spec.Framework,
                    Profile: spec.Profile.ToString(),
                    Theme: spec.Theme.ToString(),
                    Width: spec.Width,
                    Height: spec.Height,
                    DpiScale: spec.DpiScale,
                    PngFile: Path.GetRelativePath(outputDir, artifact.PngPath),
                    LayoutJsonFile: Path.GetRelativePath(outputDir, artifact.LayoutJsonPath),
                    PixelSha256: artifact.PixelSha256 ?? string.Empty));
            }
        }

        if (includeMaui)
        {
            using var mauiEngine = new HeadlessMauiEngine();
            foreach (var spec in CalibrationSceneDefinitions.MauiScenes)
            {
                var options = HeadlessRenderOptions.ForMaui(spec.Profile, spec.Width, spec.Height, spec.DpiScale, spec.Theme);
                mauiEngine.ConfigureEnvironment(options);
                var host = new ContentView();
                string wrappedXaml = $"<ContentView xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\">{spec.Xaml}</ContentView>";
                host.LoadFromXaml(wrappedXaml);
                var rootView = host.Content ?? host;

                var (artifact, _) = mauiEngine.RenderViewWithTree("Calibration", spec.SceneId, rootView, options, outputDir);
                entries.Add(new CalibrationSceneManifestEntry(
                    SceneId: spec.SceneId,
                    Framework: spec.Framework,
                    Profile: spec.Profile.ToString(),
                    Theme: spec.Theme.ToString(),
                    Width: spec.Width,
                    Height: spec.Height,
                    DpiScale: spec.DpiScale,
                    PngFile: Path.GetRelativePath(outputDir, artifact.PngPath),
                    LayoutJsonFile: Path.GetRelativePath(outputDir, artifact.LayoutJsonPath),
                    PixelSha256: artifact.PixelSha256 ?? string.Empty));
            }
        }

        var manifest = new CalibrationManifest(
            PlatformOs: $"Linux-Headless ({Environment.OSVersion})",
            FrameworkRuntime: $".NET {Environment.Version}",
            GeneratedUtc: DateTime.UtcNow,
            Scenes: entries);

        File.WriteAllText(Path.Combine(outputDir, "calibration_manifest.json"), JsonSerializer.Serialize(manifest, JsonOptions));
        return manifest;
    }
}
