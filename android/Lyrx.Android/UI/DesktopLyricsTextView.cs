using Android.Content;
using Android.Graphics;
using Android.Widget;
using GraphicsPaint = Android.Graphics.Paint;

namespace Musebase.Android.UI;

internal sealed class DesktopLyricsTextView(Context context) : TextView(context)
{
    private bool _outlineEnabled;
    private float? _highlightEdge;
    private bool _rightToLeft;
    private Color _start, _end, _unsung = Color.White;
    private LinearGradient? _gradient;
    private int _gradientWidth;

    internal void SetColors(int start, int end, int brightness)
    {
        int gray = (brightness * 255 + 50) / 100;
        var unsung = Color.Rgb(gray, gray, gray);
        var first = new Color(start | unchecked((int)0xFF000000));
        var last = new Color(end | unchecked((int)0xFF000000));
        if (_start == first && _end == last && _unsung == unsung) return;
        _start = first;
        _end = last;
        _unsung = unsung;
        _gradientWidth = 0;
        if (_highlightEdge.HasValue) SetTextColor(_unsung);
        Invalidate();
    }

    protected override void OnDetachedFromWindow()
    {
        _gradient?.Dispose();
        _gradient = null;
        _gradientWidth = 0;
        base.OnDetachedFromWindow();
    }

    internal void SetHighlight(float? edge, bool rightToLeft = false)
    {
        if (_highlightEdge == edge && _rightToLeft == rightToLeft) return;
        if (_highlightEdge.HasValue != edge.HasValue)
            SetTextColor(edge.HasValue ? _unsung : Color.White);
        _highlightEdge = edge;
        _rightToLeft = rightToLeft;
        Invalidate();
    }

    public bool OutlineEnabled
    {
        get => _outlineEnabled;
        set
        {
            if (_outlineEnabled == value) return;
            _outlineEnabled = value;
            Invalidate();
        }
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_outlineEnabled && Layout is { } layout)
        {
            // Draw the same Android text layout twice so wrapping, shaping and ellipses align.
            var paint = layout.Paint;
            var style = paint.GetStyle();
            var width = paint.StrokeWidth;
            var join = paint.StrokeJoin;
            var color = paint.Color;
            var state = canvas.Save();
            try
            {
                canvas.Translate(CompoundPaddingLeft, TotalPaddingTop);
                paint.SetStyle(GraphicsPaint.Style.Stroke);
                paint.StrokeWidth = UiHelpers.Dp(Context!, 2.25f);
                paint.StrokeJoin = GraphicsPaint.Join.Round;
                paint.Color = Color.Argb(240, 12, 13, 17);
                layout.Draw(canvas);
            }
            finally
            {
                paint.SetStyle(style);
                paint.StrokeWidth = width;
                paint.StrokeJoin = join;
                paint.Color = color;
                canvas.RestoreToCount(state);
            }
        }
        base.OnDraw(canvas);
        if (_highlightEdge is not { } edge || Layout is not { } lyrics) return;

        // Reuse the existing glyphs and outline, without rebuilding spans during playback.
        var fill = lyrics.Paint;
        var original = fill.Color;
        var saved = canvas.Save();
        try
        {
            canvas.Translate(CompoundPaddingLeft, TotalPaddingTop);
            if (_rightToLeft)
                canvas.ClipRect(edge, 0f, (float)lyrics.Width, lyrics.Height);
            else
                canvas.ClipRect(0f, 0f, edge, (float)lyrics.Height);
            fill.Color = _start;
            if (_start != _end && lyrics.Width > 0)
            {
                // Anchor to the full text, so the gradient stays still as the clip advances.
                var width = _rightToLeft ? -lyrics.Width : lyrics.Width;
                if (_gradientWidth != width)
                {
                    _gradient?.Dispose();
                    _gradient = new LinearGradient(_rightToLeft ? lyrics.Width : 0, 0,
                        _rightToLeft ? 0 : lyrics.Width, 0, _start, _end, Shader.TileMode.Clamp!);
                    _gradientWidth = width;
                }
                fill.SetShader(_gradient);
            }
            lyrics.Draw(canvas);
        }
        finally
        {
            if (_start != _end) fill.SetShader(null);
            fill.Color = original;
            canvas.RestoreToCount(saved);
        }
    }
}
