namespace Musebase.Android.Services;

public sealed class StatusBarLyricsOptions
{
    public const int DefaultHighlight = 0x5BFFB3;
    public int HighlightRgb { get; set; } = DefaultHighlight;
    public int FontSp { get; set; } = 12;
    public int Weight { get; set; } = 500;
    public int Opacity { get; set; } = 100;
    public int WidthPercent { get; set; } = 75;
    public int OffsetDp { get; set; }
    public int GapDp { get; set; } = 2;
    public bool Capsule { get; set; }
    public bool PreferTranslation { get; set; }
    public bool Karaoke { get; set; } = true;
    public bool HideInLandscape { get; set; } = true;

    internal void Normalize()
    {
        if (HighlightRgb is < 0 or > 0xFFFFFF) HighlightRgb = DefaultHighlight;
        FontSp = Math.Clamp(FontSp, 10, 20);
        Weight = Weight is 400 or 500 or 700 ? Weight : 500;
        Opacity = Math.Clamp(Opacity, 30, 100);
        WidthPercent = Math.Clamp(WidthPercent, 40, 100);
        OffsetDp = Math.Clamp(OffsetDp, -80, 80);
        GapDp = Math.Clamp(GapDp, 0, 64);
    }

    internal (int Left, int Width) Place(int available, float density)
    {
        var width = Math.Clamp((int)MathF.Round(available * WidthPercent / 100f), 1, available);
        var center = (available - width) / 2;
        return (Math.Clamp(center + (int)MathF.Round(OffsetDp * density), 0, available - width), width);
    }

    internal static float ScrollFraction(double seconds, double span) =>
        span > 0 ? (float)Math.Clamp((seconds / span - 0.1) / 0.8, 0, 1) : 0;
}
