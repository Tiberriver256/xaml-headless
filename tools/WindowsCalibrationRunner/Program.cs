using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using XamlHeadless.Core;

namespace WindowsCalibrationRunner;

internal sealed record CalibrationSceneManifestEntry(
    string SceneId,
    string Framework,
    string Profile,
    string Theme,
    int Width,
    int Height,
    double DpiScale,
    string PngFile,
    string LayoutJsonFile,
    string PixelSha256
);

internal sealed record CalibrationManifest(
    string PlatformOs,
    string FrameworkRuntime,
    DateTime GeneratedUtc,
    IReadOnlyList<CalibrationSceneManifestEntry> Scenes
);

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [STAThread]
    private static int Main(string[] args)
    {
        string outputDir = args.Length > 0
            ? Path.GetFullPath(args[0])
            : Path.GetFullPath("output/calibration-windows");
        Directory.CreateDirectory(outputDir);

        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var entries = new List<CalibrationSceneManifestEntry>();

        foreach (var spec in CalibrationSceneDefinitions.WpfScenes)
        {
            var element = (FrameworkElement)XamlReader.Parse(spec.Xaml);
            var host = new Border
            {
                Width = spec.Width,
                Height = spec.Height,
                Background = new SolidColorBrush(spec.Theme == TargetTheme.Dark
                    ? Color.FromRgb(0x0F, 0x17, 0x2A)
                    : Colors.White),
                Child = element
            };

            var size = new Size(spec.Width, spec.Height);
            host.Measure(size);
            host.Arrange(new Rect(0, 0, spec.Width, spec.Height));
            host.UpdateLayout();

            int pxW = (int)Math.Round(spec.Width * spec.DpiScale);
            int pxH = (int)Math.Round(spec.Height * spec.DpiScale);
            double dpi = 96.0 * spec.DpiScale;

            var rtb = new RenderTargetBitmap(pxW, pxH, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(host);

            string pngFile = $"{spec.SceneId}.png";
            string layoutFile = $"{spec.SceneId}.layout.json";
            string pngPath = Path.Combine(outputDir, pngFile);
            string layoutPath = Path.Combine(outputDir, layoutFile);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(pngPath))
                encoder.Save(fs);

            byte[] pixels = new byte[pxW * pxH * 4];
            rtb.CopyPixels(pixels, pxW * 4, 0);
            string sha256 = Convert.ToHexString(SHA256.HashData(pixels)).ToLowerInvariant();

            var tree = ExtractLayoutTree(element, host);
            ArtifactSerializer.WriteLayoutJson(layoutPath, tree);

            entries.Add(new CalibrationSceneManifestEntry(
                SceneId: spec.SceneId,
                Framework: spec.Framework,
                Profile: spec.Profile.ToString(),
                Theme: spec.Theme.ToString(),
                Width: spec.Width,
                Height: spec.Height,
                DpiScale: spec.DpiScale,
                PngFile: pngFile,
                LayoutJsonFile: layoutFile,
                PixelSha256: sha256));

            Console.WriteLine($"Rendered Windows native golden: {spec.SceneId} ({pxW}x{pxH}) sha256={sha256[..12]}");
        }

        var manifest = new CalibrationManifest(
            PlatformOs: $"Windows-Native ({Environment.OSVersion})",
            FrameworkRuntime: $".NET {Environment.Version}",
            GeneratedUtc: DateTime.UtcNow,
            Scenes: entries);

        File.WriteAllText(Path.Combine(outputDir, "calibration_manifest.json"), JsonSerializer.Serialize(manifest, JsonOptions));
        app.Shutdown(0);
        return 0;
    }

    private static LayoutNode ExtractLayoutTree(Visual visual, Visual root)
    {
        double x = 0, y = 0, w = 0, h = 0, opacity = 1.0;
        bool visible = true;
        string? name = null;
        string? text = null;

        if (visual is FrameworkElement fe)
        {
            name = string.IsNullOrWhiteSpace(fe.Name) ? null : fe.Name;
            w = fe.ActualWidth;
            h = fe.ActualHeight;
            opacity = fe.Opacity;
            visible = fe.Visibility == Visibility.Visible;
            try
            {
                var pt = fe.TransformToAncestor(root).Transform(new Point(0, 0));
                x = Math.Round(pt.X, 2);
                y = Math.Round(pt.Y, 2);
            }
            catch { }
        }

        if (visual is TextBlock tb)
            text = tb.Text;
        else if (visual is TextBox tbox)
            text = tbox.Text;
        else if (visual is ContentControl cc && cc.Content is string s)
            text = s;

        int childCount = VisualTreeHelper.GetChildrenCount(visual);
        var children = new List<LayoutNode>(childCount);
        for (int i = 0; i < childCount; i++)
        {
            if (VisualTreeHelper.GetChild(visual, i) is Visual childVis)
                children.Add(ExtractLayoutTree(childVis, root));
        }

        return new LayoutNode
        {
            Type = visual.GetType().Name,
            Name = name,
            X = x,
            Y = y,
            Width = Math.Round(w, 2),
            Height = Math.Round(h, 2),
            Opacity = opacity,
            IsVisible = visible,
            IsLeaf = children.Count == 0,
            Text = text,
            Children = children
        };
    }
}
