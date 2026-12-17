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
    internal Color KaraokeColor { get; set; }

    internal void SetHighlight(float? edge, bool rightToLeft = false)
    {
        if (_highlightEdge == edge && _rightToLeft == rightToLeft) return;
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
            fill.Color = KaraokeColor;
            lyrics.Draw(canvas);
        }
        finally
        {
            fill.Color = original;
            canvas.RestoreToCount(saved);
        }
    }
}
