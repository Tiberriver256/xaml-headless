using System.Runtime.InteropServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using SkiaSharp;
using XamlHeadless.Core;
using XamlHeadless.Maui;
using XamlHeadless.Verification;
using XamlHeadless.Wpf;
using Xunit;

namespace XamlHeadless.Tests;

/// <summary>
/// Deterministic property-based tests (seeded PRNG + structural generators) verifying invariants
/// across hundreds of randomized XAML trees, option boundaries, diagnostics, lockfiles, and Win32 P/Invokes.
/// </summary>
[Collection("HeadlessSerial")]
public sealed class PropertyTests : IDisposable
{
    private readonly string _tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xaml_headless_prop_" + Guid.NewGuid().ToString("N")[..8]);

    public PropertyTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void Maui_RandomTrees_AreBitExactDeterministic_AndPreserveGeometryInvariants()
    {
        var rng = new Random(20261222);
        var profiles = new[] { PlatformProfileKind.MauiWindows, PlatformProfileKind.MauiAndroid, PlatformProfileKind.MauiIos };
        var themes = new[] { TargetTheme.Light, TargetTheme.Dark };

        using var engine = new HeadlessMauiEngine();

        for (int trial = 0; trial < 30; trial++)
        {
            int seed = rng.Next();
            int width = rng.Next(260, 720);
            int height = rng.Next(220, 620);
            double dpi = rng.Next(0, 3) switch { 0 => 1.0, 1 => 1.5, _ => 2.0 };
            var profile = profiles[rng.Next(profiles.Length)];
            var theme = themes[rng.Next(themes.Length)];

            var options = HeadlessRenderOptions.ForMaui(profile, width, height, dpi, theme).InCiHashMode();
            engine.ConfigureEnvironment(options);

            var (a1, t1) = engine.RenderViewWithTree("Prop", $"Tree_{trial}", GenerateRandomMauiTree(new Random(seed)), options, _tempDir);
            var (a2, t2) = engine.RenderViewWithTree("Prop", $"Tree_{trial}", GenerateRandomMauiTree(new Random(seed)), options, _tempDir);

            Assert.Equal(a1.PixelSha256, a2.PixelSha256);
            Assert.Equal((int)Math.Round(width * dpi), a1.PixelWidth);
            Assert.Equal((int)Math.Round(height * dpi), a1.PixelHeight);
            Assert.Equal(ArtifactSerializer.CountNodes(t1), a1.NodeCount);
            Assert.Equal(a1.NodeCount, a2.NodeCount);
            AssertAllNodesValid(t1);
            AssertTreesGeometricallyEqual(t1, t2);
        }
    }

    [Fact]
    public void Maui_VerticalStackLayout_ChildrenAreMonotonicAndNonOverlapping()
    {
        var rng = new Random(90125);
        using var engine = new HeadlessMauiEngine();
        var options = HeadlessRenderOptions.ForMaui(PlatformProfileKind.MauiWindows, 500, 900, 1.0).InCiHashMode();
        engine.ConfigureEnvironment(options);

        for (int trial = 0; trial < 35; trial++)
        {
            double spacing = rng.Next(0, 20);
            double pad = rng.Next(0, 24);
            int count = rng.Next(2, 9);

            var stack = new VerticalStackLayout { Spacing = spacing, Padding = new Thickness(pad) };
            for (int i = 0; i < count; i++)
            {
                stack.Children.Add(new BoxView
                {
                    StyleId = $"Item_{i}",
                    HeightRequest = rng.Next(12, 48),
                    WidthRequest = rng.Next(40, 240),
                    Color = RandomColor(rng)
                });
            }

            var (_, tree) = engine.RenderViewWithTree("Prop", $"Stack_{trial}", stack, options, _tempDir);
            var nodes = Enumerable.Range(0, count).Select(i => FindByName(tree, $"Item_{i}")!).ToList();

            for (int i = 0; i < nodes.Count - 1; i++)
            {
                Assert.True(nodes[i].Y + nodes[i].Height <= nodes[i + 1].Y + 0.5,
                    $"Trial {trial}: child {i} bottom ({nodes[i].Y + nodes[i].Height:F2}) exceeded child {i + 1} top ({nodes[i + 1].Y:F2}).");
                Assert.True(nodes[i + 1].Y - (nodes[i].Y + nodes[i].Height) >= spacing - 0.5,
                    $"Trial {trial}: spacing violated between {i} and {i + 1}.");
            }
        }
    }

    [Fact]
    public void Maui_PlatformProfiles_EnforceCalibratedIntrinsicMinimums()
    {
        var rng = new Random(424242);
        var profiles = new[] { PlatformProfileKind.MauiWindows, PlatformProfileKind.MauiAndroid, PlatformProfileKind.MauiIos };
        using var engine = new HeadlessMauiEngine();

        for (int trial = 0; trial < 15; trial++)
        {
            string label = $"Action {trial}_{rng.Next(100, 999)}";
            var hashes = new HashSet<string>(StringComparer.Ordinal);

            foreach (var kind in profiles)
            {
                var spec = MauiPlatformProfile.FromKind(kind);
                var options = HeadlessRenderOptions.ForMaui(kind, 480, 320, 1.5).InCiHashMode();
                engine.ConfigureEnvironment(options);

                var view = new VerticalStackLayout
                {
                    Padding = 16,
                    Spacing = 10,
                    Children =
                    {
                        new Button { StyleId = "Btn", Text = label },
                        new Entry { StyleId = "Ent", Text = "Token" },
                        new Switch { StyleId = "Sw", IsToggled = trial % 2 == 0 }
                    }
                };

                var (artifact, tree) = engine.RenderViewWithTree("Prop", $"Prof_{trial}", view, options, _tempDir);
                hashes.Add(artifact.PixelSha256!);

                var btn = FindByName(tree, "Btn")!;
                var ent = FindByName(tree, "Ent")!;
                var sw = FindByName(tree, "Sw")!;

                Assert.True(btn.Height >= spec.ButtonMinHeight - 0.5, $"{kind} Button height {btn.Height} < {spec.ButtonMinHeight}");
                Assert.True(ent.Height >= spec.EntryMinHeight - 0.5, $"{kind} Entry height {ent.Height} < {spec.EntryMinHeight}");
                Assert.True(Math.Abs(sw.Height - spec.SwitchHeight) <= 1.0, $"{kind} Switch height {sw.Height} != {spec.SwitchHeight}");
            }

            Assert.Equal(3, hashes.Count);
        }
    }

    [Fact]
    public void VisualDiagnostics_OverlapRule_IsSoundAcrossRandomTextGeometries()
    {
        var rng = new Random(777333);
        string pngPath = System.IO.Path.Combine(_tempDir, "solid_text_oracle.png");
        using (var bmp = new SKBitmap(400, 400))
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black };
            for (int y = 0; y < 400; y += 8)
                canvas.DrawLine(0, y, 400, y, paint);
            using var fs = File.Create(pngPath);
            bmp.Encode(fs, SKEncodedImageFormat.Png, 100);
        }

        // 40 non-overlapping random text pairs -> zero DS003
        for (int trial = 0; trial < 40; trial++)
        {
            double y1 = rng.Next(10, 120);
            double h1 = rng.Next(16, 28);
            double y2 = y1 + h1 + rng.Next(4, 60);
            double h2 = rng.Next(16, 28);

            var root = new LayoutNode
            {
                Type = "Grid", X = 0, Y = 0, Width = 400, Height = 400,
                Children =
                [
                    new LayoutNode { Type = "Label", Name = "A", X = 20, Y = y1, Width = 140, Height = h1, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Alpha" },
                    new LayoutNode { Type = "Label", Name = "B", X = 20, Y = y2, Width = 140, Height = h2, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Beta" }
                ]
            };

            var report = VisualDiagnosticsAnalyzer.Analyze($"NoOverlap_{trial}", "MAUI", "Windows", root, pngPath, 1.0);
            Assert.DoesNotContain(report.Findings, f => f.Code == "DS003");
        }

        // 40 overlapping random text pairs (>50% intersection) -> must always emit DS003
        for (int trial = 0; trial < 40; trial++)
        {
            double x = rng.Next(10, 180);
            double y = rng.Next(10, 280);
            double w = rng.Next(60, 160);
            double h = rng.Next(18, 32);
            double dx = rng.Next(0, (int)(w * 0.2));
            double dy = rng.Next(0, (int)(h * 0.2));

            var root = new LayoutNode
            {
                Type = "Grid", X = 0, Y = 0, Width = 400, Height = 400,
                Children =
                [
                    new LayoutNode { Type = "Label", Name = "A", X = x, Y = y, Width = w, Height = h, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Primary" },
                    new LayoutNode { Type = "Label", Name = "B", X = x + dx, Y = y + dy, Width = w, Height = h, IsLeaf = true, PainterCategory = "SupportedNativeControl", Text = "Colliding" }
                ]
            };

            var report = VisualDiagnosticsAnalyzer.Analyze($"Overlap_{trial}", "MAUI", "Windows", root, pngPath, 1.0);
            Assert.Contains(report.Findings, f => f.Code == "DS003" && f.Attribution == FaultAttribution.DesignSystemOrXamlBug);
            Assert.False(report.Passed);
        }
    }

    [Fact]
    public void RenderOptions_BoundaryValidation_AcceptsValidAndRejectsInvalidInputs()
    {
        var rng = new Random(1337);
        string[] validHex = ["#FFF", "#000000", "#1E293B", "#80FFFFFF", "#a1b2c3"];
        string[] invalidHex = ["", "FFF", "#12", "#12345", "#GGGGGG", "blue", "#1234567890"];

        for (int i = 0; i < 60; i++)
        {
            var ok = new HeadlessRenderOptions(
                Width: rng.Next(1, 4096),
                Height: rng.Next(1, 4096),
                DpiScale: 0.5 + rng.NextDouble() * 3.5,
                BackgroundHex: i % 2 == 0 ? validHex[rng.Next(validHex.Length)] : null,
                SettleDelayMs: rng.Next(0, 500),
                VirtualAnimationFrames: rng.Next(0, 240));
            ok.Validate();
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessRenderOptions(Width: 0).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessRenderOptions(Height: -10).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessRenderOptions(DpiScale: 0).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessRenderOptions(DpiScale: double.NaN).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessRenderOptions(DpiScale: 9.0).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessRenderOptions(SettleDelayMs: -1).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new HeadlessRenderOptions(VirtualAnimationFrames: -5).Validate());
        Assert.Throws<ArgumentException>(() => HeadlessRenderOptions.ForMaui(PlatformProfileKind.WpfWindows));

        foreach (var bad in invalidHex)
            Assert.Throws<ArgumentException>(() => new HeadlessRenderOptions(BackgroundHex: bad).Validate());
    }

    [Fact]
    public void SnapshotLockfile_RoundtripAndComparison_PreserveExactSetAlgebra()
    {
        var rng = new Random(555111);
        string lockPath = System.IO.Path.Combine(_tempDir, "snapshots.lock.json");

        for (int trial = 0; trial < 25; trial++)
        {
            int count = rng.Next(3, 12);
            var baseline = Enumerable.Range(0, count).Select(i => MakeFakeArtifact($"Scene_{i}", $"hash_{trial}_{i:D2}", 800, 600, 10 + i)).ToList();

            var lockfile = new SnapshotLockfile();
            lockfile.RecordAll(baseline);
            lockfile.Save(lockPath);

            var reloaded = SnapshotLockfile.Load(lockPath);
            Assert.Equal(baseline.Count, reloaded.Entries.Count);

            // Mutate item 0 hash, drop item 1, add a new scene
            var mutated = baseline.Skip(2).ToList();
            mutated.Insert(0, baseline[0] with { PixelSha256 = "mutated_digest_0" });
            mutated.Add(MakeFakeArtifact("Scene_Added", "added_digest_99", 800, 600, 5));

            var cmp = reloaded.Compare(mutated);
            Assert.False(cmp.Passed);
            Assert.Equal(count - 2, cmp.MatchedCount);
            Assert.Single(cmp.Changed);
            Assert.Single(cmp.Added);
            Assert.Single(cmp.Removed);

            // Identical baseline must pass cleanly
            var exact = reloaded.Compare(baseline);
            Assert.True(exact.Passed);
            Assert.Equal(count, exact.MatchedCount);
            Assert.Empty(exact.Changed);
            Assert.Empty(exact.Removed);
        }
    }

    [Fact]
    public void Win32Shim_ConcurrentCalls_AreThreadSafeAndMonotonic()
    {
        Win32HeadlessShim.Install();
        Assert.True(Win32HeadlessShim.IsInstalled);
        Win32HeadlessShim.ResetTelemetry();

        var before = Win32HeadlessShim.GetState();
        Parallel.For(0, 8, worker =>
        {
            var rng = new Random(1000 + worker);
            for (int i = 0; i < 40; i++)
            {
                int w = rng.Next(640, 1920);
                int h = rng.Next(480, 1080);
                Win32HeadlessShim.Configure(w, h, 1.5, i % 2 == 0);
                _ = ShimProbeGetSystemMetrics(0);
                int attr = 2;
                _ = ShimProbeDwmSetWindowAttribute(0x10001, 38, ref attr, 4);
                var st = Win32HeadlessShim.GetState();
                Assert.True(st.Width >= 640 && st.Height >= 480);
                Assert.True(st.Dpi >= 72);
            }
        });

        var after = Win32HeadlessShim.GetState();
        Assert.True(after.TotalCalls >= before.TotalCalls + 640);
        var tel = Win32HeadlessShim.GetTelemetry();
        Assert.True(tel["user32!GetSystemMetrics"] >= 320);
        Assert.True(tel["dwmapi!DwmSetWindowAttribute"] >= 320);
    }

    [DllImport("user32.dll", EntryPoint = "GetSystemMetrics")]
    private static extern int ShimProbeGetSystemMetrics(int index);

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
    private static extern int ShimProbeDwmSetWindowAttribute(nint hwnd, int attr, ref int val, int size);

    private static View GenerateRandomMauiTree(Random rng)
    {
        var root = new VerticalStackLayout { Padding = new Thickness(rng.Next(4, 20)), Spacing = rng.Next(4, 14) };
        int childCount = rng.Next(3, 8);
        for (int i = 0; i < childCount; i++)
        {
            View child = rng.Next(8) switch
            {
                0 => new Label
                {
                    Text = $"Label {i}",
                    FontSize = rng.Next(11, 20),
                    TextColor = RandomColor(rng),
                    TextTransform = (TextTransform)rng.Next(0, 4),
                    TextDecorations = (TextDecorations)rng.Next(0, 4)
                },
                1 => new Button { Text = $"Btn {i}", CornerRadius = rng.Next(0, 16) },
                2 => new Border
                {
                    Padding = new Thickness(8),
                    BackgroundColor = RandomColor(rng),
                    Stroke = new SolidColorBrush(RandomColor(rng)),
                    StrokeThickness = rng.Next(1, 3),
                    StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(rng.Next(0, 14)) },
                    Content = new Label { Text = $"Card {i}", TextColor = Colors.White }
                },
                3 => new Switch { IsToggled = rng.Next(2) == 0 },
                4 => new Slider { Minimum = 0, Maximum = 100, Value = rng.Next(0, 101) },
                5 => new ProgressBar { Progress = rng.NextDouble() },
                6 => new CheckBox { IsChecked = rng.Next(2) == 0 },
                _ => new BoxView { WidthRequest = rng.Next(30, 160), HeightRequest = rng.Next(14, 40), Color = RandomColor(rng), CornerRadius = rng.Next(0, 10) }
            };
            child.Opacity = 0.4 + rng.NextDouble() * 0.6;
            child.ZIndex = rng.Next(-1, 3);
            root.Children.Add(child);
        }
        return root;
    }

    private static Color RandomColor(Random rng)
        => Color.FromRgb(rng.Next(20, 235), rng.Next(20, 235), rng.Next(20, 235));

    private static RenderArtifact MakeFakeArtifact(string scene, string sha, int w, int h, int nodes)
        => new("DS", scene, "MAUI", "Windows", "Light", w, h, 1.0, "", "", nodes, 10, null, sha);

    private static void AssertAllNodesValid(LayoutNode node)
    {
        Assert.True(double.IsFinite(node.X) && double.IsFinite(node.Y));
        Assert.True(double.IsFinite(node.Width) && node.Width >= 0);
        Assert.True(double.IsFinite(node.Height) && node.Height >= 0);
        foreach (var child in node.Children)
            AssertAllNodesValid(child);
    }

    private static void AssertTreesGeometricallyEqual(LayoutNode a, LayoutNode b)
    {
        Assert.Equal(a.Type, b.Type);
        Assert.Equal(a.X, b.X, 2);
        Assert.Equal(a.Y, b.Y, 2);
        Assert.Equal(a.Width, b.Width, 2);
        Assert.Equal(a.Height, b.Height, 2);
        Assert.Equal(a.Children.Count, b.Children.Count);
        for (int i = 0; i < a.Children.Count; i++)
            AssertTreesGeometricallyEqual(a.Children[i], b.Children[i]);
    }

    private static LayoutNode? FindByName(LayoutNode root, string name)
    {
        if (root.Name == name) return root;
        foreach (var c in root.Children)
        {
            var found = FindByName(c, name);
            if (found is not null) return found;
        }
        return null;
    }
}
