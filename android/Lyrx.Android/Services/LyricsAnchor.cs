namespace Musebase.Android.Services;

internal readonly record struct AnchorObstacle(int Left, int Top, int Right, int Bottom)
{
    internal bool Overlaps(int x, int width, int gap) => Right + gap > x && Left - gap < x + width;
}

internal enum SmartStage { Hidden, Bilingual, Original, Compact, StatusBar }

internal readonly record struct SmartPlacement(SmartStage Stage, int X, int Y, int Width, int Height);

// All coordinates are screen pixels. Measure the actual Android font and padding for
// each candidate; the selected profile is temporary and never edits saved settings.
internal sealed record SmartArea(int Left, int Top, int Right, int Bottom,
    int Header, bool HasHeader, int Limit, float Density)
{
    private int Dp(int value) => (int)MathF.Round(value * Density);

    internal SmartPlacement Choose(IReadOnlyList<AnchorObstacle> obstacles, int? previous,
        bool bilingual, StatusBarLyricsOptions? fallback, Func<SmartStage, int, int> measure)
    {
        int gap = Dp(4), available = Right - Left;
        int wide = Math.Min(Dp(360), available - 2 * gap);
        if (wide < Dp(120) || Bottom <= Top) return default;

        SmartPlacement Try(SmartStage stage, int width)
        {
            int x = Left + (available - width) / 2;
            int height = measure(stage, width);
            var y = LyricsAnchor.Place(obstacles, x, width, Top, Header, Limit, gap,
                height, Dp(72), previous, HasHeader);
            return y.HasValue ? new(stage, x, y.Value, width, height) : default;
        }

        if (bilingual && Try(SmartStage.Bilingual, wide) is { Stage: SmartStage.Bilingual } both)
            return both;
        foreach (var stage in SingleLineStages)
        {
            var full = Try(stage, wide);
            if (full.Stage != SmartStage.Hidden) return full;
            int narrow = Dp(stage == SmartStage.Original ? 280 : 200);
            if (narrow >= wide) continue;
            var slim = Try(stage, narrow);
            if (slim.Stage != SmartStage.Hidden) return slim;
        }

        // The explicitly configured status strip can overlap underlying content,
        // just like manual status mode. Never place it outside the safe window.
        if (fallback == null) return default;
        var (offset, width) = fallback.Place(available, Density);
        int y = Top + Dp(fallback.GapDp);
        int h = measure(SmartStage.StatusBar, width);
        return y + h <= Bottom ? new(SmartStage.StatusBar, Left + offset, y, width, h) : default;
    }

    private static readonly SmartStage[] SingleLineStages = [SmartStage.Original, SmartStage.Compact];
}

internal static class LyricsAnchor
{
    internal static int? Place(IReadOnlyList<AnchorObstacle> obstacles, int x, int width,
        int top, int header, int limit, int gap, int height, int maxDrop, int? previous, bool hasHeader)
    {
        // Don't chase gaps deep in the content (e.g. between a title and an
        // animated canvas). Prefer a shorter line near the toolbar instead.
        int start = Math.Max(top, header) + gap;
        var below = Find(obstacles, x, width, start, Math.Min(limit, start + maxDrop + height),
            gap, height, previous);
        if (below != null || !hasHeader) return below;
        return Find(obstacles, x, width, top + gap, Math.Min(limit, header), gap, height, previous);
    }

    // Obstacles are sorted once per accessibility snapshot, not for each lyric line.
    internal static int? Find(IReadOnlyList<AnchorObstacle> obstacles, int x, int width,
        int start, int limit, int gap, int height, int? preferredY)
    {
        if (preferredY is { } previous && previous >= start && previous + height <= limit
            && !obstacles.Any(rect => rect.Overlaps(x, width, gap)
                && rect.Bottom + gap > previous && rect.Top - gap < previous + height))
            return previous;

        var y = start;
        foreach (var rect in obstacles)
        {
            if (!rect.Overlaps(x, width, gap) || rect.Bottom + gap <= y) continue;
            if (rect.Top - gap >= y + height) break;
            y = rect.Bottom + gap;
        }
        return y + height <= limit ? y : null;
    }
}
