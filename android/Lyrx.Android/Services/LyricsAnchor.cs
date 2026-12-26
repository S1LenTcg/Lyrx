namespace Musebase.Android.Services;

internal readonly record struct AnchorObstacle(int Left, int Top, int Right, int Bottom, bool IsTextInput = false)
{
    internal bool Overlaps(int x, int width, int gap) => Right + gap > x && Left - gap < x + width;
}

internal enum SmartStage { Hidden, Bilingual, Original, Compact, StatusBar }

internal readonly record struct SmartPlacement(SmartStage Stage, int X, int Y, int Width, int Height);

// Scrolling lists repeatedly expose and cover the same small gap. Leave an
// obstructed slot immediately, but require a stable gap before expanding again.
internal sealed class SmartPlacementStability
{
    private const int SettleMs = 420;
    // Recovering from the strip changes both the position and the number of
    // rows. Allow more than two 250 ms accessibility samples to settle.
    private const int StripSettleMs = 650;
    // WeChat can hold a displaced list for two seconds across multiple pulls.
    // Only delay expansion from a safe strip in the same scrolling window.
    private const int ListStripSettleMs = 2500;
    private SmartPlacement? _candidate;
    private long _since;

    internal int DelayMs { get; private set; }

    internal SmartPlacement Resolve(SmartPlacement previous, SmartPlacement next, bool canRetain, long now,
        long? lastScroll = null, bool listWindow = false)
    {
        if (canRetain && next != previous)
        {
            if (_candidate != next)
            {
                _candidate = next;
                _since = now;
            }
            // A pulled list can expose a stable-looking gap even as the finger
            // keeps moving. Do not promote until scrolling in this window settles.
            if (lastScroll is { } scroll && scroll > _since) _since = Math.Min(now, scroll);
            var delay = previous.Stage != SmartStage.StatusBar ? SettleMs
                : listWindow ? ListStripSettleMs : StripSettleMs;
            if (now - _since < delay)
            {
                DelayMs = delay - (int)(now - _since);
                return previous;
            }
        }
        Reset();
        return next;
    }

    internal void Reset()
    {
        _candidate = null;
        DelayMs = 0;
    }
}

internal readonly record struct AnchorMotion(float From, int DurationMs, bool Reveal)
{
    internal static AnchorMotion Plan(float currentY, SmartPlacement target, SmartArea area,
        IReadOnlyList<AnchorObstacle> obstacles, bool enabled)
    {
        var (stage, x, y, width, height) = target;
        var distance = Math.Abs(currentY - y) / area.Density;
        if (!enabled || distance < 2 || stage == SmartStage.Hidden)
            return new(y, 0, false);

        int gap = (int)MathF.Round(4 * area.Density);
        var top = Math.Min(currentY, y);
        var bottom = Math.Max(currentY, y) + height;
        // The destination can be above the toolbar too. Never slide through it
        // or draw across the new page's controls, even on a window change.
        var clear = stage != SmartStage.StatusBar && top >= area.Top && bottom <= area.Limit
            && (top >= area.Header + gap || bottom <= area.Header)
            && !obstacles.Any(rect => rect.Overlaps(x, width, gap)
                && rect.Bottom + gap > top && rect.Top - gap < bottom);
        if (clear)
            return new(currentY, (int)Math.Clamp(165 + distance * .8f, 170, 280), false);

        // Reveal inside the safe destination, from the direction of travel.
        var inset = Math.Min(12 * area.Density, height * .24f);
        return new(Math.Clamp(currentY, y - inset, y + inset), 200, true);
    }
}

// Accessibility reports intermediate, translated activity bounds during a slide.
// Clipping those frames to the display can shrink a full-width lyric to a sliver.
internal sealed class AnchorWindowTransition
{
    private int _deferred;
    private (int Window, int Left, int Top, int Width, int Height) _lastFrame;

    internal bool ShouldDefer(int left, int top, int width, int height, int screenWidth, int screenHeight,
        int windowId = 0)
    {
        // WeChat's return animation on HyperOS rounds a 1220px window to 1219px.
        const int tolerance = 2;
        var fullWidth = screenWidth > 0 && Math.Abs(width - screenWidth) <= tolerance;
        var fullHeight = screenHeight > 0 && height >= screenHeight - tolerance;
        var shifted = Math.Abs(left) > tolerance ||
            (Math.Abs(top) > tolerance && Math.Abs(height - screenHeight) <= tolerance);
        // HyperOS scales the incoming activity as it slides in. A partially
        // off-screen frame can retain the display's aspect ratio but not its size.
        var overEdge = left < 0 || top < 0 || left + width > screenWidth || top + height > screenHeight;
        var scaledSlide = screenWidth > 0 && screenHeight > 0 && width > 0 && height > 0
            && overEdge && Math.Abs(width - height * (double)screenWidth / screenHeight) <= tolerance;
        if (!shifted || (!scaledSlide && !(fullWidth && fullHeight)))
        {
            Reset();
            return false;
        }

        // During rapid switching there may be no stable read between two apps.
        // Only repeated samples of the same offset window count as stationary.
        var frame = (windowId, left, top, width, height);
        if (_lastFrame != frame) _deferred = 0;
        _lastFrame = frame;
        if (_deferred >= 3) return false;
        _deferred++;
        return true;
    }

    internal void Reset() => _deferred = 0;
}

// All coordinates are screen pixels. Measure the actual Android font and padding for
// each candidate; the selected profile is temporary and never edits saved settings.
internal sealed record SmartArea(int Left, int Top, int Right, int Bottom,
    int Header, bool HasHeader, int Limit, float Density)
{
    private int Dp(int value) => (int)MathF.Round(value * Density);

    internal bool CanRetain(SmartPlacement previous, IReadOnlyList<AnchorObstacle> obstacles,
        bool bilingual, StatusBarLyricsOptions? fallback)
    {
        var (stage, x, y, width, height) = previous;
        if (stage == SmartStage.Hidden || (stage == SmartStage.Bilingual && !bilingual)
            || x < Left || x + width > Right || y < Top || y + height > Bottom) return false;
        if (stage == SmartStage.StatusBar)
            return fallback != null && y == Top + Dp(fallback.GapDp)
                && fallback.Place(Right - Left, Density) == (x - Left, width)
                && !CoversInput(obstacles, x, y, width, height);
        return LyricsAnchor.Place(obstacles, x, width, Top, Header, Limit, Dp(4),
            height, Dp(72), y, HasHeader) == y;
    }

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

        // A fallback strip may cover a dense feed, but must leave editors readable.
        if (fallback == null) return default;
        var (offset, width) = fallback.Place(available, Density);
        int y = Top + Dp(fallback.GapDp);
        int h = measure(SmartStage.StatusBar, width);
        return y + h <= Bottom && !CoversInput(obstacles, Left + offset, y, width, h)
            ? new(SmartStage.StatusBar, Left + offset, y, width, h) : default;
    }

    private static bool CoversInput(IReadOnlyList<AnchorObstacle> obstacles, int x, int y, int width, int height) =>
        obstacles.Any(rect => rect.IsTextInput && rect.Overlaps(x, width, 0)
            && rect.Top < y + height && rect.Bottom > y);

    private static readonly SmartStage[] SingleLineStages = [SmartStage.Original, SmartStage.Compact];
}

internal static class LyricsAnchor
{
    // A touch-modal dialog can be the only application window exposed by
    // accessibility. Require precise centering on both axes in this case.
    internal static bool IsIsolatedDialog(AnchorObstacle child, AnchorObstacle content, int tolerance) =>
        IsCenteredDialog(child, content)
        && Math.Abs((child.Left - content.Left) - (content.Right - child.Right)) <= tolerance
        && Math.Abs((child.Top - content.Top) - (content.Bottom - child.Bottom)) <= tolerance;

    // A centered child window over the same app is a dialog, not a new page
    // to anchor inside. Compare with the parent, not the physical display.
    internal static bool IsCenteredDialog(AnchorObstacle child, AnchorObstacle parent)
    {
        var width = parent.Right - parent.Left;
        var height = parent.Bottom - parent.Top;
        var left = child.Left - parent.Left;
        var right = parent.Right - child.Right;
        return width > 0 && height > 0 && left >= width * .05 && right >= width * .05
            && Math.Abs(left - right) <= width * .05
            && child.Top - parent.Top >= height * .1 && parent.Bottom - child.Bottom >= height * .1;
    }

    // A wide scroll surface starting near the top identifies the page body even
    // when a custom UI exposes no toolbar and only a single button far below it.
    // A list keeps its viewport while its rows stretch away from the toolbar
    // during overscroll. The transient gap belongs to the list, too.
    internal static bool ReserveListViewport(string kind, bool scrollable) =>
        scrollable && (kind.EndsWith("ListView", StringComparison.Ordinal)
            || kind.EndsWith("RecyclerView", StringComparison.Ordinal));

    internal static bool IsPageBody(int left, int top, int width, int height,
        int windowWidth, int windowHeight, int headerLimit) =>
        top >= 0 && top <= headerLimit && left >= 0 && left + width <= windowWidth
        && width >= windowWidth * .8 && height >= windowHeight * .6;

    internal static int? Place(IReadOnlyList<AnchorObstacle> obstacles, int x, int width,
        int top, int header, int limit, int gap, int height, int maxDrop, int? previous, bool hasHeader)
    {
        // Don't chase gaps deep in the content (e.g. between a title and an
        // animated canvas). Prefer a shorter line near the toolbar instead.
        int start = Math.Max(top, header) + gap;
        // A safe slot above the title must not jump below it every time a row
        // scrolls away, only to jump straight back on the next snapshot.
        if (hasHeader && previous is { } y && y + height <= header
            && Find(obstacles, x, width, top + gap, Math.Min(limit, header), gap, height, y) == y)
            return y;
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
