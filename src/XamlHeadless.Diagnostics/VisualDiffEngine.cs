using System.Net;
using System.Text;
using SkiaSharp;

namespace XamlHeadless.Diagnostics;

public sealed record VisualDiffOptions(
    int ChannelTolerance = 0,
    double MaxDiffPixelRatio = 0.0,
    double MinSsim = 1.0,
    double? MaxMeanDeltaE = null,
    double? MaxBlockChromaDeltaE = null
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
    string? SideBySidePngPath = null,
    double LuminanceSsim = 1.0,
    double MeanDeltaE = 0.0,
    double MaxBlockDeltaE = 0.0,
    double MaxBlockChromaDeltaE = 0.0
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
/// CIEDE2000 perceptual color difference (mean, max 8x8 block, and max 8x8 block chromaticity),
/// color-aware 8x8 windowed SSIM, and 3-panel side-by-side triage PNGs (Expected | Actual | Diff Heatmap).
/// </summary>
public static class VisualDiffEngine
{
    private static readonly double[] SrgbToLinearLut = BuildSrgbToLinearLut();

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
                SideBySidePngPath: null,
                LuminanceSsim: 0.0,
                MeanDeltaE: 100.0,
                MaxBlockDeltaE: 100.0,
                MaxBlockChromaDeltaE: 100.0);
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
                SideBySidePngPath: null,
                LuminanceSsim: 0.0,
                MeanDeltaE: 100.0,
                MaxBlockDeltaE: 100.0,
                MaxBlockChromaDeltaE: 100.0);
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
        double sumDeltaE = 0.0;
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

                if (localMax > 0)
                {
                    RgbToLab(er, eg, eb, out double l1, out double a1, out double b1);
                    RgbToLab(ar, ag, ab, out double l2, out double a2, out double b2);
                    sumDeltaE += ComputeCiede2000(l1, a1, b1, l2, a2, b2, chromaOnly: false);
                }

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
        double meanDeltaE = totalPixels > 0 ? sumDeltaE / totalPixels : 0.0;
        ComputeWindowedColorSsim(
            expLum, actLum, expBytes, actBytes, width, height,
            out double colorSsim,
            out double lumSsim,
            out double maxBlockDeltaE,
            out double maxBlockChromaDeltaE);
        VisualDiffBounds? bounds = diffPixels > 0 ? new VisualDiffBounds(minX, minY, maxX, maxY) : null;

        bool passed = diffRatio <= opts.MaxDiffPixelRatio
            && colorSsim >= opts.MinSsim
            && (!opts.MaxMeanDeltaE.HasValue || meanDeltaE <= opts.MaxMeanDeltaE.Value)
            && (!opts.MaxBlockChromaDeltaE.HasValue || maxBlockChromaDeltaE <= opts.MaxBlockChromaDeltaE.Value);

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
            Ssim: Math.Round(colorSsim, 6),
            ChangedBounds: bounds,
            Passed: passed,
            SideBySidePngPath: writtenPath,
            LuminanceSsim: Math.Round(lumSsim, 6),
            MeanDeltaE: Math.Round(meanDeltaE, 4),
            MaxBlockDeltaE: Math.Round(maxBlockDeltaE, 4),
            MaxBlockChromaDeltaE: Math.Round(maxBlockChromaDeltaE, 4));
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

    private static void ComputeWindowedColorSsim(
        float[] lumA,
        float[] lumB,
        ReadOnlySpan<byte> expBytes,
        ReadOnlySpan<byte> actBytes,
        int width,
        int height,
        out double colorSsim,
        out double luminanceSsim,
        out double maxBlockDeltaE,
        out double maxBlockChromaDeltaE)
    {
        const double c1 = (0.01 * 255.0) * (0.01 * 255.0); // 6.5025
        const double c2 = (0.03 * 255.0) * (0.03 * 255.0); // 58.5225
        const double colorSigma = 6.0; // CIEDE2000 perceptual scale (~3x JND)
        const int block = 8;

        double totalLumSsim = 0.0;
        double totalColorSsim = 0.0;
        maxBlockDeltaE = 0.0;
        maxBlockChromaDeltaE = 0.0;
        int windowCount = 0;

        for (int by = 0; by < height; by += block)
        {
            int bh = Math.Min(block, height - by);
            for (int bx = 0; bx < width; bx += block)
            {
                int bw = Math.Min(block, width - bx);
                int n = bw * bh;
                double sumA = 0.0, sumB = 0.0;
                bool blockDiffers = false;

                for (int dy = 0; dy < bh; dy++)
                {
                    int row = (by + dy) * width + bx;
                    int byteRow = row * 4;
                    for (int dx = 0; dx < bw; dx++)
                    {
                        sumA += lumA[row + dx];
                        sumB += lumB[row + dx];
                        int bi = byteRow + dx * 4;
                        if (!blockDiffers && (expBytes[bi] != actBytes[bi]
                            || expBytes[bi + 1] != actBytes[bi + 1]
                            || expBytes[bi + 2] != actBytes[bi + 2]
                            || expBytes[bi + 3] != actBytes[bi + 3]))
                        {
                            blockDiffers = true;
                        }
                    }
                }

                if (!blockDiffers)
                {
                    totalLumSsim += 1.0;
                    totalColorSsim += 1.0;
                    windowCount++;
                    continue;
                }

                double muA = sumA / n;
                double muB = sumB / n;
                double varA = 0.0, varB = 0.0, cov = 0.0;
                double sumL1 = 0.0, sumA1 = 0.0, sumB1 = 0.0;
                double sumL2 = 0.0, sumA2 = 0.0, sumB2 = 0.0;

                for (int dy = 0; dy < bh; dy++)
                {
                    int row = (by + dy) * width + bx;
                    int byteRow = row * 4;
                    for (int dx = 0; dx < bw; dx++)
                    {
                        double da = lumA[row + dx] - muA;
                        double db = lumB[row + dx] - muB;
                        varA += da * da;
                        varB += db * db;
                        cov += da * db;

                        int bi = byteRow + dx * 4;
                        RgbToLab(expBytes[bi + 2], expBytes[bi + 1], expBytes[bi], out double l1, out double a1, out double b1);
                        RgbToLab(actBytes[bi + 2], actBytes[bi + 1], actBytes[bi], out double l2, out double a2, out double b2);
                        sumL1 += l1; sumA1 += a1; sumB1 += b1;
                        sumL2 += l2; sumA2 += a2; sumB2 += b2;
                    }
                }

                double denomN = n > 1 ? n - 1 : 1;
                varA /= denomN;
                varB /= denomN;
                cov /= denomN;

                double num = (2.0 * muA * muB + c1) * (2.0 * cov + c2);
                double den = (muA * muA + muB * muB + c1) * (varA + varB + c2);
                double blockLum = den > 0.0 ? Math.Clamp(num / den, 0.0, 1.0) : 1.0;

                double mL1 = sumL1 / n, mA1 = sumA1 / n, mB1 = sumB1 / n;
                double mL2 = sumL2 / n, mA2 = sumA2 / n, mB2 = sumB2 / n;
                double blockDe = ComputeCiede2000(mL1, mA1, mB1, mL2, mA2, mB2, chromaOnly: false);
                double blockChromaDe = ComputeCiede2000(mL1, mA1, mB1, mL2, mA2, mB2, chromaOnly: true);

                if (blockDe > maxBlockDeltaE) maxBlockDeltaE = blockDe;
                if (blockChromaDe > maxBlockChromaDeltaE) maxBlockChromaDeltaE = blockChromaDe;

                double ratio = blockDe / colorSigma;
                double colorFactor = Math.Exp(-(ratio * ratio));
                double blockColor = blockLum * colorFactor;

                totalLumSsim += blockLum;
                totalColorSsim += blockColor;
                windowCount++;
            }
        }

        luminanceSsim = windowCount > 0 ? Math.Clamp(totalLumSsim / windowCount, 0.0, 1.0) : 1.0;
        colorSsim = windowCount > 0 ? Math.Clamp(totalColorSsim / windowCount, 0.0, 1.0) : 1.0;
    }

    private static double[] BuildSrgbToLinearLut()
    {
        var lut = new double[256];
        for (int i = 0; i < 256; i++)
        {
            double c = i / 255.0;
            lut[i] = c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return lut;
    }

    internal static void RgbToLab(int r, int g, int b, out double l, out double a, out double bStar)
    {
        double lr = SrgbToLinearLut[r];
        double lg = SrgbToLinearLut[g];
        double lb = SrgbToLinearLut[b];

        // sRGB -> CIE XYZ (D65 reference white)
        double x = (0.4124564 * lr + 0.3575761 * lg + 0.1804375 * lb) / 0.95047;
        double y = (0.2126729 * lr + 0.7151522 * lg + 0.0721750 * lb);
        double z = (0.0193339 * lr + 0.1191920 * lg + 0.9503041 * lb) / 1.08883;

        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : (7.787 * t) + (16.0 / 116.0);

        double fx = F(x);
        double fy = F(y);
        double fz = F(z);

        l = (116.0 * fy) - 16.0;
        a = 500.0 * (fx - fy);
        bStar = 200.0 * (fy - fz);
    }

    internal static double ComputeCiede2000(
        double l1, double a1, double b1,
        double l2, double a2, double b2,
        bool chromaOnly)
    {
        if (chromaOnly)
        {
            double lm = 0.5 * (l1 + l2);
            l1 = lm;
            l2 = lm;
        }

        const double deg2Rad = Math.PI / 180.0;
        const double rad2Deg = 180.0 / Math.PI;
        const double pow25To7 = 6103515625.0; // 25^7

        double c1 = Math.Sqrt(a1 * a1 + b1 * b1);
        double c2 = Math.Sqrt(a2 * a2 + b2 * b2);
        double cBar = 0.5 * (c1 + c2);
        double cBar7 = Math.Pow(cBar, 7.0);
        double g = 0.5 * (1.0 - Math.Sqrt(cBar7 / (cBar7 + pow25To7)));

        double a1p = (1.0 + g) * a1;
        double a2p = (1.0 + g) * a2;
        double c1p = Math.Sqrt(a1p * a1p + b1 * b1);
        double c2p = Math.Sqrt(a2p * a2p + b2 * b2);

        static double HueAngle(double ap, double bp)
        {
            if (ap == 0.0 && bp == 0.0) return 0.0;
            double h = Math.Atan2(bp, ap) * rad2Deg;
            return h < 0.0 ? h + 360.0 : h;
        }

        double h1p = HueAngle(a1p, b1);
        double h2p = HueAngle(a2p, b2);

        double dLp = l2 - l1;
        double dCp = c2p - c1p;

        double dhp;
        double cProd = c1p * c2p;
        if (cProd == 0.0)
        {
            dhp = 0.0;
        }
        else
        {
            double dh = h2p - h1p;
            if (Math.Abs(dh) <= 180.0) dhp = dh;
            else if (dh > 180.0) dhp = dh - 360.0;
            else dhp = dh + 360.0;
        }

        double dHp = 2.0 * Math.Sqrt(cProd) * Math.Sin(0.5 * dhp * deg2Rad);
        double lBarP = 0.5 * (l1 + l2);
        double cBarP = 0.5 * (c1p + c2p);

        double hBarP;
        if (cProd == 0.0)
        {
            hBarP = h1p + h2p;
        }
        else if (Math.Abs(h1p - h2p) <= 180.0)
        {
            hBarP = 0.5 * (h1p + h2p);
        }
        else if (h1p + h2p < 360.0)
        {
            hBarP = 0.5 * (h1p + h2p + 360.0);
        }
        else
        {
            hBarP = 0.5 * (h1p + h2p - 360.0);
        }

        double t = 1.0
            - 0.17 * Math.Cos((hBarP - 30.0) * deg2Rad)
            + 0.24 * Math.Cos((2.0 * hBarP) * deg2Rad)
            + 0.32 * Math.Cos((3.0 * hBarP + 6.0) * deg2Rad)
            - 0.20 * Math.Cos((4.0 * hBarP - 63.0) * deg2Rad);

        double dTheta = 30.0 * Math.Exp(-Math.Pow((hBarP - 275.0) / 25.0, 2.0));
        double cBarP7 = Math.Pow(cBarP, 7.0);
        double rC = 2.0 * Math.Sqrt(cBarP7 / (cBarP7 + pow25To7));

        double lm50Sq = (lBarP - 50.0) * (lBarP - 50.0);
        double sL = 1.0 + (0.015 * lm50Sq) / Math.Sqrt(20.0 + lm50Sq);
        double sC = 1.0 + 0.045 * cBarP;
        double sH = 1.0 + 0.015 * cBarP * t;
        double rT = -Math.Sin(2.0 * dTheta * deg2Rad) * rC;

        double termL = dLp / sL;
        double termC = dCp / sC;
        double termH = dHp / sH;
        double sum = (termL * termL) + (termC * termC) + (termH * termH) + (rT * termC * termH);
        return sum > 0.0 ? Math.Sqrt(sum) : 0.0;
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
                sb.Append($" | ColorSSIM: {d.Ssim:F4} | LumSSIM: {d.LuminanceSsim:F4} | MeanΔE00: {d.MeanDeltaE:F2} | MaxChromaΔE00: {d.MaxBlockChromaDeltaE:F2} | Diff: {d.DiffPixels}/{d.TotalPixels} ({d.DiffPixelRatio * 100.0:F2}%) | MaxDelta: {d.MaxChannelDelta}");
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
