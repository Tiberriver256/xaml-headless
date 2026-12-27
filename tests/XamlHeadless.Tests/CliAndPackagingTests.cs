using System.IO;
using System.Text.Json;
using SkiaSharp;
using XamlHeadless.Cli;
using XamlHeadless.Core;
using XamlHeadless.Diagnostics;
using Xunit;

namespace XamlHeadless.Tests;

[Collection("HeadlessSerial")]
public class CliAndPackagingTests : IDisposable
{
    private readonly string _tempDir;

    public CliAndPackagingTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "xaml_headless_cli_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void HelpCommand_ListsCoreSubcommandsAndReturnsZero()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        int code = CliRunner.Run(["--help"], stdout, stderr);

        Assert.Equal(0, code);
        string output = stdout.ToString();
        Assert.Contains("render", output);
        Assert.Contains("diff", output);
        Assert.Contains("test", output);
        Assert.Contains("calibrate", output);
    }

    [Fact]
    public void RenderCommand_RendersWpfAndMauiXamlFilesToPngAndLayoutJson()
    {
        string wpfXaml = Path.Combine(_tempDir, "card.wpf.xaml");
        File.WriteAllText(wpfXaml, """
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Background="#FF2563EB" CornerRadius="8" Padding="16">
              <TextBlock Text="CLI WPF Render" Foreground="#FFFFFFFF" FontSize="16"/>
            </Border>
            """);

        string wpfOut = Path.Combine(_tempDir, "out_wpf");
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int wpfCode = StaThreadRunner.Run(() => CliRunner.Run(
            ["render", wpfXaml, "--framework", "wpf", "--width", "320", "--height", "120", "--out", wpfOut],
            stdout, stderr));

        Assert.Equal(0, wpfCode);
        Assert.True(Directory.GetFiles(wpfOut, "*.png", SearchOption.AllDirectories).Length > 0);
        Assert.True(Directory.GetFiles(wpfOut, "*.layout.json", SearchOption.AllDirectories).Length > 0);

        string mauiXaml = Path.Combine(_tempDir, "card.maui.xaml");
        File.WriteAllText(mauiXaml, """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 BackgroundColor="#0F172A" Padding="16" Spacing="8">
              <Label Text="CLI MAUI Render" TextColor="#FFFFFF" FontSize="16"/>
              <Button Text="Action" BackgroundColor="#38BDF8" TextColor="#0F172A"/>
            </VerticalStackLayout>
            """);

        string mauiOut = Path.Combine(_tempDir, "out_maui");
        int mauiCode = CliRunner.Run(
            ["render", mauiXaml, "--framework", "maui", "--profile", "android", "--theme", "dark", "--width", "320", "--height", "160", "--out", mauiOut],
            stdout, stderr);

        Assert.Equal(0, mauiCode);
        Assert.True(Directory.GetFiles(mauiOut, "*.png", SearchOption.AllDirectories).Length > 0);
        Assert.True(Directory.GetFiles(mauiOut, "*.layout.json", SearchOption.AllDirectories).Length > 0);
    }

    [Fact]
    public void DiffCommand_PassesIdenticalAndFailsChangedWithHeatmapAndHtmlReport()
    {
        string a = Path.Combine(_tempDir, "a.png");
        string b = Path.Combine(_tempDir, "b.png");
        string c = Path.Combine(_tempDir, "c.png");
        WritePng(a, 120, 80, SKColors.White, new SKRectI(10, 10, 60, 50), SKColors.Blue);
        WritePng(b, 120, 80, SKColors.White, new SKRectI(10, 10, 60, 50), SKColors.Blue);
        WritePng(c, 120, 80, SKColors.White, new SKRectI(40, 20, 100, 70), SKColors.Red);

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Assert.Equal(0, CliRunner.Run(["diff", a, b], stdout, stderr));

        string diffPng = Path.Combine(_tempDir, "diff.png");
        string htmlReport = Path.Combine(_tempDir, "triage.html");
        int failCode = CliRunner.Run(["diff", a, c, "--out", diffPng, "--report", htmlReport, "--min-ssim", "0.99"], stdout, stderr);

        Assert.Equal(1, failCode);
        Assert.True(File.Exists(diffPng));
        Assert.True(File.Exists(htmlReport));
    }

    [Fact]
    public void TestCommand_RunsModelBasedTestingWithLockfileAndHtmlReport()
    {
        string assemblyPath = typeof(CliAndPackagingTests).Assembly.Location;
        string lockfile = Path.Combine(_tempDir, "snapshots.lock.json");
        string reportHtml = Path.Combine(_tempDir, "mbt_report.html");
        string reportJson = Path.Combine(_tempDir, "mbt_report.json");
        string outDir = Path.Combine(_tempDir, "mbt_out");

        var stdout = new StringWriter();
        var stderr = new StringWriter();

        // Pass 1: generate lockfile + JSON + HTML triage report
        int updateCode = CliRunner.Run(
            [
                "test", assemblyPath,
                "--framework", "wpf",
                "--max-states", "4",
                "--interactions",
                "--lockfile", lockfile,
                "--update-lockfile",
                "--report", reportHtml,
                "--json", reportJson,
                "--out", outDir
            ],
            stdout, stderr);

        Assert.Equal(0, updateCode);
        Assert.True(File.Exists(lockfile));
        Assert.True(File.Exists(reportHtml));
        Assert.True(File.Exists(reportJson));

        // Pass 2: verify against saved lockfile -> exact SHA-256 match
        int verifyCode = CliRunner.Run(
            [
                "test", assemblyPath,
                "--framework", "wpf",
                "--max-states", "4",
                "--interactions",
                "--lockfile", lockfile,
                "--out", outDir
            ],
            stdout, stderr);

        Assert.Equal(0, verifyCode);
    }

    [Fact]
    public void CalibrateCompareCommand_ComparesManifestDirectoriesAndWritesReport()
    {
        string refDir = Path.Combine(_tempDir, "cal_ref");
        string outDir = Path.Combine(_tempDir, "cal_report");
        Directory.CreateDirectory(refDir);

        WritePng(Path.Combine(refDir, "s1.png"), 100, 60, SKColors.White, new SKRectI(10, 10, 50, 40), SKColors.Green);
        var tree = new LayoutNode { Type = "Border", Name = "Root", X = 0, Y = 0, Width = 100, Height = 60, IsVisible = true };
        File.WriteAllText(Path.Combine(refDir, "s1.layout.json"), JsonSerializer.Serialize(tree));

        var manifest = new CalibrationManifest(
            "Reference", ".NET 10.0", DateTime.UtcNow,
            [new CalibrationSceneManifestEntry("s1", "WPF", "WpfWindows", "Light", 100, 60, 1.0, "s1.png", "s1.layout.json", "abc")]);
        File.WriteAllText(Path.Combine(refDir, "calibration_manifest.json"), JsonSerializer.Serialize(manifest));

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = CliRunner.Run(["calibrate", "compare", refDir, refDir, "--out", outDir], stdout, stderr);

        Assert.Equal(0, code);
        Assert.True(File.Exists(Path.Combine(outDir, "calibration_report.html")));
        Assert.True(File.Exists(Path.Combine(outDir, "calibration_report.json")));
    }

    private static void WritePng(string path, int w, int h, SKColor bg, SKRectI rect, SKColor fg)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        surface.Canvas.Clear(bg);
        using var paint = new SKPaint { Color = fg };
        surface.Canvas.DrawRect(rect, paint);
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.OpenWrite(path);
        data.SaveTo(fs);
    }
}
