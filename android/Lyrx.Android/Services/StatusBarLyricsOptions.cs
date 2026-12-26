namespace Musebase.Android.Services;

public abstract record LyricsAppearance
{
    public const int DefaultHighlight = 0x80AEFF;
    public string? HighlightMode { get; set; }
    public int UnsungBrightness { get; set; } = 72;
    // Before the mode field existed, only the RGB value was stored.
    internal string ColorMode => HighlightMode ?? (HighlightRgb is 0x5BFFB3 or DefaultHighlight ? "cover" : "solid");
    internal (int Start, int End) Colors(int? cover) => ColorMode switch
    {
        "cover" => (cover ?? DefaultHighlight, cover ?? DefaultHighlight),
        "dusk" => (0x80AEFF, 0xC09AF5),
        "sunset" => (0xFFBA80, 0xE98BA7),
        _ => (HighlightRgb, HighlightRgb),
    };

    public int HighlightRgb { get; set; } = DefaultHighlight;
    public abstract int FontSp { get; set; }
    public int Weight { get; set; } = 500;
    public int Opacity { get; set; } = 100;
    public bool Capsule { get; set; }
    public bool Karaoke { get; set; }
    public bool HideInLandscape { get; set; }

    internal void CopyAppearanceTo(LyricsAppearance target)
    {
        target.FontSp = FontSp;
        target.Weight = Weight;
        target.Capsule = Capsule;
        target.Opacity = Opacity;
        target.Karaoke = Karaoke;
        target.HighlightRgb = HighlightRgb;
        target.HighlightMode = ColorMode;
        target.UnsungBrightness = UnsungBrightness;
    }

    internal void NormalizeAppearance()
    {
        if (HighlightRgb is < 0 or > 0xFFFFFF) HighlightRgb = DefaultHighlight;
        if (HighlightMode is not ("cover" or "solid" or "dusk" or "sunset")) HighlightMode = null;
        HighlightMode = ColorMode;
        UnsungBrightness = Math.Clamp(UnsungBrightness, 45, 100);
        FontSp = Math.Clamp(FontSp, 10, 20);
        Weight = Weight is 400 or 500 or 600 or 700 ? Weight : 500;
        Opacity = Math.Clamp(Opacity, 30, 100);
    }
}

public sealed record StatusBarLyricsOptions : LyricsAppearance
{
    public StatusBarLyricsOptions()
    {
        Karaoke = true;
        HideInLandscape = true;
    }

    public override int FontSp { get; set; } = 12;
    public int WidthPercent { get; set; } = 75;
    public int OffsetDp { get; set; }
    public int GapDp { get; set; } = 2;
    public bool PreferTranslation { get; set; }

    internal string ContentMode => PreferTranslation ? "translation" : Karaoke ? "karaoke" : "original";
    internal string ContentLabel => PreferTranslation ? "优先译文" : Karaoke ? "逐字高亮" : "仅原文";

    internal void SelectContent(string mode)
    {
        PreferTranslation = mode == "translation";
        if (!PreferTranslation) Karaoke = mode == "karaoke";
    }

    internal void Normalize()
    {
        NormalizeAppearance();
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
