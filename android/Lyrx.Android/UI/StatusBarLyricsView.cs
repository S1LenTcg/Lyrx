using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.OS;
using Android.Widget;
using Musebase.Android.Services;

namespace Musebase.Android.UI;

// Shared by status mode, the calibration page and each scrolling smart-lyrics row.
internal sealed class StatusBarLyricsView : FrameLayout
{
    private readonly DesktopLyricsTextView _line;
    private readonly Java.Lang.Runnable _frame;
    private StatusBarLine _content = new("", 0);
    private StatusBarTimeline? _timeline;
    private long _tick;
    private bool _framePending;
    private bool _rtl;
    private int _overflow;
    private int _viewportWidth;
    private int _textPadding;
    private float _translation;
    private readonly int _fadeLength;
    private double _elapsed;
    private bool _scroll;
    private bool _awaitingLayout;
    private bool _sampleHighlight;
    private bool _highlight = true;

    internal StatusBarLyricsView(Context context) : base(context)
    {
        _frame = new Java.Lang.Runnable(Interpolate);
        _fadeLength = Math.Max(1, UiHelpers.Dp(context, 12));
        SetWillNotDraw(false);
        SetFadingEdgeLength(_fadeLength);
        _line = new DesktopLyricsTextView(context) { Gravity = GravityFlags.Center };
        _line.SetIncludeFontPadding(false);
        _line.SetMaxLines(1);
        _line.SetTextColor(Color.White);
        _line.SetShadowLayer(UiHelpers.Dp(context, 1.5f), 0, UiHelpers.Dp(context, 0.5f),
            Color.Argb(180, 0, 0, 0));
        AddView(_line, new LayoutParams(LayoutParams.WrapContent, LayoutParams.WrapContent));
    }

    internal void ApplyStyle(StatusBarLyricsOptions style)
    {
        _highlight = style.Karaoke;
        ApplyColors(style);
        var ctx = Context!;
        _line.SetTextSize(ComplexUnitType.Sp, style.FontSp);
        UiHelpers.SetFontWeight(_line, style.Weight);
        _line.OutlineEnabled = !style.Capsule;
        _line.Alpha = style.Opacity / 100f;
        var x = UiHelpers.Dp(ctx, style.Capsule ? 9 : 2);
        var y = UiHelpers.Dp(ctx, style.Capsule ? 3 : 2);
        _line.SetPadding(x, y, x, y);
        _textPadding = x;
        Background = style.Capsule ? UiHelpers.RoundedRect(ctx,
            Color.Argb(200 * style.Opacity / 100, 20, 21, 25), 24) : null;
        ClipToOutline = style.Capsule;
    }

    internal void ApplyRowStyle(float sp, FloatingLyricsStyle style, bool translation)
    {
        _highlight = style.Karaoke && !translation;
        if (!_highlight) _line.SetHighlight(null);
        ApplyColors(style);
        Background = null;
        ClipToOutline = false;
        _line.Alpha = 1f;
        _line.SetTextSize(ComplexUnitType.Sp, sp);
        UiHelpers.SetFontWeight(_line, translation ? UiHelpers.FontWeightRegular : style.Weight);
        _line.OutlineEnabled = !style.Capsule;
        _textPadding = UiHelpers.Dp(Context!, 2);
        _line.SetPadding(_textPadding, translation ? UiHelpers.Dp(Context!, 3) : 0, _textPadding, 0);
    }

    internal void ApplyColors(LyricsAppearance style)
    {
        if (!_highlight) return;
        var colors = style.Colors(style.ColorMode == "cover" ? LyrxApp.Instance.NowPlaying.CoverHighlight : null);
        _line.SetColors(colors.Start, colors.End, style.UnsungBrightness);
    }

    internal void ShowSample(string text, bool highlight)
    {
        SetLine(new StatusBarLine(text, 0));
        _sampleHighlight = highlight;
        RequestLayout();
    }

    internal void SetLine(StatusBarLine content, double elapsed = 0)
    {
        var scroll = double.IsFinite(content.Span) && content.Span > 0 && ValueAnimator.AreAnimatorsEnabled();
        if (_content == content && _scroll == scroll && !_sampleHighlight)
        {
            UpdateProgress(elapsed);
            return;
        }
        StopFrames();
        _sampleHighlight = false;
        _content = content;
        _timeline = null;
        _elapsed = elapsed;
        _awaitingLayout = true;
        _line.SetHighlight(null);
        _scroll = scroll;
        _line.Ellipsize = _scroll ? null : TextUtils.TruncateAt.End;
        _line.Text = content.Text.Replace('\n', ' ').Replace('\r', ' ');
        RequestLayout();
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var width = MeasureSpec.GetSize(widthMeasureSpec);
        _line.Measure(MeasureSpec.MakeMeasureSpec(width, _scroll ? MeasureSpecMode.Unspecified : MeasureSpecMode.AtMost),
            MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
        SetMeasuredDimension(ResolveSize(_line.MeasuredWidth, widthMeasureSpec),
            ResolveSize(_line.MeasuredHeight, heightMeasureSpec));
    }

    protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
    {
        var x = Math.Max(0, (Width - _line.MeasuredWidth) / 2);
        _line.Layout(x, 0, x + _line.MeasuredWidth, _line.MeasuredHeight);
        var layout = _line.Layout;
        _rtl = layout?.GetParagraphDirection(0) == TextLayoutDirection.RightToLeft;
        _viewportWidth = Width;
        _overflow = Math.Max(0, _line.Width - _viewportWidth);
        // Disabling system animations stops marquee motion. Keep the sung
        // portion visible on untruncated lines using engine ticks alone.
        var staticHighlight = _highlight && layout != null && layout.GetEllipsisCount(0) == 0;
        _timeline = layout != null && (staticHighlight || (_scroll && _overflow > 0))
            ? StatusBarTimeline.Create(_content, layout.GetPrimaryHorizontal) : null;
        HorizontalFadingEdgeEnabled = _scroll && _overflow > 0;
        _awaitingLayout = false;
        if (_sampleHighlight && layout != null)
            _line.SetHighlight(layout.Width * 0.52f, _rtl);
        else
            DrawProgress(_elapsed);
    }

    protected override float LeftFadingEdgeStrength =>
        Math.Clamp(-_translation / _fadeLength, 0, 1);

    protected override float RightFadingEdgeStrength =>
        Math.Clamp((_overflow + _translation) / _fadeLength, 0, 1);

    internal void UpdateProgress(double seconds, bool interpolate = true)
    {
        if (!double.IsFinite(seconds)) return;
        _elapsed = seconds;
        if (_awaitingLayout || (_timeline == null && (!_scroll || _overflow == 0))) return;
        DrawProgress(seconds);
        if (!_scroll) return;
        _tick = SystemClock.UptimeMillis();
        if (!interpolate || !IsAttachedToWindow) return;
        // Predict at most one engine tick. Skip idle sections and stop when ticks stop.
        var moving = _timeline is { } timeline
            ? timeline.PositionAt(seconds) != timeline.PositionAt(seconds + 0.1)
            : StatusBarLyricsOptions.ScrollFraction(seconds, _content.Span)
                != StatusBarLyricsOptions.ScrollFraction(seconds + 0.1, _content.Span);
        if (!moving) StopFrames();
        else if (!_framePending)
        {
            _framePending = true;
            PostOnAnimation(_frame);
        }
    }

    private void Interpolate()
    {
        _framePending = false;
        if (_awaitingLayout || !IsAttachedToWindow) return;
        var ms = SystemClock.UptimeMillis() - _tick;
        DrawProgress(_elapsed + Math.Min(100, ms) / 1000.0);
        if (ms < 100)
        {
            _framePending = true;
            PostOnAnimation(_frame);
        }
    }

    private void DrawProgress(double seconds)
    {
        if (_timeline != null)
        {
            var edge = _timeline.PositionAt(seconds);
            _line.SetHighlight(_highlight ? edge : null, _rtl);
            MoveTo(StatusBarTimeline.Translation(edge + _textPadding, _viewportWidth, _viewportWidth + _overflow));
        }
        else
        {
            _line.SetHighlight(null);
            MoveTo(StatusBarTimeline.LineTranslation(seconds, _content.Span, _overflow, _rtl));
        }
    }

    private void MoveTo(float x)
    {
        if (_translation == x) return;
        _translation = x;
        _line.TranslationX = x;
        Invalidate();
    }

    private void StopFrames()
    {
        if (_framePending) RemoveCallbacks(_frame);
        _framePending = false;
    }

    protected override void OnDetachedFromWindow()
    {
        StopFrames();
        base.OnDetachedFromWindow();
    }
}
