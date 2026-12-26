using MaterialColorUtilities.ColorAppearance;
using MaterialColorUtilities.Quantize;

namespace Musebase.Core.Palette;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";
}

public readonly record struct CoverReadingPalette(RgbColor Background, RgbColor Subdued);

/// <summary>
/// 跨平台（Windows &amp; Android 共用）专辑封面动态取色核心。
/// 基于 Celebi 量化聚类、CIEDE2000 与同色相阴影合并、黑白/微影调去噪、
/// 素底高色度主视觉跃迁（排除人物肤色与 1%~2.5% 边角小标）及分色相明暗可读性校准。
/// 为消除不同缩略图分辨率 / 聚类数造成的边界翻色，对多组 Celebi 聚类数分别取色后取感知色差中位（medoid）结果。
/// </summary>
public static class CoverPaletteExtractor
{
    public static readonly RgbColor DefaultBackground = new(28, 28, 30);
    public static readonly RgbColor DefaultSubdued = new(164, 164, 165);

    private sealed class MutableCluster
    {
        public double Weight;
        public double R;
        public double G;
        public double B;
    }

    private readonly record struct LabColor(double L, double A, double B);

    private readonly record struct SwatchNode(
        RgbColor Color,
        double Share,
        double Hue,
        double Saturation,
        double Lightness,
        double HslChroma,
        double HctChroma);

    /// <summary>
    /// 从 BGRA32 字节缓冲区（每像素 4 字节：B, G, R, A，建议缩放至最长边 ≤ 64）提取歌词页背景色与待唱行颜色。
    /// </summary>
    public static CoverReadingPalette ExtractFromBgra32(ReadOnlySpan<byte> bgraPixels, int maxColors = 20,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (bgraPixels.Length < 4)
            return new CoverReadingPalette(DefaultBackground, DefaultSubdued);

        int pixelCount = bgraPixels.Length / 4;
        var opaquePixels = new List<uint>(pixelCount);
        var colorAlphaWeights = new Dictionary<uint, double>();
        double totalVisibleWeight = 0.0;
        double weightedLightSum = 0.0;

        for (int i = 0; i <= bgraPixels.Length - 4; i += 4)
        {
            byte a = bgraPixels[i + 3];
            if (a == 0) continue;
            byte r = bgraPixels[i + 2];
            byte g = bgraPixels[i + 1];
            byte b = bgraPixels[i];
            AccumulatePixel(r, g, b, a, opaquePixels, colorAlphaWeights, ref totalVisibleWeight, ref weightedLightSum);
        }

        return ExtractEnsemble(opaquePixels, colorAlphaWeights, totalVisibleWeight, weightedLightSum, maxColors, cancellationToken);
    }

    /// <summary>
    /// 从 ARGB32 整型数组（每像素 <c>0xAARRGGBB</c>，供 Android <c>Bitmap.GetPixels</c> 直接调用）提取歌词页配色。
    /// 与 <see cref="ExtractFromBgra32"/> 对相同输入像素返回完全一致的 RGB 色值。
    /// </summary>
    public static CoverReadingPalette ExtractFromArgb32(ReadOnlySpan<int> argbPixels, int maxColors = 20,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (argbPixels.IsEmpty)
            return new CoverReadingPalette(DefaultBackground, DefaultSubdued);

        var opaquePixels = new List<uint>(argbPixels.Length);
        var colorAlphaWeights = new Dictionary<uint, double>();
        double totalVisibleWeight = 0.0;
        double weightedLightSum = 0.0;

        foreach (int px in argbPixels)
        {
            byte a = (byte)((px >> 24) & 0xFF);
            if (a == 0) continue;
            byte r = (byte)((px >> 16) & 0xFF);
            byte g = (byte)((px >> 8) & 0xFF);
            byte b = (byte)(px & 0xFF);
            AccumulatePixel(r, g, b, a, opaquePixels, colorAlphaWeights, ref totalVisibleWeight, ref weightedLightSum);
        }

        return ExtractEnsemble(opaquePixels, colorAlphaWeights, totalVisibleWeight, weightedLightSum, maxColors, cancellationToken);
    }

    // 多聚类数集成：K 值以调用方 maxColors 为中心，覆盖 16~32，取与其余结果感知色差总和最小的结果
    private static readonly int[] EnsembleOffsets = [0, -4, 4, 8, 12];

    private static CoverReadingPalette ExtractEnsemble(
        List<uint> opaquePixels,
        Dictionary<uint, double> colorAlphaWeights,
        double totalVisibleWeight,
        double weightedLightSum,
        int maxColors, CancellationToken cancellationToken)
    {
        if (opaquePixels.Count == 0) return new(DefaultBackground, DefaultSubdued);
        if (MeasureDominantColor(colorAlphaWeights, totalVisibleWeight) is not { } anchor)
            return new(DefaultBackground, DefaultSubdued);
        var pixels = opaquePixels.ToArray();
        int baseK = Math.Clamp(maxColors, 8, 64);
        var results = new List<RgbColor>(EnsembleOffsets.Length);
        foreach (int off in EnsembleOffsets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int k = Math.Max(4, baseK + off);
            results.Add(ExtractCore(pixels, colorAlphaWeights, totalVisibleWeight, weightedLightSum, anchor, k));
        }

        var labs = results.Select(ToLab).ToArray();
        int bestIdx = 0;
        double bestSum = double.PositiveInfinity;
        for (int i = 0; i < results.Count; i++)
        {
            double sum = 0.0;
            for (int j = 0; j < results.Count; j++)
                if (i != j) sum += DeltaE2000(labs[i], labs[j]);
            // 严格小于：并列时保留更靠前（以 maxColors 为中心）的结果，保证确定性
            if (sum < bestSum - 1e-9)
            {
                bestSum = sum;
                bestIdx = i;
            }
        }
        var background = results[bestIdx];
        return new(background, BuildSubdued(background));
    }

    private static void AccumulatePixel(
        byte r, byte g, byte b, byte a,
        List<uint> opaquePixels,
        Dictionary<uint, double> colorAlphaWeights,
        ref double totalVisibleWeight,
        ref double weightedLightSum)
    {
        double w = a / 255.0;
        uint argb = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
        opaquePixels.Add(argb);
        colorAlphaWeights[argb] = colorAlphaWeights.TryGetValue(argb, out var prev) ? prev + w : w;
        totalVisibleWeight += w;

        var (_, _, l) = ToHsl(r, g, b);
        weightedLightSum += w * l;
    }

    // Measure the visible color mass before quantization. Adjacent hue bands
    // overlap so small JPEG decoding differences cannot move a whole swatch
    // across a bucket boundary.
    private static SwatchNode? MeasureDominantColor(Dictionary<uint, double> weights, double totalWeight)
    {
        var support = new (double Area, double Weight, double R, double G, double B)[36];
        foreach (var (pixel, alpha) in weights)
        {
            var (hue, saturation, lightness) = ToHsl((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel);
            double chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
            if (chroma <= 0.04) continue;
            double weight = alpha * (chroma - 0.04) / totalWeight
                * SmoothStep(0.025, 0.085, lightness) * SmoothStep(0.025, 0.085, 1 - lightness);
            // 10° spacing with a triangular 40° radius, wrapping at red.
            int center = (int)(hue / 10);
            for (int i = center - 3; i <= center + 4; i++)
            {
                ref var band = ref support[(i + 36) % 36];
                double overlap = 1 - Math.Abs(hue - 10 * i) / 40;
                double contribution = weight * overlap;
                band.Area += alpha * overlap / totalWeight;
                band.Weight += contribution;
                band.R += contribution * ((pixel >> 16) & 255);
                band.G += contribution * ((pixel >> 8) & 255);
                band.B += contribution * (pixel & 255);
            }
        }
        var peak = support.MaxBy(b => b.Weight)!;
        // Require both sufficient coverage and chroma. A small logo can have
        // high chroma, while a broad, almost neutral tint can have high area.
        if (peak.Area < 0.032 || peak.Weight < 0.014) return null;
        var color = new RgbColor((byte)Math.Round(peak.R / peak.Weight),
            (byte)Math.Round(peak.G / peak.Weight), (byte)Math.Round(peak.B / peak.Weight));
        return MakeSwatchFromColor(color, peak.Area);
    }

    private static RgbColor ExtractCore(
        uint[] opaquePixels,
        Dictionary<uint, double> colorAlphaWeights,
        double totalVisibleWeight,
        double weightedLightSum,
        SwatchNode anchor,
        int maxColors)
    {
        double coverMeanLightness = weightedLightSum / totalVisibleWeight;

        // 1. Celebi 确定性聚类，并将半透明像素权重精确归并至最近质心
        var rawQuantized = QuantizerCelebi.Quantize(opaquePixels, (uint)maxColors);
        var centroids = rawQuantized.Keys.OrderBy(k => k).ToArray();
        var nodes = new List<MutableCluster>(centroids.Length);
        foreach (uint c in centroids)
        {
            nodes.Add(new MutableCluster
            {
                R = (c >> 16) & 0xFF,
                G = (c >> 8) & 0xFF,
                B = c & 0xFF,
                Weight = 0.0,
            });
        }

        foreach (var (argb, alphaWeight) in colorAlphaWeights)
        {
            double pr = (argb >> 16) & 0xFF;
            double pg = (argb >> 8) & 0xFF;
            double pb = argb & 0xFF;
            int bestIdx = 0;
            double bestDist = double.PositiveInfinity;
            for (int c = 0; c < nodes.Count; c++)
            {
                double dr = pr - nodes[c].R;
                double dg = pg - nodes[c].G;
                double db = pb - nodes[c].B;
                double d = dr * dr + dg * dg + db * db;
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = c;
                }
            }
            nodes[bestIdx].Weight += alphaWeight;
        }
        nodes.RemoveAll(n => n.Weight <= 1e-9);

        MergeSimilarColors(nodes);

        // 3. 第二轮合并：先以宽松门限 (0.024) 聚合同一色相的明暗阴影面（避免深色背景面被拆碎），随后再做感知彩色门控
        var preChromatic = new List<SwatchNode>();
        foreach (var n in nodes.OrderByDescending(x => x.Weight))
        {
            var sw = MakeSwatch(n, totalVisibleWeight);
            if (sw.HslChroma >= 0.024 && sw.Lightness is >= 0.045 and <= 0.955)
                preChromatic.Add(sw);
        }

        var consolidated = new List<SwatchNode>();
        foreach (var sw in preChromatic.OrderByDescending(s => s.Share))
        {
            int matchIdx = -1;
            for (int i = 0; i < consolidated.Count; i++)
            {
                var ex = consolidated[i];
                if (CircularHueDiff(ex.Hue, sw.Hue) <= 18.0
                    && Math.Abs(ex.Lightness - sw.Lightness) <= 0.28
                    && Math.Abs(ex.Saturation - sw.Saturation) <= 0.24)
                {
                    matchIdx = i;
                    break;
                }
            }
            if (matchIdx < 0)
            {
                consolidated.Add(sw);
            }
            else
            {
                var ex = consolidated[matchIdx];
                double totalShare = ex.Share + sw.Share;
                double wEx = ex.Share * (0.35 + 0.65 * ex.HslChroma);
                double wSw = sw.Share * (0.35 + 0.65 * sw.HslChroma);
                double wSum = Math.Max(1e-9, wEx + wSw);
                double radEx = ex.Hue * Math.PI / 180.0;
                double radSw = sw.Hue * Math.PI / 180.0;
                double mergedHue = (Math.Atan2(
                    wEx * Math.Sin(radEx) + wSw * Math.Sin(radSw),
                    wEx * Math.Cos(radEx) + wSw * Math.Cos(radSw)) * 180.0 / Math.PI + 360.0) % 360.0;
                double mergedSat = (ex.Saturation * wEx + sw.Saturation * wSw) / wSum;
                double mergedLight = (ex.Lightness * ex.Share + sw.Lightness * sw.Share) / totalShare;
                consolidated[matchIdx] = MakeSwatchFromColor(FromHsl(mergedHue, mergedSat, mergedLight), totalShare);
            }
        }

        // 4. 黑白/双色调摄影与微弱阴影过滤：
        // - 基础彩色门限：HSL Chroma >= 0.056、Sat >= 0.070、CAM16 HCT Chroma >= 5.2
        // - 极弱色调 (HSL Chroma < 0.085 && HCT Chroma < 11) 必须占据 >= 18% 大面积才视为低饱和主题色，避免黑白封面局部阴影偏色
        var candidates = consolidated
            .Where(c => c.HslChroma >= 0.056 && c.Saturation >= 0.070 && c.HctChroma >= 5.2)
            .Where(c => !(c.HslChroma < 0.085 && c.HctChroma < 11.0 && c.Share < 0.18))
            .Where(c => !(c.Share < 0.06 && c.HslChroma < 0.14))
            .ToList();

        double chromaticTotalShare = candidates.Sum(c => c.Share);
        if (chromaticTotalShare < 0.030)
            return MapTone(anchor, coverMeanLightness);

        // 5. 大面积主体氛围选色
        SwatchNode? dominant = null;
        double bestDomScore = double.NegativeInfinity;
        foreach (var c in candidates)
        {
            if (c.Share < 0.032) continue;
            double areaTerm = Math.Pow(c.Share, 0.65) * SmoothStep(0.028, 0.082, c.Share);
            double normChroma = Math.Min(c.HslChroma, 0.78) / 0.78;
            double vividTerm = 0.28 + 0.72 * Math.Pow(normChroma, 0.65);
            double toneTerm = 0.84 + 0.16 * Math.Clamp(1.0 - Math.Abs(c.Lightness - 0.46) / 0.48, 0.0, 1.0);
            double sc = areaTerm * vividTerm * toneTerm;
            if (sc > bestDomScore)
            {
                bestDomScore = sc;
                dominant = c;
            }
        }

        if (dominant is not { } dom)
            return MapTone(anchor, coverMeanLightness);

        // 6. 素底 / 同冷暖色系鲜艳主视觉跃迁：
        // 当大面积底色偏灰/素淡 (HctChroma < 22) 且存在占比 >= 3.2%、高色度 (HctChroma >= 36, Sat >= 0.48) 的设计焦点色时：
        // - 优先选择与主导底色同色系 (色相差 <= 45°) 且明暗沉稳 (L ∈ [0.17, 0.55]) 的鲜艳色块
        //   （如 How Sweet：保留冷藏青底色对应的翠绿外套蓝绿调，同时避开顶栏亮红文字）；
        // - 否则仅在不存在另一组异色相 (> 45°, Share >= 3.2%, HctChroma >= 24) 竞争鲜艳色时才允许跨色相跃迁。
        SwatchNode winner = dom;
        if (dom.HctChroma < 22.0)
        {
            var focalPool = candidates
                .Where(c => c.Share >= 0.032 && c.HctChroma >= 36.0 && c.Saturation >= 0.48 && c.HctChroma >= dom.HctChroma * 1.75)
                .OrderByDescending(c => Math.Pow(c.Share, 0.25) * c.HctChroma)
                .ToList();

            var sameHueFocal = focalPool
                .FirstOrDefault(c => CircularHueDiff(dom.Hue, c.Hue) <= 45.0 && c.Lightness is >= 0.17 and <= 0.55);

            if (sameHueFocal.Share > 0)
            {
                winner = sameHueFocal;
            }
            else if (focalPool.Count > 0)
            {
                var focal = focalPool[0];
                bool hasCompetingVividHue = candidates.Any(o =>
                    CircularHueDiff(o.Hue, focal.Hue) > 45.0
                    && o.Share >= 0.032
                    && o.HctChroma >= 24.0);

                if (!hasCompetingVividHue)
                    winner = focal;
            }
        }

        // Preserve a vivid focal accent on a muted background. For competing
        // swatches, progressively favor the unquantized color as hues diverge.
        if (winner == dom || anchor.HctChroma >= 22)
        {
            double distance = CircularHueDiff(winner.Hue, anchor.Hue);
            double amount = SmoothStep(5, 30, distance);
            if (amount > 0)
                winner = MakeSwatchFromColor(BlendColor(winner.Color, anchor.Color, amount), winner.Share);
        }
        return MapTone(winner, coverMeanLightness);
    }

    private static RgbColor MapTone(SwatchNode winner, double coverMeanLightness)
    {
        // 7. 分色相感知明度、饱和度与可读性映射（v2 校准：沉稳耐看、无刺眼荧光，黄/金保持通透不发暗绿）
        const double satScale = 1.10;
        double targetSat = winner.Saturation < 0.20
            ? Math.Clamp((0.04 + winner.Saturation * 1.08) * satScale, 0.08, 0.30)
            : Math.Clamp((winner.Saturation * 1.05 + 0.05) * satScale, 0.24, 0.86);

        if (winner.Hue is >= 62.0 and <= 155.0)
            targetSat = Math.Min(targetSat, 0.80);

        if (targetSat >= 0.25)
            targetSat = Math.Min(0.86, targetSat * 1.04);

        bool isYellowGold = winner.Hue is >= 32.0 and <= 56.0 && winner.Saturation >= 0.55;
        const double minLum = 0.044;
        double maxLum = isYellowGold ? 0.125 : 0.115;

        double effLight = 0.70 * winner.Lightness + 0.30 * coverMeanLightness;
        double normPos = Math.Clamp(0.12 + 0.95 * effLight + 0.10 * winner.HslChroma, 0.0, 1.0);
        if (winner.Hue is >= 32.0 and <= 56.0 && winner.Saturation >= 0.60)
            normPos = Math.Clamp(normPos + 0.16, 0.0, 1.0);

        // Map the original tone once, before rounding to RGB. Compress the
        // midtones smoothly while retaining the full range for light covers.
        double targetLum = minLum + (maxLum - minLum) * Math.Pow(normPos, 1.25);

        byte maxAllowedChannel = 235;
        if (winner.Lightness < 0.36)
        {
            if (winner.Hue < 16.0 || winner.Hue > 335.0)
                maxAllowedChannel = 160;
            else if (winner.Hue is >= 215.0 and <= 265.0)
                maxAllowedChannel = 176;
        }

        double lo = FindLightness(winner.Hue, targetSat, targetLum, maxAllowedChannel);
        var bg = FromHsl(winner.Hue, targetSat, lo);
        while (WhiteContrast(bg) < 5.5 && lo > 0.04)
        {
            lo -= 0.005;
            bg = FromHsl(winner.Hue, targetSat, lo);
        }
        return bg;
    }

    private static double FindLightness(double hue, double saturation, double targetLum, byte maxAllowedChannel)
    {
        double lo = 0.02, hi = 0.80;
        for (int i = 0; i < 14; i++)
        {
            double mid = 0.5 * (lo + hi);
            var probe = FromHsl(hue, saturation, mid);
            byte maxCh = Math.Max(probe.R, Math.Max(probe.G, probe.B));
            if (RelativeLuminance(probe) < targetLum && maxCh <= maxAllowedChannel)
                lo = mid;
            else
                hi = mid;
        }

        return lo;
    }

    // 每次合并只改变一个质心。保留原索引及遍历顺序，等距时仍取最后一对。
    private static void MergeSimilarColors(List<MutableCluster> nodes)
    {
        if (nodes.Count < 2) return;
        static LabColor Lab(MutableCluster n) =>
            ToLab(new((byte)Math.Round(n.R), (byte)Math.Round(n.G), (byte)Math.Round(n.B)));

        var labs = nodes.Select(Lab).ToArray();
        var distances = new double[nodes.Count, nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
            for (int j = i + 1; j < nodes.Count; j++)
                distances[i, j] = DeltaE2000(labs[i], labs[j]);

        while (true)
        {
            int left = -1, right = -1;
            double best = 8.5;
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].Weight == 0) continue;
                for (int j = i + 1; j < nodes.Count; j++)
                {
                    if (nodes[j].Weight == 0 || distances[i, j] > best) continue;
                    best = distances[i, j];
                    left = i;
                    right = j;
                }
            }
            if (left < 0) break;
            var a = nodes[left];
            var b = nodes[right];
            double weight = a.Weight + b.Weight;
            a.R = (a.R * a.Weight + b.R * b.Weight) / weight;
            a.G = (a.G * a.Weight + b.G * b.Weight) / weight;
            a.B = (a.B * a.Weight + b.B * b.Weight) / weight;
            a.Weight = weight;
            b.Weight = 0;
            labs[left] = Lab(a);
            for (int i = 0; i < nodes.Count; i++)
            {
                if (i == left || nodes[i].Weight == 0) continue;
                int lo = Math.Min(i, left), hi = Math.Max(i, left);
                distances[lo, hi] = DeltaE2000(labs[lo], labs[hi]);
            }
        }
        nodes.RemoveAll(n => n.Weight == 0);
    }

    public static RgbColor BuildSubdued(RgbColor bg, double minContrast = 4.55)
    {
        double bgLum = RelativeLuminance(bg);
        double minSubduedLum = (bgLum + 0.05) * minContrast - 0.05;
        double tint = 0.60;
        var white = new RgbColor(255, 255, 255);
        var subdued = BlendColor(bg, white, tint);
        while (tint < 0.96 && RelativeLuminance(subdued) < minSubduedLum)
        {
            tint += 0.01;
            subdued = BlendColor(bg, white, tint);
        }
        return subdued;
    }

    public static double RelativeLuminance(RgbColor c)
    {
        static double Linearize(byte ch)
        {
            double v = ch / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
    }

    public static double WhiteContrast(RgbColor bg) =>
        1.05 / (RelativeLuminance(bg) + 0.05);

    public static double PairContrast(RgbColor fg, RgbColor bg)
    {
        double l1 = RelativeLuminance(fg);
        double l2 = RelativeLuminance(bg);
        var (hi, lo) = l1 >= l2 ? (l1, l2) : (l2, l1);
        return (hi + 0.05) / (lo + 0.05);
    }

    public static RgbColor BlendColor(RgbColor from, RgbColor to, double amount)
    {
        double t = Math.Clamp(amount, 0.0, 1.0);
        return new RgbColor(
            (byte)Math.Round(from.R + (to.R - from.R) * t),
            (byte)Math.Round(from.G + (to.G - from.G) * t),
            (byte)Math.Round(from.B + (to.B - from.B) * t));
    }

    private static SwatchNode MakeSwatch(MutableCluster n, double totalWeight)
    {
        var color = new RgbColor(
            (byte)Math.Clamp(Math.Round(n.R), 0, 255),
            (byte)Math.Clamp(Math.Round(n.G), 0, 255),
            (byte)Math.Clamp(Math.Round(n.B), 0, 255));
        return MakeSwatchFromColor(color, n.Weight / totalWeight);
    }

    private static SwatchNode MakeSwatchFromColor(RgbColor color, double share)
    {
        var (h, s, l) = ToHsl(color.R, color.G, color.B);
        double hslChroma = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        uint argb = 0xFF000000u | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        var hct = Hct.FromInt(argb);
        return new SwatchNode(color, share, h, s, l, hslChroma, hct.Chroma);
    }

    private static LabColor ToLab(RgbColor c)
    {
        static double Lin(byte ch)
        {
            double v = ch / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        double x = (0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047;
        double y = (0.2126729 * r + 0.7151522 * g + 0.0721750 * b) / 1.00000;
        double z = (0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883;

        static double F(double t) => t > 0.008856451679 ? Math.Cbrt(t) : 7.787037037 * t + 16.0 / 116.0;
        double fx = F(x), fy = F(y), fz = F(z);
        return new LabColor(116.0 * fy - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz));
    }

    private static double DeltaE2000(LabColor lab1, LabColor lab2)
    {
        const double deg2Rad = Math.PI / 180.0;
        const double rad2Deg = 180.0 / Math.PI;

        double l1 = lab1.L, a1 = lab1.A, b1 = lab1.B;
        double l2 = lab2.L, a2 = lab2.A, b2 = lab2.B;

        double c1 = Math.Sqrt(a1 * a1 + b1 * b1);
        double c2 = Math.Sqrt(a2 * a2 + b2 * b2);
        double cBar = 0.5 * (c1 + c2);
        double cBar7 = Math.Pow(cBar, 7.0);
        double g = 0.5 * (1.0 - Math.Sqrt(cBar7 / (cBar7 + 6103515625.0)));

        double a1p = (1.0 + g) * a1;
        double a2p = (1.0 + g) * a2;
        double c1p = Math.Sqrt(a1p * a1p + b1 * b1);
        double c2p = Math.Sqrt(a2p * a2p + b2 * b2);

        static double HueAngle(double ap, double b)
        {
            if (ap == 0.0 && b == 0.0) return 0.0;
            double h = Math.Atan2(b, ap) * rad2Deg;
            return h < 0.0 ? h + 360.0 : h;
        }

        double h1p = HueAngle(a1p, b1);
        double h2p = HueAngle(a2p, b2);

        double dLp = l2 - l1;
        double dCp = c2p - c1p;

        double dhp;
        if (c1p * c2p == 0.0) dhp = 0.0;
        else if (Math.Abs(h2p - h1p) <= 180.0) dhp = h2p - h1p;
        else if (h2p - h1p > 180.0) dhp = h2p - h1p - 360.0;
        else dhp = h2p - h1p + 360.0;

        double dHp = 2.0 * Math.Sqrt(c1p * c2p) * Math.Sin(0.5 * dhp * deg2Rad);

        double lBarP = 0.5 * (l1 + l2);
        double cBarP = 0.5 * (c1p + c2p);

        double hBarP;
        if (c1p * c2p == 0.0) hBarP = h1p + h2p;
        else if (Math.Abs(h1p - h2p) <= 180.0) hBarP = 0.5 * (h1p + h2p);
        else if (h1p + h2p < 360.0) hBarP = 0.5 * (h1p + h2p + 360.0);
        else hBarP = 0.5 * (h1p + h2p - 360.0);

        double t = 1.0
            - 0.17 * Math.Cos((hBarP - 30.0) * deg2Rad)
            + 0.24 * Math.Cos((2.0 * hBarP) * deg2Rad)
            + 0.32 * Math.Cos((3.0 * hBarP + 6.0) * deg2Rad)
            - 0.20 * Math.Cos((4.0 * hBarP - 63.0) * deg2Rad);

        double dTheta = 30.0 * Math.Exp(-Math.Pow((hBarP - 275.0) / 25.0, 2.0));
        double cBarP7 = Math.Pow(cBarP, 7.0);
        double rC = 2.0 * Math.Sqrt(cBarP7 / (cBarP7 + 6103515625.0));

        double lTerm = lBarP - 50.0;
        double sL = 1.0 + (0.015 * lTerm * lTerm) / Math.Sqrt(20.0 + lTerm * lTerm);
        double sC = 1.0 + 0.045 * cBarP;
        double sH = 1.0 + 0.015 * cBarP * t;
        double rT = -Math.Sin(2.0 * dTheta * deg2Rad) * rC;

        double kl = dLp / sL;
        double kc = dCp / sC;
        double kh = dHp / sH;
        return Math.Sqrt(kl * kl + kc * kc + kh * kh + rT * kc * kh);
    }

    private static double CircularHueDiff(double h1, double h2)
    {
        double d = Math.Abs(h1 - h2) % 360.0;
        return d > 180.0 ? 360.0 - d : d;
    }

    private static double SmoothStep(double edge0, double edge1, double x)
    {
        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    public static (double Hue, double Saturation, double Lightness) ToHsl(byte r, byte g, byte b)
    {
        double red = r / 255.0, green = g / 255.0, blue = b / 255.0;
        double max = Math.Max(red, Math.Max(green, blue));
        double min = Math.Min(red, Math.Min(green, blue));
        double l = 0.5 * (max + min);
        double d = max - min;
        if (d == 0.0) return (0.0, 0.0, l);
        double h = max == red ? (green - blue) / d
            : max == green ? (blue - red) / d + 2.0
            : (red - green) / d + 4.0;
        return ((h * 60.0 + 360.0) % 360.0, d / (1.0 - Math.Abs(2.0 * l - 1.0)), l);
    }

    public static RgbColor FromHsl(double hue, double saturation, double lightness)
    {
        double chroma = (1.0 - Math.Abs(2.0 * lightness - 1.0)) * saturation;
        double section = ((hue % 360.0) + 360.0) % 360.0 / 60.0;
        double mid = chroma * (1.0 - Math.Abs(section % 2.0 - 1.0));
        var (r, g, b) = (int)section switch
        {
            0 => (chroma, mid, 0.0),
            1 => (mid, chroma, 0.0),
            2 => (0.0, chroma, mid),
            3 => (0.0, mid, chroma),
            4 => (mid, 0.0, chroma),
            _ => (chroma, 0.0, mid),
        };
        double offset = lightness - 0.5 * chroma;
        return new RgbColor(
            (byte)Math.Clamp(Math.Round((r + offset) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g + offset) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b + offset) * 255.0), 0, 255));
    }
}
