using System.Net;
using System.Text;
using SkiaSharp;

namespace XamlHeadless.Diagnostics;

public sealed record VisualDiffOptions(
    int ChannelTolerance = 0,
    double MaxDiffPixelRatio = 0.0,
    double MinSsim = 1.0
);

public sealed record VisualDiffBounds(
    int MinX,
    int MinY,
    int MaxX,
    int MaxY
)
{
    public int Width => MaxX - MinX + 1;
    public int Height => MaxY - MinY + 1;
}

public sealed record VisualDiffResult(
    bool DimensionsMatch,
    int Width,
    int Height,
    int TotalPixels,
    int DiffPixels,
    double DiffPixelRatio,
    int MaxChannelDelta,
    double MeanAbsoluteError,
    double Ssim,
    VisualDiffBounds? ChangedBounds,
    bool Passed,
    string? SideBySidePngPath = null
);

public sealed record TriageReportEntry(
    string Key,
    string Framework,
    string Status,
    string ExpectedSha,
    string ActualSha,
    string? ExpectedPngPath = null,
    string? ActualPngPath = null,
    VisualDiffResult? Diff = null,
    string? Notes = null
);

/// <summary>
/// Perceptual visual diff engine computing exact per-channel deltas, changed bounding boxes,
/// 8x8 windowed luminance SSIM, and 3-panel side-by-side triage PNGs (Expected | Actual | Diff Heatmap).
/// </summary>
public static class VisualDiffEngine
{
    public static VisualDiffResult Compare(
        string expectedPngPath,
        string actualPngPath,
        VisualDiffOptions? options = null,
        string? sideBySideOutputPath = null)
    {
        using var expected = SKBitmap.Decode(expectedPngPath);
        using var actual = SKBitmap.Decode(actualPngPath);
        if (expected is null || actual is null)
        {
            return new VisualDiffResult(
                DimensionsMatch: false,
                Width: expected?.Width ?? 0,
                Height: expected?.Height ?? 0,
                TotalPixels: 0,
                DiffPixels: 0,
                DiffPixelRatio: 1.0,
                MaxChannelDelta: 255,
                MeanAbsoluteError: 255.0,
                Ssim: 0.0,
                ChangedBounds: null,
                Passed: false,
                SideBySidePngPath: null);
        }

        return Compare(expected, actual, options, sideBySideOutputPath);
    }

    public static VisualDiffResult Compare(
        SKBitmap expected,
        SKBitmap actual,
        VisualDiffOptions? options = null,
        string? sideBySideOutputPath = null)
    {
        var opts = options ?? new VisualDiffOptions();
        if (expected.Width != actual.Width || expected.Height != actual.Height || expected.Width <= 0 || expected.Height <= 0)
        {
            return new VisualDiffResult(
                DimensionsMatch: false,
                Width: actual.Width,
                Height: actual.Height,
                TotalPixels: Math.Max(0, actual.Width * actual.Height),
                DiffPixels: Math.Max(0, actual.Width * actual.Height),
                DiffPixelRatio: 1.0,
                MaxChannelDelta: 255,
                MeanAbsoluteError: 255.0,
                Ssim: 0.0,
                ChangedBounds: null,
                Passed: false,
                SideBySidePngPath: null);
        }

        int width = expected.Width;
        int height = expected.Height;
        int totalPixels = width * height;

        using var expNorm = EnsureBgra8888(expected);
        using var actNorm = EnsureBgra8888(actual);

        ReadOnlySpan<byte> expBytes = expNorm.GetPixelSpan();
        ReadOnlySpan<byte> actBytes = actNorm.GetPixelSpan();

        int diffPixels = 0;
        int maxDelta = 0;
        long sumAbsError = 0;
        int minX = width, minY = height, maxX = -1, maxY = -1;

        var expLum = new float[totalPixels];
        var actLum = new float[totalPixels];

        int tol = Math.Max(0, opts.ChannelTolerance);
        int pixelIdx = 0;
        for (int y = 0; y < height; y++)
        {
            int rowOffset = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int i = rowOffset + (x * 4);
                int eb = expBytes[i];
                int eg = expBytes[i + 1];
                int er = expBytes[i + 2];
                int ea = expBytes[i + 3];

                int ab = actBytes[i];
                int ag = actBytes[i + 1];
                int ar = actBytes[i + 2];
                int aa = actBytes[i + 3];

                int db = Math.Abs(eb - ab);
                int dg = Math.Abs(eg - ag);
                int dr = Math.Abs(er - ar);
                int da = Math.Abs(ea - aa);
                int localMax = Math.Max(Math.Max(db, dg), Math.Max(dr, da));

                if (localMax > maxDelta) maxDelta = localMax;
                sumAbsError += db + dg + dr + da;

                if (localMax > tol)
                {
                    diffPixels++;
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }

                // Rec. 709 luminance in [0..255]
                expLum[pixelIdx] = 0.2126f * er + 0.7152f * eg + 0.0722f * eb;
                actLum[pixelIdx] = 0.2126f * ar + 0.7152f * ag + 0.0722f * ab;
                pixelIdx++;
            }
        }

        double diffRatio = totalPixels > 0 ? (double)diffPixels / totalPixels : 0.0;
        double mae = totalPixels > 0 ? (double)sumAbsError / (totalPixels * 4.0) : 0.0;
        double ssim = ComputeWindowedSsim(expLum, actLum, width, height);
        VisualDiffBounds? bounds = diffPixels > 0 ? new VisualDiffBounds(minX, minY, maxX, maxY) : null;

        bool passed = diffRatio <= opts.MaxDiffPixelRatio && ssim >= opts.MinSsim;

        string? writtenPath = null;
        if (!string.IsNullOrWhiteSpace(sideBySideOutputPath))
        {
            WriteSideBySideDiffPng(expNorm, actNorm, expBytes, actBytes, tol, sideBySideOutputPath);
            writtenPath = sideBySideOutputPath;
        }

        return new VisualDiffResult(
            DimensionsMatch: true,
            Width: width,
            Height: height,
            TotalPixels: totalPixels,
            DiffPixels: diffPixels,
            DiffPixelRatio: Math.Round(diffRatio, 6),
            MaxChannelDelta: maxDelta,
            MeanAbsoluteError: Math.Round(mae, 4),
            Ssim: Math.Round(ssim, 6),
            ChangedBounds: bounds,
            Passed: passed,
            SideBySidePngPath: writtenPath);
    }

    private static SKBitmap EnsureBgra8888(SKBitmap source)
    {
        if (source.ColorType == SKColorType.Bgra8888 && source.AlphaType == SKAlphaType.Premul)
            return source.Copy();

        var converted = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(converted);
        canvas.Clear(SKColors.Transparent);
        using (var img = SKImage.FromBitmap(source))
        {
            if (img is not null)
                canvas.DrawImage(img, 0, 0, SKSamplingOptions.Default);
        }
        canvas.Flush();
        return converted;
    }

    private static double ComputeWindowedSsim(float[] lumA, float[] lumB, int width, int height)
    {
        const double c1 = (0.01 * 255.0) * (0.01 * 255.0); // 6.5025
        const double c2 = (0.03 * 255.0) * (0.03 * 255.0); // 58.5225
        const int block = 8;

        double totalSsim = 0.0;
        int windowCount = 0;

        for (int by = 0; by < height; by += block)
        {
            int bh = Math.Min(block, height - by);
            for (int bx = 0; bx < width; bx += block)
            {
                int bw = Math.Min(block, width - bx);
                int n = bw * bh;
                double sumA = 0.0, sumB = 0.0;
                for (int dy = 0; dy < bh; dy++)
                {
                    int row = (by + dy) * width + bx;
                    for (int dx = 0; dx < bw; dx++)
                    {
                        sumA += lumA[row + dx];
                        sumB += lumB[row + dx];
                    }
                }

                double muA = sumA / n;
                double muB = sumB / n;
                double varA = 0.0, varB = 0.0, cov = 0.0;

                for (int dy = 0; dy < bh; dy++)
                {
                    int row = (by + dy) * width + bx;
                    for (int dx = 0; dx < bw; dx++)
                    {
                        double da = lumA[row + dx] - muA;
                        double db = lumB[row + dx] - muB;
                        varA += da * da;
                        varB += db * db;
                        cov += da * db;
                    }
                }

                double denomN = n > 1 ? n - 1 : 1;
                varA /= denomN;
                varB /= denomN;
                cov /= denomN;

                double num = (2.0 * muA * muB + c1) * (2.0 * cov + c2);
                double den = (muA * muA + muB * muB + c1) * (varA + varB + c2);
                totalSsim += den > 0.0 ? num / den : 1.0;
                windowCount++;
            }
        }

        return windowCount > 0 ? Math.Clamp(totalSsim / windowCount, 0.0, 1.0) : 1.0;
    }

    private static void WriteSideBySideDiffPng(
        SKBitmap expNorm,
        SKBitmap actNorm,
        ReadOnlySpan<byte> expBytes,
        ReadOnlySpan<byte> actBytes,
        int tolerance,
        string outputPath)
    {
        int w = expNorm.Width;
        int h = expNorm.Height;
        using var heatmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        Span<byte> heatBytes = heatmap.GetPixelSpan();

        for (int i = 0; i < expBytes.Length; i += 4)
        {
            int db = Math.Abs(expBytes[i] - actBytes[i]);
            int dg = Math.Abs(expBytes[i + 1] - actBytes[i + 1]);
            int dr = Math.Abs(expBytes[i + 2] - actBytes[i + 2]);
            int da = Math.Abs(expBytes[i + 3] - actBytes[i + 3]);
            int localMax = Math.Max(Math.Max(db, dg), Math.Max(dr, da));

            if (localMax > tolerance)
            {
                // Highlight changed pixels in vivid magenta/red proportional to delta
                byte intensity = (byte)Math.Clamp(140 + (localMax * 115 / 255), 140, 255);
                heatBytes[i] = 96;          // B
                heatBytes[i + 1] = 24;      // G
                heatBytes[i + 2] = intensity; // R
                heatBytes[i + 3] = 255;     // A
            }
            else
            {
                // Muted grayscale backdrop for unchanged context
                byte gray = (byte)Math.Clamp((int)(0.2126 * actBytes[i + 2] + 0.7152 * actBytes[i + 1] + 0.0722 * actBytes[i]), 0, 255);
                byte dimmed = (byte)(210 + (gray / 6));
                heatBytes[i] = dimmed;
                heatBytes[i + 1] = dimmed;
                heatBytes[i + 2] = dimmed;
                heatBytes[i + 3] = 255;
            }
        }

        int totalW = w * 3 + 2;
        using var composite = new SKBitmap(new SKImageInfo(totalW, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(composite);
        canvas.Clear(new SKColor(0x94, 0xA3, 0xB8)); // 1px slate divider lines
        using (var expImg = SKImage.FromBitmap(expNorm))
        using (var actImg = SKImage.FromBitmap(actNorm))
        using (var heatImg = SKImage.FromBitmap(heatmap))
        {
            if (expImg is not null) canvas.DrawImage(expImg, 0, 0, SKSamplingOptions.Default);
            if (actImg is not null) canvas.DrawImage(actImg, w + 1, 0, SKSamplingOptions.Default);
            if (heatImg is not null) canvas.DrawImage(heatImg, (w * 2) + 2, 0, SKSamplingOptions.Default);
        }
        canvas.Flush();

        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var pixmap = composite.PeekPixels();
        using var fs = File.Create(outputPath);
        pixmap.Encode(fs, new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, zLibLevel: 1));
    }
}

/// <summary>
/// Generates a self-contained single-file HTML visual triage report with embedded PNG data URIs,
/// interactive status filters, perceptual SSIM metrics, and optional MBT violation summaries.
/// </summary>
public static class VisualTriageReportGenerator
{
    public static void WriteHtmlReport(
        string outputHtmlPath,
        string title,
        IReadOnlyList<TriageReportEntry> entries,
        IReadOnlyList<LibraryTimeToTestReport>? modelReports = null)
    {
        string? dir = Path.GetDirectoryName(outputHtmlPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        int total = entries.Count;
        int passed = entries.Count(e => string.Equals(e.Status, "Passed", StringComparison.OrdinalIgnoreCase));
        int changed = entries.Count(e => string.Equals(e.Status, "Changed", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(e.Status, "Failed", StringComparison.OrdinalIgnoreCase));
        int added = entries.Count(e => string.Equals(e.Status, "Added", StringComparison.OrdinalIgnoreCase));

        var sb = new StringBuilder(16_384);
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\" />");
        sb.AppendLine($"<title>{WebUtility.HtmlEncode(title)}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:system-ui,-apple-system,sans-serif;margin:0;padding:24px;background:#0f172a;color:#e2e8f0;}");
        sb.AppendLine("h1{margin:0 0 8px 0;font-size:22px;} .sub{color:#94a3b8;margin-bottom:20px;font-size:13px;}");
        sb.AppendLine(".stats{display:flex;gap:12px;flex-wrap:wrap;margin-bottom:20px;}");
        sb.AppendLine(".stat{background:#1e293b;border:1px solid #334155;border-radius:8px;padding:10px 16px;min-width:110px;}");
        sb.AppendLine(".stat b{display:block;font-size:20px;} .filters{display:flex;gap:8px;margin-bottom:18px;}");
        sb.AppendLine(".filters button{background:#1e293b;color:#e2e8f0;border:1px solid #334155;border-radius:6px;padding:6px 14px;cursor:pointer;}");
        sb.AppendLine(".filters button.active{background:#0284c7;border-color:#38bdf8;}");
        sb.AppendLine(".card{background:#1e293b;border:1px solid #334155;border-radius:10px;padding:16px;margin-bottom:14px;}");
        sb.AppendLine(".card-head{display:flex;justify-content:space-between;align-items:center;gap:12px;margin-bottom:10px;flex-wrap:wrap;}");
        sb.AppendLine(".badge{padding:2px 8px;border-radius:999px;font-size:12px;font-weight:600;}");
        sb.AppendLine(".b-passed{background:#065f46;color:#a7f3d0;} .b-changed,.b-failed{background:#7f1d1d;color:#fecaca;} .b-added{background:#1e3a8a;color:#bfdbfe;}");
        sb.AppendLine(".meta{font-family:ui-monospace,monospace;font-size:12px;color:#94a3b8;margin-bottom:10px;}");
        sb.AppendLine(".preview{max-width:100%;border:1px solid #334155;border-radius:6px;background:#fff;display:block;}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;background:#1e293b;border-radius:8px;overflow:hidden;margin-top:20px;}");
        sb.AppendLine("th,td{padding:8px 12px;border-bottom:1px solid #334155;text-align:left;font-size:13px;} th{background:#0b1220;}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine($"<h1>{WebUtility.HtmlEncode(title)}</h1>");
        sb.AppendLine($"<div class=\"sub\">Generated UTC: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z</div>");
        sb.AppendLine("<div class=\"stats\">");
        sb.AppendLine($"<div class=\"stat\"><span>Total</span><b>{total}</b></div>");
        sb.AppendLine($"<div class=\"stat\"><span>Passed</span><b>{passed}</b></div>");
        sb.AppendLine($"<div class=\"stat\"><span>Changed / Failed</span><b>{changed}</b></div>");
        sb.AppendLine($"<div class=\"stat\"><span>Added</span><b>{added}</b></div>");
        sb.AppendLine("</div>");

        sb.AppendLine("<div class=\"filters\">");
        sb.AppendLine("<button class=\"active\" onclick=\"filterEntries('all', this)\">All</button>");
        sb.AppendLine("<button onclick=\"filterEntries('changed', this)\">Changed / Failed</button>");
        sb.AppendLine("<button onclick=\"filterEntries('passed', this)\">Passed</button>");
        sb.AppendLine("<button onclick=\"filterEntries('added', this)\">Added</button>");
        sb.AppendLine("</div>");

        sb.AppendLine("<div id=\"entries\">");
        foreach (var entry in entries)
        {
            string normStatus = entry.Status.ToLowerInvariant();
            string filterBucket = normStatus is "failed" or "changed" ? "changed" : normStatus;
            sb.AppendLine($"<div class=\"card\" data-status=\"{filterBucket}\">");
            sb.AppendLine("<div class=\"card-head\">");
            sb.AppendLine($"<div><strong>{WebUtility.HtmlEncode(entry.Key)}</strong> <span style=\"color:#94a3b8\">({WebUtility.HtmlEncode(entry.Framework)})</span></div>");
            sb.AppendLine($"<span class=\"badge b-{normStatus}\">{WebUtility.HtmlEncode(entry.Status)}</span>");
            sb.AppendLine("</div>");

            sb.Append($"<div class=\"meta\">Expected SHA: {WebUtility.HtmlEncode(entry.ExpectedSha)} | Actual SHA: {WebUtility.HtmlEncode(entry.ActualSha)}");
            if (entry.Diff is { } d)
            {
                sb.Append($" | SSIM: {d.Ssim:F4} | Diff: {d.DiffPixels}/{d.TotalPixels} ({d.DiffPixelRatio * 100.0:F2}%) | MaxDelta: {d.MaxChannelDelta}");
                if (d.ChangedBounds is { } b)
                    sb.Append($" | Box: ({b.MinX},{b.MinY})..({b.MaxX},{b.MaxY})");
            }
            if (!string.IsNullOrWhiteSpace(entry.Notes))
                sb.Append($" | {WebUtility.HtmlEncode(entry.Notes)}");
            sb.AppendLine("</div>");

            string? imgPath = entry.Diff?.SideBySidePngPath ?? entry.ActualPngPath ?? entry.ExpectedPngPath;
            string? dataUri = TryEncodePngDataUri(imgPath);
            if (dataUri is not null)
            {
                string caption = entry.Diff?.SideBySidePngPath is not null
                    ? "Expected | Actual | Diff Heatmap"
                    : "Rendered Output";
                sb.AppendLine($"<div style=\"font-size:11px;color:#94a3b8;margin-bottom:4px;\">{caption}</div>");
                sb.AppendLine($"<img class=\"preview\" src=\"{dataUri}\" alt=\"{WebUtility.HtmlEncode(entry.Key)}\" />");
            }
            sb.AppendLine("</div>");
        }
        sb.AppendLine("</div>");

        if (modelReports is { Count: > 0 })
        {
            sb.AppendLine("<h2>Model-Based Testing Summary</h2>");
            sb.AppendLine("<table><thead><tr><th>Library</th><th>Framework</th><th>Rendered / Discovered</th><th>States</th><th>Live Transitions</th><th>Oracles</th><th>Violations</th><th>Time</th></tr></thead><tbody>");
            foreach (var r in modelReports)
            {
                string elapsed = r.TotalElapsedMs >= 1000 ? $"{r.TotalElapsedMs / 1000.0:F2} s" : $"{r.TotalElapsedMs:F0} ms";
                sb.AppendLine($"<tr><td>{WebUtility.HtmlEncode(r.LibraryName)}</td><td>{WebUtility.HtmlEncode(r.Framework)}</td><td>{r.RenderedComponents}/{r.DiscoveredComponents}</td><td>{r.TotalStatesRendered}</td><td>{r.LiveInstanceTransitions}</td><td>{r.OracleChecksPassed}/{r.OracleChecksTotal}</td><td>{r.OracleViolationCount}</td><td>{elapsed}</td></tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        sb.AppendLine("<script>");
        sb.AppendLine("function filterEntries(kind, btn){document.querySelectorAll('.filters button').forEach(b=>b.classList.remove('active'));btn.classList.add('active');document.querySelectorAll('#entries .card').forEach(c=>{c.style.display=(kind==='all'||c.dataset.status===kind)?'block':'none';});}");
        sb.AppendLine("</script></body></html>");

        File.WriteAllText(outputHtmlPath, sb.ToString(), Encoding.UTF8);
    }

    private static string? TryEncodePngDataUri(string? pngPath)
    {
        if (string.IsNullOrWhiteSpace(pngPath) || !File.Exists(pngPath))
            return null;
        try
        {
            byte[] bytes = File.ReadAllBytes(pngPath);
            return "data:image/png;base64," + Convert.ToBase64String(bytes);
        }
        catch
        {
            return null;
        }
    }
}
