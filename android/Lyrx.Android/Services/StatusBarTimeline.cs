using Musebase.Engine;

namespace Musebase.Android.Services;

// Keep the displayed text and its timing together, including during a pending crossfade.
internal sealed record StatusBarLine(string Text, double Span, IReadOnlyList<KaraokeMark>? Marks = null,
    double? Duration = null, int LeadingSpaces = 0, bool EstimateHighlight = false)
{
    internal static StatusBarLine From(PlaybackViewState state, StatusBarLyricsOptions options)
    {
        if (options.PreferTranslation && !string.IsNullOrWhiteSpace(state.LineTranslation))
            return new(state.LineTranslation.Trim(), state.LineSpanSeconds);

        return Original(state, options.Karaoke) with { EstimateHighlight = options.Karaoke };
    }

    internal static StatusBarLine Original(PlaybackViewState state, bool useTiming = true)
    {
        var raw = state.LineContent ?? "";
        return new(raw.Trim(), state.LineSpanSeconds, useTiming ? state.Karaoke : null,
            state.KaraokeDurationSeconds, raw.Length - raw.TrimStart().Length);
    }
}

// Resolve UTF-16 boundaries through the actual shaped Android layout once per line.
// The drawing loop only looks up positions and interpolates between adjacent marks.
internal sealed class StatusBarTimeline
{
    private readonly record struct Point(double Time, float X);
    private readonly List<Point> _points = new();

    internal static StatusBarTimeline? Create(StatusBarLine line, Func<int, float> position)
    {
        if (line.Text.Length == 0) return null;
        if (line.Marks is { Count: > 0 } marks && TryBuild(line, marks, position) is { } timed)
            return timed;
        // Only status lyrics opt in. Spread an untimed line over whole graphemes
        // so emoji and combining marks never get separate timing slots.
        if (!line.EstimateHighlight || !double.IsFinite(line.Span) || line.Span <= 0) return null;
        var starts = System.Globalization.StringInfo.ParseCombiningCharacters(line.Text);
        var estimated = new KaraokeMark[starts.Length];
        for (var i = 1; i < starts.Length; i++)
            estimated[i - 1] = new(starts[i], line.Span * i / starts.Length);
        estimated[^1] = new(line.Text.Length, line.Span);
        return TryBuild(line with { LeadingSpaces = 0 }, estimated, position);
    }

    private static StatusBarTimeline? TryBuild(StatusBarLine line, IReadOnlyList<KaraokeMark> marks,
        Func<int, float> position)
    {
        var length = line.Text.Length;
        var start = position(0);
        var end = position(length);
        if (!float.IsFinite(start) || !float.IsFinite(end) || start == end) return null;
        var direction = Math.Sign(end - start);
        var timeline = new StatusBarTimeline();
        var points = timeline._points;
        points.Add(new(0, start));
        var previous = 0;
        foreach (var mark in marks)
        {
            if (mark.Index < 0 || !double.IsFinite(mark.Time) || mark.Time < points[^1].Time)
                return null;
            var index = Math.Clamp(mark.Index - line.LeadingSpaces, 0, length);
            if (index > 0 && index < length && char.IsSurrogatePair(line.Text, index - 1)) index++;
            if (index < previous) return null;
            if (index == previous && mark.Time == points[^1].Time) continue;
            var x = position(index);
            // A single clip cannot follow runs with opposing visual directions.
            if (!float.IsFinite(x) || (x - points[^1].X) * direction < 0 || (end - x) * direction < 0)
                return null;
            points.Add(new(mark.Time, x));
            previous = index;
            if (index == length) break;
        }
        if (previous == 0 || points[^1].Time <= 0) return null;
        if (previous < length)
        {
            var duration = line.Duration is { } d && double.IsFinite(d) && d > points[^1].Time
                ? d : line.Span;
            if (!double.IsFinite(duration) || duration <= points[^1].Time) return null;
            points.Add(new(duration, end));
        }
        return timeline;
    }

    internal float PositionAt(double elapsed)
    {
        if (elapsed < 0) return _points[0].X;
        if (elapsed >= _points[^1].Time) return _points[^1].X;
        var lo = 0;
        var hi = _points.Count - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (_points[mid].Time <= elapsed) lo = mid;
            else hi = mid;
        }
        var a = _points[lo];
        var b = _points[hi];
        return a.X + (b.X - a.X) * (float)((elapsed - a.Time) / (b.Time - a.Time));
    }

    internal static float Translation(float x, int width, int contentWidth) =>
        -Math.Clamp(x - width / 2f, 0, Math.Max(0, contentWidth - width));

    internal static float LineTranslation(double seconds, double span, int overflow, bool rtl)
    {
        var fraction = StatusBarLyricsOptions.ScrollFraction(seconds, span);
        return -overflow * (rtl ? 1 - fraction : fraction);
    }
}
