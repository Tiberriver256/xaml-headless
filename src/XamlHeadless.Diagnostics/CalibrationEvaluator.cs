using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using XamlHeadless.Core;

namespace XamlHeadless.Diagnostics;

public sealed record CalibrationSceneManifestEntry(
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

public sealed record CalibrationManifest(
    string PlatformOs,
    string FrameworkRuntime,
    DateTime GeneratedUtc,
    IReadOnlyList<CalibrationSceneManifestEntry> Scenes
);

public sealed record LayoutIoUMatch(
    string NodeKey,
    string TypeName,
    double RefX,
    double RefY,
    double RefWidth,
    double RefHeight,
    double CandX,
    double CandY,
    double CandWidth,
    double CandHeight,
    double IoU,
    bool Matched
);

public sealed record CalibrationSceneScore(
    string SceneId,
    string Framework,
    string Profile,
    double Ssim,
    double DiffPixelRatio,
    double MeanLayoutIoU,
    double MinLayoutIoU,
    int MatchedNodes,
    int TotalRefNodes,
    int TotalCandNodes,
    string? DiffImagePath,
    bool Passed,
    string Summary,
    double MeanDeltaE = 0.0,
    double MaxBlockChromaDeltaE = 0.0
);

public sealed record CalibrationSuiteReport(
    string ReferencePlatform,
    string CandidatePlatform,
    DateTime GeneratedUtc,
    double MinSsimThreshold,
    double MinIoUThreshold,
    IReadOnlyList<CalibrationSceneScore> Scenes,
    double MeanSsim,
    double MeanLayoutIoU,
    int PassedCount,
    int TotalCount,
    bool Passed,
    double MaxMeanDeltaEThreshold = 2.5,
    double MaxBlockChromaDeltaEThreshold = 4.0,
    double MaxObservedMeanDeltaE = 0.0,
    double MaxObservedBlockChromaDeltaE = 0.0
);

/// <summary>
/// Evaluates layout bounding-box IoU, color-aware SSIM, and CIEDE2000 color accuracy between
/// a real-OS reference capture (for example Windows native WPF) and a Linux headless capture.
/// </summary>
public static class CalibrationEvaluator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static double ComputeBoxIoU(
        double ax, double ay, double aw, double ah,
        double bx, double by, double bw, double bh)
    {
        double areaA = Math.Max(0, aw) * Math.Max(0, ah);
        double areaB = Math.Max(0, bw) * Math.Max(0, bh);
        if (areaA <= 0 && areaB <= 0)
            return Math.Abs(ax - bx) <= 1.0 && Math.Abs(ay - by) <= 1.0 ? 1.0 : 0.0;
        if (areaA <= 0 || areaB <= 0)
            return 0.0;

        double ix1 = Math.Max(ax, bx);
        double iy1 = Math.Max(ay, by);
        double ix2 = Math.Min(ax + aw, bx + bw);
        double iy2 = Math.Min(ay + ah, by + bh);

        double iw = Math.Max(0, ix2 - ix1);
        double ih = Math.Max(0, iy2 - iy1);
        double intersection = iw * ih;
        double union = areaA + areaB - intersection;
        return union <= 0 ? 0.0 : intersection / union;
    }

    public static IReadOnlyList<LayoutIoUMatch> ComputeLayoutIoU(
        LayoutNode referenceRoot,
        LayoutNode candidateRoot,
        out double meanIoU,
        out double minIoU)
    {
        var refNamed = FlattenNamedNodes(referenceRoot);
        var candNamed = FlattenNamedNodes(candidateRoot);
        bool useNamedOnly = refNamed.Count > 0 && candNamed.Count > 0;

        var refNodes = useNamedOnly ? refNamed : FlattenStructuralNodes(referenceRoot);
        var candNodes = useNamedOnly ? candNamed : FlattenStructuralNodes(candidateRoot);
        var candMap = new Dictionary<string, LayoutNode>(StringComparer.Ordinal);
        foreach (var (key, node) in candNodes)
            candMap.TryAdd(key, node);

        var matches = new List<LayoutIoUMatch>(refNodes.Count);
        double sum = 0.0;
        double min = 1.0;

        foreach (var (key, refNode) in refNodes)
        {
            if (candMap.TryGetValue(key, out var candNode))
            {
                double iou = ComputeBoxIoU(
                    refNode.X, refNode.Y, refNode.Width, refNode.Height,
                    candNode.X, candNode.Y, candNode.Width, candNode.Height);
                matches.Add(new LayoutIoUMatch(
                    key, refNode.Type,
                    refNode.X, refNode.Y, refNode.Width, refNode.Height,
                    candNode.X, candNode.Y, candNode.Width, candNode.Height,
                    Math.Round(iou, 6), Matched: true));
                sum += iou;
                if (iou < min) min = iou;
            }
            else
            {
                matches.Add(new LayoutIoUMatch(
                    key, refNode.Type,
                    refNode.X, refNode.Y, refNode.Width, refNode.Height,
                    0, 0, 0, 0, 0.0, Matched: false));
                min = 0.0;
            }
        }

        meanIoU = matches.Count == 0 ? 1.0 : sum / matches.Count;
        minIoU = matches.Count == 0 ? 1.0 : min;
        return matches;
    }

    public static CalibrationSceneScore CompareScene(
        string sceneId,
        string framework,
        string profile,
        string referencePngPath,
        string candidatePngPath,
        LayoutNode referenceLayout,
        LayoutNode candidateLayout,
        string? diffImageOutputPath = null,
        double minSsim = 0.85,
        double minIoU = 0.85,
        double maxMeanDeltaE = 2.5,
        double maxBlockChromaDeltaE = 4.0)
        => CompareSceneInternal(
            sceneId, framework, profile, referencePngPath, candidatePngPath,
            referenceLayout, candidateLayout, diffImageOutputPath,
            minSsim, minIoU, maxMeanDeltaE, maxBlockChromaDeltaE).Score;

    private static (CalibrationSceneScore Score, VisualDiffResult Diff) CompareSceneInternal(
        string sceneId,
        string framework,
        string profile,
        string referencePngPath,
        string candidatePngPath,
        LayoutNode referenceLayout,
        LayoutNode candidateLayout,
        string? diffImageOutputPath,
        double minSsim,
        double minIoU,
        double maxMeanDeltaE,
        double maxBlockChromaDeltaE)
    {
        var diffOptions = new VisualDiffOptions(
            ChannelTolerance: 6,
            MaxDiffPixelRatio: 1.0,
            MinSsim: minSsim,
            MaxMeanDeltaE: maxMeanDeltaE,
            MaxBlockChromaDeltaE: maxBlockChromaDeltaE);
        var diff = VisualDiffEngine.Compare(referencePngPath, candidatePngPath, diffOptions, diffImageOutputPath);

        var iouMatches = ComputeLayoutIoU(referenceLayout, candidateLayout, out double meanIoU, out double minNodeIoU);
        int matchedNodes = iouMatches.Count(m => m.Matched);
        var candNamed = FlattenNamedNodes(candidateLayout);
        int candCount = candNamed.Count > 0 ? candNamed.Count : FlattenStructuralNodes(candidateLayout).Count;
        bool passed = diff.Ssim >= minSsim
            && diff.MeanDeltaE <= maxMeanDeltaE
            && diff.MaxBlockChromaDeltaE <= maxBlockChromaDeltaE
            && meanIoU >= minIoU;

        string summary = $"ColorSSIM={diff.Ssim:F4} (min {minSsim:F2}), MeanΔE00={diff.MeanDeltaE:F2} (max {maxMeanDeltaE:F1}), MaxChromaΔE00={diff.MaxBlockChromaDeltaE:F2} (max {maxBlockChromaDeltaE:F1}), MeanIoU={meanIoU:F4} (min {minIoU:F2}), Matched={matchedNodes}/{iouMatches.Count}";
        var score = new CalibrationSceneScore(
            SceneId: sceneId,
            Framework: framework,
            Profile: profile,
            Ssim: Math.Round(diff.Ssim, 6),
            DiffPixelRatio: Math.Round(diff.DiffPixelRatio, 6),
            MeanLayoutIoU: Math.Round(meanIoU, 6),
            MinLayoutIoU: Math.Round(minNodeIoU, 6),
            MatchedNodes: matchedNodes,
            TotalRefNodes: iouMatches.Count,
            TotalCandNodes: candCount,
            DiffImagePath: diff.SideBySidePngPath,
            Passed: passed,
            Summary: summary,
            MeanDeltaE: Math.Round(diff.MeanDeltaE, 4),
            MaxBlockChromaDeltaE: Math.Round(diff.MaxBlockChromaDeltaE, 4));
        return (score, diff);
    }

    public static CalibrationSuiteReport CompareDirectories(
        string referenceDir,
        string candidateDir,
        string outputDir,
        double minSsim = 0.85,
        double minIoU = 0.85,
        double maxMeanDeltaE = 2.5,
        double maxBlockChromaDeltaE = 4.0)
    {
        string refManifestPath = Path.Combine(referenceDir, "calibration_manifest.json");
        string candManifestPath = Path.Combine(candidateDir, "calibration_manifest.json");
        if (!File.Exists(refManifestPath))
            throw new FileNotFoundException("Reference calibration manifest not found.", refManifestPath);
        if (!File.Exists(candManifestPath))
            throw new FileNotFoundException("Candidate calibration manifest not found.", candManifestPath);

        var refManifest = JsonSerializer.Deserialize<CalibrationManifest>(File.ReadAllText(refManifestPath), JsonOptions)
            ?? throw new InvalidDataException($"Could not parse reference manifest: {refManifestPath}");
        var candManifest = JsonSerializer.Deserialize<CalibrationManifest>(File.ReadAllText(candManifestPath), JsonOptions)
            ?? throw new InvalidDataException($"Could not parse candidate manifest: {candManifestPath}");

        Directory.CreateDirectory(outputDir);
        string diffDir = Path.Combine(outputDir, "diffs");
        Directory.CreateDirectory(diffDir);

        var candById = candManifest.Scenes.ToDictionary(s => s.SceneId, StringComparer.OrdinalIgnoreCase);
        var scores = new List<CalibrationSceneScore>();
        var triageEntries = new List<TriageReportEntry>();

        foreach (var refScene in refManifest.Scenes)
        {
            if (!candById.TryGetValue(refScene.SceneId, out var candScene))
                continue;

            string refPng = Path.Combine(referenceDir, refScene.PngFile);
            string candPng = Path.Combine(candidateDir, candScene.PngFile);
            string refLayoutPath = Path.Combine(referenceDir, refScene.LayoutJsonFile);
            string candLayoutPath = Path.Combine(candidateDir, candScene.LayoutJsonFile);

            var refLayout = JsonSerializer.Deserialize<LayoutNode>(File.ReadAllText(refLayoutPath), JsonOptions)
                ?? new LayoutNode { Type = "Unknown" };
            var candLayout = JsonSerializer.Deserialize<LayoutNode>(File.ReadAllText(candLayoutPath), JsonOptions)
                ?? new LayoutNode { Type = "Unknown" };

            string diffPng = Path.Combine(diffDir, $"{refScene.SceneId}.diff.png");
            var (score, visualDiff) = CompareSceneInternal(
                refScene.SceneId,
                refScene.Framework,
                refScene.Profile,
                refPng,
                candPng,
                refLayout,
                candLayout,
                diffPng,
                minSsim,
                minIoU,
                maxMeanDeltaE,
                maxBlockChromaDeltaE);
            scores.Add(score);

            triageEntries.Add(new TriageReportEntry(
                Key: refScene.SceneId,
                Framework: $"{refScene.Framework} ({refScene.Profile})",
                Status: score.Passed ? "Passed" : "Failed",
                ExpectedSha: refScene.PixelSha256,
                ActualSha: candScene.PixelSha256,
                ExpectedPngPath: refPng,
                ActualPngPath: candPng,
                Diff: visualDiff with { Passed = score.Passed, SideBySidePngPath = diffPng },
                Notes: score.Summary));
        }

        double meanSsim = scores.Count == 0 ? 0.0 : scores.Average(s => s.Ssim);
        double meanIoU = scores.Count == 0 ? 0.0 : scores.Average(s => s.MeanLayoutIoU);
        double maxObsMeanDe = scores.Count == 0 ? 0.0 : scores.Max(s => s.MeanDeltaE);
        double maxObsChromaDe = scores.Count == 0 ? 0.0 : scores.Max(s => s.MaxBlockChromaDeltaE);
        int passedCount = scores.Count(s => s.Passed);

        var report = new CalibrationSuiteReport(
            ReferencePlatform: refManifest.PlatformOs,
            CandidatePlatform: candManifest.PlatformOs,
            GeneratedUtc: DateTime.UtcNow,
            MinSsimThreshold: minSsim,
            MinIoUThreshold: minIoU,
            Scenes: scores,
            MeanSsim: Math.Round(meanSsim, 6),
            MeanLayoutIoU: Math.Round(meanIoU, 6),
            PassedCount: passedCount,
            TotalCount: scores.Count,
            Passed: scores.Count > 0 && passedCount == scores.Count,
            MaxMeanDeltaEThreshold: maxMeanDeltaE,
            MaxBlockChromaDeltaEThreshold: maxBlockChromaDeltaE,
            MaxObservedMeanDeltaE: Math.Round(maxObsMeanDe, 4),
            MaxObservedBlockChromaDeltaE: Math.Round(maxObsChromaDe, 4));

        File.WriteAllText(Path.Combine(outputDir, "calibration_report.json"), JsonSerializer.Serialize(report, JsonOptions));
        VisualTriageReportGenerator.WriteHtmlReport(
            Path.Combine(outputDir, "calibration_report.html"),
            $"Cross-OS Calibration: {refManifest.PlatformOs} vs {candManifest.PlatformOs}",
            triageEntries);
        File.WriteAllText(Path.Combine(outputDir, "calibration_summary.md"), BuildMarkdownSummary(report));

        return report;
    }

    public static string BuildMarkdownSummary(CalibrationSuiteReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"## Cross-OS Calibration Report ({report.ReferencePlatform} vs {report.CandidatePlatform})");
        sb.AppendLine();
        sb.AppendLine($"- Scenes passed: **{report.PassedCount} / {report.TotalCount}**");
        sb.AppendLine($"- Mean Color SSIM: **{report.MeanSsim:F4}** (min `{report.MinSsimThreshold:F2}`)");
        sb.AppendLine($"- Max Mean ΔE00: **{report.MaxObservedMeanDeltaE:F2}** (max `{report.MaxMeanDeltaEThreshold:F1}`), Max Block Chroma ΔE00: **{report.MaxObservedBlockChromaDeltaE:F2}** (max `{report.MaxBlockChromaDeltaEThreshold:F1}`)");
        sb.AppendLine($"- Mean Layout IoU: **{report.MeanLayoutIoU:F4}** (min `{report.MinIoUThreshold:F2}`)");
        sb.AppendLine();
        sb.AppendLine("| Scene | Framework | Color SSIM | Mean ΔE00 | Max Chroma ΔE00 | Diff Pixels | Mean Layout IoU | Matched Nodes | Status |");
        sb.AppendLine("| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |");
        foreach (var s in report.Scenes)
        {
            sb.AppendLine($"| `{s.SceneId}` | {s.Framework} ({s.Profile}) | `{s.Ssim:F4}` | `{s.MeanDeltaE:F2}` | `{s.MaxBlockChromaDeltaE:F2}` | `{s.DiffPixelRatio * 100.0:F2}%` | `{s.MeanLayoutIoU:F4}` | `{s.MatchedNodes}/{s.TotalRefNodes}` | {(s.Passed ? "PASS" : "FAIL")} |");
        }
        return sb.ToString();
    }

    private static List<(string Key, LayoutNode Node)> FlattenNamedNodes(LayoutNode root)
    {
        var list = new List<(string, LayoutNode)>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);

        void Visit(LayoutNode node)
        {
            if (!node.IsVisible)
                return;

            if (!string.IsNullOrWhiteSpace(node.Name))
            {
                string baseKey = $"name:{node.Name}";
                seen.TryGetValue(baseKey, out int ordinal);
                seen[baseKey] = ordinal + 1;
                string key = ordinal == 0 ? baseKey : $"{baseKey}#{ordinal}";
                list.Add((key, node));
            }

            foreach (var child in node.Children)
                Visit(child);
        }

        Visit(root);
        return list;
    }

    private static List<(string Key, LayoutNode Node)> FlattenStructuralNodes(LayoutNode root)
    {
        var list = new List<(string, LayoutNode)>();
        var seenTypes = new Dictionary<string, int>(StringComparer.Ordinal);

        void Visit(LayoutNode node)
        {
            if (!node.IsVisible)
                return;

            bool include = list.Count == 0 || node.Children.Count == 0;
            if (include && (node.Width > 0 || node.Height > 0))
            {
                string baseKey = $"type:{node.Type}";
                seenTypes.TryGetValue(baseKey, out int ordinal);
                seenTypes[baseKey] = ordinal + 1;
                string key = ordinal == 0 ? baseKey : $"{baseKey}#{ordinal}";
                list.Add((key, node));
            }

            foreach (var child in node.Children)
                Visit(child);
        }

        Visit(root);
        return list;
    }
}
